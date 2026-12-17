using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using ImGuiNET;
using StoneEngine.Core;
using StoneEngine.Editor.Data;

namespace StoneEngine.Editor.UI
{
    /// <summary>
    /// 模块选择 UI 的共享绘制（新建向导 Step2 与已有工程「引擎功能模块」设置共用）。
    /// <para>
    /// 必要模块锁定展示（灰置勾选 + 「必需」徽标 + 原因），可选模块逐项展示说明与依赖，
    /// 勾选/取消统一走 <see cref="ModuleSelectionDraft.TrySetEnabled"/>（维护依赖闭包）。
    /// 字体仅中文 + ASCII：不使用箭头/勾选符号/emoji，徽标用中文短词。
    /// </para>
    /// </summary>
    internal static class ModuleSelectionUi
    {
        internal static readonly Vector4 Accent = new(0.45f, 0.72f, 1.0f, 1f);
        internal static readonly Vector4 Muted = new(0.60f, 0.65f, 0.74f, 1f);
        internal static readonly Vector4 ErrorColor = new(0.95f, 0.45f, 0.40f, 1f);
        internal static readonly Vector4 SuccessColor = new(0.45f, 0.90f, 0.55f, 1f);
        internal static readonly Vector4 WarnColor = new(0.95f, 0.72f, 0.35f, 1f);

        internal static readonly Vector4 PrimaryButton = new(0.24f, 0.47f, 0.78f, 1f);
        internal static readonly Vector4 PrimaryButtonHovered = new(0.30f, 0.55f, 0.88f, 1f);
        internal static readonly Vector4 PrimaryButtonActive = new(0.20f, 0.40f, 0.70f, 1f);

        /// <summary>绘制模块选择区（预设 + 必要模块 + 可选模块 + 计数 + 提示）。</summary>
        public static void DrawSelection(ModuleSelectionDraft selection)
        {
            if (selection == null) return;

            // —— 快速预设 ——
            ImGuiNET.ImGui.TextDisabled("快速预设：");
            IReadOnlyList<(string Id, string Label)> presets = NewProjectWizardRules.Presets;
            if (presets.Count > 0) ImGuiNET.ImGui.SameLine();
            for (int i = 0; i < presets.Count; i++)
            {
                if (i > 0) ImGuiNET.ImGui.SameLine();
                if (ImGuiNET.ImGui.Button(presets[i].Label + "##modules_preset_" + presets[i].Id))
                    selection.ApplyPreset(presets[i].Id);
            }
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip("「仅必要」只启用渲染/脚本/资源管理（新建项目默认）；「全部」启用全部功能模块。");

            int requiredCount = EngineModuleCatalog.RequiredIds.Count;
            int optionalCount = selection.OptionalEnabledCount;
            ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, Muted);
            ImGuiNET.ImGui.TextWrapped($"已启用 {selection.EnabledModules.Count} 个模块：必要 {requiredCount} 个（固定启用） + 可选 {optionalCount} 个。"
                + "未启用的可选模块不会进入脚本引用与游戏构建输出。");
            ImGuiNET.ImGui.PopStyleColor();

            // —— 必要模块（锁定展示） ——
            ImGuiNET.ImGui.Spacing();
            ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, Accent);
            ImGuiNET.ImGui.TextUnformatted("必要模块（固定启用，不可关闭）");
            ImGuiNET.ImGui.PopStyleColor();
            foreach (EngineModuleDefinition def in EngineModuleCatalog.All)
            {
                if (def.Required) DrawModuleRow(selection, def, locked: true);
            }

            // —— 可选模块 ——
            ImGuiNET.ImGui.Spacing();
            ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, Accent);
            ImGuiNET.ImGui.TextUnformatted("可选功能模块（按需启用）");
            ImGuiNET.ImGui.PopStyleColor();
            foreach (EngineModuleDefinition def in EngineModuleCatalog.All)
            {
                if (!def.Required) DrawModuleRow(selection, def, locked: false);
            }

            // —— 反馈 ——
            if (!string.IsNullOrEmpty(selection.Notice))
            {
                ImGuiNET.ImGui.Spacing();
                ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, SuccessColor);
                ImGuiNET.ImGui.TextWrapped(selection.Notice);
                ImGuiNET.ImGui.PopStyleColor();
            }
            if (!string.IsNullOrEmpty(selection.Error))
            {
                ImGuiNET.ImGui.Spacing();
                ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, ErrorColor);
                ImGuiNET.ImGui.TextWrapped("错误：" + selection.Error);
                ImGuiNET.ImGui.PopStyleColor();
            }
            if (!selection.Validate(out string validationError))
            {
                ImGuiNET.ImGui.Spacing();
                ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, ErrorColor);
                ImGuiNET.ImGui.TextWrapped("模块配置错误：" + validationError);
                ImGuiNET.ImGui.PopStyleColor();
            }
        }

        private static void DrawModuleRow(ModuleSelectionDraft selection, EngineModuleDefinition def, bool locked)
        {
            ImGuiNET.ImGui.PushID("module_" + def.Id);

            bool enabled = locked || selection.IsEnabled(def.Id);
            if (locked) ImGuiNET.ImGui.BeginDisabled();
            bool toggled = ImGuiNET.ImGui.Checkbox("##enabled", ref enabled);
            if (locked) ImGuiNET.ImGui.EndDisabled();
            if (ImGuiNET.ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGuiNET.ImGui.SetTooltip(locked
                    ? "必要模块：始终启用，不可关闭。"
                    : "勾选/取消本模块；依赖会自动补齐或级联处理。");
            if (toggled && !locked)
                selection.TrySetEnabled(def.Id, enabled, out _);

            ImGuiNET.ImGui.SameLine();
            ImGuiNET.ImGui.AlignTextToFramePadding();
            ImGuiNET.ImGui.TextUnformatted(def.DisplayName + "（" + def.Id + "）");

            if (locked)
            {
                ImGuiNET.ImGui.SameLine();
                ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, WarnColor);
                ImGuiNET.ImGui.TextUnformatted("必需");
                ImGuiNET.ImGui.PopStyleColor();
            }

            ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, Muted);
            if (locked)
            {
                string reason = string.IsNullOrWhiteSpace(def.RequiredReason) ? "必要模块，不可关闭。" : def.RequiredReason;
                ImGuiNET.ImGui.TextWrapped("    必需原因：" + reason
                    + (string.IsNullOrWhiteSpace(def.Description) ? string.Empty : " " + def.Description));
            }
            else
            {
                // 依赖与说明各占一行并自动换行（save 的 6 个依赖 + 中文长名在窄窗口下不能挤在同一行）。
                ImGuiNET.ImGui.TextWrapped("    " + NewProjectWizardRules.DescribeDependencies(def));
                ImGuiNET.ImGui.TextWrapped("    " + def.Description);
            }
            ImGuiNET.ImGui.PopStyleColor();
            if (!locked && ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip("启用本模块会自动启用它依赖的模块；关闭被依赖的模块会同时关闭依赖它的模块。");
            ImGuiNET.ImGui.Spacing();
            ImGuiNET.ImGui.PopID();
        }
    }

    /// <summary>
    /// 已有工程的「引擎功能模块」设置窗口（独立窗口，排他绘制；菜单「项目 → 引擎功能模块…」入口）。
    /// <para>
    /// 修改 <see cref="ModuleSelectionDraft"/> 草稿 → 点保存才调用
    /// <see cref="EditorApp.SaveProjectModules"/>（写 EnabledModules → Project.Save → EnsureScriptProjectFile → 重载脚本）。
    /// 取消/关闭不改工程文件。旧工程 EnabledModules=null 时按全部模块展示，保存后写入显式列表。
    /// </para>
    /// </summary>
    public sealed class ProjectModulesDialog
    {
        public const string WindowId = "引擎功能模块###project_modules_dialog";

        private const float WindowWidth = 780f;
        private const float WindowHeight = 640f;

        private bool _open;
        private EditorProject? _project;
        private List<string> _baseline = new();
        private bool _legacy;
        private bool _busy;
        private int _drawnFrames;

        /// <summary>当前模块选择草稿（自检/外部可读写；UI toggle 走其闭包方法）。</summary>
        public ModuleSelectionDraft Selection { get; } = new();

        /// <summary>窗口当前是否打开（自检访问器）。</summary>
        public bool IsOpen => _open;

        /// <summary>窗口已真实绘制帧数（Begin 返回 true 的帧数；自检访问器）。</summary>
        public int DrawnFrames => _drawnFrames;

        /// <summary>打开时工程是否没有显式模块列表（旧工程 = 全部模块）。</summary>
        public bool IsLegacyProject => _legacy;

        /// <summary>当前草稿相对打开时是否有修改。</summary>
        public bool IsDirty => Selection.DiffersFrom(_baseline);

        /// <summary>打开时绑定的工程名/路径（展示用）。</summary>
        public string LoadedProjectName { get; private set; } = string.Empty;
        public string LoadedProjectPath { get; private set; } = string.Empty;

        /// <summary>为当前工程打开模块设置窗口（无工程/运行期不打开）。</summary>
        public void Open(EditorApp app)
        {
            EditorProject? project = app.Project;
            if (project == null) return;
            _project = project;
            _legacy = project.EnabledModules == null;
            LoadedProjectName = project.Name;
            LoadedProjectPath = project.RootPath;
            Selection.Load(project.GetEnabledModules());
            _baseline = Selection.Snapshot();
            _busy = false;
            _open = true;
        }

        /// <summary>自检用：打开并可覆盖草稿模块列表（不写盘）。</summary>
        public void OpenForSelfCheck(EditorApp app, IEnumerable<string>? modules = null)
        {
            Open(app);
            if (!_open) return;
            if (modules != null) Selection.Load(modules);
        }

        /// <summary>取消/关闭（不写盘）。</summary>
        public void Close()
        {
            _open = false;
            _busy = false;
        }

        /// <summary>
        /// 自检/外部调用：按当前草稿保存并应用（校验 → EditorApp.SaveProjectModules）。
        /// 成功后窗口关闭；失败返回 false 并带错误。不弹 WinForms。
        /// </summary>
        public bool SelfCheckSave(EditorApp app, out string error)
        {
            error = string.Empty;
            if (!_open) { error = "模块设置窗口未打开。"; return false; }
            return Save(app, out error);
        }

        private bool Save(EditorApp app, out string error)
        {
            error = string.Empty;
            if (!Selection.Validate(out error)) return false;
            bool ok = app.SaveProjectModules(Selection.Snapshot(), out error);
            if (ok)
            {
                _baseline = Selection.Snapshot();
                _legacy = false;
                Close();
            }
            return ok;
        }

        /// <summary>每帧绘制（由 EditorUi.Draw 最前排他调用）。</summary>
        public void Draw(EditorApp app)
        {
            if (!_open) return;
            if (app.Project == null || !ReferenceEquals(app.Project, _project))
            {
                Close();
                return;
            }

            var vp = ImGuiNET.ImGui.GetMainViewport();
            uint backdrop = ImGuiNET.ImGui.ColorConvertFloat4ToU32(new Vector4(0.03f, 0.035f, 0.05f, 0.78f));
            ImGuiNET.ImGui.GetBackgroundDrawList().AddRectFilled(vp.WorkPos, vp.WorkPos + vp.WorkSize, backdrop);
            float width = MathF.Min(WindowWidth, MathF.Max(520f, vp.WorkSize.X - 48f));
            float height = MathF.Min(WindowHeight, MathF.Max(420f, vp.WorkSize.Y - 48f));
            ImGuiNET.ImGui.SetNextWindowSize(new Vector2(width, height), ImGuiCond.Always);
            ImGuiNET.ImGui.SetNextWindowPos(vp.WorkPos + vp.WorkSize * 0.5f, ImGuiCond.Always, new Vector2(0.5f, 0.5f));

            const ImGuiWindowFlags flags = ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoResize
                | ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.NoSavedSettings;
            bool open = true;
            if (!ImGuiNET.ImGui.Begin(WindowId, ref open, flags))
            {
                ImGuiNET.ImGui.End();
                if (!open) Close();
                return;
            }
            _drawnFrames++;

            bool saveRequested = false;
            bool cancelRequested = false;
            try
            {
                DrawHeader();
                float footerReserve = ImGuiNET.ImGui.GetFrameHeight()
                    + 2f * ImGuiNET.ImGui.GetTextLineHeightWithSpacing() + 24f;
                float bodyHeight = MathF.Max(120f, ImGuiNET.ImGui.GetContentRegionAvail().Y - footerReserve);
                ImGuiNET.ImGui.BeginChild("##project_modules_body", new Vector2(0f, bodyHeight),
                    ImGuiChildFlags.None, ImGuiWindowFlags.None);
                DrawIntro();
                ModuleSelectionUi.DrawSelection(Selection);
                ImGuiNET.ImGui.EndChild();

                if (!ImGuiNET.ImGui.GetIO().WantTextInput && ImGuiNET.ImGui.IsKeyPressed(ImGuiKey.Escape))
                    cancelRequested = true;

                DrawFooter(app, ref saveRequested, ref cancelRequested);
            }
            finally
            {
                ImGuiNET.ImGui.End();
            }

            if (cancelRequested || !open)
            {
                Close();
                return;
            }
            if (saveRequested && !_busy)
            {
                _busy = true;
                try
                {
                    if (Save(app, out string error))
                    {
                        app.ShowToast("引擎功能模块配置已保存；请重新构建（F5）以应用新的模块集合。", 6f);
                    }
                    else
                    {
                        Selection.Error = error;
                    }
                }
                finally
                {
                    _busy = false;
                }
            }
        }

        private void DrawHeader()
        {
            ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, ModuleSelectionUi.Accent);
            ImGuiNET.ImGui.TextUnformatted("引擎功能模块");
            ImGuiNET.ImGui.PopStyleColor();
            ImGuiNET.ImGui.SameLine();
            ImGuiNET.ImGui.AlignTextToFramePadding();
            ImGuiNET.ImGui.TextDisabled("工程：" + LoadedProjectName);
            ImGuiNET.ImGui.Separator();
            ImGuiNET.ImGui.Spacing();
        }

        private void DrawIntro()
        {
            ImGuiNET.ImGui.TextWrapped("选择此工程要接入的引擎功能模块。必要模块始终启用；可选模块可按需启用。"
                + "该配置决定脚本工程引用与游戏构建包含的模块，保存后请重新构建以核对输出。");
            if (_legacy)
            {
                ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, ModuleSelectionUi.WarnColor);
                ImGuiNET.ImGui.TextWrapped("旧工程未显式记录模块配置（EnabledModules=null）：当前按全部模块运行；"
                    + "保存后将写入显式模块列表，之后可按需关闭不用的可选模块。");
                ImGuiNET.ImGui.PopStyleColor();
            }
            else if (IsDirty)
            {
                ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, ModuleSelectionUi.WarnColor);
                ImGuiNET.ImGui.TextWrapped("有未保存的修改（尚未写入工程文件）。");
                ImGuiNET.ImGui.PopStyleColor();
            }
            ImGuiNET.ImGui.Spacing();
        }

        private void DrawFooter(EditorApp app, ref bool saveRequested, ref bool cancelRequested)
        {
            string error = Selection.Error;
            if (string.IsNullOrEmpty(error) && !Selection.Validate(out string validationError))
                error = "模块配置错误：" + validationError;
            if (!string.IsNullOrEmpty(error))
            {
                ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, ModuleSelectionUi.ErrorColor);
                ImGuiNET.ImGui.TextWrapped(error);
                ImGuiNET.ImGui.PopStyleColor();
            }
            else if (IsDirty)
            {
                ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, ModuleSelectionUi.WarnColor);
                ImGuiNET.ImGui.TextUnformatted("有未保存的修改。");
                ImGuiNET.ImGui.PopStyleColor();
            }
            else
            {
                ImGuiNET.ImGui.TextDisabled("保存时写入工程文件、重建脚本工程并重载脚本；已生成的游戏输出需重新构建。");
            }
            ImGuiNET.ImGui.Separator();

            float startX = ImGuiNET.ImGui.GetCursorPosX();
            float avail = ImGuiNET.ImGui.GetContentRegionAvail().X;
            float spacing = ImGuiNET.ImGui.GetStyle().ItemSpacing.X;
            const float cancelWidth = 96f;
            const float saveWidth = 108f;

            if (ImGuiNET.ImGui.Button("取消##project_modules_cancel", new Vector2(cancelWidth, 0f)))
                cancelRequested = true;

            float saveX = startX + avail - saveWidth;
            float minSaveX = startX + cancelWidth + spacing;
            if (saveX < minSaveX) saveX = minSaveX;
            ImGuiNET.ImGui.SameLine(saveX);

            bool canSave = !_busy && Selection.Validate(out _) && !app.IsPlaying && !app.IsPlayBuilding;
            ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Button, ModuleSelectionUi.PrimaryButton);
            ImGuiNET.ImGui.PushStyleColor(ImGuiCol.ButtonHovered, ModuleSelectionUi.PrimaryButtonHovered);
            ImGuiNET.ImGui.PushStyleColor(ImGuiCol.ButtonActive, ModuleSelectionUi.PrimaryButtonActive);
            ImGuiNET.ImGui.BeginDisabled(!canSave);
            if (ImGuiNET.ImGui.Button("保存##project_modules_save", new Vector2(saveWidth, 0f)) && canSave)
                saveRequested = true;
            ImGuiNET.ImGui.EndDisabled();
            if (ImGuiNET.ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGuiNET.ImGui.SetTooltip("写入 EnabledModules → 保存工程 → 重建脚本工程 → 重载脚本。");
            ImGuiNET.ImGui.PopStyleColor(3);
        }
    }
}
