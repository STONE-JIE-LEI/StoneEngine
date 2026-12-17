using System;
using System.Collections.Generic;
using System.IO;
using StoneEngine.Script.Sandbox;

namespace StoneEngine.Script
{
    /// <summary>
    /// 脚本来源模式（决定脚本从哪来、是否支持热重载）。
    /// </summary>
    public enum ScriptSourceMode
    {
        /// <summary>
        /// 自动（默认）：存在脚本包（<see cref="ScriptOptions.ScriptPackagePath"/> 指向的文件
        /// 或入口程序集的 <c>.spak</c> 嵌入资源）→ <see cref="EncryptedPackage"/>；否则 → <see cref="PlainFiles"/>。
        /// </summary>
        Auto = 0,

        /// <summary>明文目录模式：从 <see cref="ScriptOptions.ScriptDirectory"/> 读 <c>*.cs</c>，支持 F5/文件监视热重载（Debug 默认路径）。</summary>
        PlainFiles = 1,

        /// <summary>加密包模式：从 <c>.spak</c> 解密到内存后编译，源码不落盘、不支持热重载（Release 发布形态）。</summary>
        EncryptedPackage = 2,
    }

    /// <summary>
    /// 脚本模块配置。默认值可直接使用；需要定制时在 <c>ScriptManagerInitializer</c> 之前
    /// 调用 <see cref="ScriptOptions.Configure"/> 修改全局单例。
    /// </summary>
    public sealed class ScriptOptions
    {
        // ===== 单例 =====

        private static readonly ScriptOptions _instance = new ScriptOptions();

        /// <summary>全局脚本配置单例（默认实例，可现场修改字段后生效）。</summary>
        public static ScriptOptions Instance => _instance;

        /// <summary>执行一次配置动作（可在初始化前按需定制）。</summary>
        public static void Configure(Action<ScriptOptions> action) => action?.Invoke(_instance);

        // ===== 目录与触发 =====

        /// <summary>脚本源目录（默认 <c>&lt;运行目录&gt;/Scripts</c>；相对路径基于运行目录解析）。</summary>
        public string ScriptDirectory { get; set; } = Path.Combine(AppContext.BaseDirectory, "Scripts");

        /// <summary>是否启用文件监视自动热重载（默认 true）。</summary>
        public bool AutoReload { get; set; } = true;

        /// <summary>
        /// 首次脚本编译是否<b>同步</b>完成（默认 false = 后台编译，不阻塞启动）。
        /// <para>
        /// ★ 宿主若在 <c>OnInitialize</c> 里<b>立即构建场景</b>（独立运行 Player、模板游戏），
        /// 必须置 true：否则场景绑定发生时后台编译尚未应用，<c>SceneScriptBinder</c> 会因脚本
        /// 程序集为空而跳过全部 <c>ScriptComponent</c>（表现为“脚本没创建/没挂载”）。
        /// 后续热重载仍走后台编译，不阻塞游戏帧。
        /// </para>
        /// </summary>
        public bool InitialCompileSynchronous { get; set; }

        /// <summary>文件变更后的防抖毫秒数（默认 400；IDE 连续保存时避免重复编译）。</summary>
        public int ReloadDebounceMs { get; set; } = 400;

        /// <summary>是否启用 F5 手动热重载（默认 true）。</summary>
        public bool HotkeyReload { get; set; } = true;

        /// <summary>脚本目录不存在时是否自动创建（默认 true；加密包模式下不创建）。</summary>
        public bool CreateDirectoryIfMissing { get; set; } = true;

        // ===== 脚本来源（明文目录 / 加密包）=====

        /// <summary>
        /// 脚本来源模式（默认 <see cref="ScriptSourceMode.Auto"/>）：有包走包、无包走明文目录。
        /// 显式设为 <see cref="ScriptSourceMode.PlainFiles"/> 可强制忽略已嵌入的包（调试用）。
        /// </summary>
        public ScriptSourceMode Mode { get; set; } = ScriptSourceMode.Auto;

        /// <summary>
        /// 显式脚本包（<c>.spak</c>）文件路径；留空则从入口程序集的嵌入资源中查找。
        /// 用于"单独分发脚本包"的部署方式（热更/分包）。
        /// </summary>
        public string ScriptPackagePath { get; set; } = string.Empty;

        /// <summary>
        /// 手动注入的脚本包解密密钥（32 字节）。留空则自动反射读取构建期生成的
        /// <c>ScriptPackageKey</c> 常量类。仅用于自定义打包/分发流程。
        /// </summary>
        public byte[]? PackageKeyOverride { get; set; }

        // ===== 程序集引用集（决定脚本能解析哪些类型，不是安全边界）=====

        /// <summary>
        /// 脚本引用范围（当前工程/构建启用的引擎模块程序集 + 模块额外程序集，如 Physics 的 Aether.Physics2D）。
        /// <para>
        /// <c>null</c> = 不裁剪，允许动态发现的全部 <c>StoneEngine*</c> 程序集（旧工程、模板脚本、无工程/自检兼容行为）。
        /// 宿主在打开工程、模块配置变更、Player 启动或构建校验前通过
        /// <see cref="ScriptReferenceScope.FromEnabledModules"/> 设置本属性；设置后必须调用
        /// <see cref="ScriptReferencePolicy.BumpVersion"/>，使引擎程序集发现缓存与 MetadataReference 缓存失效。
        /// 引用集与 ALC 放行判定（<see cref="ScriptReferencePolicy.IsAllowed(string?)"/>）共用本范围。
        /// </para>
        /// </summary>
        public ScriptReferenceScope? ReferenceScope { get; set; }

        /// <summary>
        /// 引用集配置修订号。<b>改动下方任一引用集集合后必须自增</b>（引用集缓存按此失效）。
        /// 见 <c>ScriptReferencePolicy</c>。
        /// </summary>
        public int WhiteListRevision { get; set; } = 1;

        /// <summary>
        /// BCL 程序集名前缀（<b>仅用于 BCL</b> —— 它们的程序集名天然以这些开头）。
        /// <para>★ 原先含 <c>MonoGame</c> / <c>Microsoft.Xna.Framework</c>，已移除：前缀会匹配
        /// <c>Content.Pipeline</c> 等构建期程序集，不应放行给脚本。MonoGame.Framework 由
        /// <c>ScriptReferencePolicy</c> 显式添加。</para>
        /// </summary>
        public List<string> BclAssemblyPrefixes { get; set; } = new List<string>
        {
            "System",
            "netstandard",
            "mscorlib",
            "Microsoft.CSharp",
        };

        /// <summary>
        /// 额外放行的程序集<b>精确名</b>集合（不含 <c>.dll</c>）。
        /// <para>★ <b>精确匹配，不是前缀匹配</b>：前缀会把 <c>StoneEngineXxx</c> 之类第三方程序集一并放行。</para>
        /// <para><see cref="ReferenceScope"/> 为 null（旧工程/模板/无工程）时，引擎程序集（<c>StoneEngine.*</c>）
        /// 由 <c>ScriptReferencePolicy</c> 动态发现，无需在此列出；设置了 <see cref="ReferenceScope"/> 时，
        /// 引擎程序集以模块 scope 为硬上限（这里写未启用模块名也不会放行），本集合只用于额外第三方程序集。</para>
        /// <para>2026-11-30 起脚本不再做代码内容检查：只要某个 DLL 进了引用集，脚本就能用它的
        /// 全部类型与命名空间。要把自研/第三方库开放给脚本，往这里加名字即可。</para>
        /// </summary>
        public List<string> AllowedAssemblyNames { get; set; } = new List<string>();

        /// <summary>
        /// 额外放行的程序集<b>完整路径</b>（非引擎程序集但脚本需要的DLL）。
        /// </summary>
        public List<string> AdditionalReferencePaths { get; set; } = new List<string>();
    }
}
