using System;

namespace StoneEngine.Runtime
{
    /// <summary>脚本构建模式。</summary>
    public enum ScriptPackagingMode
    {
        /// <summary>复制明文 .cs，由 Player 运行时 Roslyn 编译。</summary>
        PlainFiles = 0,

        /// <summary>构建期加密为 .spak，密钥编入 Player；需要自包含发布。</summary>
        EncryptedPackage = 1,
    }

    /// <summary>分发方式。</summary>
    public enum DistributionMode
    {
        /// <summary>普通文件夹输出（exe + DLL + Content/Scenes/Scripts 同目录）。</summary>
        Folder = 0,
        /// <summary>额外产出 .sepkg 引擎包 + .segpkg 游戏包 + Launcher。</summary>
        EngineGamePackages = 1,
    }

    /// <summary>
    /// 工程构建配置（M1 第一版）：构建元数据与输出策略。
    /// <para>
    /// 仅放“当前构建管线真正消费”的字段；自包含发布、脚本加密包、资源裁剪等
    /// 在后续 M1b 扩展时再加入，避免 UI 出现“可勾选但不生效”的假配置。
    /// </para>
    /// </summary>
    public sealed class BuildProfile
    {
        /// <summary>配置名（工程内唯一；用于下拉选择）。</summary>
        public string Name { get; set; } = "Default";

        /// <summary>游戏版本号（写入 build-info.json）。</summary>
        public string Version { get; set; } = "1.0.0";

        /// <summary>产品名；空 = 使用工程名。</summary>
        public string ProductName { get; set; } = string.Empty;

        /// <summary>
        /// 是否按场景资产引用裁剪 Content（默认 false = 全量复制）。
        /// <para>
        /// 裁剪使用保守依赖闭包；脚本里动态拼资源名仍可能引用未扫描到的资产，
        /// 因此默认关闭，启用后需在 Player 中实测。
        /// </para>
        /// </summary>
        public bool PruneUnusedAssets { get; set; }

        /// <summary>
        /// 是否用 <c>dotnet publish --self-contained</c> 生成自包含 Player（先支持 win-x64）。
        /// 需要本机可访问 Player 源码工程与 .NET SDK；发布体积明显增大。
        /// </summary>
        public bool SelfContained { get; set; }

        /// <summary>是否生成单文件 Player（仅自包含时生效）。</summary>
        public bool SingleFile { get; set; }

        /// <summary>脚本构建模式；加密包需要自包含发布。</summary>
        public ScriptPackagingMode ScriptMode { get; set; } = ScriptPackagingMode.PlainFiles;

        /// <summary>
        /// 应用图标文件（.ico，可选）。相对路径按工程根目录解析。
        /// 构建时复制到输出根目录 <c>game.ico</c> 并写入 game.json/build-info。
        /// </summary>
        public string IconPath { get; set; } = string.Empty;

        /// <summary>构建完成后是否把输出目录打成 ZIP（默认 false；ZIP 不含 Saves/）。</summary>
        public bool PackageAsZip { get; set; }

        /// <summary>分发方式：普通文件夹，或额外产出引擎包 + 游戏包 + Launcher。</summary>
        public DistributionMode Distribution { get; set; } = DistributionMode.Folder;

        /// <summary>深拷贝。</summary>
        public BuildProfile Clone() => new()
        {
            Name = Name,
            Version = Version,
            ProductName = ProductName,
            PruneUnusedAssets = PruneUnusedAssets,
            SelfContained = SelfContained,
            SingleFile = SingleFile,
            ScriptMode = ScriptMode,
            IconPath = IconPath,
            PackageAsZip = PackageAsZip,
            Distribution = Distribution,
        };

        /// <summary>收敛空/非法值；不抛异常。</summary>
        public void Normalize()
        {
            Name = string.IsNullOrWhiteSpace(Name) ? "Default" : Name.Trim();
            Version = string.IsNullOrWhiteSpace(Version) ? "1.0.0" : Version.Trim();
            ProductName ??= string.Empty;
            IconPath = (IconPath ?? string.Empty).Trim();
        }
    }
}
