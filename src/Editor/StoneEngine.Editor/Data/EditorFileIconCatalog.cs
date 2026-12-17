using System;
using System.IO;

namespace StoneEngine.Editor.Data
{
    /// <summary>
    /// 编辑器文件树/内容面板使用的图标类别。
    /// <para>
    /// 只有文件夹与通用文本/代码文件使用图标；引擎特殊格式（场景/工程/动画/图集/着色器产物等）
    /// 与其他未知格式统一使用 <see cref="EngineLogo"/>（stone_engine_logo.png）。
    /// C#/JSON/XML/FX 不再使用难以辨认的独立图片，统一用 text_file_icon.png，再由原生 UI 文本徽标区分。
    /// </para>
    /// </summary>
    public enum EditorFileIconKind
    {
        /// <summary>默认回退：StoneEngine 引擎 Logo（stone_engine_logo.png）。</summary>
        EngineLogo = 0,
        /// <summary>文件夹（folder_icon.png）。</summary>
        Folder = 1,
        /// <summary>文本/代码文件（text_file_icon.png）；C#/JSON/XML/FX 由 <see cref="EditorFileIconCatalog.BadgeFor"/> 提供原生徽标。</summary>
        Text = 2,
    }

    /// <summary>
    /// 编辑器文件图标映射的纯规则（无 GraphicsDevice 依赖，供文件树、详情与测试共用）。
    /// <para>
    /// 匹配顺序很重要：**引擎特殊格式优先于通用扩展名**。例如 <c>Main.scene.json</c> 虽然以
    /// <c>.json</c> 结尾，但属于引擎场景格式，必须回退引擎 Logo；同理 <c>.gui.json</c> /
    /// <c>.uith</c>（主题 XML）/ <c>.mgfxo</c>（已编译的 FX 产物）也不使用文本图标。
    /// 通用 <c>.cs/.json/.xml/.fx</c> 与 .txt/.md 等共用 text_file_icon.png，仅通过
    /// <see cref="BadgeFor"/> 返回的原生徽标（C#/JSON/XML/FX）区分。
    /// </para>
    /// </summary>
    public static class EditorFileIconCatalog
    {
        public const string EngineLogoFile = "stone_engine_logo.png";
        public const string FolderFile = "folder_icon.png";
        public const string TextFile = "text_file_icon.png";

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
            ".cs", ".json", ".xml", ".fx",
        };

        /// <summary>图标类别 → Resources 目录下的 PNG 文件名。</summary>
        public static string ResourceFileName(EditorFileIconKind kind) => kind switch
        {
            EditorFileIconKind.Folder => FolderFile,
            EditorFileIconKind.Text => TextFile,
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
        /// 规则：引擎特殊格式 / 未知格式 → 默认引擎 Logo；文本与通用 .cs/.json/.xml/.fx → Text；
        /// 文件夹 → Folder。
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

            for (int i = 0; i < TextSuffixes.Length; i++)
            {
                if (lower.EndsWith(TextSuffixes[i], StringComparison.Ordinal))
                    return EditorFileIconKind.Text;
            }

            return EditorFileIconKind.EngineLogo;
        }

        /// <summary>
        /// 原生 UI 徽标（绘制在图标右下角）：仅通用 C#/JSON/XML/FX 有值；普通文本与引擎特殊 JSON/XML 返回 null。
        /// 徽标是 ImGui 文本而非图片，任意缩放下都清晰。
        /// </summary>
        public static string? BadgeFor(string? fileName, bool isDirectory = false)
        {
            if (isDirectory) return null;
            string name = (fileName ?? string.Empty).Trim();
            if (name.Length == 0) return null;
            if (ResolveFileName(name, isDirectory: false) != EditorFileIconKind.Text) return null;
            return Path.GetExtension(name.ToLowerInvariant()) switch
            {
                ".cs" => "C#",
                ".json" => "JSON",
                ".xml" => "XML",
                ".fx" => "FX",
                _ => null,
            };
        }
    }
}
