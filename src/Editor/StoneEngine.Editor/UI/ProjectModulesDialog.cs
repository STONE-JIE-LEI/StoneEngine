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
    /// 必要模块为锁定卡片（「必需」徽标），可选模块为可点击卡片；长说明/依赖只在底部信息条按悬停展示，
    /// 勾选/取消统一走 <see cref="ModuleSelectionDraft.TrySetEnabled"/>（维护依赖闭包）。
    /// 字体仅中文 + ASCII：不使用箭头/勾选符号/emoji，徽标用中文短词。
    /// </para>
    /// </summary>
    internal static class ModuleSelectionUi
    {
        internal static readonly Vector4 Accent = new(0.45f, 0.72f, 1.0f, 1f);
        internal static readonly Vector4 Muted = new(0.62f, 0.67f, 0.76f, 1f);
        internal static readonly Vector4 ErrorColor = new(0.95f, 0.45f, 0.40f, 1f);
        internal static readonly Vector4 SuccessColor = new(0.45f, 0.90f, 0.55f, 1f);
        internal static readonly Vector4 WarnColor = new(0.95f, 0.72f, 0.35f, 1f);

        internal static readonly Vector4 PrimaryButton = new(0.24f, 0.47f, 0.78f, 1f);
        internal static readonly Vector4 PrimaryButtonHovered = new(0.30f, 0.55f, 0.88f, 1f);
        internal static readonly Vector4 PrimaryButtonActive = new(0.20f, 0.40f, 0.70f, 1f);

        private static readonly Vector4 CardBgOff = new(0.10f, 0.115f, 0.145f, 0.96f);
        private static readonly Vector4 CardBgOn = new(0.115f, 0.17f, 0.25f, 0.98f);
        private static readonly Vector4 CardHoverOff = new(0.145f, 0.165f, 0.20f, 1f);
        private static readonly Vector4 CardHoverOn = new(0.15f, 0.225f, 0.325f, 1f);
        private static readonly Vector4 CardBorderOff = new(0.20f, 0.23f, 0.28f, 0.9f);
        private static readonly Vector4 CardBorderOn = new(0.26f, 0.49f, 0.76f, 0.95f);
        private static readonly Vector4 CardBorderHover = new(0.43f, 0.70f, 0.98f, 1f);
        private static readonly Vector4 CardTitleOff = new(0.78f, 0.82f, 0.88f, 1f);
        private static readonly Vector4 CardTitleOn = new(0.94f, 0.97f, 1f, 1f);

        /// <summary>
        /// 绘制模块选择区：紧凑卡片网格（必要 3 张 + 可选 3 列），名称/类别常驻，长说明与依赖只在底部信息条出现。
        /// </summary>
        public static void DrawSelection(ModuleSelectionDraft selection)
        {
            if (selection == null) return;

            float availW = MathF.Max(1f, ImGuiNET.ImGui.GetContentRegionAvail().X);
            DrawPresetRow(selection, availW);

            // 自动补齐/级联反馈：只占一行，不把它混进卡片说明里。
            if (!string.IsNullOrEmpty(selection.Notice))
            {
                ImGuiNET.ImGui.Spacing();
                ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, SuccessColor);
                ImGuiNET.ImGui.TextWrapped(selection.Notice);
                ImGuiNET.ImGui.PopStyleColor();
            }

            string? hoveredId = null;

            ImGuiNET.ImGui.Spacing();
            DrawSectionHeader("必要模块", "固定启用 · 不可关闭", EngineModuleCatalog.RequiredIds.Count);
            DrawModuleGrid(selection, required: true, availW, ref hoveredId);

            ImGuiNET.ImGui.Spacing();
            DrawSectionHeader("可选模块", "按需启用 · 自动处理依赖", EngineModuleCatalog.OptionalIds.Count);
            DrawModuleGrid(selection, required: false, availW, ref hoveredId);

            ImGuiNET.ImGui.Spacing();
            DrawInfoStrip(selection, hoveredId);
        }

        private static void DrawPresetRow(ModuleSelectionDraft selection, float availW)
        {
            float startX = ImGuiNET.ImGui.GetCursorPosX();
            bool requiredOnly = selection.OptionalEnabledCount == 0;
            bool allEnabled = EngineModuleCatalog.All.Count > 0
                && EngineModuleCatalog.All.All(m => selection.IsEnabled(m.Id));

            ImGuiNET.ImGui.AlignTextToFramePadding();
            ImGuiNET.ImGui.TextDisabled("快速预设");
            ImGuiNET.ImGui.SameLine();

            IReadOnlyList<(string Id, string Label)> presets = NewProjectWizardRules.Presets;
            for (int i = 0; i < presets.Count; i++)
            {
                if (i > 0) ImGuiNET.ImGui.SameLine();
                bool active = presets[i].Id == NewProjectWizardRules.PresetRequired
                    ? requiredOnly
                    : presets[i].Id == NewProjectWizardRules.PresetAll && allEnabled;
                ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Button,
                    active ? PrimaryButton : new Vector4(0.16f, 0.19f, 0.24f, 1f));
                ImGuiNET.ImGui.PushStyleColor(ImGuiCol.ButtonHovered,
                    active ? PrimaryButtonHovered : new Vector4(0.21f, 0.25f, 0.32f, 1f));
                ImGuiNET.ImGui.PushStyleColor(ImGuiCol.ButtonActive,
                    active ? PrimaryButtonActive : new Vector4(0.19f, 0.23f, 0.29f, 1f));
                if (ImGuiNET.ImGui.Button(presets[i].Label + "##modules_preset_" + presets[i].Id))
                    selection.ApplyPreset(presets[i].Id);
                ImGuiNET.ImGui.PopStyleColor(3);
                if (ImGuiNET.ImGui.IsItemHovered())
                    ImGuiNET.ImGui.SetTooltip("「仅必要」只启用渲染/脚本/资源管理（新建项目默认）；「全部」启用全部功能模块。");
            }

            string count = $"已启用 {selection.EnabledModules.Count} / {EngineModuleCatalog.All.Count}";
            float countW = ImGuiNET.ImGui.CalcTextSize(count).X;
            float rightX = startX + availW - countW;
            if (ImGuiNET.ImGui.GetCursorPosX() + 12f < rightX)
            {
                ImGuiNET.ImGui.SameLine(rightX);
                ImGuiNET.ImGui.AlignTextToFramePadding();
                ImGuiNET.ImGui.TextDisabled(count);
            }
        }

        private static void DrawSectionHeader(string title, string hint, int count)
        {
            ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, Accent);
            ImGuiNET.ImGui.TextUnformatted(title);
            ImGuiNET.ImGui.PopStyleColor();
            ImGuiNET.ImGui.SameLine();
            ImGuiNET.ImGui.TextDisabled($"{hint} · {count} 个");
            ImGuiNET.ImGui.Spacing();
        }

        private static void DrawModuleGrid(ModuleSelectionDraft selection, bool required, float availW, ref string? hoveredId)
        {
            var defs = new List<EngineModuleDefinition>();
            foreach (EngineModuleDefinition def in EngineModuleCatalog.All)
                if (def.Required == required) defs.Add(def);
            if (defs.Count == 0) return;

            const float gap = 8f;
            int cols = availW >= 660f ? 3 : availW >= 440f ? 2 : 1;
            float cardW = MathF.Max(120f, (availW - gap * (cols - 1)) / cols);
            const float cardH = 58f;
            Vector2 origin = ImGuiNET.ImGui.GetCursorScreenPos();

            for (int i = 0; i < defs.Count; i++)
            {
                int col = i % cols;
                int row = i / cols;
                var pos = new Vector2(origin.X + col * (cardW + gap), origin.Y + row * (cardH + gap));
                DrawModuleCard(selection, defs[i], required, pos, cardW, cardH, ref hoveredId);
            }

            int rows = (defs.Count + cols - 1) / cols;
            float totalH = rows * cardH + MathF.Max(0, rows - 1) * gap;
            ImGuiNET.ImGui.SetCursorScreenPos(new Vector2(origin.X, origin.Y + totalH));
            ImGuiNET.ImGui.Dummy(new Vector2(1f, 1f));
        }

        private static void DrawModuleCard(ModuleSelectionDraft selection, EngineModuleDefinition def,
            bool required, Vector2 pos, float cardW, float cardH, ref string? hoveredId)
        {
            ImGuiNET.ImGui.PushID("module_card_" + def.Id);
            try
            {
                ImGuiNET.ImGui.SetCursorScreenPos(pos);
                ImGuiNET.ImGui.InvisibleButton("##card", new Vector2(cardW, cardH));
                bool hovered = ImGuiNET.ImGui.IsItemHovered();
                if (hovered) hoveredId = def.Id;

                bool enabled = required || selection.IsEnabled(def.Id);
                bool clicked = ImGuiNET.ImGui.IsItemClicked(ImGuiMouseButton.Left);
                if (clicked && !required)
                {
                    selection.TrySetEnabled(def.Id, !selection.IsEnabled(def.Id), out _);
                    enabled = selection.IsEnabled(def.Id);
                }

                Vector4 bg = enabled
                    ? (hovered ? CardHoverOn : CardBgOn)
                    : (hovered ? CardHoverOff : CardBgOff);
                Vector4 border = enabled
                    ? (hovered ? CardBorderHover : CardBorderOn)
                    : (hovered ? CardBorderHover : CardBorderOff);
                Vector4 titleColor = enabled ? CardTitleOn : CardTitleOff;

                var dl = ImGuiNET.ImGui.GetWindowDrawList();
                uint bgU = ImGuiNET.ImGui.ColorConvertFloat4ToU32(bg);
                uint borderU = ImGuiNET.ImGui.ColorConvertFloat4ToU32(border);
                uint titleU = ImGuiNET.ImGui.ColorConvertFloat4ToU32(titleColor);
                uint subU = ImGuiNET.ImGui.ColorConvertFloat4ToU32(Muted);
                uint accentU = ImGuiNET.ImGui.ColorConvertFloat4ToU32(Accent);

                dl.AddRectFilled(pos, pos + new Vector2(cardW, cardH), bgU, 6f);
                dl.AddRect(pos, pos + new Vector2(cardW, cardH), borderU, 6f, 0, hovered ? 2f : 1.2f);

                // 自绘复选框：选中 = 实心蓝底 + 深色勾，关闭 = 描边方框；必要模块也保持实心，但整卡不可切换。
                const float cbSize = 18f;
                Vector2 cbMin = new(pos.X + 14f, pos.Y + (cardH - cbSize) * 0.5f);
                Vector2 cbMax = cbMin + new Vector2(cbSize, cbSize);
                if (enabled)
                {
                    dl.AddRectFilled(cbMin, cbMax, accentU, 4f);
                    uint mark = 0xFF10161D;
                    dl.AddLine(new Vector2(cbMin.X + 4f, cbMin.Y + 9f), new Vector2(cbMin.X + 7.5f, cbMin.Y + 12.5f), mark, 2.2f);
                    dl.AddLine(new Vector2(cbMin.X + 7.5f, cbMin.Y + 12.5f), new Vector2(cbMin.X + 14f, cbMin.Y + 5.5f), mark, 2.2f);
                }
                else
                {
                    dl.AddRect(cbMin, cbMax, borderU, 4f, 0, 1.8f);
                }

                ImFontPtr font = ImGuiNET.ImGui.GetFont();
                float baseSize = MathF.Max(1f, ImGuiNET.ImGui.GetFontSize());
                float subSize = MathF.Max(11f, baseSize * 0.72f);
                string secondary = def.Category;
                if (def.RequiredDependencies.Count > 0) secondary += $" · 依赖 {def.RequiredDependencies.Count}";
                dl.AddText(font, baseSize, new Vector2(pos.X + 42f, pos.Y + 8f), titleU, def.DisplayName);
                dl.AddText(font, subSize, new Vector2(pos.X + 42f, pos.Y + 32f), subU, secondary);

                if (required)
                {
                    const string badge = "必需";
                    float badgeFont = MathF.Max(11f, baseSize * 0.68f);
                    float badgeW = ImGuiNET.ImGui.CalcTextSize(badge).X * (badgeFont / baseSize) + 12f;
                    float badgeH = badgeFont + 6f;
                    Vector2 badgeMin = new(pos.X + cardW - badgeW - 12f, pos.Y + 10f);
                    uint badgeBg = ImGuiNET.ImGui.ColorConvertFloat4ToU32(
                        new Vector4(WarnColor.X, WarnColor.Y, WarnColor.Z, 0.18f));
                    uint badgeText = ImGuiNET.ImGui.ColorConvertFloat4ToU32(WarnColor);
                    dl.AddRectFilled(badgeMin, badgeMin + new Vector2(badgeW, badgeH), badgeBg, 9f);
                    dl.AddText(font, badgeFont, new Vector2(badgeMin.X + 6f, badgeMin.Y + 3f), badgeText, badge);
                }

                if (hovered && !required) ImGuiNET.ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            }
            finally
            {
                ImGuiNET.ImGui.PopID();
            }
        }

        private static void DrawInfoStrip(ModuleSelectionDraft selection, string? hoveredId)
        {
            const float stripH = 80f;
            bool hasError = !string.IsNullOrEmpty(selection.Error);
            string validationError = string.Empty;
            if (!hasError && !selection.Validate(out validationError)) hasError = validationError.Length > 0;

            ImGuiNET.ImGui.BeginChild("##module_info_strip", new Vector2(0f, stripH),
                ImGuiChildFlags.None, ImGuiWindowFlags.NoScrollbar);
            try
            {
                var wp = ImGuiNET.ImGui.GetWindowPos();
                var ws = ImGuiNET.ImGui.GetWindowSize();
                var dl = ImGuiNET.ImGui.GetWindowDrawList();
                uint stripBg = ImGuiNET.ImGui.ColorConvertFloat4ToU32(new Vector4(0.075f, 0.095f, 0.125f, 0.92f));
                uint stripBorder = ImGuiNET.ImGui.ColorConvertFloat4ToU32(new Vector4(0.24f, 0.35f, 0.50f, 0.55f));
                dl.AddRectFilled(wp, wp + ws, stripBg, 6f);
                dl.AddRect(wp, wp + ws, stripBorder, 6f, 0, 1.2f);
                ImGuiNET.ImGui.SetCursorPos(new Vector2(12f, 8f));

                if (hasError)
                {
                    ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, ErrorColor);
                    ImGuiNET.ImGui.TextWrapped("模块配置错误：" + (selection.Error.Length > 0 ? selection.Error : validationError));
                    ImGuiNET.ImGui.PopStyleColor();
                }
                else if (hoveredId != null && EngineModuleCatalog.Find(hoveredId) is { } def)
                {
                    string head = def.DisplayName + "  ·  " + def.Category
                        + (def.Required ? "  ·  必需模块" : selection.IsEnabled(def.Id) ? "  ·  已启用" : "  ·  未启用");
                    ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, Accent);
                    ImGuiNET.ImGui.TextUnformatted(head);
                    ImGuiNET.ImGui.PopStyleColor();
                    string detail = def.Description;
                    if (def.Required && !string.IsNullOrWhiteSpace(def.RequiredReason))
                        detail += "  必需原因：" + def.RequiredReason;
                    else if (def.RequiredDependencies.Count > 0)
                        detail += "  依赖：" + string.Join("、", def.RequiredDependencies
                            .Select(id => EngineModuleCatalog.Find(id)?.DisplayName ?? id));
                    ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, Muted);
                    ImGuiNET.ImGui.TextWrapped(detail);
                    ImGuiNET.ImGui.PopStyleColor();
                }
                else
                {
                    ImGuiNET.ImGui.TextDisabled("悬停模块查看说明；勾选可选模块会自动补齐依赖，关闭时级联关闭依赖它的模块。");
                }
            }
            finally
            {
                ImGuiNET.ImGui.EndChild();
            }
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

        private const float WindowWidth = 880f;
        private const float WindowHeight = 670f;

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

                if (!ImGuiNET.ImGui.GetIO().WantTextInput && ImGuiNET.ImGui.IsKeyPressed(ImGuiKey.Escape, false))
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
            ImGuiNET.ImGui.AlignTextToFramePadding();
            ImGuiNET.ImGui.TextDisabled("工程");
            ImGuiNET.ImGui.SameLine();
            ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, ModuleSelectionUi.Accent);
            ImGuiNET.ImGui.TextUnformatted(LoadedProjectName);
            ImGuiNET.ImGui.PopStyleColor();
            ImGuiNET.ImGui.SameLine();
            ImGuiNET.ImGui.TextDisabled("模块配置");
            ImGuiNET.ImGui.Separator();
            ImGuiNET.ImGui.Spacing();
        }

        private void DrawIntro()
        {
            if (_legacy)
            {
                ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, ModuleSelectionUi.WarnColor);
                ImGuiNET.ImGui.TextWrapped("旧工程未显式记录模块配置：当前按全部模块运行；保存后写入显式列表，可按需关闭可选模块。");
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
                ImGuiNET.ImGui.TextDisabled("选择要接入的引擎模块；必要模块固定启用，可选模块按需启用。");
            }
            ImGuiNET.ImGui.Spacing();
        }

        private void DrawFooter(EditorApp app, ref bool saveRequested, ref bool cancelRequested)
        {
            if (IsDirty)
            {
                ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, ModuleSelectionUi.WarnColor);
                ImGuiNET.ImGui.TextUnformatted("有未保存的修改。");
                ImGuiNET.ImGui.PopStyleColor();
            }
            else
            {
                ImGuiNET.ImGui.TextDisabled("保存后写入工程并重建脚本工程；游戏输出需重新构建。");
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
