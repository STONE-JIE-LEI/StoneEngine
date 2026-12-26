using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ImGuiNET;
using StoneEngine.Editor.Commands;
using StoneEngine.Editor.Data;
using StoneEngine.Editor.Gui;
using StoneEngine.Editor.UI.PropertyEditors;
using StoneEngine.GUI;
using AnchorStyles = StoneEngine.GUI.AnchorStyles;

namespace StoneEngine.Editor.UI
{
    /// <summary>
    /// GUI 控件树编辑器面板：与视口共用同一个 <see cref="GuiEditSession"/>。
    /// <para>
    /// 能力：树选择（Ctrl 多选）/搜索、添加/删除/上移下移/置顶置底、复制粘贴、
    /// 公共属性 + 类型专属属性（schema 驱动）、网格吸附设置、撤销/重做、保存/重载。
    /// </para>
    /// <para>★ 属性编辑走“激活帧快照 + 失焦帧入栈”，拖拽/输入过程不会产生一帧一条撤销记录。</para>
    /// </summary>
    public sealed partial class GuiEditorPanel
    {
        private readonly EditorApp _app;
        private readonly PropertyFieldHost _propertyFields;
        /// <summary>当前绑定的会话；由 <see cref="SwitchSession"/> 在 .gui/.comc 编辑之间切换。</summary>
        private GuiEditSession _session;
        /// <summary>组合控件预览（null = 用 EditorApp.GuiPreview 的场景活预览）。</summary>
        private GuiLivePreview? _previewOverride;
        /// <summary>是否 .comc 组合控件编辑模式（根面板/资产区 UI 与场景 GUI 编辑不同）。</summary>
        private bool _compositeMode;
        private bool _open = true;

        private string _search = string.Empty;

        // 属性编辑的撤销会话（GraphEditorPanel.TrackEdit 同款约定）
        private string _editKey = string.Empty;
        private object? _editValue;

        // 关闭确认
        private bool _confirmClosePending;
        private bool _closeAfterSave;

        /// <summary>创建面板（会话由 EditorApp 的会话池提供，面板不自己持有资产）。</summary>
        public GuiEditorPanel(EditorApp app, GuiEditSession session,
            GuiLivePreview? previewOverride = null, bool compositeMode = false)
        {
            _app = app;
            _session = session;
            _previewOverride = previewOverride;
            _compositeMode = compositeMode;
            _propertyFields = new PropertyFieldHost(
                "GuiEditor",
                PropertyDrawerRegistry.CreateDefault(),
                new EditorPropertyEditorServices(app));
        }

        /// <summary>
        /// 切换这个共享控件树面板显示的会话（`.gui` 场景界面 / `.comc` 组合控件）。
        /// 窗口 ID 固定为 <c>###shared_gui_tree</c>，因此始终只有一个控件树面板。
        /// </summary>
        public void SwitchSession(GuiEditSession session, GuiLivePreview? previewOverride,
            bool compositeMode)
        {
            bool changed = !ReferenceEquals(_session, session)
                           || !ReferenceEquals(_previewOverride, previewOverride)
                           || _compositeMode != compositeMode;
            _session = session;
            _previewOverride = previewOverride;
            _compositeMode = compositeMode;
            _open = true;
            if (!changed) return;
            _search = string.Empty;
            _editKey = string.Empty;
            _editValue = null;
            _confirmClosePending = false;
            _closeAfterSave = false;
        }

        /// <summary>是否独立组合控件编辑模式。</summary>
        public bool IsCompositeMode => _compositeMode;

        /// <summary>面板是否打开。</summary>
        public bool IsOpen => _open;

        /// <summary>绑定的资产路径。</summary>
        public string? Uri => _session.Uri;

        /// <summary>绑定的编辑会话。</summary>
        public GuiEditSession Session => _session;

        /// <summary>请求关闭（EditorUi 下一帧回收）。</summary>
        public void RequestClose() => _open = false;

        /// <summary>重新打开（窗口被关掉但会话还留着时用）。</summary>
        public void Reopen() => _open = true;

        /// <summary>F5 前保存脏资产；返回 false 表示失败（调用方应阻止构建）。</summary>
        public bool SaveIfDirty(bool force = false)
        {
            // 运行时预览：改动只存内存，绝不写盘（与 EditorApp 的写盘闸门同一语义）。
            if (_app.IsPlaying)
            {
                StoneEngine.Core.DebugLog.Warn("[运行时] 预览运行中已忽略 GUI 资产保存（改动仅存内存）。");
                _app.ShowToast("运行时预览：GUI 改动不会写入磁盘", 3f);
                return true;
            }
            if (!_session.SaveIfDirty(force)) return false;
            if (force) _app.RefreshCatalog();
            return true;
        }

        /// <summary>资产在磁盘上被替换后重新加载。</summary>
        public void ReloadAsset() => _session.Reload();

        public void Draw()
        {
            if (!_open) return;
            bool open = _open;
            // ★ 标题里的未保存标记必须放在 "###" 之前、稳定 ID 放在之后：
            //   否则 dirty 一切换窗口 ID 就变，停靠/尺寸会被 ImGui 当成新窗口重置。
            // 所有 .gui/.comc 共用一个控件树窗口：标题固定，内容随会话切换。
            string title = "控件树 - " + _session.DisplayName
                           + (_compositeMode ? "（组合控件）" : string.Empty)
                           + (_session.Dirty ? " *" : string.Empty)
                           + "###shared_gui_tree";
            ImGuiNET.ImGui.SetNextWindowSizeConstraints(
                new System.Numerics.Vector2(240f, 200f),
                new System.Numerics.Vector2(float.MaxValue, float.MaxValue));
            if (!ImGuiNET.ImGui.Begin(title, ref open, ImGuiWindowFlags.HorizontalScrollbar))
            {
                // ★ 点 X：有未保存改动时先弹确认，不直接丢（程序化关闭 RequestClose 不弹）。
                if (!open)
                {
                    if (_session.Dirty)
                    {
                        _confirmClosePending = true;
                        _open = true;
                        ImGuiNET.ImGui.End();
                        DrawCloseConfirm();
                        return;
                    }
                    _open = false;
                }
                ImGuiNET.ImGui.End();
                return;
            }
            try
            {
                if (_compositeMode
                    && (ImGuiNET.ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows)
                        || (ImGuiNET.ImGui.IsWindowHovered()
                            && ImGuiNET.ImGui.IsMouseClicked(ImGuiMouseButton.Left))))
                {
                    _app.CompositeTreeFocused = true;
                }
                DrawCloseConfirm();
                float footer = ImGuiNET.ImGui.GetFrameHeightWithSpacing() + 8f;
                float height = Math.Max(96f, ImGuiNET.ImGui.GetContentRegionAvail().Y - footer);
                DrawTreePane(height);
            }
            finally
            {
                ImGuiNET.ImGui.End();
                if (!open) _open = false;
            }
            // 覆盖目标选择器是独立窗口：必须在控件树窗口 End 之后起，避免嵌套窗口作用域。
            DrawOverrideTargetPicker();
            // 绑定源选择器同样独立起窗（禁 BeginPopupModal：会锁死 ImGui 输入）。
            DrawBindingSourcePicker();
            DrawTwoWaySourcePicker(); // 独立「双向数据源绑定」源选择器
        }

        /// <summary>
        /// 只绘制控件树子区（共享控件树窗口内部用；不包含窗口/关闭确认/资产栏）。
        /// </summary>
        /// <param name="height">树区域高度（0 = 占满剩余空间）。</param>
        public void DrawTreePane(float height = 0f)
        {
            if (!_session.IsLoaded)
            {
                ImGuiNET.ImGui.TextColored(new System.Numerics.Vector4(1f, 0.5f, 0.3f, 1f),
                    "GUI 资产未加载：" + _session.Status);
                return;
            }
            ImGuiNET.ImGui.Separator();
            if (height <= 0f) height = ImGuiNET.ImGui.GetContentRegionAvail().Y;
            ImGuiNET.ImGui.BeginChild("##gui_tree", new System.Numerics.Vector2(0f, height),
                ImGuiChildFlags.Borders, ImGuiWindowFlags.HorizontalScrollbar);
            DrawTree();
            ImGuiNET.ImGui.EndChild();
        }

        private void DrawCloseConfirm()
        {
            if (_confirmClosePending)
            {
                ImGuiNET.ImGui.OpenPopup("###gui_close_confirm");
                _confirmClosePending = false;
            }
            if (!ImGuiNET.ImGui.BeginPopupModal("未保存的 GUI 改动###gui_close_confirm",
                    ImGuiWindowFlags.AlwaysAutoResize)) return;
            ImGuiNET.ImGui.TextUnformatted($"《{_session.DisplayName}》有未保存改动。");
            ImGuiNET.ImGui.Spacing();
            if (ImGuiNET.ImGui.Button("保存并关闭", new System.Numerics.Vector2(120f, 0f)))
            {
                // 运行时预览：不写盘，直接关闭（改动本来就是临时的）。
                if (_app.IsPlaying || _session.Save()) _open = false;
                ImGuiNET.ImGui.CloseCurrentPopup();
            }
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("放弃改动并关闭", new System.Numerics.Vector2(150f, 0f)))
            {
                _open = false;
                ImGuiNET.ImGui.CloseCurrentPopup();
            }
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("取消", new System.Numerics.Vector2(90f, 0f))
                || ImGuiNET.ImGui.IsKeyPressed(ImGuiKey.Escape))
            {
                ImGuiNET.ImGui.CloseCurrentPopup();
            }
            ImGuiNET.ImGui.EndPopup();
        }

        /// <summary>
        /// 检查器里的 GUI 专属面板：<b>界面资产</b>（可展开，保存/重载/撤销/主题/全局字体字号/设计尺寸）
        /// + <b>选中控件</b>的公共/专属属性与事件。
        /// <para>控件树窗口只保留树与右键菜单，不再画属性。</para>
        /// </summary>
        public void DrawInspector()
        {
            if (!_session.IsLoaded)
            {
                ImGuiNET.ImGui.TextColored(new System.Numerics.Vector4(1f, 0.5f, 0.3f, 1f),
                    "GUI 资产未加载：" + _session.Status);
                return;
            }
            ImGuiNET.ImGui.PushID("gui_inspector_" + (_session.Uri ?? _session.DisplayName));
            string assetTitle = "界面资产 - " + _session.DisplayName + (_session.Dirty ? "  *" : string.Empty);
            if (ImGuiNET.ImGui.CollapsingHeader(assetTitle + "##asset", ImGuiTreeNodeFlags.DefaultOpen))
                DrawAssetSection();
            ImGuiNET.ImGui.Spacing();
            GuiNodeData? primary = _session.Primary;
            string controlTitle = primary == null
                ? "控件（未选中）"
                : $"控件 - {primary.Type}（{primary.Name}）";
            if (ImGuiNET.ImGui.CollapsingHeader(controlTitle + "##control", ImGuiTreeNodeFlags.DefaultOpen))
            {
                if (primary != null)
                    DrawProperties();
            }
            ImGuiNET.ImGui.PopID();
        }

        /// <summary>界面资产属性（保存/重载/撤销/吸附/设计尺寸/主题/全局字体字号）。</summary>
        private void DrawAssetSection()
        {
            // 功能按钮竖排、整行宽度（更好点按）。
            float fullWidth = ImGuiNET.ImGui.GetContentRegionAvail().X;
            // 运行期锁定 .gui 资产保存。
            if (_app.IsPlaying) ImGuiNET.ImGui.BeginDisabled();
            if (ImGuiNET.ImGui.Button("保存", new System.Numerics.Vector2(fullWidth, 0f))) SaveIfDirty(force: true);
            if (_app.IsPlaying) ImGuiNET.ImGui.EndDisabled();
            if (ImGuiNET.ImGui.Button("重新加载", new System.Numerics.Vector2(fullWidth, 0f))) _session.Reload();
            bool canUndo = _session.CanUndo;
            if (!canUndo) ImGuiNET.ImGui.BeginDisabled();
            if (ImGuiNET.ImGui.Button("撤销", new System.Numerics.Vector2(fullWidth, 0f))) _session.Undo();
            if (!canUndo) ImGuiNET.ImGui.EndDisabled();
            if (canUndo && ImGuiNET.ImGui.IsItemHovered()) ImGuiNET.ImGui.SetTooltip("撤销：" + _session.UndoName);
            bool canRedo = _session.CanRedo;
            if (!canRedo) ImGuiNET.ImGui.BeginDisabled();
            if (ImGuiNET.ImGui.Button("重做", new System.Numerics.Vector2(fullWidth, 0f))) _session.Redo();
            if (!canRedo) ImGuiNET.ImGui.EndDisabled();
            if (canRedo && ImGuiNET.ImGui.IsItemHovered()) ImGuiNET.ImGui.SetTooltip("重做：" + _session.RedoName);
            if (_session.Dirty)
                ImGuiNET.ImGui.TextColored(new System.Numerics.Vector4(1f, 0.75f, 0.3f, 1f), "未保存");

            // 吸附与设计尺寸（竖排）
            ImGuiNET.ImGui.Spacing();
            bool snap = _app.Flags.GuiSnapEnabled;
            if (ImGuiNET.ImGui.Checkbox("网格吸附", ref snap)) _app.Flags.GuiSnapEnabled = snap;
            FieldLabel("吸附步长");
            ImGuiNET.ImGui.SetNextItemWidth(-1f);
            int step = _app.Flags.GuiSnapStep;
            if (ImGuiNET.ImGui.DragInt("##asset_step", ref step, 1f, 1, 256))
                _app.Flags.GuiSnapStep = Math.Max(1, step);

            // 设计尺寸：跟随项目初始窗口大小（task-20 起 VirtualWidth/Height 为只读派生 = WindowWidth/Height），只读 ——
            // 可编辑会让"编辑期设计框"和"运行时窗口"漂移，视口预览与构建结果对不上（实测反馈）。
            // （Player 运行期 VirtualResolution 随实际窗口 resize 自动跟随；此处取工程初始窗口口径用于编辑画布。）
            var playWindow = _app.Project?.PlayWindow;
            int runtimeW = playWindow?.VirtualWidth ?? 1280;
            int runtimeH = playWindow?.VirtualHeight ?? 720;
            if (runtimeW <= 0) runtimeW = 1280;
            if (runtimeH <= 0) runtimeH = 720;

            if (_session.Asset is { } designAsset
                && (designAsset.DesignWidth != runtimeW || designAsset.DesignHeight != runtimeH))
            {
                // 静默同步（不入撤销栈）：这是"环境对齐"，不是用户编辑动作
                SetDesignSize(runtimeW, runtimeH, pushCommand: false);
            }

            FieldLabel("设计尺寸（编辑画布，只读）",
                "等于工程初始窗口大小（WindowWidth/Height；虚拟分辨率=窗口，只读派生）。运行时 UI 按「呈现表面像素」1:1 绘制、永不缩放，根面板铺满整个表面。");
            ImGuiNET.ImGui.TextDisabled($"{runtimeW} × {runtimeH}");

            // —— 外观：主题 / 字体资产 / 默认字号 ——
            // ★ 屏幕界面：直接生效；组合控件（.comc）：仅当实例选择「外观自持」时才作用于实例
            //   （默认继承宿主），独立预览始终按本资产外观渲染。
            {
            ImGuiNET.ImGui.Spacing();
            string theme = _session.Asset?.Theme ?? string.Empty;
            FieldLabel("主题", "内置主题或 Content 下 .uith 主题资产；空 = 跟随全局。");
            ImGuiNET.ImGui.SetNextItemWidth(-1f);
            if (ImGuiNET.ImGui.BeginCombo("##asset_theme", GuiThemes.Label(theme)))
            {
                foreach ((string name, string label) in GuiThemes.Builtins)
                {
                    bool selected = string.Equals(theme, name,
                        name.Length == 0 ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);
                    if (ImGuiNET.ImGui.Selectable(label + "###theme_" + name, selected)) SetAssetTheme(name);
                }
                var themeAssets = _app.Catalog.Themes;
                if (themeAssets.Count > 0) ImGuiNET.ImGui.Separator();
                foreach (var entry in themeAssets)
                {
                    bool selected = string.Equals(theme, entry.Name, StringComparison.OrdinalIgnoreCase);
                    if (ImGuiNET.ImGui.Selectable(entry.DisplayName + "###theme_asset_" + entry.Name, selected))
                        SetAssetTheme(entry.Name);
                }
                ImGuiNET.ImGui.EndCombo();
            }
            if (ImGuiNET.ImGui.Button("导出当前主题…", new System.Numerics.Vector2(fullWidth, 0f))) ExportCurrentTheme();
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip("把当前主题导出成 Content/themes/<名字>.uith，并自动刷新资产目录。");
            if (ImGuiNET.ImGui.Button("编辑主题…", new System.Numerics.Vector2(fullWidth, 0f)))
                _app.Flags.ShowThemeEditor = true;
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip("打开主题编辑器（选控件实时预览 + 保存/导出/导入 .uith）。");

            IReadOnlyList<string> fonts = ListFontAssets();
            string font = _session.Asset?.Font ?? string.Empty;
            FieldLabel("全局字体", "整棵界面的默认字体资产（Content 下 .ttf/.otf）；控件可在基础属性里单独覆盖。");
            ImGuiNET.ImGui.SetNextItemWidth(-1f);
            if (ImGuiNET.ImGui.BeginCombo("##asset_font", string.IsNullOrEmpty(font) ? "（内置字体）" : font))
            {
                if (ImGuiNET.ImGui.Selectable("（内置字体）###font_builtin", font.Length == 0)) SetAssetFont(string.Empty);
                foreach (string name in fonts)
                {
                    bool selected = string.Equals(font, name, StringComparison.OrdinalIgnoreCase);
                    if (ImGuiNET.ImGui.Selectable(name + "###font_" + name, selected)) SetAssetFont(name);
                }
                if (fonts.Count == 0) ImGuiNET.ImGui.TextDisabled("Content 里没有 .ttf/.otf 字体资产");
                ImGuiNET.ImGui.EndCombo();
            }

            GuiTreeAsset? appearanceAsset = _session.Asset;
            if (appearanceAsset != null)
            {
                FieldLabel("全局字号（0=16）");
                ImGuiNET.ImGui.SetNextItemWidth(-1f);
                float fontSize = appearanceAsset.FontSize;
                float fontSizeBefore = fontSize;
                if (ImGuiNET.ImGui.DragFloat("##asset_fontsize", ref fontSize, 0.5f, 0f, 200f))
                {
                    appearanceAsset.FontSize = fontSize;
                    _session.Notify(GuiChangeKind.Reload, true, $"全局字号：{fontSize:0.#}");
                }
                TrackEdit("asset.fontSize", fontSizeBefore, appearanceAsset.FontSize, v =>
                {
                    appearanceAsset.FontSize = v;
                }, "修改全局字号", GuiChangeKind.Reload);
            }
            }

            if (!string.IsNullOrEmpty(_session.Status))
                ImGuiNET.ImGui.TextWrapped(_session.Status);

            ImGuiNET.ImGui.Spacing();
            if (!_compositeMode
                && ImGuiNET.ImGui.Button("退出界面编辑", new System.Numerics.Vector2(fullWidth, 0f)))
                _app.ExitGuiEditMode();
        }

        private void SetAssetTheme(string name)
        {
            GuiTreeAsset? asset = _session.Asset;
            if (asset == null) return;
            string before = asset.Theme ?? string.Empty;
            string after = string.IsNullOrWhiteSpace(name) ? string.Empty : name;
            if (string.Equals(before, after, StringComparison.OrdinalIgnoreCase)) return;
            asset.Theme = after.Length == 0 ? null : after;
            _session.Commands.Push(new GuiValueCommand<string?>("修改主题", before, asset.Theme,
                v => asset.Theme = v, GuiChangeKind.Reload));
            _session.Notify(GuiChangeKind.Reload, true, "主题：" + GuiThemes.Label(asset.Theme));
        }

        /// <summary>把当前生效主题导出为 <c>Content/themes/&lt;名字&gt;.uith</c>，并刷新资产目录（自动注册）。</summary>
        private void ExportCurrentTheme()
        {
            EditorProject? project = _app.Project;
            if (project == null)
            {
                _session.NotifyProperties("导出主题失败：没有打开工程。");
                return;
            }
            UIThemeData theme = GuiThemes.Resolve(_session.Asset?.Theme) ?? UITheme.Current;
            string baseName = string.IsNullOrWhiteSpace(theme.Name) ? "Theme" : theme.Name!;
            foreach (char invalid in Path.GetInvalidFileNameChars())
                baseName = baseName.Replace(invalid, '_');
            try
            {
                string dir = Path.Combine(project.ContentDir, "themes");
                Directory.CreateDirectory(dir);
                string path = Path.Combine(dir, baseName + ".uith");
                UITheme.SaveToXml(theme, path);
                GuiThemes.ResetCache();
                _app.RefreshCatalog();
                _session.Notify(GuiChangeKind.Reload, true,
                    $"已导出主题资产：themes/{baseName}.uith（已注册，可在主题下拉中选择）");
            }
            catch (Exception ex)
            {
                _session.NotifyProperties($"导出主题失败：{ex.GetType().Name}: {ex.Message}");
            }
        }

        private void SetAssetFont(string name)
        {
            GuiTreeAsset? asset = _session.Asset;
            if (asset == null) return;
            string before = asset.Font ?? string.Empty;
            string after = string.IsNullOrWhiteSpace(name) ? string.Empty : name;
            if (string.Equals(before, after, StringComparison.OrdinalIgnoreCase)) return;
            asset.Font = after.Length == 0 ? null : after;
            _session.Commands.Push(new GuiValueCommand<string?>("修改字体", before, asset.Font,
                v => asset.Font = v, GuiChangeKind.Reload));
            _session.Notify(GuiChangeKind.Reload, true, "字体：" + (asset.Font ?? "内置"));
        }

        private IReadOnlyList<string> ListFontAssets()
            => _app.Catalog.Fonts.Select(f => f.Name).Where(n => !string.IsNullOrWhiteSpace(n)).ToList();

        /// <summary>控件专属字体（Reload：让活预览重建，恢复“继承”时旧字体会被清掉）。</summary>
        private void SetNodeFont(GuiNodeData node, string font)
        {
            string before = node.Font ?? string.Empty;
            string after = string.IsNullOrWhiteSpace(font) ? string.Empty : font.Trim();
            if (string.Equals(before, after, StringComparison.OrdinalIgnoreCase)) return;
            node.Font = after.Length == 0 ? null : after;
            _session.Commands.Push(new GuiValueCommand<string?>("修改控件字体", before, node.Font,
                v => node.Font = v, GuiChangeKind.Reload));
            _session.Notify(GuiChangeKind.Reload, true, "控件字体：" + (node.Font ?? "继承"));
        }

        private static string EventMethod(GuiNodeData node, string key)
            => node.Events != null && node.Events.TryGetValue(key, out string? method) ? method : string.Empty;

        private static void ApplyEvent(GuiNodeData node, string key, string? method)
        {
            if (string.IsNullOrWhiteSpace(method))
            {
                node.Events?.Remove(key);
                if (node.Events != null && node.Events.Count == 0) node.Events = null;
                return;
            }
            node.Events ??= new Dictionary<string, string>(StringComparer.Ordinal);
            node.Events[key] = method!.Trim();
        }

        private int _designTrackedW = -1;
        private int _designTrackedH = -1;

        /// <summary>锚定多选的一行：勾选态用 ASCII 的 <c>[x]</c> / <c>[ ]</c>（字体图集没有 ✓）。</summary>
        private static bool AnchorFlagRow(string label, AnchorStyles flag, ref AnchorStyles value)
        {
            bool on = (value & flag) == flag;
            string text = (on ? "[x] " : "[ ] ") + label;
            if (!ImGuiNET.ImGui.Selectable(text + "###anchor_" + flag, false)) return false;
            value = on ? value & ~flag : value | flag;
            return true;
        }

        /// <summary>写回锚定（TopLeft 视为默认存空串；一条撤销命令）。</summary>
        private void ApplyAnchor(GuiNodeData node, AnchorStyles before, AnchorStyles after)
        {
            string beforeText = GuiAnchors.Format(before);
            string afterText = GuiAnchors.Format(after);
            if (string.Equals(beforeText, afterText, StringComparison.Ordinal)) return;
            _session.Commands.Execute(new GuiValueCommand<string?>("修改锚定", beforeText, afterText,
                v => node.Anchor = string.IsNullOrWhiteSpace(v) ? null : v));
            _session.NotifyProperties("锚定：" + GuiAnchors.Label(afterText));
        }

        private void SetDesignSize(int width, int height, bool pushCommand)
        {
            GuiTreeAsset? asset = _session.Asset;
            if (asset == null) return;
            if (asset.DesignWidth == width && asset.DesignHeight == height) return;
            asset.DesignWidth = width;
            asset.DesignHeight = height;
            // 根面板固定：大小永远 = 设计画布（× Stretch 缩放 = 铺满目标表面）
            if (asset.Root != null)
            {
                asset.Root.X = 0;
                asset.Root.Y = 0;
                asset.Root.Width = Math.Max(1, width);
                asset.Root.Height = Math.Max(1, height);
            }
            if (pushCommand)
            {
                _session.Commands.Push(new DesignSizeCommand(asset, _designTrackedW, _designTrackedH, width, height));
            }
            _session.NotifyProperties($"设计尺寸：{width}×{height}");
        }

        private void DrawTree()
        {
            GuiNodeData? root = _session.Root;
            if (root == null)
            {
                ImGuiNET.ImGui.TextDisabled("（无根控件）");
                return;
            }
            ImGuiNET.ImGui.SetNextItemWidth(-1f);
            ImGuiNET.ImGui.InputTextWithHint("##gui_search", "搜索控件名/类型…", ref _search, 64);
            ImGuiNET.ImGui.Separator();
            DrawNode(root, "root", 0);
            // 非视觉覆盖层（ToolTip）在树中与根面板同级展示：数据仍挂根下，构建时提升到 Desktop 顶层。
            for (int i = 0; i < root.Children.Count; i++)
            {
                GuiNodeData child = root.Children[i];
                if (GuiControlFactory.IsNonVisual(child.Type))
                    DrawNode(child, "overlay/" + i, 0);
            }
        }

        private void DrawNode(GuiNodeData node, string id, int depth)
        {
            ImGuiNET.ImGui.PushID(id);
            string label = string.IsNullOrWhiteSpace(node.Name) ? node.Type : node.Name;
            bool matches = Matches(node, label);
            if (matches || depth == 0)
            {
                ImGuiTreeNodeFlags flags = ImGuiTreeNodeFlags.OpenOnArrow | ImGuiTreeNodeFlags.SpanAvailWidth;
                if (_session.IsSelected(node)) flags |= ImGuiTreeNodeFlags.Selected;
                bool hasOverrideRows = GuiComposite.IsTemplateInstance(node)
                                       && (node.Overrides?.Count ?? 0) > 0;
                if (node.Children.Count == 0 && !hasOverrideRows) flags |= ImGuiTreeNodeFlags.Leaf;
                if (depth == 0 || !string.IsNullOrEmpty(_search)) flags |= ImGuiTreeNodeFlags.DefaultOpen;
                string? compositeName = GuiComposite.IsTemplateInstance(node)
                    ? GuiComposite.GetTemplateName(node)
                    : null;
                int overrideCount = GuiComposite.IsTemplateInstance(node) ? node.Overrides?.Count ?? 0 : 0;
                string text = $"{label}  ({node.Type})" +
                              (node.Visible ? string.Empty : "  [隐藏]") +
                              (GuiControlFactory.IsNonVisual(node.Type) ? "  [提示层]" : string.Empty) +
                              (string.IsNullOrEmpty(compositeName) ? string.Empty : "  [组合控件 " + compositeName + "]") +
                              (overrideCount == 0 ? string.Empty : "  [覆盖 " + overrideCount + "]");
                bool open = ImGuiNET.ImGui.TreeNodeEx(text, flags);
                if (ImGuiNET.ImGui.IsItemClicked())
                    _session.Select(node, additive: ImGuiNET.ImGui.GetIO().KeyCtrl);
                if (ImGuiNET.ImGui.IsItemClicked(ImGuiMouseButton.Right) && !_session.IsSelected(node))
                    _session.Select(node);
                if (ImGuiNET.ImGui.BeginPopupContextItem("##gui_node_ctx"))
                {
                    DrawNodeContextMenu(node);
                    ImGuiNET.ImGui.EndPopup();
                }
                if (open)
                {
                    for (int i = 0; i < node.Children.Count; i++)
                    {
                        if (GuiControlFactory.IsNonVisual(node.Children[i].Type)) continue;
                        DrawNode(node.Children[i], id + "/" + i, depth + 1);
                    }
                    // 组合实例的覆盖条目作为「伪子节点」显示（不是资产子节点，只在树里可见/可点）。
                    if (GuiComposite.IsTemplateInstance(node)) DrawOverrideTreeRows(node, depth + 1);
                    ImGuiNET.ImGui.TreePop();
                }
            }
            else
            {
                // 搜索过滤：自身不匹配但子孙可能匹配 → 需要继续下钻
                bool anyChild = AnyDescendantMatches(node);
                if (anyChild)
                {
                    for (int i = 0; i < node.Children.Count; i++)
                    {
                        if (GuiControlFactory.IsNonVisual(node.Children[i].Type)) continue;
                        DrawNode(node.Children[i], id + "/" + i, depth + 1);
                    }
                }
            }
            ImGuiNET.ImGui.PopID();
        }

        /// <summary>控件树右键菜单：控件操作全部集中在这里（树窗口不再有工具栏）。</summary>
        private void DrawNodeContextMenu(GuiNodeData node)
        {
            bool isRoot = _session.IsRoot(node);
            bool isTabControl = string.Equals(node.Type, "TabControl", StringComparison.Ordinal);
            bool isTabPage = GuiControlFactory.IsTabPage(node.Type);
            bool isContainer = GuiControlFactory.IsContainer(node.Type);
            int selected = _session.Selection.Count;

            if (GuiComposite.IsTemplateInstance(node))
            {
                string? control = GuiComposite.GetTemplateName(node);
                CompositeControlInfo? info = control == null ? null : _app.FindCompositeControl(control);
                if (ImGuiNET.ImGui.MenuItem("编辑组合控件…", "", false, info != null))
                    _app.OpenCompositeControlEditor(info!.Name);
                if (info == null)
                    ImGuiNET.ImGui.TextDisabled("组合控件未设置/未注册");
                ImGuiNET.ImGui.Separator();
            }
            if (isTabControl && ImGuiNET.ImGui.MenuItem("添加页"))
                _session.AddTabPage(node);
            if (isContainer && ImGuiNET.ImGui.BeginMenu("添加子控件"))
            {
                foreach (string type in GuiControlFactory.AddableTypes)
                {
                    if (ImGuiNET.ImGui.MenuItem(type + "##ctxadd_" + type))
                        _session.AddControl(type, node);
                }
                ImGuiNET.ImGui.EndMenu();
            }
            else if (!isContainer && !isTabPage && ImGuiNET.ImGui.BeginMenu("在下方添加同级控件"))
            {
                GuiNodeData? parent = _session.ParentOf(node) ?? _session.Root;
                foreach (string type in GuiControlFactory.AddableTypes)
                {
                    if (ImGuiNET.ImGui.MenuItem(type + "##ctxadds_" + type))
                        _session.AddControl(type, parent);
                }
                ImGuiNET.ImGui.EndMenu();
            }

            ImGuiNET.ImGui.Separator();
            if (ImGuiNET.ImGui.MenuItem("复制", "Ctrl+C", false, !isRoot)) _session.CopySelection();
            if (ImGuiNET.ImGui.MenuItem("剪切", "Ctrl+X", false, !isRoot)) _session.CutSelection();
            if (ImGuiNET.ImGui.MenuItem("粘贴", "Ctrl+V")) _session.Paste();
            if (ImGuiNET.ImGui.MenuItem("删除", "Del", false, !isRoot)) _session.DeleteSelected();

            ImGuiNET.ImGui.Separator();
            if (ImGuiNET.ImGui.MenuItem("上移", "", false, !isRoot)) _session.MoveSelected(-1);
            if (ImGuiNET.ImGui.MenuItem("下移", "", false, !isRoot)) _session.MoveSelected(+1);
            if (ImGuiNET.ImGui.MenuItem("置顶", "", false, !isRoot)) _session.MoveSelectedToEnd(+1);
            if (ImGuiNET.ImGui.MenuItem("置底", "", false, !isRoot)) _session.MoveSelectedToEnd(-1);

            ImGuiNET.ImGui.Separator();
            ImGuiNET.ImGui.BeginDisabled(selected < 2);
            if (ImGuiNET.ImGui.MenuItem("左对齐")) _session.AlignSelection(GuiTreeLayout.GuiAlignKind.Left);
            if (ImGuiNET.ImGui.MenuItem("水平居中")) _session.AlignSelection(GuiTreeLayout.GuiAlignKind.CenterX);
            if (ImGuiNET.ImGui.MenuItem("右对齐")) _session.AlignSelection(GuiTreeLayout.GuiAlignKind.Right);
            if (ImGuiNET.ImGui.MenuItem("上对齐")) _session.AlignSelection(GuiTreeLayout.GuiAlignKind.Top);
            if (ImGuiNET.ImGui.MenuItem("垂直居中")) _session.AlignSelection(GuiTreeLayout.GuiAlignKind.CenterY);
            if (ImGuiNET.ImGui.MenuItem("下对齐")) _session.AlignSelection(GuiTreeLayout.GuiAlignKind.Bottom);
            ImGuiNET.ImGui.EndDisabled();
            ImGuiNET.ImGui.BeginDisabled(selected < 3);
            if (ImGuiNET.ImGui.MenuItem("水平等间距")) _session.DistributeSelection(horizontal: true);
            if (ImGuiNET.ImGui.MenuItem("垂直等间距")) _session.DistributeSelection(horizontal: false);
            ImGuiNET.ImGui.EndDisabled();

            if (isTabPage)
            {
                ImGuiNET.ImGui.Separator();
                if (ImGuiNET.ImGui.MenuItem("设为当前页")) SetCurrentTabPage(node);
            }
        }

        /// <summary>把某个 TabPage 设为 TabControl 的当前页（写 selectedIndex，可撤销）。</summary>
        private void SetCurrentTabPage(GuiNodeData page)
        {
            GuiNodeData? tab = _session.ParentOf(page);
            GuiPropertyDef? def = GuiPropertySchema.Find("TabControl", "selectedIndex");
            if (tab == null || def == null) return;
            int index = 0;
            foreach (GuiNodeData child in tab.Children)
            {
                if (!GuiControlFactory.IsTabPage(child.Type)) continue;
                if (ReferenceEquals(child, page)) break;
                index++;
            }
            string before = GuiPropertySchema.GetValue(tab, def);
            string next = index.ToString();
            if (string.Equals(before, next, StringComparison.Ordinal)) return;
            GuiPropertySchema.SetValue(tab, def, next);
            _session.Commands.Push(new GuiValueCommand<string>("切换页", before, next,
                v => GuiPropertySchema.SetValue(tab, def, v)));
            _session.NotifyProperties("当前页：" + (index + 1));
        }

        private bool Matches(GuiNodeData node, string label)        {
            if (string.IsNullOrEmpty(_search)) return true;
            string? template = GuiComposite.IsTemplateInstance(node)
                ? GuiComposite.GetTemplateName(node)
                : null;
            return label.Contains(_search, StringComparison.OrdinalIgnoreCase)
                   || node.Type.Contains(_search, StringComparison.OrdinalIgnoreCase)
                   || (template != null && template.Contains(_search, StringComparison.OrdinalIgnoreCase));
        }

        private bool AnyDescendantMatches(GuiNodeData node)
        {
            foreach (GuiNodeData child in node.Children)
            {
                string label = string.IsNullOrWhiteSpace(child.Name) ? child.Type : child.Name;
                if (Matches(child, label) || AnyDescendantMatches(child)) return true;
            }
            return false;
        }

        /// <summary>
        /// 控件检查器：<b>基础属性</b>（Control 基类公共属性）/ <b>类型专属属性</b>（schema）/
        /// <b>事件</b>（当前类型 + 基类可用事件）三个独立可展开栏；所有字段竖排（标签在上、编辑框在下）。
        /// </summary>
        private void DrawProperties()
        {
            GuiNodeData? node = _session.Primary;
            if (node == null)
            {
                ImGuiNET.ImGui.TextDisabled("在控件树/视口中选择控件以编辑属性。");
                return;
            }
            ImGuiNET.ImGui.TextUnformatted($"{node.Type}  ({node.Name})");

            if (ImGuiNET.ImGui.CollapsingHeader("基础属性##gui_base", ImGuiTreeNodeFlags.DefaultOpen))
                DrawBaseProperties(node);
            if (ImGuiNET.ImGui.CollapsingHeader($"类型专属属性（{node.Type}）##gui_type",
                    ImGuiTreeNodeFlags.DefaultOpen))
                DrawTypeProperties(node);
            // 组合实例本身不提供事件：组合控件内控件的事件在 .comc 编辑器里绑定（所有实例共享）。
            if (!GuiComposite.IsTemplateInstance(node)
                && ImGuiNET.ImGui.CollapsingHeader(
                    $"事件（{GuiEventKeys.For(node.Type).Count}）##gui_events", ImGuiTreeNodeFlags.DefaultOpen))
                DrawEventProperties(node);
            // 数据绑定：与事件同属「跨切面行为」，放在最后（实例本身不提供绑定，内部控件在 .comc 里编辑）。
            if (!GuiComposite.IsTemplateInstance(node)
                && ImGuiNET.ImGui.CollapsingHeader(
                    $"数据绑定（{node.Bindings?.Count ?? 0}）##gui_bindings", ImGuiTreeNodeFlags.DefaultOpen))
                DrawBindings(node);
            // 双向数据源绑定：独立新功能，与上方旧「数据绑定」互不影响。
            if (!GuiComposite.IsTemplateInstance(node)
                && ImGuiNET.ImGui.CollapsingHeader(
                    $"双向数据源绑定（{node.TwoWayBindings?.Count ?? 0}）##gui_two_way_bindings",
                    ImGuiTreeNodeFlags.DefaultOpen))
                DrawTwoWayBindings(node);
        }

        private bool _guiSliceOpen;
        private int _guiSliceDrag = -1;

        /// <summary>
        /// GUI 控件背景纹理的自定义九宫格切分：复用 NineSliceEditor。
        /// 写回走 GuiPropertySchema.SetValueAndApply（与四个数值框同一条路径：有脏标记、实时预览）。
        /// </summary>
        private void DrawBackgroundNineSlice(GuiNodeData node)
        {
            var imageDef = GuiPropertySchema.Find(node.Type, "backgroundImage");
            var live = LiveGuiControl(node);
            string? imageName = imageDef == null ? null : GuiPropertySchema.GetValue(node, imageDef, live);
            int texW = live?.BackgroundImage?.Width ?? 0;
            int texH = live?.BackgroundImage?.Height ?? 0;
            if (string.IsNullOrEmpty(imageName) || texW <= 0 || texH <= 0) return;
            // 只有"背景布局 = NineSlice"才需要切分；其它布局显示这一坨只会干扰
            if (live?.BackgroundImageLayout != StoneEngine.GUI.BackgroundImageLayout.NineSlice) return;

            ImGuiNET.ImGui.SeparatorText("背景九宫格切分");
            float width = ImGuiNET.ImGui.GetContentRegionAvail().X;
            if (ImGuiNET.ImGui.Button(_guiSliceOpen ? "收起切分面板" : "自定义切分…",
                    new System.Numerics.Vector2(width, 0f)))
                _guiSliceOpen = !_guiSliceOpen;
            if (!_guiSliceOpen) return;

            var border = live!.BackgroundImageBorder;
            if (!UI.NineSliceEditor.Draw("gui_" + (node.Name ?? "node"), _app.GetTextureHandle(imageName),
                    texW, texH, ref border, ref _guiSliceDrag))
                return;

            ApplyGuiBorder(node, live, "backgroundBorderLeft", border.Left);
            ApplyGuiBorder(node, live, "backgroundBorderTop", border.Top);
            ApplyGuiBorder(node, live, "backgroundBorderRight", border.Right);
            ApplyGuiBorder(node, live, "backgroundBorderBottom", border.Bottom);
        }

        private static void ApplyGuiBorder(GuiNodeData node, StoneEngine.GUI.Control live, string key, int value)
        {
            var def = GuiPropertySchema.Find(node.Type, key);
            if (def == null) return;
            GuiPropertySchema.SetValueAndApply(node, def, value.ToString(), live);
        }

        /// <summary>基础属性：Control 基类/公共接口的属性（名称、布局、可见、背景、锚定、字体、文本）。</summary>
        private void DrawBaseProperties(GuiNodeData node)
        {
            bool isRoot = _session.IsRoot(node);
            bool isTabPage = GuiControlFactory.IsTabPage(node.Type);
            bool isTabControl = string.Equals(node.Type, "TabControl", StringComparison.Ordinal);

            TextField("名称", "name", node, () => node.Name, v => node.Name = v, "重命名控件", 128);
            if (isRoot && _compositeMode)
            {
                BoolField("输入穿透", "rootInputTransparent", node,
                    () => node.InputTransparent ?? false,
                    v => node.InputTransparent = v);
                ColorField("背景色", "rootBackground", node,
                    () => node.BackgroundColor, v => node.BackgroundColor = v,
                    "组合控件背景（空 = 主题默认）", read: c => c.BackgroundColor);
                FloatField("字号（0=默认）", "rootFontSize", node,
                    () => node.FontSize, v => node.FontSize = Math.Max(0f, v));
            }
            else if (isRoot)
            {
            }
            else if (GuiControlFactory.IsNonVisual(node.Type))
            {
            }
            else if (isTabPage)
            {
                IntField("X（相对页面内容区）", "x", node, () => node.X, v => node.X = v);
                IntField("Y（相对页面内容区）", "y", node, () => node.Y, v => node.Y = v);
            }
            else
            {
                IntField("X", "x", node, () => node.X, v => node.X = v);
                IntField("Y", "y", node, () => node.Y, v => node.Y = v);
                if (GuiControlFactory.IsAutoSized(node.Type))
                {
                    ImGuiNET.ImGui.TextDisabled("宽/高：自动（按文本与字体度量）");
                }
                else
                {
                    IntField("宽", "w", node, () => node.Width, v => node.Width = Math.Max(1, v), 1, 16384);
                    IntField("高", "h", node, () => node.Height, v => node.Height = Math.Max(1, v), 1, 16384);
                }
            }

            if (!isRoot)
            {
                BoolField("可见", "visible", node, () => node.Visible, v => node.Visible = v);
                BoolField("启用", "enabled", node, () => node.Enabled, v => node.Enabled = v);
                bool defaultTransparent = GuiComposite.IsTemplateInstance(node);
                BoolField("输入穿透", "inputTransparent", node,
                    () => node.InputTransparent ?? defaultTransparent,
                    v => node.InputTransparent = v);

                ColorField("背景色", "background", node,
                    () => node.BackgroundColor, v => SetBackgroundColor(node, v),
                    "背景色（空 = 主题默认）", read: c => c.BackgroundColor);

                // 锚定：容器尺寸变化时按锚定规则调整位置/尺寸（运行时 Anchor）
                // 锚定：AnchorStyles 是 [Flags] ⇒ 多选下拉（逐位勾选），组合结果写回资产文本。
                string anchorValue = node.Anchor ?? string.Empty;
                AnchorStyles anchorFlags = GuiAnchors.TryParse(anchorValue, out AnchorStyles parsedAnchor)
                    ? parsedAnchor
                    : AnchorStyles.TopLeft;
                FieldLabel("锚定", "可多选（Flags）：Left/Top = 固定边距；Right/Bottom = 随容器拉伸；\n" +
                                   "Center* = 居中优先；全不选 = 不锚定。Left+Top 即默认（位置固定）。");
                ImGuiNET.ImGui.SetNextItemWidth(-1f);
                if (ImGuiNET.ImGui.BeginCombo("##anchor_" + node.GetHashCode(), GuiAnchors.Label(anchorValue)))
                {
                    AnchorStyles edited = anchorFlags;
                    bool toggled = false;
                    toggled |= AnchorFlagRow("左 Left", AnchorStyles.Left, ref edited);
                    toggled |= AnchorFlagRow("上 Top", AnchorStyles.Top, ref edited);
                    toggled |= AnchorFlagRow("右 Right", AnchorStyles.Right, ref edited);
                    toggled |= AnchorFlagRow("下 Bottom", AnchorStyles.Bottom, ref edited);
                    ImGuiNET.ImGui.Separator();
                    toggled |= AnchorFlagRow("居中 Center", AnchorStyles.Center, ref edited);
                    toggled |= AnchorFlagRow("水平居中", AnchorStyles.CenterHorizontal, ref edited);
                    toggled |= AnchorFlagRow("垂直居中", AnchorStyles.CenterVertical, ref edited);
                    if (toggled) ApplyAnchor(node, anchorFlags, edited);
                    ImGuiNET.ImGui.EndCombo();
                }
                ImGuiNET.ImGui.Spacing();

                FloatField("字号（0=默认）", "fontSize", node, () => node.FontSize, v => node.FontSize = Math.Max(0f, v));

                // 控件专属字体（覆盖资产级默认字体；空 = 继承）
                IReadOnlyList<string> nodeFonts = ListFontAssets();
                string nodeFont = node.Font ?? string.Empty;
                FieldLabel("控件字体", "只影响这个控件（运行时按控件克隆字体实例，改字号不串味）。");
                ImGuiNET.ImGui.SetNextItemWidth(-1f);
                if (ImGuiNET.ImGui.BeginCombo("##nodefont_" + node.GetHashCode(),
                        string.IsNullOrEmpty(nodeFont) ? "（继承资产默认）" : nodeFont))
                {
                    if (ImGuiNET.ImGui.Selectable("（继承资产默认）###nodefont_inherit", nodeFont.Length == 0))
                        SetNodeFont(node, string.Empty);
                    foreach (string name in nodeFonts)
                    {
                        bool selected = string.Equals(nodeFont, name, StringComparison.OrdinalIgnoreCase);
                        if (ImGuiNET.ImGui.Selectable(name + "###nodefont_" + name, selected)) SetNodeFont(node, name);
                    }
                    if (nodeFonts.Count == 0) ImGuiNET.ImGui.TextDisabled("Content 里没有 .ttf/.otf 字体资产");
                    ImGuiNET.ImGui.EndCombo();
                }
                ImGuiNET.ImGui.Spacing();
            }

            // —— 文本（Control 公共属性；RichTextBox 用富文本工具栏）——
            if (TypeHasText(node.Type))
            {
                if (node.Type is "RichTextBox")
                {
                    DrawRichTextEditor(node);
                }
                else if (node.Type is "TextArea")
                {
                    MultilineTextField("文本", "text", node, () => node.Text, v => node.Text = v, "修改文本");
                }
                else
                {
                    TextField("文本", "text", node, () => node.Text, v => node.Text = v, "修改文本", 512);
                }
            }
            if (!isRoot)
            {
                TextField("悬停提示", "tooltip", node, () => node.ToolTip, v => node.ToolTip = v,
                    "修改悬停提示", 512);
            }
        }

        /// <summary>类型专属属性（schema 驱动，如 Button 的前景/边框/悬停色）。</summary>
        private void DrawTypeProperties(GuiNodeData node)
        {
            IReadOnlyList<GuiPropertyDef> defs = GuiPropertySchema.For(node.Type);
            bool isRoot = _session.IsRoot(node);
            string group = string.Empty;
            foreach (GuiPropertyDef def in defs)
            {
                // ★ 根面板的边框被构建器强制 None（铺满表面 + 无边框）⇒ 不给可编辑行，避免「改了没用」。
                if (isRoot && string.Equals(def.Key, "borderStyle", StringComparison.Ordinal))
                    continue;
                if (!string.IsNullOrEmpty(def.VisibleWhenKey))
                {
                    GuiPropertyDef? dependency = GuiPropertySchema.Find(node.Type, def.VisibleWhenKey);
                    string dependencyValue = dependency == null
                        ? string.Empty
                        : GuiPropertySchema.GetValue(node, dependency);
                    if (!string.Equals(dependencyValue, def.VisibleWhenValue,
                            StringComparison.OrdinalIgnoreCase))
                        continue;
                }
                if (!string.Equals(group, def.Group, StringComparison.Ordinal))
                {
                    group = def.Group;
                    if (group.Length > 0) ImGuiNET.ImGui.TextDisabled("· " + group);
                }
                DrawSchemaProperty(node, def);

                // 切分编辑器**贴着**背景布局出现（同一组、同一语义），而不是甩到面板末尾
                if (string.Equals(def.Key, "backgroundLayout", StringComparison.Ordinal))
                    DrawBackgroundNineSlice(node);
            }
            if (GuiComposite.IsTemplateInstance(node)) DrawCompositeProperties(node);
        }

        /// <summary>组合实例附加区：组合控件设计尺寸/缩放比/按设计尺寸/编辑组合控件/缺失提示。</summary>
        private void DrawCompositeProperties(GuiNodeData node)
        {
            string? control = GuiComposite.GetTemplateName(node);
            CompositeControlInfo? info = control == null ? null : _app.FindCompositeControl(control);
            ImGuiNET.ImGui.Spacing();
            if (info != null)
            {
                float scaleX = node.Width / (float)Math.Max(1, info.DesignWidth);
                float scaleY = node.Height / (float)Math.Max(1, info.DesignHeight);
                string scaleText = GuiComposite.GetScalePolicy(node) switch
                {
                    GuiScaleMode.None => "1x（不缩放，超出部分裁剪）",
                    GuiScaleMode.Fit => $"{Math.Min(scaleX, scaleY):0.##}x（等比，居中留白）",
                    _ => $"{scaleX:0.##}x{scaleY:0.##}（两轴拉伸）",
                };
                ImGuiNET.ImGui.TextDisabled(
                    $"组合控件设计尺寸：{info.DesignWidth}×{info.DesignHeight}  实例缩放：{scaleText}" +
                    "  ·  悬停此行看预览");
                // 悬停信息行 → 1:1 预览（不再常驻占一块缩略图位置）。
                if (ImGuiNET.ImGui.IsItemHovered())
                {
                    CompositeThumbnailCache.DrawHoverPreview(_app.GetCompositeThumbnail(info.Name),
                        info.Name + "  " + info.DisplayName + "（随 .comc 保存自动更新）");
                }
                float fullWidth = ImGuiNET.ImGui.GetContentRegionAvail().X;
                if (ImGuiNET.ImGui.Button("按组合控件尺寸", new System.Numerics.Vector2(fullWidth, 0f)))
                    _session.FitCompositeToControl(node, info.DesignWidth, info.DesignHeight);
                if (ImGuiNET.ImGui.Button("编辑组合控件…", new System.Numerics.Vector2(fullWidth, 0f)))
                    _app.OpenCompositeControlEditor(info.Name);
            }
            else if (!string.IsNullOrEmpty(control))
            {
                ImGuiNET.ImGui.TextColored(new System.Numerics.Vector4(1f, 0.45f, 0.35f, 1f),
                    "组合控件缺失/未注册：" + control);
            }
            else
            {
                ImGuiNET.ImGui.TextColored(new System.Numerics.Vector4(1f, 0.65f, 0.35f, 1f),
                    "未设置组合控件：实例是空容器。");
            }
            DrawOverrideSection(node);
        }

        /// <summary>事件：当前类型 + 基类可用的全部事件（只存方法名，运行时解析 [EventCallback]）。</summary>
        private void DrawEventProperties(GuiNodeData node)
        {
            IReadOnlyList<(string Key, string Label)> eventDefs = GuiEventKeys.For(node.Type);
            if (eventDefs.Count == 0) return;
            IReadOnlyList<StoneEngine.SceneAssets.EventMethodOption> options =
                InspectorPanel.EventCallbackOptions(() => Array.Empty<Type>());
            foreach ((string key, string label) in eventDefs)
            {
                string current = EventMethod(node, key);
                FieldLabel(label);
                ImGuiNET.ImGui.SetNextItemWidth(-1f);
                string display = string.IsNullOrEmpty(current) ? "（无）" : current;
                if (ImGuiNET.ImGui.BeginCombo("##evt_" + key + "_" + node.GetHashCode(), display))
                {
                    if (ImGuiNET.ImGui.Selectable("（无）###evt_none", current.Length == 0))
                        SetEventValue(node, key, string.Empty, label);
                    foreach (StoneEngine.SceneAssets.EventMethodOption option in options)
                    {
                        string item = option.DisplayName
                                      + (string.IsNullOrEmpty(option.SourceType) ? "" : "  · " + option.SourceType);
                        bool selected = string.Equals(option.Name, current, StringComparison.Ordinal);
                        if (ImGuiNET.ImGui.Selectable(item + "###evtopt_" + key + "_" + option.Name + "_" + option.Kind,
                                selected))
                        {
                            SetEventValue(node, key, option.Name, label);
                        }
                    }
                    if (options.Count == 0)
                        ImGuiNET.ImGui.TextDisabled("没有可用的 [EventCallback] 方法");
                    ImGuiNET.ImGui.EndCombo();
                }
                ImGuiNET.ImGui.Spacing();
            }
        }

        /// <summary>事件方法名（下拉选择，可撤销）。</summary>
        private void SetEventValue(GuiNodeData node, string key, string? method, string label)
        {
            string before = EventMethod(node, key);
            string after = string.IsNullOrWhiteSpace(method) ? string.Empty : method!.Trim();
            if (string.Equals(before, after, StringComparison.Ordinal)) return;
            ApplyEvent(node, key, after);
            _session.Commands.Push(new GuiValueCommand<string>("修改事件 " + label, before, after,
                v => ApplyEvent(node, key, v)));
            _session.NotifyProperties("事件 " + label + "：" + (after.Length == 0 ? "（无）" : after));
        }

        /// <summary>哪些资产键是「图片」（需要缩略图预览）。</summary>
        private static bool IsImageAssetKey(string key)
            => string.Equals(key, "image", StringComparison.Ordinal)
               || string.Equals(key, "backgroundImage", StringComparison.Ordinal);

        /// <summary>是否有「文本」编辑行（GameForm = 窗口标题；TabControl 刻意不含：其 Text 会改写当前页标签）。</summary>
        internal static bool TypeHasText(string type) => GuiTextTargets.Supports(type);

        // ------------------------------------------------------------------
        // 富文本（BBCode）工具栏：选区感知 + 包裹/去包裹 + 颜色/字号/对齐 + 预览
        // ------------------------------------------------------------------

        private static readonly (string Label, string Hex)[] BbcodeColors =
        {
            ("白", "#FFFFFF"), ("浅灰", "#C8C8C8"), ("黑", "#000000"), ("红", "#FF5555"),
            ("橙", "#FF9F45"), ("黄", "#FFD966"), ("绿", "#7BD88F"), ("青", "#5BC8D6"),
            ("蓝", "#6FA8FF"), ("紫", "#B78CFF"),
        };

        private int _bbcodeSelStart = -1;
        private int _bbcodeSelEnd = -1;
        private int _bbcodeCursor = -1;
        private int _bbcodePendingSelStart = -1;
        private int _bbcodePendingSelEnd = -1;
        private int _bbcodeNodeKey;
        private int _rtFontSize = 20;
        private System.Numerics.Vector3 _rtColor = new(1f, 1f, 1f);

        /// <summary>ImGui 文本输入回调：每帧捕获选区；工具栏设置 pending 后在同一帧写回光标/选区。</summary>
        private unsafe int OnBbcodeEditCallback(ImGuiInputTextCallbackData* data)
        {
            if (data == null) return 0;
            if (data->EventFlag != ImGuiInputTextFlags.CallbackAlways) return 0;
            _bbcodeSelStart = data->SelectionStart;
            _bbcodeSelEnd = data->SelectionEnd;
            _bbcodeCursor = data->CursorPos;
            if (_bbcodePendingSelStart >= 0)
            {
                data->SelectionStart = _bbcodePendingSelStart;
                data->SelectionEnd = _bbcodePendingSelEnd < _bbcodePendingSelStart ? _bbcodePendingSelStart : _bbcodePendingSelEnd;
                data->CursorPos = data->SelectionEnd;
                _bbcodePendingSelStart = -1;
                _bbcodePendingSelEnd = -1;
            }
            return 0;
        }

        private unsafe void DrawRichTextEditor(GuiNodeData node)
        {
            int key = node.GetHashCode();
            if (_bbcodeNodeKey != key)
            {
                _bbcodeNodeKey = key;
                _bbcodeSelStart = _bbcodeSelEnd = -1;
                _bbcodeCursor = -1;
                _bbcodePendingSelStart = -1;
                _bbcodePendingSelEnd = -1;
            }

            if (ImGuiNET.ImGui.SmallButton("B##rtb")) WrapBbcode(node, "[b]", "[/b]", "粗体");
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.SmallButton("I##rti")) WrapBbcode(node, "[i]", "[/i]", "斜体");
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.SmallButton("U##rtu")) WrapBbcode(node, "[u]", "[/u]", "下划线");
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.SmallButton("颜色…##rtcolor")) ImGuiNET.ImGui.OpenPopup("##rtcolor_popup");
            if (ImGuiNET.ImGui.BeginPopup("##rtcolor_popup"))
            {
                foreach ((string label, string hex) in BbcodeColors)
                {
                    if (!ImGuiNET.ImGui.MenuItem(label + "  " + hex + "###rtc_" + hex)) continue;
                    WrapBbcode(node, "[color=" + hex + "]", "[/color]", "颜色");
                    ImGuiNET.ImGui.CloseCurrentPopup();
                }
                ImGuiNET.ImGui.Separator();
                ImGuiNET.ImGui.ColorEdit3("自定义", ref _rtColor,
                    ImGuiNET.ImGuiColorEditFlags.NoInputs | ImGuiNET.ImGuiColorEditFlags.NoLabel);
                if (ImGuiNET.ImGui.MenuItem("应用自定义颜色"))
                {
                    string hex = $"#{((int)(_rtColor.X * 255f)):X2}{((int)(_rtColor.Y * 255f)):X2}{((int)(_rtColor.Z * 255f)):X2}";
                    WrapBbcode(node, "[color=" + hex + "]", "[/color]", "颜色");
                    ImGuiNET.ImGui.CloseCurrentPopup();
                }
                ImGuiNET.ImGui.EndPopup();
            }
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.SmallButton("字号…##rtsize")) ImGuiNET.ImGui.OpenPopup("##rtsize_popup");
            if (ImGuiNET.ImGui.BeginPopup("##rtsize_popup"))
            {
                ImGuiNET.ImGui.SetNextItemWidth(120f);
                ImGuiNET.ImGui.DragInt("字号##rtsize_drag", ref _rtFontSize, 1f, 6, 200);
                if (ImGuiNET.ImGui.MenuItem("应用字号"))
                {
                    WrapBbcode(node, "[size=" + _rtFontSize + "]", "[/size]", "字号");
                    ImGuiNET.ImGui.CloseCurrentPopup();
                }
                ImGuiNET.ImGui.EndPopup();
            }
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.SmallButton("左##rtal")) SetRichTextAlign(node, "Left");
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.SmallButton("中##rtac")) SetRichTextAlign(node, "Center");
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.SmallButton("右##rtar")) SetRichTextAlign(node, "Right");
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.SmallButton("清除格式##rtclear")) ClearBbcodeFormatting(node);

            string before = node.Text ?? string.Empty;
            string buffer = before;
            ImGuiNET.ImGui.SetNextItemWidth(-1f);
            if (ImGuiNET.ImGui.InputTextMultiline("##rttext_" + key, ref buffer, 16384u,
                    new System.Numerics.Vector2(-1f, 160f), ImGuiInputTextFlags.CallbackAlways,
                    OnBbcodeEditCallback))
            {
                node.Text = buffer;
                _session.NotifyProperties();
            }
            TrackEdit("text:" + key, before, node.Text ?? string.Empty, v => node.Text = v, "修改文本");
            ImGuiNET.ImGui.TextDisabled("支持 [b][i][u][color=#RRGGBB][size=N][align=Center]，可嵌套。");
            ImGuiNET.ImGui.TextWrapped("预览：" + StripBbcode(node.Text ?? string.Empty));
        }

        /// <summary>把 BBCode 标签包到当前选区（或光标处）；已包裹/两侧已有标签时反向去包裹。</summary>
        private void WrapBbcode(GuiNodeData node, string open, string close, string command)
        {
            string text = node.Text ?? string.Empty;
            int start = _bbcodeSelStart;
            int end = _bbcodeSelEnd;
            if (start < 0 || end < 0)
            {
                int cursor = Math.Clamp(_bbcodeCursor < 0 ? text.Length : _bbcodeCursor, 0, text.Length);
                start = end = cursor;
            }
            if (end < start) (start, end) = (end, start);
            start = Math.Clamp(start, 0, text.Length);
            end = Math.Clamp(end, start, text.Length);
            string selected = text[start..end];

            if (selected.Length >= open.Length + close.Length
                && selected.StartsWith(open, StringComparison.Ordinal)
                && selected.EndsWith(close, StringComparison.Ordinal))
            {
                string inner = selected[open.Length..^close.Length];
                string unwrapped = text[..start] + inner + text[end..];
                _bbcodePendingSelStart = start;
                _bbcodePendingSelEnd = start + inner.Length;
                SetRichText(node, unwrapped, "取消" + command);
                return;
            }
            if (start >= open.Length
                && text[..start].EndsWith(open, StringComparison.Ordinal)
                && text[end..].StartsWith(close, StringComparison.Ordinal))
            {
                string unwrapped = text[..(start - open.Length)] + selected + text[(end + close.Length)..];
                _bbcodePendingSelStart = start - open.Length;
                _bbcodePendingSelEnd = _bbcodePendingSelStart + selected.Length;
                SetRichText(node, unwrapped, "取消" + command);
                return;
            }

            string result = text[..start] + open + selected + close + text[end..];
            _bbcodePendingSelStart = start + open.Length;
            _bbcodePendingSelEnd = _bbcodePendingSelStart + selected.Length;
            SetRichText(node, result, command);
        }

        private void SetRichText(GuiNodeData node, string next, string command)
        {
            string before = node.Text ?? string.Empty;
            if (string.Equals(before, next, StringComparison.Ordinal)) return;
            node.Text = next;
            _session.Commands.Push(new GuiValueCommand<string>(command, before, next, v => node.Text = v));
            _session.NotifyProperties("富文本：" + command);
        }

        private void SetRichTextAlign(GuiNodeData node, string align)
        {
            GuiPropertyDef? def = GuiPropertySchema.Find(node.Type, "textAlign");
            if (def == null) return;
            string before = GuiPropertySchema.GetValue(node, def);
            if (string.Equals(before, align, StringComparison.OrdinalIgnoreCase)) return;
            GuiPropertySchema.SetValue(node, def, align);
            _session.Commands.Push(new GuiValueCommand<string>("文本对齐", before, align,
                v => GuiPropertySchema.SetValue(node, def, v)));
            _session.NotifyProperties("文本对齐：" + align);
        }

        private void ClearBbcodeFormatting(GuiNodeData node)
        {
            string text = node.Text ?? string.Empty;
            string stripped = StripBbcode(text);
            if (string.Equals(text, stripped, StringComparison.Ordinal)) return;
            SetRichText(node, stripped, "清除格式");
            _bbcodeSelStart = _bbcodeSelEnd = -1;
            _bbcodeCursor = -1;
            _bbcodePendingSelStart = _bbcodePendingSelEnd = -1;
        }

        private static string StripBbcode(string text)
            => string.IsNullOrEmpty(text) ? string.Empty : System.Text.RegularExpressions.Regex.Replace(text, @"\[[^\[\]]*\]", string.Empty);

        // ------------------------------------------------------------------
        // 字段控件 + 撤销会话
        // ------------------------------------------------------------------

        private void TrackEdit<T>(string key, T beforeWidget, T afterWidget, Action<T> apply, string name,
            GuiChangeKind change = GuiChangeKind.Properties)
        {
            if (ImGuiNET.ImGui.IsItemActivated())
            {
                _editKey = key;
                _editValue = beforeWidget;
            }
            if (!ImGuiNET.ImGui.IsItemDeactivatedAfterEdit()) return;
            T before = _editKey == key && _editValue is T tracked ? tracked : beforeWidget;
            _editKey = string.Empty;
            _editValue = null;
            if (EqualityComparer<T>.Default.Equals(before, afterWidget)) return;
            _session.Commands.Push(new GuiValueCommand<T>(name, before, afterWidget, apply, change));
            _session.NotifyProperties();
        }

        /// <summary>竖排属性行的标签（属性名在上，编辑控件在下一行）。</summary>
        private static void FieldLabel(string label, string? tooltip = null)
        {
            ImGuiNET.ImGui.TextDisabled(label);
            if (tooltip != null && ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip(tooltip);
        }

        private string GuiFieldTarget(GuiNodeData node)
            => "Gui/" + (_session.Uri ?? (_compositeMode ? "composite" : "graph")) + "/" + node.GetHashCode();

        private void TextField(string label, string key, GuiNodeData node,
            Func<string> get, Action<string> set, string commandName, int maxLength)
        {
            var descriptor = new PropertyFieldDescriptor
            {
                Key = "gui." + key,
                Label = label,
                ValueType = typeof(string),
                Kind = PropertyFieldKind.String,
                MaxLength = maxLength,
            };
            var binding = new GuiNodePropertyBinding<string>(
                _session, descriptor, GuiFieldTarget(node), get, set, commandName);
            _propertyFields.Draw(binding, new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.MutedStacked,
                ShowClearButton = false,
                ShowRevertOverrideButton = false,
            });
            ImGuiNET.ImGui.Spacing();
        }

        private void MultilineTextField(string label, string key, GuiNodeData node,
            Func<string> get, Action<string> set, string commandName)
        {
            var descriptor = new PropertyFieldDescriptor
            {
                Key = "gui." + key,
                Label = label,
                ValueType = typeof(string),
                Kind = PropertyFieldKind.MultilineText,
                MaxLength = 16384,
            };
            var binding = new GuiNodePropertyBinding<string>(
                _session, descriptor, GuiFieldTarget(node), get, set, commandName);
            _propertyFields.Draw(binding, new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.MutedStacked,
                MultilineHeight = 96f,
                ShowClearButton = false,
                ShowRevertOverrideButton = false,
            });
            ImGuiNET.ImGui.Spacing();
        }

        private void IntField(string label, string key, GuiNodeData node,
            Func<int> get, Action<int> set, int min = int.MinValue, int max = int.MaxValue)
        {
            var descriptor = new PropertyFieldDescriptor
            {
                Key = "gui." + key,
                Label = label,
                ValueType = typeof(int),
                Kind = PropertyFieldKind.Int,
                Min = min,
                Max = max,
                Step = 1,
            };
            var binding = new GuiNodePropertyBinding<int>(
                _session, descriptor, GuiFieldTarget(node), get, set, "修改 " + label);
            _propertyFields.Draw(binding, new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.MutedStacked,
                NumericMode = NumericFieldMode.Drag,
                NumericStepOverride = 1,
                ShowClearButton = false,
                ShowRevertOverrideButton = false,
            });
            ImGuiNET.ImGui.Spacing();
        }

        private void FloatField(string label, string key, GuiNodeData node,
            Func<float> get, Action<float> set)
        {
            var descriptor = new PropertyFieldDescriptor
            {
                Key = "gui." + key,
                Label = label,
                ValueType = typeof(float),
                Kind = PropertyFieldKind.Float,
                Min = 0,
                Max = 400,
                Step = 0.1,
            };
            var binding = new GuiNodePropertyBinding<float>(
                _session, descriptor, GuiFieldTarget(node), get, set, "修改 " + label);
            _propertyFields.Draw(binding, new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.MutedStacked,
                NumericMode = NumericFieldMode.Drag,
                NumericStepOverride = 0.1,
                FormatOverride = "%.3f",
                ShowClearButton = false,
                ShowRevertOverrideButton = false,
            });
            ImGuiNET.ImGui.Spacing();
        }

        private void BoolField(string label, string key, GuiNodeData node, Func<bool> get, Action<bool> set)
        {
            var descriptor = new PropertyFieldDescriptor
            {
                Key = "gui." + key,
                Label = label,
                ValueType = typeof(bool),
                Kind = PropertyFieldKind.Bool,
            };
            var binding = new GuiNodePropertyBinding<bool>(
                _session, descriptor, GuiFieldTarget(node), get, set, "修改 " + label,
                commitPolicy: FieldCommitPolicy.ExecuteImmediate);
            _propertyFields.Draw(binding, new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.MutedStacked,
                ShowBoolYesNoSuffix = true,
                ShowClearButton = false,
                ShowRevertOverrideButton = false,
            });
            ImGuiNET.ImGui.Spacing();
        }

        /// <summary>读取当前运行时控件（场景活预览 / 独立组合控件预览）；没有映射时 null。</summary>
        private StoneEngine.GUI.Control? LiveGuiControl(GuiNodeData node)
        {
            GuiLivePreview preview = _previewOverride ?? _app.GuiPreview;
            return preview.TryGetControl(node, out StoneEngine.GUI.Control? control) ? control : null;
        }

        /// <summary>
        /// 方向切换后的尺寸联动（写回与撤销共用，保证两者对称）：
        /// <list type="bullet">
        /// <item><b>TabControl</b>：各页内容区尺寸随方向变化 ⇒ 把数据宽高同步成控件真实内容区；
        ///   否则检查器仍显示旧值、编辑器工作区也按旧数据算。</item>
        /// <item><b>TrackBar</b>：外框必须转置（横条 ↔ 竖条）⇒ 数据与控件同时交换宽高；
        ///   不交换的话"数据是横的、控件是竖的"，编辑器工作区永远停在旧的那一个。</item>
        /// </list>
        /// </summary>
        private void ApplyOrientationSizeSwap(GuiNodeData node, StoneEngine.GUI.GuiPropertyDef def, string value)
        {
            if (!string.Equals(def.Key, "orientation", StringComparison.Ordinal)) return;
            StoneEngine.GUI.Control? live = LiveGuiControl(node);
            if (live is StoneEngine.GUI.Controls.TabControl tabControl)
            {
                SyncTabPageDataSizes(node, tabControl);
                return;
            }
            if (!string.Equals(node.Type, "TrackBar", StringComparison.Ordinal)) return;
            int width = node.Width;
            node.Width = node.Height;
            node.Height = width;
            if (live != null)
                live.Size = new Microsoft.Xna.Framework.Point(live.Size.Y, live.Size.X);
        }

        /// <summary>
        /// 把 TabControl 各页的**数据尺寸**同步成运行时控件的真实内容区尺寸。
        /// <para>TabPage 的 <c>Size</c> 是只读覆盖（= TabControl 尺寸 - 页条尺寸），切方向后
        /// 数值会整体变化；数据层若不跟着改，检查器里会一直显示旧值（"页宽远超页最大宽度"），
        /// 选中框/工作区也与视口对不上。</para>
        /// </summary>
        private void SyncTabPageDataSizes(GuiNodeData tabNode, StoneEngine.GUI.Controls.TabControl tab)
        {
            if (tabNode.Children == null) return;
            GuiLivePreview preview = _previewOverride ?? _app.GuiPreview;
            foreach (GuiNodeData pageData in tabNode.Children)
            {
                if (!StoneEngine.GUI.GuiControlFactory.IsTabPage(pageData.Type)) continue;
                if (!preview.TryGetControl(pageData, out StoneEngine.GUI.Control? pageControl) || pageControl == null)
                    continue;
                pageData.Width = System.Math.Max(1, pageControl.Size.X);
                pageData.Height = System.Math.Max(1, pageControl.Size.Y);
            }
        }

        /// <summary>
        /// 写背景色：**同时改数据与活控件**。
        /// <para>
        /// 之前只写 <c>node.BackgroundColor</c>，活控件要等下一次重建才生效 ——
        /// 于是"设为透明"看起来毫无反应（实测反馈）。颜色编辑必须即时生效。
        /// </para>
        /// </summary>
        private void SetBackgroundColor(GuiNodeData node, string value)
        {
            node.BackgroundColor = value;
            StoneEngine.GUI.Control? live = LiveGuiControl(node);
            if (live == null) return;

            if (!string.IsNullOrWhiteSpace(value) && StoneEngine.GUI.GuiColors.TryParse(value, out var color))
            {
                live.BackgroundColor = color;   // A=0 会被引擎判定为"不填底色"
                return;
            }
            // 清空 = 回到**主题默认**：必须把控件槽位置 null（getter 才会回落到 DefaultBackgroundColor）。
            live.ClearBackgroundColor();

            // 根容器/组合实例的"默认"语义本身就是透明，显式再压一次（它们不进主题表面色）。
            if (GuiComposite.IsTemplateInstance(node) || live is StoneEngine.GUI.Panel)
                live.BackgroundColor = Microsoft.Xna.Framework.Color.Transparent;
        }

        /// <summary>颜色属性的有效颜色：显式值优先；否则读运行时控件（已按主题解析）。</summary>
        private static Microsoft.Xna.Framework.Color EffectiveColor(StoneEngine.GUI.Control? control,
            string? stored, Func<StoneEngine.GUI.Control, Microsoft.Xna.Framework.Color>? read)
        {
            if (!string.IsNullOrWhiteSpace(stored) && GuiColors.TryParse(stored, out var parsed)) return parsed;
            if (control != null && read != null) return read(control);
            return StoneEngine.GUI.UITheme.Surface;
        }

        /// <summary>颜色属性：使用默认（跟随主题）开关 + 取色块（点击弹出取色板，不手写十六进制）。</summary>
        private void ColorField(string label, string key, GuiNodeData node,
            Func<string> get, Action<string> set, string tooltip,
            Func<StoneEngine.GUI.Control, Microsoft.Xna.Framework.Color>? read = null)
        {
            string beforeWidget = get() ?? string.Empty;
            string id = key + "_" + node.GetHashCode();
            StoneEngine.GUI.Control? live = LiveGuiControl(node);
            Microsoft.Xna.Framework.Color effective = EffectiveColor(live, beforeWidget, read);
            FieldLabel(label, tooltip);
            bool useDefault = string.IsNullOrWhiteSpace(beforeWidget);
            if (ImGuiNET.ImGui.Checkbox("使用默认##" + id, ref useDefault))
            {
                string next = useDefault ? string.Empty : GuiColors.Format(effective);
                set(next);
                _session.Commands.Push(new GuiValueCommand<string>("修改 " + label, beforeWidget, next, set));
                _session.NotifyProperties("修改 " + label);
            }
            System.Numerics.Vector4 rgba = ColorToVector(effective);
            if (useDefault)
            {
                ImGuiNET.ImGui.ColorButton("##" + id + "_default", rgba,
                    ImGuiColorEditFlags.AlphaBar | ImGuiColorEditFlags.AlphaPreviewHalf |
                    ImGuiColorEditFlags.NoTooltip,
                    new System.Numerics.Vector2(Math.Max(80f, ImGuiNET.ImGui.GetContentRegionAvail().X),
                        ImGuiNET.ImGui.GetFrameHeight()));
                if (ImGuiNET.ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                    ImGuiNET.ImGui.SetTooltip("跟随主题：" + GuiColors.Format(effective));
            }
            else
            {
                // 取色器右侧留 24px 给通用「透明」预设
                ImGuiNET.ImGui.SetNextItemWidth(-(20f + ImGuiNET.ImGui.GetStyle().ItemSpacing.X + 4f));
                if (ImGuiNET.ImGui.ColorEdit4("##" + id, ref rgba, ImGuiColorEditFlags.AlphaBar |
                        ImGuiColorEditFlags.AlphaPreviewHalf | ImGuiColorEditFlags.NoInputs))
                {
                    set(GuiColors.Format(new Microsoft.Xna.Framework.Color(rgba.X, rgba.Y, rgba.Z, rgba.W)));
                    _session.NotifyProperties("修改 " + label);
                }
                TrackEdit(id, beforeWidget, get() ?? string.Empty, set, "修改 " + label);

                ImGuiNET.ImGui.SameLine();
                if (UI.EditorUiKit.TransparentSwatch(id, 20f))
                {
                    // ★ 按钮型编辑必须**显式**入栈 + NotifyProperties：
                    //   TrackEdit 依赖 IsItemActivated/DeactivatedAfterEdit（那是拖拽控件的语义），
                    //   对 Button 永远不成立 ⇒ 既没有撤销条目、也不触发预览同步（"点了没反应"的真因）。
                    var clear = GuiColors.Format(new Microsoft.Xna.Framework.Color(
                        (byte)MathF.Round(rgba.X * 255f), (byte)MathF.Round(rgba.Y * 255f),
                        (byte)MathF.Round(rgba.Z * 255f), (byte)0));
                    string beforeValue = get() ?? string.Empty;
                    set(clear);
                    _session.Commands.Push(new GuiValueCommand<string>("修改 " + label + "（透明）", beforeValue, clear, set));
                    _session.NotifyProperties("修改 " + label + "：透明");
                }
            }
            ImGuiNET.ImGui.Spacing();
        }

        /// <summary>颜色 → 取色器分量。</summary>
        private static System.Numerics.Vector4 ColorToVector(Microsoft.Xna.Framework.Color color)
            => new(color.R / 255f, color.G / 255f, color.B / 255f, color.A / 255f);

        // ------------------------------------------------------------------
        // schema 属性渲染
        // ------------------------------------------------------------------

        // ---- schema 基础类型：Bool/Int/Float 走共享字段（Enum/Color/Asset/Template/MultiLine 仍为专用） ----

        private void DrawSchemaBool(GuiNodeData node, GuiPropertyDef def)
        {
            var descriptor = new PropertyFieldDescriptor
            {
                Key = "schema." + def.Key,
                Label = def.Label,
                ValueType = typeof(bool),
                Kind = PropertyFieldKind.Bool,
            };
            var binding = new GuiNodePropertyBinding<bool>(
                _session, descriptor, GuiFieldTarget(node),
                () => GuiPropertySchema.ParseBool(GuiPropertySchema.GetValue(node, def, LiveGuiControl(node))),
                v =>
                {
                    string next = v ? "true" : "false";
                    bool isDefault = string.Equals(next, def.DefaultValue, StringComparison.OrdinalIgnoreCase);
                    GuiPropertySchema.SetValueAndApply(node, def, isDefault ? string.Empty : next,
                        LiveGuiControl(node));
                },
                "修改 " + def.Label, commitPolicy: FieldCommitPolicy.DraftOnly,
                previewStatus: "修改 " + def.Label);
            _propertyFields.Draw(binding, new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.MutedStacked,
                ShowBoolYesNoSuffix = true,
                ShowClearButton = false,
                ShowRevertOverrideButton = false,
            });
            ImGuiNET.ImGui.Spacing();
        }

        private void DrawSchemaInt(GuiNodeData node, GuiPropertyDef def)
        {
            int min = (int)def.Min;
            int max = def.Max > def.Min ? (int)def.Max : int.MaxValue;
            var descriptor = new PropertyFieldDescriptor
            {
                Key = "schema." + def.Key,
                Label = def.Label,
                ValueType = typeof(int),
                Kind = PropertyFieldKind.Int,
                Min = min,
                Max = max,
                Step = 1,
            };
            var binding = new GuiNodePropertyBinding<int>(
                _session, descriptor, GuiFieldTarget(node),
                () => GuiPropertySchema.ParseInt(GuiPropertySchema.GetValue(node, def, LiveGuiControl(node))),
                v => GuiPropertySchema.SetValue(node, def, GuiPropertySchema.FormatInt(v)),
                "修改 " + def.Label, previewStatus: "修改 " + def.Label);
            _propertyFields.Draw(binding, new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.MutedStacked,
                NumericMode = NumericFieldMode.Drag,
                NumericStepOverride = 1,
                ShowClearButton = false,
                ShowRevertOverrideButton = false,
            });
            ImGuiNET.ImGui.Spacing();
        }

        private void DrawSchemaFloat(GuiNodeData node, GuiPropertyDef def)
        {
            var descriptor = new PropertyFieldDescriptor
            {
                Key = "schema." + def.Key,
                Label = def.Label,
                ValueType = typeof(float),
                Kind = PropertyFieldKind.Float,
                Min = 0,
                Max = 0,
                Step = 0.1,
            };
            var binding = new GuiNodePropertyBinding<float>(
                _session, descriptor, GuiFieldTarget(node),
                () => GuiPropertySchema.ParseFloat(GuiPropertySchema.GetValue(node, def, LiveGuiControl(node))),
                v => GuiPropertySchema.SetValue(node, def, GuiPropertySchema.FormatFloat(v)),
                "修改 " + def.Label, previewStatus: "修改 " + def.Label);
            _propertyFields.Draw(binding, new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.MutedStacked,
                NumericMode = NumericFieldMode.Drag,
                NumericStepOverride = 0.1,
                FormatOverride = "%.3f",
                ShowClearButton = false,
                ShowRevertOverrideButton = false,
            });
            ImGuiNET.ImGui.Spacing();
        }

        private void DrawSchemaEnum(GuiNodeData node, GuiPropertyDef def)
        {
            var choices = new List<PropertyChoice>(def.Options.Count);
            foreach (string option in def.Options)
            {
                // 光标枚举存名字，下拉显示中文（其它枚举原名即可）。
                string optionLabel = string.Equals(def.Key, "defaultCursor", StringComparison.Ordinal)
                    ? GuiCursors.Label(option)
                    : option;
                choices.Add(new PropertyChoice(option, optionLabel));
            }
            var descriptor = new PropertyFieldDescriptor
            {
                Key = "schema." + def.Key,
                Label = def.Label,
                ValueType = typeof(string),
                Kind = PropertyFieldKind.Choice,
                Choices = choices,
            };
            var binding = new GuiNodePropertyBinding<string>(
                _session, descriptor, GuiFieldTarget(node),
                () => GuiPropertySchema.GetValue(node, def, LiveGuiControl(node)),
                v =>
                {
                    // 写回 + 方向相关的尺寸转置走同一个 Action，撤销/重做才不会只回滚一半。
                    GuiPropertySchema.SetValueAndApply(node, def, v, LiveGuiControl(node));
                    ApplyOrientationSizeSwap(node, def, v);
                },
                "修改 " + def.Label, commitPolicy: FieldCommitPolicy.ExecuteImmediate,
                commitStatus: "修改 " + def.Label);
            _propertyFields.Draw(binding, new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.MutedStacked,
                ExplicitControlWidth = -1f,
                EmptyChoiceLabel = def.DefaultValue,
                ShowClearButton = false,
                ShowRevertOverrideButton = false,
            });
            ImGuiNET.ImGui.Spacing();
        }

        private void DrawSchemaMultiLine(GuiNodeData node, GuiPropertyDef def)
        {
            var descriptor = new PropertyFieldDescriptor
            {
                Key = "schema." + def.Key,
                Label = def.Label,
                ValueType = typeof(string),
                Kind = PropertyFieldKind.MultilineText,
                MaxLength = 4096,
            };
            var binding = new GuiNodePropertyBinding<string>(
                _session, descriptor, GuiFieldTarget(node),
                () => GuiPropertySchema.GetValue(node, def, LiveGuiControl(node)),
                v => GuiPropertySchema.SetValue(node, def, v),
                "修改 " + def.Label, previewStatus: "修改 " + def.Label);
            _propertyFields.Draw(binding, new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.MutedStacked,
                MultilineHeight = 68f,
                MaxLengthOverride = 4096,
                InlineHint = string.Equals(def.Key, "items", StringComparison.Ordinal)
                    ? "每行一项；仅存文本（不支持图标/业务对象）"
                    : null,
                ShowClearButton = false,
                ShowRevertOverrideButton = false,
            });
            ImGuiNET.ImGui.Spacing();
        }

        private void DrawSchemaProperty(GuiNodeData node, GuiPropertyDef def)
        {
            // ★ 传活控件：缺键时显示控件当前真实值（不是表里手写的默认值，避免「显示 Left 实际 Center」）。
            StoneEngine.GUI.Control? schemaLive = LiveGuiControl(node);
            if (def.NotWritable)
            {
                // 该类型不按此属性绘制（只读 override / 无条件自绘）⇒ 只显示说明，不写资产。
                FieldLabel(def.Label);
                ImGuiNET.ImGui.TextDisabled("该控件不绘制此属性（只读）");
                ImGuiNET.ImGui.Spacing();
                return;
            }
            string current = GuiPropertySchema.GetValue(node, def, schemaLive);
            string key = "schema:" + def.Key + ":" + node.GetHashCode();
            switch (def.Kind)
            {
                case GuiPropertyKind.Bool:
                {
                    DrawSchemaBool(node, def);
                    break;
                }
                case GuiPropertyKind.Int:
                {
                    DrawSchemaInt(node, def);
                    break;
                }
                case GuiPropertyKind.Float:
                {
                    DrawSchemaFloat(node, def);
                    break;
                }
                case GuiPropertyKind.Enum:
                {
                    DrawSchemaEnum(node, def);
                    break;
                }
                case GuiPropertyKind.MultiLine:
                {
                    DrawSchemaMultiLine(node, def);
                    break;
                }
                case GuiPropertyKind.Color:
                {
                    string beforeWidget = current;
                    StoneEngine.GUI.Control? live = LiveGuiControl(node);
                    Microsoft.Xna.Framework.Color effective = EffectiveColor(live, current, def.ReadColor);
                    bool useDefaultColor = string.IsNullOrWhiteSpace(current);
                    FieldLabel(def.Label);
                    if (ImGuiNET.ImGui.Checkbox("使用默认##" + key, ref useDefaultColor))
                    {
                        string next = useDefaultColor ? string.Empty : GuiColors.Format(effective);
                        // ★ 勾「使用默认」= 清空 → 走 Reset 才能真正回到主题色（只删键不够）。
                        GuiPropertySchema.SetValueAndApply(node, def, next, live);
                        _session.Commands.Push(new GuiValueCommand<string>("修改 " + def.Label, beforeWidget,
                            GuiPropertySchema.GetValue(node, def),
                            v => GuiPropertySchema.SetValueAndApply(node, def, v, LiveGuiControl(node))));
                        _session.NotifyProperties($"修改 {def.Label}");
                    }
                    System.Numerics.Vector4 rgba = ColorToVector(effective);
                    if (useDefaultColor)
                    {
                        ImGuiNET.ImGui.ColorButton("##" + key + "_default", rgba,
                            ImGuiColorEditFlags.AlphaBar | ImGuiColorEditFlags.AlphaPreviewHalf |
                            ImGuiColorEditFlags.NoTooltip,
                            new System.Numerics.Vector2(Math.Max(80f, ImGuiNET.ImGui.GetContentRegionAvail().X),
                                ImGuiNET.ImGui.GetFrameHeight()));
                        if (ImGuiNET.ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                            ImGuiNET.ImGui.SetTooltip("跟随主题：" + GuiColors.Format(effective));
                    }
                    else
                    {
                        ImGuiNET.ImGui.SetNextItemWidth(-1f);
                        if (ImGuiNET.ImGui.ColorEdit4("##" + key, ref rgba, ImGuiColorEditFlags.AlphaBar |
                                ImGuiColorEditFlags.AlphaPreviewHalf | ImGuiColorEditFlags.NoInputs))
                        {
                            GuiPropertySchema.SetValueAndApply(node, def,
                                GuiColors.Format(new Microsoft.Xna.Framework.Color(rgba.X, rgba.Y, rgba.Z, rgba.W)),
                                live);
                            _session.NotifyProperties($"修改 {def.Label}");
                        }
                        TrackEdit(key, beforeWidget, GuiPropertySchema.GetValue(node, def),
                            v => GuiPropertySchema.SetValueAndApply(node, def, v, LiveGuiControl(node)),
                            "修改 " + def.Label);
                    }
                    ImGuiNET.ImGui.Spacing();
                    break;
                }
                case GuiPropertyKind.Asset:
                {
                    FieldLabel(def.Label);
                    ImGuiNET.ImGui.SetNextItemWidth(-1f);
                    List<string> textures = ListTextureAssets().ToList();
                    string display = string.IsNullOrEmpty(current) ? "（无）" : current;
                    // 图片类资产顺带显示像素尺寸（选图时判断是否够用，省去打开图片查看器）。
                    if (string.Equals(def.Key, "image", StringComparison.Ordinal)
                        && !string.IsNullOrEmpty(current))
                    {
                        Microsoft.Xna.Framework.Graphics.Texture2D? picked = _app.ResolveGuiTexture(current);
                        if (picked != null) display += $"  ({picked.Width}×{picked.Height})";
                    }
                    if (ImGuiNET.ImGui.BeginCombo("##" + key, display))
                    {
                        void Choose(string? value)
                        {
                            string after = value ?? string.Empty;
                            if (string.Equals(after, current, StringComparison.Ordinal)) return;
                            // ★ 必须走 SetValueAndApply：SetValue 只删/写资产键，
                            //   「（无）」= 空值会把键删掉 ⇒ ApplyAll 只遍历存在的键 ⇒ 活控件**保留旧纹理**
                            //   （用户报障：背景图片切 None 不刷新）。SetValueAndApply 对空值走 def.Reset
                            //   / Asset 的显式 apply，能把控件上的旧值真正清掉。
                            GuiPropertySchema.SetValueAndApply(node, def, after, LiveGuiControl(node),
                                _app.ResolveGuiTexture);
                            _session.Commands.Push(new GuiValueCommand<string>("修改 " + def.Label, current, after,
                                v => GuiPropertySchema.SetValueAndApply(node, def, v, LiveGuiControl(node),
                                    _app.ResolveGuiTexture)));
                            _session.NotifyProperties($"修改 {def.Label}");
                        }

                        if (ImGuiNET.ImGui.Selectable("（无）###asset_none", string.IsNullOrEmpty(current)))
                            Choose(string.Empty);
                        foreach (string texture in textures)
                        {
                            bool selected = string.Equals(texture, current, StringComparison.Ordinal);
                            if (ImGuiNET.ImGui.Selectable(texture + "###asset_" + texture, selected))
                                Choose(texture);
                        }
                        if (textures.Count == 0)
                            ImGuiNET.ImGui.TextDisabled("Content 里没有可用纹理");
                        ImGuiNET.ImGui.EndCombo();
                    }
                    // 图片类资产：下拉下方给缩略图（等比缩到 max 120×90），悬停显示真实尺寸。
                    if (IsImageAssetKey(def.Key) && !string.IsNullOrEmpty(current))
                    {
                        Microsoft.Xna.Framework.Graphics.Texture2D? preview = _app.ResolveGuiTexture(current);
                        nint handle = _app.GetTextureHandle(current);
                        if (preview != null && handle != 0)
                        {
                            float scale = MathF.Min(1f, MathF.Min(120f / Math.Max(1, preview.Width),
                                90f / Math.Max(1, preview.Height)));
                            ImGuiNET.ImGui.Image(handle, new System.Numerics.Vector2(
                                Math.Max(1f, preview.Width * scale), Math.Max(1f, preview.Height * scale)));
                            if (ImGuiNET.ImGui.IsItemHovered())
                                ImGuiNET.ImGui.SetTooltip($"{current}   {preview.Width}×{preview.Height}");
                        }
                    }
                    ImGuiNET.ImGui.Spacing();
                    break;
                }
                case GuiPropertyKind.Template:
                {
                    void Choose(string? value)
                    {
                        string after = GuiComposite.NormalizeTemplateName(value);
                        if (string.Equals(after, GuiComposite.NormalizeTemplateName(current),
                                StringComparison.OrdinalIgnoreCase)) return;
                        _session.SetCompositeTemplate(node, after);
                    }

                    FieldLabel(def.Label);
                    ImGuiNET.ImGui.SetNextItemWidth(-1f);
                    CompositeControlInfo? selectedInfo = _app.FindCompositeControl(current);
                    string display = string.IsNullOrEmpty(current)
                        ? "（无）"
                        : current + (selectedInfo == null ? "  （缺失）" : string.Empty);
                    if (ImGuiNET.ImGui.BeginCombo("##" + key, display))
                    {
                        if (ImGuiNET.ImGui.Selectable("（无）###tmpl_none", string.IsNullOrEmpty(current)))
                            Choose(string.Empty);
                        IReadOnlyList<CompositeControlInfo> controls = _app.CompositeControls;
                        string? editingControl = CurrentCompositeControlName();
                        foreach (CompositeControlInfo control in controls)
                        {
                            if (!string.IsNullOrEmpty(editingControl)
                                && string.Equals(control.Name, editingControl, StringComparison.OrdinalIgnoreCase))
                                continue;
                            bool selected = string.Equals(control.Name, current, StringComparison.OrdinalIgnoreCase);
                            string label = control.Name + "  " + control.DesignWidth + "×" + control.DesignHeight;
                            if (ImGuiNET.ImGui.Selectable(label + "###tmpl_" + control.Name, selected))
                                Choose(control.Name);
                        }
                        if (controls.Count == 0)
                            ImGuiNET.ImGui.TextDisabled("无组合控件");
                        ImGuiNET.ImGui.EndCombo();
                    }
                    if (!string.IsNullOrEmpty(current) && selectedInfo == null)
                    {
                        ImGuiNET.ImGui.TextColored(new System.Numerics.Vector4(1f, 0.45f, 0.35f, 1f),
                            "组合控件缺失/未注册：" + current);
                    }
                    ImGuiNET.ImGui.Spacing();
                    break;
                }
                default:
                {
                    string beforeWidget = current;
                    string buffer = current;
                    FieldLabel(def.Label);
                    ImGuiNET.ImGui.SetNextItemWidth(-1f);
                    if (ImGuiNET.ImGui.InputText("##" + key, ref buffer, 256))
                    {
                        GuiPropertySchema.SetValue(node, def, buffer);
                        _session.NotifyProperties($"修改 {def.Label}");
                    }
                    TrackEdit(key, beforeWidget, GuiPropertySchema.GetValue(node, def),
                        v => GuiPropertySchema.SetValue(node, def, v), "修改 " + def.Label);
                    ImGuiNET.ImGui.Spacing();
                    break;
                }
            }
        }

        /// <summary>当前独立编辑的 .comc canonical 名（Content 相对路径去后缀；用于下拉过滤自引用）。</summary>
        private string? CurrentCompositeControlName()
        {
            if (!_compositeMode || _session.Uri == null || _app.Project == null) return null;
            string rel = System.IO.Path.GetRelativePath(_app.Project.ContentDir, _session.Uri)
                .Replace('\\', '/');
            string canonical = GuiComposite.NormalizeTemplateName(rel);
            return canonical.Length > 0 ? canonical : null;
        }

        private IEnumerable<string> ListTextureAssets()
        {
            // 只列纹理类资产（Content 下的 png/jpg），避免把 .gui/场景塞进图片下拉。
            foreach (Data.AssetCatalog.AssetEntry entry in _app.Catalog.Textures) yield return entry.Name;
        }

        /// <summary>设计尺寸命令（可撤销）。</summary>
        private sealed class DesignSizeCommand : IGuiCommand
        {
            private readonly GuiTreeAsset _asset;
            private readonly int _beforeW, _beforeH, _afterW, _afterH;

            public DesignSizeCommand(GuiTreeAsset asset, int beforeW, int beforeH, int afterW, int afterH)
            {
                _asset = asset;
                _beforeW = beforeW;
                _beforeH = beforeH;
                _afterW = afterW;
                _afterH = afterH;
            }

            public string Name => "修改设计尺寸";

            public GuiChangeKind Change => GuiChangeKind.Properties;

            public void Do() => Apply(_afterW, _afterH);

            public void Undo() => Apply(_beforeW, _beforeH);

            private void Apply(int width, int height)
            {
                _asset.DesignWidth = width;
                _asset.DesignHeight = height;
                if (_asset.Root == null) return;
                _asset.Root.X = 0;
                _asset.Root.Y = 0;
                _asset.Root.Width = width;
                _asset.Root.Height = height;
            }
        }
    }
}
