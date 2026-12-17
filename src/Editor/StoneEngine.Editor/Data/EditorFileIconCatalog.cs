using System;
using System.IO;

namespace StoneEngine.Editor.Data
{
    /// <summary>
    /// 编辑器文件树/内容面板使用的图标类别。
    /// <para>
    /// 只有常见的通用文件格式与文件夹使用专属图标；引擎特殊格式（场景/工程/动画/图集/着色器产物等）
    /// 与其他未知格式统一使用 <see cref="EngineLogo"/>（stone_engine_logo.png）。
    /// </para>
    /// </summary>
    public enum EditorFileIconKind
    {
        /// <summary>默认回退：StoneEngine 引擎 Logo（stone_engine_logo.png）。</summary>
        EngineLogo = 0,
        /// <summary>文件夹（folder_icon.png）。</summary>
        Folder = 1,
        /// <summary>通用文本文件（text_file_icon.png）。</summary>
        Text = 2,
        /// <summary>C# 脚本源文件（csharp_script_file_icon.png）。</summary>
        CSharp = 3,
        /// <summary>JSON 文件（json_file_icon.png）。</summary>
        Json = 4,
        /// <summary>XML 文件（xml_file_icon.png）。</summary>
        Xml = 5,
        /// <summary>MonoGame 着色器源文件 .fx（fx_file_icon.png）。</summary>
        Fx = 6,
    }

    /// <summary>
    /// 编辑器文件图标映射的纯规则（无 GraphicsDevice 依赖，供文件树、详情与测试共用）。
    /// <para>
    /// 匹配顺序很重要：**引擎特殊格式优先于通用扩展名**。例如 <c>Main.scene.json</c> 虽然以
    /// <c>.json</c> 结尾，但属于引擎场景格式，必须回退引擎 Logo，而不是 JSON 图标；同理
    /// <c>.gui.json</c> / <c>.uith</c>（主题 XML）/ <c>.mgfxo</c>（已编译的 FX 产物）都不使用
    /// JSON/XML/FX 专属图标。只有合法的通用 <c>.json</c>/<c>.xml</c>/<c>.fx</c> 才分别使用对应图标。
    /// </para>
    /// </summary>
    public static class EditorFileIconCatalog
    {
        public const string EngineLogoFile = "stone_engine_logo.png";
        public const string FolderFile = "folder_icon.png";
        public const string TextFile = "text_file_icon.png";
        public const string CSharpFile = "csharp_script_file_icon.png";
        public const string JsonFile = "json_file_icon.png";
        public const string XmlFile = "xml_file_icon.png";
        public const string FxFile = "fx_file_icon.png";

        /// <summary>应用/编辑器窗口图标（.ico）。</summary>
        public const string AppIconFile = "stone_engine_logo_icon.ico";

        /// <summary>
        /// 引擎特殊格式后缀（大小写不敏感）。命中即用默认引擎 Logo（即使看起来像通用 json/xml/fx）。
        /// 覆盖场景、工程、脚本工程、动画、图集、瓦片、GUI、AI、AI 状态机、主题、编译产物与二进制等。
        /// </summary>
        private static readonly string[] EngineSpecialSuffixes =
        {
            ".scene.json", ".gui.json",
            ".smgproj", ".csproj", ".sln", ".slnx", ".props", ".targets",
            ".asm", ".aifsm", ".ainav", ".anim", ".sepa", ".setmx", ".uith",
            ".comc", ".cvsh", ".ppef", ".sntpl", ".lvlset", ".gui",
            ".mgfxo", ".fxb", ".spak", ".gpkg", ".sepkg", ".segpkg",
            ".dll", ".exe", ".pdb", ".ico", ".png", ".jpg", ".jpeg", ".bmp", ".gif",
            ".ttf", ".otf", ".wav", ".ogg", ".mp3", ".flac",
        };

        /// <summary>通用文本文件后缀。</summary>
        private static readonly string[] TextSuffixes =
        {
            ".txt", ".text", ".md", ".markdown", ".log", ".ini", ".cfg", ".conf",
            ".csv", ".tsv", ".yaml", ".yml", ".toml", ".nfo", ".properties", ".env",
        };

        /// <summary>图标类别 → Resources 目录下的 PNG 文件名。</summary>
        public static string ResourceFileName(EditorFileIconKind kind) => kind switch
        {
            EditorFileIconKind.Folder => FolderFile,
            EditorFileIconKind.Text => TextFile,
            EditorFileIconKind.CSharp => CSharpFile,
            EditorFileIconKind.Json => JsonFile,
            EditorFileIconKind.Xml => XmlFile,
            EditorFileIconKind.Fx => FxFile,
            _ => EngineLogoFile,
        };

        /// <summary>图标类别 → 运行时资源绝对路径（AppContext.BaseDirectory/Resources/…）。</summary>
        public static string ResourcePath(EditorFileIconKind kind)
            => Path.Combine(AppContext.BaseDirectory, "Resources", ResourceFileName(kind));

        /// <summary>应用/编辑器窗口 .ico 的运行时资源路径。</summary>
        public static string AppIconPath
            => Path.Combine(AppContext.BaseDirectory, "Resources", AppIconFile);

        /// <summary>按完整路径判定图标类别。</summary>
        public static EditorFileIconKind Resolve(string? fullPath, bool isDirectory)
            => ResolveFileName(isDirectory ? null : Path.GetFileName(fullPath), isDirectory);

        /// <summary>
        /// 按文件名判定图标类别。<paramref name="isDirectory"/> 为 true 时固定返回文件夹图标。
        /// 规则：引擎特殊格式 / 未知格式 → 默认引擎 Logo；文本 → Text；.cs → C#；.json → Json；
        /// .xml → Xml；.fx → Fx；文件夹 → Folder。
        /// </summary>
        public static EditorFileIconKind ResolveFileName(string? fileName, bool isDirectory)
        {
            if (isDirectory) return EditorFileIconKind.Folder;

            string name = (fileName ?? string.Empty).Trim();
            if (name.Length == 0) return EditorFileIconKind.EngineLogo;
            string lower = name.ToLowerInvariant();

            for (int i = 0; i < EngineSpecialSuffixes.Length; i++)
            {
                if (lower.EndsWith(EngineSpecialSuffixes[i], StringComparison.Ordinal))
                    return EditorFileIconKind.EngineLogo;
            }

            string ext = Path.GetExtension(lower);
            if (string.Equals(ext, ".cs", StringComparison.Ordinal)) return EditorFileIconKind.CSharp;
            if (string.Equals(ext, ".json", StringComparison.Ordinal)) return EditorFileIconKind.Json;
            if (string.Equals(ext, ".xml", StringComparison.Ordinal)) return EditorFileIconKind.Xml;
            if (string.Equals(ext, ".fx", StringComparison.Ordinal)) return EditorFileIconKind.Fx;

            for (int i = 0; i < TextSuffixes.Length; i++)
            {
                if (lower.EndsWith(TextSuffixes[i], StringComparison.Ordinal))
                    return EditorFileIconKind.Text;
            }

            return EditorFileIconKind.EngineLogo;
        }
    }
}
