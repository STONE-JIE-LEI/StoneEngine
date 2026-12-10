using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework.Graphics;

namespace StoneEngine.Rendering.Shader
{
    /// <summary>
    /// 工程 shader 的<b>按名加载与缓存</b>。
    /// <para>
    /// 资源名约定 = 工程 <c>Content/</c> 下 <c>.fx</c> 的相对路径（<b>去扩展名</b>），
    /// 如 <c>Shaders/sprite_tint</c> —— 检查器下拉里显示的就是它。
    /// </para>
    /// <para>
    /// ★ 加载的是<b>编译产物</b> <c>.mgfxo</c>：编辑器只负责"按名找产物 + 加载"，
    /// <b>不负责编译</b>（.fx → .mgfxo 由游戏工程构建期 targets 或手工 mgfxc 产出）。
    /// 产物缺失时<b>显式告警并附编译命令</b>，不静默失效。
    /// </para>
    /// <para>
    /// 缓存按名去重：同一 shader 被多个 Sprite 引用只加载一次
    /// （<see cref="Shader"/> 持有 <see cref="Effect"/>，每个 Sprite 各自 new 会重复占用 GPU 资源）。
    /// </para>
    /// </summary>
    public static class ShaderLibrary
    {
        private static readonly Dictionary<string, Shader> _cache = new(StringComparer.OrdinalIgnoreCase);
        private static readonly List<string> _searchRoots = new();
        private static readonly HashSet<string> _warned = new(StringComparer.Ordinal);
        private static readonly List<string> _warnings = new();

        /// <summary>本会话累计的去重告警（供编辑器控制台 / 自检查看）。</summary>
        public static IReadOnlyList<string> Warnings => _warnings;

        /// <summary>当前生效的产物搜索根（按优先级，供诊断显示）。</summary>
        public static IReadOnlyList<string> SearchRoots => _searchRoots;

        /// <summary>
        /// 设置产物搜索根（按优先级）。宿主调用：
        /// 编辑器传 <c>Project.ContentDir</c>（源码同目录产物）+ 运行目录的 <c>Content</c>（构建产物）；
        /// 游戏运行时传 <c>Content.RootDirectory</c> 的绝对路径。
        /// </summary>
        public static void SetSearchRoots(params string?[] roots)
        {
            _searchRoots.Clear();
            foreach (var r in roots)
                if (!string.IsNullOrWhiteSpace(r) && !_searchRoots.Contains(r!)) _searchRoots.Add(r!);
        }

        /// <summary>清空缓存与告警（编辑器换工程 / 停播时调用）。</summary>
        public static void Clear()
        {
            _cache.Clear();
            _warned.Clear();
            _warnings.Clear();
        }

        /// <summary>
        /// 按名取 shader（缓存命中直接返回）。<paramref name="shaderName"/> 形如 <c>Shaders/sprite_tint</c>；
        /// 空名 / 产物缺失 / 加载失败均返回 null，并记录一条去重告警。
        /// </summary>
        public static Shader? Get(GraphicsDevice? graphicsDevice, string? shaderName)
        {
            if (string.IsNullOrWhiteSpace(shaderName)) return null;
            if (graphicsDevice == null) return null;
            if (_cache.TryGetValue(shaderName!, out var cached)) return cached;

            string? mgfxo = ResolveMgfxoPath(shaderName!);
            if (mgfxo == null)
            {
                // 区分"没编译"与"名字写错"：前者源码存在，提示更准确
                bool sourceThere = SourceExists(shaderName!);
                Warn($"[Shader] 找不到着色器《{shaderName}》的编译产物 .mgfxo" +
                     (sourceThere ? "（源码 .fx 存在 → 尚未编译）" : "（源码 .fx 也不存在 → 名字可能写错）") +
                     $"。搜索根：{string.Join(" | ", _searchRoots)}。" +
                     $"编译：dotnet <mgfxc.dll> \"{shaderName}.fx\" \"{shaderName}.mgfxo\" /Profile:DirectX_11");
                return null;
            }

            try
            {
                var shader = Shader.FromMGFXOFile(graphicsDevice, mgfxo);
                shader.SourceName = shaderName;   // 回填资源名：.mgfxo 无 Effect 名，日志/检查器靠它显示
                _cache[shaderName!] = shader;
                // 成功也要留痕：否则"没有告警"既可能是加载成功、也可能是这条路径压根没被走到，
                // 用户排障时拿不到任何正向信号（实测反馈"运行时控制台没有任何输出"）。
                StoneEngine.Core.DebugLog.Info($"[Shader] 已加载《{shader.DisplayName}》← {mgfxo}");
                return shader;
            }
            catch (Exception ex)
            {
                Warn($"[Shader] 加载《{shaderName}》失败（{ex.GetType().Name}: {ex.Message}）；产物：{mgfxo}");
                return null;
            }
        }

        /// <summary>
        /// 资源名 → 产物绝对路径（<b>纯函数</b>，可自检）：在搜索根下依次尝试
        /// <c>&lt;root&gt;/&lt;name&gt;.mgfxo</c>，命中即返回；都找不到返回 null。
        /// </summary>
        public static string? ResolveMgfxoPath(string shaderName, IReadOnlyList<string>? roots = null)
        {
            if (string.IsNullOrWhiteSpace(shaderName)) return null;
            roots ??= _searchRoots;
            string rel = shaderName.Replace('/', Path.DirectorySeparatorChar) + ".mgfxo";
            foreach (var root in roots)
            {
                try
                {
                    string p = Path.Combine(root, rel);
                    if (File.Exists(p)) return p;
                }
                catch { /* 非法路径字符：跳过该根 */ }
            }
            return null;
        }

        /// <summary>源码 <c>.fx</c> 是否存在 —— 用于把"没编译"与"名字写错"区分开。</summary>
        public static bool SourceExists(string shaderName, IReadOnlyList<string>? roots = null)
        {
            if (string.IsNullOrWhiteSpace(shaderName)) return false;
            roots ??= _searchRoots;
            string rel = shaderName.Replace('/', Path.DirectorySeparatorChar) + ".fx";
            foreach (var root in roots)
            {
                try { if (File.Exists(Path.Combine(root, rel))) return true; }
                catch { }
            }
            return false;
        }

        private static void Warn(string message)
        {
            // ★ 同时打到引擎日志（控制台面板可见）—— 只存进 Warnings 列表的话，
            //   用户界面上完全看不到，排障时等于「静默失效」。
            if (_warned.Add(message))
            {
                _warnings.Add(message);
                StoneEngine.Core.DebugLog.Warn(message);
            }
        }
    }
}
