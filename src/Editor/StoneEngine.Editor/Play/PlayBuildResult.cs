using System;
using System.Collections.Generic;
using StoneEngine.Runtime;
using StoneEngine.SceneAssets;

namespace StoneEngine.Editor.Play
{
    /// <summary>一次 Play 构建请求（全部为值/字符串，可安全交给后台线程）。</summary>
    public sealed class PlayBuildRequest
    {
        /// <summary>工程名（显示与输出目录名）。</summary>
        public string ProjectName { get; init; } = "Game";

        /// <summary>源 <c>.smgproj</c> 绝对路径（仅写入 game.json/build-info 供诊断）。</summary>
        public string SourceProjectPath { get; init; } = string.Empty;

        /// <summary>工程 Content 目录（必须存在）。</summary>
        public string ContentDirectory { get; init; } = string.Empty;

        /// <summary>工程 Scenes 目录（必须存在）。</summary>
        public string ScenesDirectory { get; init; } = string.Empty;

        /// <summary>工程 Scripts 目录（可不存在）。</summary>
        public string ScriptsDirectory { get; init; } = string.Empty;

        /// <summary>入口场景 + 窗口设置。</summary>
        public GameProjectManifest Manifest { get; init; } = new();

        /// <summary>Play 根目录（通常是 bin/&lt;Config&gt;/Play）。</summary>
        public string PlayRoot { get; init; } = string.Empty;

        /// <summary>PlayerHost 模板目录。</summary>
        public string PlayerHostDirectory { get; init; } = string.Empty;

        /// <summary>Debug / Release（用于 build-info 与诊断）。</summary>
        public string ConfigurationName { get; init; } = "Debug";

        /// <summary>当前构建配置（M1a：版本/产品名；后续扩展资源/脚本策略）。</summary>
        public BuildProfile Profile { get; init; } = new();

        /// <summary>组件注册表；用于扫描场景组件资产引用（无图形设备，可后台只读）。</summary>
        public SceneComponentRegistry? Registry { get; init; }

        /// <summary>Player 源码工程路径（仅自包含发布需要；常规构建只用 PlayerHost）。</summary>
        public string PlayerProjectPath { get; init; } = string.Empty;

        /// <summary>Launcher 运行时目录（引擎包分发用；空 = 自动查找 LauncherHost）。</summary>
        public string LauncherHostDirectory { get; init; } = string.Empty;
    }

    /// <summary>Play 构建结果。</summary>
    public sealed class PlayBuildResult
    {
        public bool Success { get; init; }
        public string OutputDirectory { get; init; } = string.Empty;
        public string ExecutablePath { get; init; } = string.Empty;

        /// <summary>ZIP 包路径（未启用 PackageAsZip 或打包失败时为空）。</summary>
        public string PackagePath { get; init; } = string.Empty;

        /// <summary>引擎包 + 游戏包分发包目录（Distribution=Packages 时）。</summary>
        public string DistributionDirectory { get; init; } = string.Empty;

        /// <summary>引擎包路径（安全三包模式 = &lt;SafeName&gt;.exe 自解压引擎包）。</summary>
        public string EnginePackagePath { get; init; } = string.Empty;

        /// <summary>兼容别名：引擎包 + 启动器 exe（同 <see cref="EnginePackagePath"/>）。</summary>
        public string EngineBundlePath => EnginePackagePath;

        /// <summary>游戏资产包 .gpkg 路径。</summary>
        public string GamePackagePath { get; init; } = string.Empty;

        /// <summary>兼容别名：游戏资产包（同 <see cref="GamePackagePath"/>）。</summary>
        public string GameAssetPackagePath => GamePackagePath;

        /// <summary>脚本包 .spak 路径（独立第三包）。</summary>
        public string ScriptPackagePath { get; init; } = string.Empty;

        /// <summary>
        /// 本次构建有效启用的引擎模块 ID（有效闭包，稳定顺序）。
        /// <c>null</c> = 旧工程未配置模块（legacy：全量宿主、不裁剪、不强制模块校验）。
        /// </summary>
        public IReadOnlyList<string>? EnabledModules { get; init; }

        /// <summary>本次构建从宿主输出中排除的模块 ID（legacy 时为空）。</summary>
        public IReadOnlyList<string> ExcludedModules { get; init; } = Array.Empty<string>();

        public List<string> Errors { get; init; } = new();
        public List<string> Warnings { get; init; } = new();
        public List<string> Log { get; init; } = new();

        /// <summary>构建报告（预检/输出统计）；失败时也尽量填充。</summary>
        public BuildReport? Report { get; init; }

        public static PlayBuildResult Fail(string error, IEnumerable<string>? warnings = null)
            => new()
            {
                Success = false,
                Errors = new List<string> { error },
                Warnings = warnings != null ? new List<string>(warnings) : new List<string>(),
            };

        public static PlayBuildResult Fail(IEnumerable<string> errors, IEnumerable<string>? warnings = null)
            => new()
            {
                Success = false,
                Errors = new List<string>(errors),
                Warnings = warnings != null ? new List<string>(warnings) : new List<string>(),
            };
    }
}
