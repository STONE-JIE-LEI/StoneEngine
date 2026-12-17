using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using StoneEngine.Core;

namespace StoneEngine.Runtime
{
    /// <summary>
    /// 独立运行输出目录的入口描述（<c>game.json</c>）。
    /// <para>
    /// 编辑器 F5 时把当前工程落盘成一份磁盘快照，再写入本文件；<c>StoneEngine.Player.exe</c>
    /// 只读取这个文件与同目录的 <c>Content/Scenes/Scripts</c>，不接触编辑器内存。
    /// </para>
    /// <para>
    /// 路径约定：<see cref="EntryScene"/> 永远是相对输出根目录的路径（使用 <c>/</c>），
    /// 禁止绝对路径与 <c>..</c> 逃逸。
    /// </para>
    /// </summary>
    public sealed class GameProjectManifest
    {
        /// <summary>当前 schema 版本。</summary>
        public const int CurrentSchemaVersion = 1;

        /// <summary>输出目录中的固定文件名。</summary>
        public const string FileName = "game.json";

        /// <summary>build-info.json 文件名。</summary>
        public const string BuildInfoFileName = "build-info.json";

        /// <summary>schema 版本；未来字段变更时递增。</summary>
        public int SchemaVersion { get; set; } = CurrentSchemaVersion;

        /// <summary>工程名（用于窗口标题/诊断）。</summary>
        public string ProjectName { get; set; } = "Game";

        /// <summary>入口场景相对路径，如 <c>Scenes/MainScene.scene.json</c>。</summary>
        public string EntryScene { get; set; } = string.Empty;

        /// <summary>窗口/虚拟分辨率设置。</summary>
        public GameWindowSettings Window { get; set; } = new();

        /// <summary>工程级引擎运行配置（物理/音频/场景/粒子/输入/脚本等）。</summary>
        public EngineSettings EngineSettings { get; set; } = new();

        /// <summary>工程级后处理链配置（内置效果 + .ppef；F5 构建写入）。</summary>
        public PostProcessingSettings PostProcessing { get; set; } = new();

        /// <summary>
        /// 工程级渲染设置（色彩空间 / HDR / tonemap / 曝光；F5 构建写入）。
        /// Player 在构造函数里应用 —— 必须早于 RenderManager 构造（色彩空间决定 RT 格式与纹理解码）。
        /// </summary>
        public RenderingSettingsSnapshot Rendering { get; set; } = new();

        /// <summary>
        /// 本构建启用的引擎功能模块 ID（见 <see cref="EngineModuleCatalog"/>）。
        /// <c>null</c> = 旧产物未声明模块配置，Player 按旧行为兼容（输出目录里的模块全部可用）。
        /// 显式列表时，Player 只按此清单加载模块并校验 DLL 集合。
        /// </summary>
        public List<string>? EnabledModules { get; set; }

        /// <summary>脚本模式：<c>PlainFiles</c> / <c>EncryptedPackage</c>。</summary>
        public string ScriptMode { get; set; } = "PlainFiles";

        /// <summary>加密脚本包相对输出根目录的路径（仅 EncryptedPackage）。</summary>
        public string ScriptPackageFile { get; set; } = string.Empty;

        /// <summary>构建配置里指定的应用图标（相对输出根目录；空 = 未配置）。</summary>
        public string IconFile { get; set; } = string.Empty;

        /// <summary>源 <c>.smgproj</c> 绝对路径（仅诊断，可缺省）。</summary>
        public string SourceProject { get; set; } = string.Empty;

        /// <summary>构建时间（UTC，仅诊断）。</summary>
        public DateTime BuiltAtUtc { get; set; } = DateTime.UtcNow;

        private static readonly JsonSerializerOptions Options = new()
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        };

        /// <summary>规范化字段并做基础校验；返回错误列表（空 = 可继续）。</summary>
        public List<string> ValidateBasic()
        {
            var errors = new List<string>();
            if (SchemaVersion <= 0) SchemaVersion = CurrentSchemaVersion;
            if (SchemaVersion > CurrentSchemaVersion)
                errors.Add($"game.json schemaVersion={SchemaVersion} 高于当前支持的 {CurrentSchemaVersion}，请更新 Player。");
            if (string.IsNullOrWhiteSpace(ProjectName)) errors.Add("game.json 缺少 projectName。");
            if (string.IsNullOrWhiteSpace(EntryScene))
            {
                errors.Add("game.json 缺少 entryScene。");
            }
            else
            {
                string normalized = EntryScene.Replace('\\', '/');
                if (Path.IsPathRooted(normalized))
                    errors.Add($"entryScene 不能是绝对路径：{EntryScene}");
                if (normalized.Split('/', StringSplitOptions.RemoveEmptyEntries).Any(s => s == ".."))
                    errors.Add($"entryScene 不能包含 ..：{EntryScene}");
            }
            Window ??= new GameWindowSettings();
            Window.Normalize();
            EngineSettings ??= new EngineSettings();
            PostProcessing ??= new PostProcessingSettings();
            if (EnabledModules != null)
            {
                foreach (string error in EngineModuleCatalog.Validate(EnabledModules))
                    errors.Add("game.json EnabledModules：" + error);
            }
            ScriptMode = string.IsNullOrWhiteSpace(ScriptMode) ? "PlainFiles" : ScriptMode;
            ScriptPackageFile ??= string.Empty;
            IconFile ??= string.Empty;
            return errors;
        }

        /// <summary>把入口场景相对路径解析为输出根下的绝对路径；越界抛异常。</summary>
        public string ResolveEntryScenePath(string rootDirectory)
        {
            if (string.IsNullOrWhiteSpace(rootDirectory))
                throw new ArgumentException("输出根目录不能为空。", nameof(rootDirectory));
            var basic = ValidateBasic();
            if (basic.Count > 0)
                throw new InvalidOperationException(string.Join("；", basic));

            string root = Path.GetFullPath(rootDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string rel = EntryScene.Replace('\\', '/').Replace('/', Path.DirectorySeparatorChar);
            string full = Path.GetFullPath(Path.Combine(root, rel));
            if (!IsUnderRoot(root, full))
                throw new InvalidOperationException($"entryScene 越出输出根目录：{EntryScene}");
            return full;
        }

        /// <summary>判断 <paramref name="path"/> 是否在 <paramref name="root"/> 之下（含根自身）。</summary>
        public static bool IsUnderRoot(string root, string path)
        {
            string r = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string p = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return string.Equals(p, r, StringComparison.OrdinalIgnoreCase)
                || p.StartsWith(r + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>转成引擎启动配置。</summary>
        public GameStartConfig ToStartConfig() => (Window ?? new GameWindowSettings()).ToStartConfig(ProjectName);

        /// <summary>写盘（自动创建父目录）。</summary>
        public void Save(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("路径不能为空。", nameof(path));
            Window ??= new GameWindowSettings();
            Window.Normalize();
            if (BuiltAtUtc == default) BuiltAtUtc = DateTime.UtcNow;
            string? dir = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(path, JsonSerializer.Serialize(this, Options));
        }

        /// <summary>从磁盘读取并规范化。</summary>
        public static GameProjectManifest Load(string path)
        {
            if (!File.Exists(path))
                throw new FileNotFoundException($"找不到游戏清单：{path}", path);
            var manifest = JsonSerializer.Deserialize<GameProjectManifest>(File.ReadAllText(path), Options)
                ?? throw new InvalidOperationException($"游戏清单解析失败：{path}");
            manifest.Window ??= new GameWindowSettings();
            manifest.Window.Normalize();
            return manifest;
        }
    }
}
