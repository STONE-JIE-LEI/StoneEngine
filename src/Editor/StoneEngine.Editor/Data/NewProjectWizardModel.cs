using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using StoneEngine.Core;

namespace StoneEngine.Editor.Data
{
    /// <summary>新建项目向导步骤（顺序推进：Info → Modules → Confirm）。</summary>
    public enum NewProjectWizardStep
    {
        Info = 0,
        Modules = 1,
        Confirm = 2,
    }

    /// <summary>新建项目创建动作的结果（Cancelled = 用户在保存/放弃确认里取消，不是错误）。</summary>
    public enum ProjectCreateOutcome
    {
        Created,
        Cancelled,
        Failed,
    }

    /// <summary>
    /// 向导确认后的不可变创建请求：名称（已 Trim）、根目录绝对路径、规范化模块列表。
    /// 由 <see cref="NewProjectWizardDraft.TryCreateRequest"/> 产出，供创建管线消费。
    /// </summary>
    public sealed class NewProjectWizardRequest
    {
        public NewProjectWizardRequest(string name, string rootPath, IReadOnlyList<string> enabledModules)
        {
            Name = name ?? string.Empty;
            RootPath = rootPath ?? string.Empty;
            EnabledModules = enabledModules?.ToArray() ?? Array.Empty<string>();
        }

        public string Name { get; }
        public string RootPath { get; }
        public IReadOnlyList<string> EnabledModules { get; }
    }

    /// <summary>
    /// 新建项目向导的纯规则（无 ImGui / WinForms / 当前工程依赖）：
    /// 项目名/根目录校验、模块依赖说明。UI、自检与 ConsoleVerify 共用同一份逻辑，避免
    /// 「按钮能点但创建失败」或「校验不落盘、创建时才写」的不一致。
    /// </summary>
    public static class NewProjectWizardRules
    {
        /// <summary>项目名称最大长度（与向导 InputText 缓冲一致）。</summary>
        public const int NameMaxLength = 64;

        /// <summary>向导步骤总数。</summary>
        public const int StepCount = 3;

        /// <summary>预设：仅必要模块（默认）。</summary>
        public const string PresetRequired = "required";

        /// <summary>预设：全部模块。</summary>
        public const string PresetAll = "all";

        /// <summary>模块预设（ID 与显示名；点击后直接覆盖草稿选择）。</summary>
        public static readonly IReadOnlyList<(string Id, string Label)> Presets = new[]
        {
            (PresetRequired, "仅必要（默认）"),
            (PresetAll, "全部模块"),
        };

        /// <summary>C# 保留关键字：不能作为项目名（会生成非法命名空间/脚本工程名）。</summary>
        private static readonly HashSet<string> CSharpKeywords = new(StringComparer.Ordinal)
        {
            "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked",
            "class", "const", "continue", "decimal", "default", "delegate", "do", "double", "else",
            "enum", "event", "explicit", "extern", "false", "finally", "fixed", "float", "for",
            "foreach", "goto", "if", "implicit", "in", "int", "interface", "internal", "is", "lock",
            "long", "namespace", "new", "null", "object", "operator", "out", "override", "params",
            "private", "protected", "public", "readonly", "ref", "return", "sbyte", "sealed", "short",
            "sizeof", "stackalloc", "static", "string", "struct", "switch", "this", "throw", "true",
            "try", "typeof", "uint", "ulong", "unchecked", "unsafe", "ushort", "using", "virtual",
            "void", "volatile", "while",
        };

        /// <summary>Windows 保留设备名（英文与常见别名）：`&lt;Name&gt;.smgproj` 不可创建。</summary>
        private static readonly HashSet<string> ReservedDeviceNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "CON", "PRN", "AUX", "NUL",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
        };

        private static readonly string[] StepDisplayNames = { "项目信息", "引擎功能模块", "确认创建" };

        /// <summary>步骤显示名（用于窗口内步骤条）。</summary>
        public static string StepDisplayName(NewProjectWizardStep step)
        {
            int i = (int)step;
            return i >= 0 && i < StepDisplayNames.Length ? StepDisplayNames[i] : string.Empty;
        }

        /// <summary>步骤显示名（按索引；供不需要引用枚举的调用方使用）。</summary>
        public static string StepDisplayName(int step)
            => step >= 0 && step < StepDisplayNames.Length ? StepDisplayNames[step] : string.Empty;

        /// <summary>是否为 C# 保留关键字（项目名不可用）。</summary>
        public static bool IsCSharpReservedKeyword(string? name)
            => !string.IsNullOrEmpty(name) && CSharpKeywords.Contains(name);

        /// <summary>是否为 Windows 保留设备名（不区分大小写；`&lt;Name&gt;.smgproj` 不可用）。</summary>
        public static bool IsWindowsReservedDeviceName(string? name)
            => !string.IsNullOrEmpty(name) && ReservedDeviceNames.Contains(name.Trim());

        /// <summary>
        /// 校验项目名称：
        /// 1) 非空、Trim 后 1..<see cref="NameMaxLength"/> 字符；
        /// 2) 合法 C# 标识符（字母/下划线开头，后续仅字母/数字/下划线；允许 Unicode 字母，与现有脚本命名规则一致）；
        /// 3) 不是纯下划线、不是 C# 保留关键字、不是 Windows 保留设备名、可安全作为文件名。
        /// 不访问磁盘。
        /// </summary>
        public static bool TryValidateProjectName(string? raw, out string name, out string error)
        {
            name = string.Empty;
            error = string.Empty;
            string trimmed = (raw ?? string.Empty).Trim();
            if (trimmed.Length == 0)
            {
                error = "请输入项目名称。";
                return false;
            }
            if (trimmed.Length > NameMaxLength)
            {
                error = $"项目名称过长（最多 {NameMaxLength} 个字符）。";
                return false;
            }
            if (trimmed.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                error = "项目名称包含不能用作文件名的字符。";
                return false;
            }

            for (int i = 0; i < trimmed.Length; i++)
            {
                char c = trimmed[i];
                bool ok = i == 0
                    ? (char.IsLetter(c) || c == '_')
                    : (char.IsLetterOrDigit(c) || c == '_');
                if (!ok)
                {
                    error = "项目名称需为合法 C# 标识符：以字母或下划线开头，且只能包含字母、数字、下划线。";
                    return false;
                }
            }

            if (trimmed.All(c => c == '_'))
            {
                error = "项目名称不能只包含下划线。";
                return false;
            }
            if (IsCSharpReservedKeyword(trimmed))
            {
                error = $"项目名称不能使用 C# 关键字「{trimmed}」。";
                return false;
            }
            if (IsWindowsReservedDeviceName(trimmed))
            {
                error = $"项目名称不能使用 Windows 保留设备名「{trimmed}」。";
                return false;
            }

            name = trimmed;
            return true;
        }

        /// <summary>
        /// 校验工程根目录（只读，绝不创建目录）：
        /// 1) 非空、完整绝对路径（去掉首尾成对引号，支持资源管理器「复制为路径」）；
        /// 2) 不是文件；已存在的目录必须为空；
        /// 3) 尚不存在的目录：最近的存在祖先必须是目录（允许在已有父目录下新建目录）；
        /// 4) 不能直接使用磁盘根目录。
        /// </summary>
        public static bool TryValidateProjectRoot(string? raw, out string fullPath, out string error)
        {
            fullPath = string.Empty;
            error = string.Empty;
            string text = (raw ?? string.Empty).Trim();
            if (text.Length >= 2 && text[0] == '"' && text[^1] == '"')
                text = text[1..^1].Trim();
            if (text.Length == 0)
            {
                error = "请选择或输入工程根目录。";
                return false;
            }

            try
            {
                if (!Path.IsPathFullyQualified(text))
                {
                    error = "请输入完整路径（例如 D:\\Games\\MyGame）。";
                    return false;
                }
                string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(text));
                string pathRoot = Path.GetPathRoot(full) ?? string.Empty;
                if (pathRoot.Length > 0
                    && string.Equals(Path.TrimEndingDirectorySeparator(full),
                        Path.TrimEndingDirectorySeparator(pathRoot), StringComparison.OrdinalIgnoreCase))
                {
                    error = "不能直接使用磁盘根目录作为工程根目录，请在磁盘下选择一个空文件夹。";
                    return false;
                }
                if (!TryValidatePathSegments(full, out error))
                    return false;

                if (File.Exists(full))
                {
                    error = "该路径是一个文件，请选择文件夹。";
                    return false;
                }

                if (Directory.Exists(full))
                {
                    if (!TryCheckEmptyDirectory(full, out error))
                        return false;
                    fullPath = full;
                    return true;
                }

                // 目标尚不存在：要求最近的存在祖先仍是目录（不创建目录、不写盘）。
                string probe = full;
                while (!Directory.Exists(probe))
                {
                    if (File.Exists(probe))
                    {
                        error = $"路径中的「{probe}」是文件，不是文件夹。";
                        return false;
                    }
                    string? parent = Path.GetDirectoryName(probe);
                    if (string.IsNullOrEmpty(parent)
                        || string.Equals(parent, probe, StringComparison.OrdinalIgnoreCase))
                        break;
                    probe = parent;
                }
                if (string.IsNullOrEmpty(probe) || !Directory.Exists(probe))
                {
                    error = "工程根目录的上级目录不存在，或驱动器不可用：" + full;
                    return false;
                }

                fullPath = full;
                return true;
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException
                or PathTooLongException or IOException or UnauthorizedAccessException
                or System.Security.SecurityException)
            {
                error = "路径无效：" + ex.Message;
                return false;
            }
        }

        private static bool TryCheckEmptyDirectory(string full, out string error)
        {
            error = string.Empty;
            try
            {
                List<string> entries = Directory.EnumerateFileSystemEntries(full).Take(4).ToList();
                if (entries.Count == 0) return true;
                List<string> names = entries.Take(3)
                    .Select(p => "「" + Path.GetFileName(p.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)) + "」")
                    .ToList();
                error = "该文件夹不是空的：新建项目需要空文件夹（如已有工程请用「打开项目…」）。已发现："
                    + string.Join("、", names) + (entries.Count > 3 ? " 等" : string.Empty);
                return false;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                or System.Security.SecurityException)
            {
                error = "无法读取该文件夹：" + ex.Message;
                return false;
            }
        }

        /// <summary>逐段检查目录名（Windows 不允许的字符/尾点/保留设备名），只读。</summary>
        private static bool TryValidatePathSegments(string full, out string error)
        {
            error = string.Empty;
            string root = Path.GetPathRoot(full) ?? string.Empty;
            string rest = full.Length > root.Length ? full[root.Length..] : string.Empty;
            foreach (string segment in rest.Split(
                         new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar },
                         StringSplitOptions.RemoveEmptyEntries))
            {
                if (segment is "." or ".."
                    || segment.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
                    || segment.EndsWith('.') || segment.EndsWith(' '))
                {
                    error = "路径中包含无效的目录名：「" + segment + "」。";
                    return false;
                }
                string stem = segment.Split('.')[0];
                if (ReservedDeviceNames.Contains(stem))
                {
                    error = "路径中包含 Windows 保留设备名：「" + segment + "」。";
                    return false;
                }
            }
            return true;
        }

        /// <summary>
        /// 校验 Step1 信息：名称合法 + 根目录合法 + 目标 `.smgproj` 尚未存在。
        /// 只读（不创建目录/文件），可在自检与 ConsoleVerify 里直接调用。
        /// </summary>
        public static bool TryValidateInfo(string? name, string? rootPath,
            out string projectName, out string rootFull, out string error)
        {
            projectName = string.Empty;
            rootFull = string.Empty;
            if (!TryValidateProjectName(name, out projectName, out error)) return false;
            if (!TryValidateProjectRoot(rootPath, out rootFull, out error)) return false;
            string projectPath = ProjectFilePath(rootFull, projectName);
            if (File.Exists(projectPath))
            {
                error = "同名工程文件已存在：" + projectPath;
                return false;
            }
            return true;
        }

        /// <summary>工程文件完整路径（`&lt;root&gt;\&lt;name&gt;.smgproj`）。</summary>
        public static string ProjectFilePath(string rootFull, string projectName)
            => Path.Combine(rootFull, projectName + EditorProject.FileExtension);

        /// <summary>把模块 ID 列表显示为中文显示名（找不到时回退 ID）。</summary>
        public static string JoinModuleNames(IEnumerable<string>? moduleIds)
        {
            if (moduleIds == null) return string.Empty;
            return string.Join("、", moduleIds.Select(id =>
                EngineModuleCatalog.Find(id)?.DisplayName ?? id));
        }

        /// <summary>模块依赖的一行说明（供模块列表每行展示；不依赖 tooltip）。</summary>
        public static string DescribeDependencies(EngineModuleDefinition? module)
        {
            if (module == null) return string.Empty;
            IReadOnlyList<string> deps = module.RequiredDependencies;
            if (deps.Count == 0) return "依赖：无（基础底座恒定可用）";
            return "依赖：" + string.Join("、", deps.Select(d =>
            {
                EngineModuleDefinition? dep = EngineModuleCatalog.Find(d);
                return dep == null ? d : $"{dep.DisplayName}（{d}）";
            }));
        }
    }

    /// <summary>
    /// 模块选择草稿（纯逻辑）：必要模块恒定启用；可选模块按依赖闭包维护：
    /// 勾选 ON 自动补齐全部传递依赖；取消 OFF 自动级联关闭依赖它的已启用模块。
    /// 任何 toggle 之后集合都保持「必要齐全 + 依赖闭合」；<see cref="Validate"/> 仍可兜底校验。
    /// </summary>
    public sealed class ModuleSelectionDraft
    {
        private readonly List<string> _enabled = new();

        public ModuleSelectionDraft()
        {
            Reset();
        }

        /// <summary>当前启用的模块 ID（catalog 顺序，已规范化）。</summary>
        public IReadOnlyList<string> EnabledModules => _enabled;

        /// <summary>最近一次 toggle / preset 操作产生的提示（自动补依赖 / 级联关闭）。</summary>
        public string Notice { get; set; } = string.Empty;

        /// <summary>最近一次 toggle 操作的错误（必要模块不可关 / 未知模块等）。</summary>
        public string Error { get; set; } = string.Empty;

        /// <summary>重置为默认：仅必要模块。</summary>
        public void Reset()
        {
            SetEnabledList(EngineModuleCatalog.RequiredOnly());
            Notice = string.Empty;
            Error = string.Empty;
        }

        /// <summary>
        /// 按「有效启用列表」载入（旧工程 null = 全部模块；会补必要模块与依赖闭包）。
        /// 载入后清空提示/错误。
        /// </summary>
        public void Load(IEnumerable<string>? effectiveEnabled)
        {
            SetEnabledList(EngineModuleCatalog.ResolveEnabled(effectiveEnabled));
            Notice = string.Empty;
            Error = string.Empty;
        }

        /// <summary>该模块当前是否启用。</summary>
        public bool IsEnabled(string moduleId)
            => _enabled.Contains(moduleId, StringComparer.OrdinalIgnoreCase);

        /// <summary>该模块是否为必要模块（catalog Required）。</summary>
        public bool IsRequired(string moduleId)
            => EngineModuleCatalog.Find(moduleId)?.Required == true;

        /// <summary>已启用可选模块数量。</summary>
        public int OptionalEnabledCount => _enabled.Count(id => EngineModuleCatalog.Find(id)?.Required != true);

        /// <summary>校验当前选择（必要齐全、ID 已知、依赖闭合、无重复）；合法返回 true。</summary>
        public bool Validate(out string error)
        {
            List<string> errors = EngineModuleCatalog.Validate(_enabled);
            if (errors.Count > 0)
            {
                error = string.Join("；", errors);
                return false;
            }
            error = string.Empty;
            return true;
        }

        /// <summary>
        /// 设置某模块的启用状态（UI Checkbox 的唯一入口；保持依赖闭包）。
        /// 必要模块不可关闭（返回 false，<see cref="Error"/> 说明原因）。
        /// </summary>
        public bool TrySetEnabled(string moduleId, bool enabled, out string error)
        {
            error = string.Empty;
            Notice = string.Empty;
            Error = string.Empty;
            EngineModuleDefinition? def = EngineModuleCatalog.Find(moduleId);
            if (def == null)
            {
                error = "未知引擎模块：" + moduleId;
                Error = error;
                return false;
            }
            if (def.Required && !enabled)
            {
                error = $"「{def.DisplayName}」是必要模块，不能关闭。";
                Error = error;
                return false;
            }

            var before = new HashSet<string>(_enabled, StringComparer.OrdinalIgnoreCase);
            var next = new HashSet<string>(before, StringComparer.OrdinalIgnoreCase);

            if (enabled)
            {
                if (before.Contains(def.Id)) return true;
                next.Add(def.Id);
                IReadOnlyList<string> resolved = EngineModuleCatalog.ResolveEnabled(next);
                List<string> auto = resolved
                    .Where(id => !before.Contains(id) && !string.Equals(id, def.Id, StringComparison.OrdinalIgnoreCase))
                    .ToList();
                SetEnabledList(resolved);
                if (auto.Count > 0)
                    Notice = $"启用「{def.DisplayName}」时自动启用了依赖模块：{NewProjectWizardRules.JoinModuleNames(auto)}";
                return true;
            }

            // 关闭：必要模块闭包依赖的模块不可关；否则级联关闭所有（传递）依赖它的已启用可选模块。
            IReadOnlyList<string> requiredClosure = EngineModuleCatalog.ResolveEnabled(EngineModuleCatalog.RequiredOnly());
            if (requiredClosure.Contains(def.Id, StringComparer.OrdinalIgnoreCase))
            {
                error = $"「{def.DisplayName}」被必要模块依赖，不能关闭。";
                Error = error;
                return false;
            }

            var removedDependents = new List<string>();
            var queue = new Queue<string>();
            queue.Enqueue(def.Id);
            while (queue.Count > 0)
            {
                string current = queue.Dequeue();
                foreach (string dependentId in EngineModuleCatalog.GetDirectDependents(current))
                {
                    EngineModuleDefinition? dependentDef = EngineModuleCatalog.Find(dependentId);
                    if (dependentDef == null || dependentDef.Required) continue;
                    if (!next.Contains(dependentId)) continue;
                    next.Remove(dependentId);
                    removedDependents.Add(dependentId);
                    queue.Enqueue(dependentId);
                }
            }
            next.Remove(def.Id);
            IReadOnlyList<string> after = EngineModuleCatalog.ResolveEnabled(next);
            List<string> readded = removedDependents.Concat(new[] { def.Id })
                .Where(id => after.Contains(id, StringComparer.OrdinalIgnoreCase))
                .ToList();
            if (readded.Count > 0)
            {
                error = $"无法关闭「{def.DisplayName}」：仍被必要模块依赖。";
                Error = error;
                return false;
            }

            SetEnabledList(after);
            if (removedDependents.Count > 0)
            {
                // 按 catalog 顺序展示（与模块列表一致），而不是 BFS 发现顺序。
                var removedSet = new HashSet<string>(removedDependents, StringComparer.OrdinalIgnoreCase);
                List<string> ordered = EngineModuleCatalog.All
                    .Where(m => removedSet.Contains(m.Id)).Select(m => m.Id).ToList();
                Notice = $"关闭「{def.DisplayName}」时同时关闭了依赖它的模块："
                    + NewProjectWizardRules.JoinModuleNames(ordered);
            }
            return true;
        }

        /// <summary>套用预设：<see cref="NewProjectWizardRules.PresetRequired"/>（默认仅必要）或 <see cref="NewProjectWizardRules.PresetAll"/>。</summary>
        public void ApplyPreset(string presetId)
        {
            Error = string.Empty;
            if (string.Equals(presetId, NewProjectWizardRules.PresetAll, StringComparison.OrdinalIgnoreCase))
            {
                SetEnabledList(EngineModuleCatalog.AllIds);
                Notice = "已启用全部引擎功能模块。";
            }
            else
            {
                SetEnabledList(EngineModuleCatalog.RequiredOnly());
                Notice = "已恢复为仅必要模块（默认）。";
            }
        }

        /// <summary>当前选择快照（新 List，可用于写入 EditorProject.EnabledModules）。</summary>
        public List<string> Snapshot() => new(_enabled);

        /// <summary>与一组基线 ID 是否不同（用于 UI 的「有未保存修改」提示）。</summary>
        public bool DiffersFrom(IEnumerable<string>? baseline)
        {
            var baseSet = new HashSet<string>(baseline ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            return !baseSet.SetEquals(_enabled);
        }

        private void SetEnabledList(IEnumerable<string> ids)
        {
            var set = new HashSet<string>(ids, StringComparer.OrdinalIgnoreCase);
            _enabled.Clear();
            _enabled.AddRange(EngineModuleCatalog.All.Where(m => set.Contains(m.Id)).Select(m => m.Id));
        }
    }

    /// <summary>
    /// 新建项目向导的纯状态机（Info → Modules → Confirm）。不依赖 ImGui/WinForms/当前工程：
    /// <list type="bullet">
    /// <item>Step 只通过 <see cref="TryNext"/>/<see cref="TryBack"/> 顺序变化；</item>
    /// <item><see cref="CanGoNext"/> / <see cref="CanCreate"/> 实时由纯校验决定（按钮可用性与提交前复验同一判据）；</item>
    /// <item><see cref="TryCreateRequest"/> 只在 Confirm 且 Info+Modules 仍有效时产出请求；</item>
    /// <item>打开/切步/取消/校验都不写盘；唯一写盘点由 <c>EditorApp.CreateProjectFromWizard</c> 负责。</item>
    /// </list>
    /// </summary>
    public sealed class NewProjectWizardDraft
    {
        public NewProjectWizardStep Step { get; private set; } = NewProjectWizardStep.Info;

        /// <summary>项目名称原始输入（UI InputText 双向绑定；校验时 Trim）。</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>根目录原始输入（可为带引号/尾斜杠；校验输出规范绝对路径）。</summary>
        public string RootPath { get; set; } = string.Empty;

        /// <summary>模块选择草稿（默认仅必要模块）。</summary>
        public ModuleSelectionDraft Modules { get; } = new();

        /// <summary>当前步骤级错误（下一步校验失败 / 浏览失败 / 创建失败 / 取消提示）。</summary>
        public string Error { get; private set; } = string.Empty;

        /// <summary>非错误的中性提示（如「已取消创建；当前工程未改动」）。</summary>
        public string InfoMessage { get; private set; } = string.Empty;

        /// <summary>创建进行中标志（防重复提交；UI 按钮禁用）。</summary>
        public bool IsCreating { get; set; }

        /// <summary>回到初始状态：Step=Info、空名称/路径、仅必要模块、清空消息。</summary>
        public void Reset()
        {
            Step = NewProjectWizardStep.Info;
            Name = string.Empty;
            RootPath = string.Empty;
            Modules.Reset();
            Error = string.Empty;
            InfoMessage = string.Empty;
            IsCreating = false;
        }

        /// <summary>校验 Step1 信息（纯函数；不改 Error）。</summary>
        public bool ValidateInfo(out string projectName, out string rootFull, out string error)
            => NewProjectWizardRules.TryValidateInfo(Name, RootPath, out projectName, out rootFull, out error);

        /// <summary>校验 Step2 模块选择（纯函数；不改 Error）。</summary>
        public bool ValidateModules(out string error) => Modules.Validate(out error);

        /// <summary>当前步骤的「下一步」是否可用（Info/Modules 有效；Confirm 不可 Next）。</summary>
        public bool CanGoNext
        {
            get
            {
                if (Step == NewProjectWizardStep.Info)
                    return ValidateInfo(out _, out _, out _);
                if (Step == NewProjectWizardStep.Modules)
                    return ValidateModules(out _);
                return false;
            }
        }

        /// <summary>Confirm 步的「创建项目」是否可用（Step=Confirm、未在创建、Info 与 Modules 当前均有效）。</summary>
        public bool CanCreate
        {
            get
            {
                if (Step != NewProjectWizardStep.Confirm || IsCreating) return false;
                return ValidateInfo(out _, out _, out _) && ValidateModules(out _);
            }
        }

        /// <summary>
        /// 推进到下一步：先校验当前步，失败则写 <see cref="Error"/> 并留在原步；成功则清消息并换步。
        /// </summary>
        public bool TryNext(out string error)
        {
            error = string.Empty;
            if (Step == NewProjectWizardStep.Info)
            {
                if (!ValidateInfo(out _, out _, out error))
                {
                    ReportError(error);
                    return false;
                }
                Step = NewProjectWizardStep.Modules;
                Error = string.Empty;
                InfoMessage = string.Empty;
                return true;
            }
            if (Step == NewProjectWizardStep.Modules)
            {
                if (!ValidateModules(out error))
                {
                    ReportError(error);
                    return false;
                }
                Step = NewProjectWizardStep.Confirm;
                Error = string.Empty;
                InfoMessage = string.Empty;
                return true;
            }
            error = "已在最后一步，请点击「创建项目」。";
            return false;
        }

        /// <summary>回退一步（Info 步返回 false）；保留名称/路径/模块选择。</summary>
        public bool TryBack()
        {
            if (Step == NewProjectWizardStep.Info) return false;
            Step = (NewProjectWizardStep)((int)Step - 1);
            Error = string.Empty;
            InfoMessage = string.Empty;
            Modules.Error = string.Empty;
            return true;
        }

        /// <summary>
        /// 产出创建请求：只在 Confirm 且 Info+Modules 仍有效时成功（会重新校验磁盘上的目录是否仍为空）。
        /// 失败时写 <see cref="Error"/>；不做任何写盘。
        /// </summary>
        public bool TryCreateRequest(out NewProjectWizardRequest? request, out string error)
        {
            request = null;
            error = string.Empty;
            if (Step != NewProjectWizardStep.Confirm)
            {
                error = "请先完成前面的步骤。";
                ReportError(error);
                return false;
            }
            if (!ValidateInfo(out string name, out string rootFull, out error))
            {
                ReportError(error);
                return false;
            }
            if (!ValidateModules(out error))
            {
                ReportError(error);
                return false;
            }
            request = new NewProjectWizardRequest(name, rootFull, Modules.Snapshot());
            return true;
        }

        /// <summary>记录错误并清除中性提示（由 UI 浏览失败/Next 失败/创建失败调用）。</summary>
        public void ReportError(string message)
        {
            Error = message ?? string.Empty;
            InfoMessage = string.Empty;
        }

        /// <summary>记录中性提示并清除错误（如用户取消创建）。</summary>
        public void ReportInfo(string message)
        {
            InfoMessage = message ?? string.Empty;
            Error = string.Empty;
        }

        /// <summary>清空两类消息（编辑字段/切换步骤时调用）。</summary>
        public void ClearMessages()
        {
            Error = string.Empty;
            InfoMessage = string.Empty;
        }
    }
}
