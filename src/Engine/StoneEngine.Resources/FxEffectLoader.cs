using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Core;

namespace StoneEngine.Resources
{
    /// <summary>
    /// 支持 .fx 源码自动编译的效果加载器（<see cref="IAssetLoader{T}"/> for <see cref="Effect"/>）。
    /// <list type="bullet">
    /// <item>uri 以 <c>.fx</c> 结尾：优先读取构建期产物（同名 <c>.mgfxo</c>，存在且不旧）；
    ///   缺失/过旧时在 <c>DEBUG</c>（运行环境携带 mgfxc 运行包）下调用
    ///   <see cref="RuntimeShaderCompiler"/> 即时编译落盘；失败则警告并返回 null（安全退回）。</item>
    /// <item>其它 uri（<c>.mgfxo</c>、<c>res:</c> 嵌入资源）：委托 <see cref="EffectLoader"/>，保持原行为。</item>
    /// </list>
    /// 注册方式：<c>rm.Register&lt;Effect&gt;("glow", "Shaders/glow.fx")</c> 后
    /// <c>rm.Load&lt;Effect&gt;("glow")</c> / <c>rm.TryLoadEffect("glow")</c> 使用。
    /// </summary>
    public sealed class FxEffectLoader : IAssetLoader<Effect>
    {
        private readonly EffectLoader _inner = new EffectLoader();
        private readonly HashSet<string> _warned = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>后台 IO：返回 .mgfxo 字节（必要时先自动编译 .fx）。</summary>
        /// <param name="ctx">加载上下文。</param>
        /// <returns>效果字节；失败返回 null（上游已警告）。</returns>
        public byte[] LoadBytes(ResourceContext ctx)
        {
            string uri = ctx.Uri;
            if (uri == null) return null;

            // 嵌入资源 / .mgfxo / 其他：维持原 EffectLoader 行为
            if (uri.StartsWith("res", StringComparison.OrdinalIgnoreCase))
                return _inner.LoadBytes(ctx);
            if (!uri.EndsWith(".fx", StringComparison.OrdinalIgnoreCase))
                return _inner.LoadBytes(ctx);

            return LoadFxBytes(ctx);
        }

        private byte[] LoadFxBytes(ResourceContext ctx)
        {
            string fxPath = Path.Combine(ctx.BaseDirectory ?? string.Empty, ctx.Uri);
            string mgfxoPath = Path.ChangeExtension(fxPath, ".mgfxo");
            if (!File.Exists(fxPath))
            {
                WarnOnce(ctx.Uri, "源 .fx 不存在：" + fxPath);
                return null;
            }

            // 1) 构建期产物可用（Debug/Release 通用）→ 直读
            if (File.Exists(mgfxoPath) &&
                File.GetLastWriteTimeUtc(mgfxoPath) >= File.GetLastWriteTimeUtc(fxPath))
                return File.ReadAllBytes(mgfxoPath);

            // 2) 缺失/过旧：仅开发模式（构建期随包投放了编译器）即时编译落盘
#if DEBUG
            if (RuntimeShaderCompiler.TryCompile(fxPath, mgfxoPath, out string err))
                return File.ReadAllBytes(mgfxoPath);
            WarnOnce(ctx.Uri, "自动编译失败：" + err);
#else
            WarnOnce(ctx.Uri, "缺少编译产物 '" + mgfxoPath + "'（Release 构建不携带编译器，请让游戏工程接入构建期自动编译）");
#endif
            return null;
        }

        /// <summary>主线程构造：从 .mgfxo 字节创建 <see cref="Effect"/>；raw 为空时安全返回 null。</summary>
        public Effect Construct(byte[] raw, ResourceContext ctx)
        {
            if (raw == null || raw.Length == 0) return null;  // 上游加载失败已警告，安全退回
            return _inner.Construct(raw, ctx);
        }

        /// <summary>释放 GPU 效果资源。</summary>
        public void Release(Effect asset) => _inner.Release(asset);

        private void WarnOnce(string uri, string detail)
        {
            if (_warned.Add(uri))
                Debug.WriteLine($"[ResourceManager] 效果资源 '{uri}' 异常：{detail}（已安全回退为 null）");
        }
    }

    /// <summary>
    /// 运行时兜底编译器：进程外调用构建期投放的 mgfxc 运行包，把 .fx 编译为 .mgfxo。
    /// 命令行与 tools/recompile-shaders.sh 保持一致（/Profile:DirectX_11）。
    /// </summary>
    internal static class RuntimeShaderCompiler
    {
        private const string Profile = "DirectX_11";

        /// <summary>定位随 Debug 构建投放的 mgfxc 运行包入口（AppContext.BaseDirectory 下）。</summary>
        public static string ResolveMgfxcDll()
        {
            string p = Path.Combine(AppContext.BaseDirectory, "StoneEngineBuildTools", "mgfxc", "mgfxc.dll");
            return File.Exists(p) ? p : null;
        }

        /// <summary>编译 .fx → .mgfxo；成功返回 true。失败时 error 携带 mgfxc 诊断文本。</summary>
        public static bool TryCompile(string fxPath, string mgfxoPath, out string error)
        {
            error = null;
            string mgfxc = ResolveMgfxcDll();
            if (mgfxc == null)
            {
                error = "未找到 mgfxc 运行包（" + Path.Combine("StoneEngineBuildTools", "mgfxc") + "，需 Debug 构建生成）";
                return false;
            }
            string dir = Path.GetDirectoryName(mgfxoPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            var psi = new ProcessStartInfo
            {
                FileName = "dotnet",
                Arguments = $"\"{mgfxc}\" \"{fxPath}\" \"{mgfxoPath}\" /Profile:{Profile}",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            try
            {
                using var p = System.Diagnostics.Process.Start(psi);
                if (p == null) { error = "dotnet 启动失败"; return false; }
                string stdout = p.StandardOutput.ReadToEnd();
                string stderr = p.StandardError.ReadToEnd();
                if (!p.WaitForExit(60000))
                {
                    try { p.Kill(); } catch { /* 忽略 */ }
                    error = "编译超时（60s）";
                    return false;
                }
                if (p.ExitCode != 0)
                {
                    error = string.Join(Environment.NewLine, stderr.Trim(), stdout.Trim());
                    if (string.IsNullOrWhiteSpace(error)) error = "mgfxc 退出码 " + p.ExitCode;
                    return false;
                }
                return File.Exists(mgfxoPath);
            }
            catch (Exception ex)
            {
                error = ex.GetType().Name + ": " + ex.Message;
                return false;
            }
        }
    }

    /// <summary><see cref="IResourceManager"/> 的效果资产安全加载扩展。</summary>
    public static class ResourceFxExtensions
    {
        /// <summary>
        /// 安全加载效果资产：内部 <see cref="IResourceManager.Load{T}"/>，任何失败
        /// （未注册/编译失败/类型不符）都记录警告并返回 null，**不抛异常**。
        /// 适合对"资源异常应优雅降级"的渲染路径（缺失时由调用方跳过效果绘制）。
        /// </summary>
        /// <param name="rm">资源管理器。</param>
        /// <param name="name">效果资产名（注册时用的 key）。</param>
        /// <returns>Effect；失败返回 null。</returns>
        public static Effect TryLoadEffect(this IResourceManager rm, string name)
        {
            if (rm == null) return null;
            try
            {
                return rm.Load<Effect>(name);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[ResourceManager] TryLoadEffect('{name}') 失败，已安全回退为 null：{ex.GetType().Name} {ex.Message}");
                return null;
            }
        }
    }
}