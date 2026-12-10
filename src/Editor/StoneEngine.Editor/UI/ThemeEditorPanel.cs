using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ImGuiNET;
using StoneEngine.Editor.Data;
using StoneEngine.Editor.Gui;
using StoneEngine.GUI;
using XnaColor = Microsoft.Xna.Framework.Color;

namespace StoneEngine.Editor.UI
{
    /// <summary>
    /// 主题编辑器：编辑 <c>.uith</c> / <see cref="UIThemeData"/> 的全部字段，实时预览（整体或单个控件），
    /// 支持保存 / 重载 / 导入 / 导出 / 复位 / 应用。
    ///
    /// <para><b>交互流程</b></para>
    /// <list type="number">
    /// <item>打开面板：默认以"当前生效主题"的克隆作为工作副本 <c>_working</c>，同时记录基线 <c>_baseline</c>
    ///   用于脏判定与"复位"。</item>
    /// <item>改动任意字段：若勾选"实时预览"，整体模式立刻 <see cref="UITheme.Apply"/>（所有 GUI 控件即时重解析主题）；
    ///   单控件模式给目标控件设 <c>ThemeOverride</c>（只有它变），退出预览时只清除自己设的那一个。</item>
    /// <item>保存：写回当前文件（先备份 <c>.bak</c>），刷新资产目录；另存为 = 换名写新文件。</item>
    /// <item>重载：从当前文件重新读取，丢弃未保存改动。</item>
    /// <item>导入：从任意 <c>.uith</c> 读取并复制到 <c>Content/themes</c>（自动注册）；失败不动当前编辑态。</item>
    /// <item>导出：把当前编辑内容写到指定路径（不注册、不改工作副本）。</item>
    /// </list>
    ///
    /// <para><b>校验规则</b>（<see cref="Validate"/>）</para>
    /// <list type="bullet">
    /// <item>Name 必须非空、长度不超过 64、剔除非法文件名字符后仍非空；否则拒绝保存。</item>
    /// <item>BorderThickness 运行时夹到 [0,8]；颜色分量写入前再 Clamp 一次（ColorEdit 已限 0..255）。</item>
    /// <item>加载 / 导入的 XML 解析失败只报错，<b>不替换</b>当前工作副本（避免"编辑一半被坏文件冲掉"）。</item>
    /// <item>保存路径无法创建 / 无写权限：捕获异常并显示，不改变工作副本与脏状态。</item>
    /// </list>
    ///
    /// <para><b>编辑类型与控件对应</b>：每个颜色字段在 tooltip 中标注它影响的控件，
    /// 覆盖 SurfaceInput（输入区）、SurfaceWindow（窗体）、Surface（面板）、TitleBar（标题栏）、
    /// Border/BorderFocused、Text/TextMuted、Accent 系列（按钮/选中/进度）、Danger（危险态）、
    /// Scroll 系列（滚动条），以及 BorderThickness（全部边框）。</para>
    /// </summary>
    public sealed class ThemeEditorPanel
    {
        /// <summary>一个可编辑主题字段（颜色）的元数据。</summary>
        internal readonly record struct ColorField(
            string Key,
            string Label,
            int Group,
            Func<UIThemeData, ThemeColor> Get,
            Action<UIThemeData, ThemeColor> Set,
            string Affects);

        private static readonly string[] GroupTitles =
        {
            "表面（容器 / 窗体 / 输入区）",
            "边框与标题栏",
            "文本",
            "强调色（按钮 / 选中 / 进度）",
            "状态色",
            "滚动条",
        };

        /// <summary>全部颜色字段（18 个，与 <see cref="UIThemeData"/> 一一对应）。</summary>
        internal static readonly ColorField[] Fields =
        {
            new("SurfaceInput", "输入区底色", 0,
                t => t.SurfaceInput, (t, v) => t.SurfaceInput = v,
                "TextBox / ComboBox / ListBox 的输入区背景"),
            new("SurfaceWindow", "窗体底色", 0,
                t => t.SurfaceWindow, (t, v) => t.SurfaceWindow = v,
                "GameForm 窗体主体背景"),
            new("Surface", "容器底色", 0,
                t => t.Surface, (t, v) => t.Surface = v,
                "Panel / GroupBox / 通用容器背景"),
            new("SurfaceElevated", "抬升层底色", 0,
                t => t.SurfaceElevated, (t, v) => t.SurfaceElevated = v,
                "浮层 / 提示气泡 / 下拉列表背景"),
            new("TitleBar", "标题栏底色", 1,
                t => t.TitleBar, (t, v) => t.TitleBar = v,
                "GameForm 标题栏"),
            new("Border", "边框色", 1,
                t => t.Border, (t, v) => t.Border = v,
                "所有控件的普通边框 / 分隔线"),
            new("BorderFocused", "聚焦边框色", 1,
                t => t.BorderFocused, (t, v) => t.BorderFocused = v,
                "获得焦点控件的边框（输入框、选中项）"),
            new("Text", "主文本色", 2,
                t => t.Text, (t, v) => t.Text = v,
                "Button / Label / ComboBox 等的主文本"),
            new("TextMuted", "次要文本色", 2,
                t => t.TextMuted, (t, v) => t.TextMuted = v,
                "占位符 / 未选中页签 / 禁用态文本"),
            new("Accent", "强调色", 3,
                t => t.Accent, (t, v) => t.Accent = v,
                "主按钮、进度条、选中标记"),
            new("AccentHover", "强调悬停色", 3,
                t => t.AccentHover, (t, v) => t.AccentHover = v,
                "按钮 / 可点元素的悬停态"),
            new("AccentSubtle", "强调淡色", 3,
                t => t.AccentSubtle, (t, v) => t.AccentSubtle = v,
                "选中项背景、悬停底色、滚动条悬停"),
            new("AccentMuted", "强调暗色", 3,
                t => t.AccentMuted, (t, v) => t.AccentMuted = v,
                "TrackBar 轨道、进度条底槽"),
            new("Danger", "危险色", 4,
                t => t.Danger, (t, v) => t.Danger = v,
                "删除类按钮 / 错误提示"),
            new("ScrollTrack", "滚动条轨道", 5,
                t => t.ScrollTrack, (t, v) => t.ScrollTrack = v,
                "ScrollBar 底槽"),
            new("ScrollThumb", "滚动条滑块", 5,
                t => t.ScrollThumb, (t, v) => t.ScrollThumb = v,
                "ScrollBar 滑块常态"),
            new("ScrollThumbHover", "滚动条悬停", 5,
                t => t.ScrollThumbHover, (t, v) => t.ScrollThumbHover = v,
                "ScrollBar 滑块悬停"),
            new("ScrollThumbDrag", "滚动条拖拽", 5,
                t => t.ScrollThumbDrag, (t, v) => t.ScrollThumbDrag = v,
                "ScrollBar 滑块拖拽中"),
        };

        private readonly EditorApp _app;

        /// <summary>编辑中的工作副本（与生效主题分离）。</summary>
        private UIThemeData _working = UITheme.Dark.Clone();

        /// <summary>加载/复位基线（脏判定与"复位"用）。</summary>
        private UIThemeData _baseline = UITheme.Dark.Clone();

        /// <summary>预览前的全局主题（关闭预览时还原）。</summary>

        private string _path = string.Empty;
        private string _status = "就绪（工作副本 = 当前生效主题）。";
        private bool _statusError;
        /// <summary>当前选中的预览控件类型（不依赖任何资产/会话）。</summary>
        private string? _previewType = "Button";

        /// <summary>按类型缓存的合成预览节点。</summary>
        private readonly Dictionary<string, StoneEngine.GUI.GuiNodeData> _previewNodes = new();
        private StoneEngine.GUI.Control? _previewControl;
        private bool _confirmReload;

        public ThemeEditorPanel(EditorApp app)
        {
            _app = app;
            _controlPreview = new ThemeControlPreview(app);
            SyncFromCurrentTheme();
        }

        /// <summary>是否与基线不同（存在未保存改动）。</summary>
        private bool IsDirty => !string.Equals(
            SerializeToString(_working), SerializeToString(_baseline), StringComparison.Ordinal);

        // ==================== 面板绘制 ====================

        public void Draw()
        {
            if (!_app.Flags.ShowThemeEditor) return;
            bool open = true;
            // 给标题栏留足空间：窗口被拖到很窄时关闭按钮会与边框挤在一起（截图反馈的"× 边框错误"）。
            ImGuiNET.ImGui.SetNextWindowSizeConstraints(
                new System.Numerics.Vector2(520f, 360f), new System.Numerics.Vector2(float.MaxValue, float.MaxValue));
            if (!ImGuiNET.ImGui.Begin("主题编辑器", ref open))
            {
                ImGuiNET.ImGui.End();
                if (!open) _app.Flags.ShowThemeEditor = false;
                return;
            }
            try
            {
                ApplyWorking();
                DrawContent();
            }
            finally
            {
                ImGuiNET.ImGui.End();
            }
            // ★ 关键：Begin 返回 true 的那一帧点关闭，open 会变 false，必须回写标志位，
            //   否则下一帧又从 Flags 里读到 true —— 表现为"窗口关不掉"。
            if (!open) _app.Flags.ShowThemeEditor = false;
        }

        // ==================== 布局（第二版：轻量、预览优先） ====================
        //
        // 使命：从"内容"区右键 .uith 或 GUI 编辑面板的快捷按钮打开 -> 改色 -> 保存。
        // 因此：
        //   [顶部条]  只能选控件 + 保存 / 复位（右对齐）；没有名称输入框（导出对话框取文件名）
        //   [预览区]  占据主要高度（默认 45%），单个控件的**真实离屏渲染**，随主题即时重画
        //   [属性区]  18 个颜色 + 边框粗细，分组折叠，无"数据源/元数据"等多余标签
        //   [底部条]  重新加载 / 导出 / 导入（右对齐）
        // 实时预览常开：任何改动下一帧就 Apply 并重画预览，没有开关。
        //
        // 响应式：
        //   - 颜色行：宽 >= 阈值单行（色块48/标签弹性/hex/复位），否则两行；标签列宽 clamp(88, 42%, 150)
        //   - 预览图按可用区等比缩放并居中，不拉伸
        //   - 底部/顶部按钮组宽度不足时自动换行，不叠字

        /// <summary>预览区高度占比（可在分隔条上拖拽调整，存像素）。</summary>
        private float _previewHeight = 260f;

        private ThemeControlPreview _controlPreview = null!;

        /// <summary>工作副本有改动，等待下一帧 Apply。</summary>
        private bool _pendingApply;

        private bool _saveDialogOpen;
        private bool _saveDialogIsExport;
        private string _saveFileName = "Theme";

        private void DrawContent()
        {
            DrawTopBar();
            ImGuiNET.ImGui.Separator();
            DrawPreviewArea();
            DrawSplitter();
            DrawPropertyPanel();
            DrawFooterBar();
            DrawSaveDialog();
        }

        // ---- 顶部条 ----

        private void DrawTopBar()
        {
            DrawControlPickerInline();
            ImGuiNET.ImGui.SameLine();
            // 右对齐：保存 / 复位
            const float buttonWidth = 72f;
            float spacing = ImGuiNET.ImGui.GetStyle().ItemSpacing.X;
            float groupWidth = buttonWidth * 2f + spacing;
            float available = ImGuiNET.ImGui.GetContentRegionAvail().X;
            if (available > groupWidth + 8f)
                ImGuiNET.ImGui.SetCursorPosX(ImGuiNET.ImGui.GetCursorPosX() + available - groupWidth);
            if (ImGuiNET.ImGui.Button("保存", new System.Numerics.Vector2(buttonWidth, 0f))) OpenSaveDialog(false);
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("复位", new System.Numerics.Vector2(buttonWidth, 0f))) ResetWorking();
        }

        /// <summary>
        /// 预览目标 = **控件类型**（与"添加控件"同一份支持列表），不依赖任何 .gui 资产或编辑会话：
        /// 主题是全局的，选一个类型就能看到它在当前配色下的样子。
        /// 有文本语义的控件统一用内置字体 + "测试文本"渲染。
        /// </summary>
        private void DrawControlPickerInline()
        {
            float width = MathF.Max(160f, ImGuiNET.ImGui.GetContentRegionAvail().X - 168f);
            ImGuiNET.ImGui.SetNextItemWidth(width);
            string current = _previewType ?? "选择要预览的控件";
            if (ImGuiNET.ImGui.BeginCombo("##preview_type", current))
            {
                foreach (string type in StoneEngine.GUI.GuiControlFactory.AddableTypes)
                {
                    if (IsPreviewUnsupported(type)) continue;
                    if (ImGuiNET.ImGui.Selectable(type + "###pt_" + type,
                            string.Equals(type, _previewType, StringComparison.Ordinal)))
                    {
                        _previewType = type;
                    }
                }
                ImGuiNET.ImGui.EndCombo();
            }
        }

        /// <summary>没有视觉表现的控件不放进预览列表。</summary>
        private static bool IsPreviewUnsupported(string type) => type is "ToolTip";

        /// <summary>
        /// 合成一个用于预览的控件节点：默认尺寸 + 文本"测试文本" + 各类型的必需属性。
        /// 字体不设，构建器会回退 <c>GuiFonts.Builtin</c>（内置字体）。
        /// </summary>
        private StoneEngine.GUI.GuiNodeData? BuildPreviewNode(string? type)
        {
            if (string.IsNullOrEmpty(type)) return null;
            if (_previewNodes.TryGetValue(type, out StoneEngine.GUI.GuiNodeData? cached)) return cached;

            Microsoft.Xna.Framework.Point size = StoneEngine.GUI.GuiControlFactory.DefaultSize(type);
            var node = new StoneEngine.GUI.GuiNodeData
            {
                Type = type,
                Name = "preview_" + type,
                Width = Math.Max(24, size.X),
                Height = Math.Max(16, size.Y),
                Text = "测试文本",
            };
            var properties = new Dictionary<string, string>();
            switch (type)
            {
                case "ComboBox":
                case "ListBox":
                    properties["items"] = "选项一\n选项二\n选项三";
                    properties["selectedIndex"] = "0";
                    break;
                case "TrackBar":
                    properties["minimum"] = "0";
                    properties["maximum"] = "100";
                    properties["value"] = "40";
                    break;
                case "NumericUpDown":
                    properties["value"] = "10";
                    break;
                case "HorizontalProgressBar":
                    properties["maxValue"] = "100";
                    properties["value"] = "45";
                    break;
                case "CheckBox":
                    // 复选框默认尺寸只够方框，文本画在 Bounds 外侧会被裁剪 → 给足宽度
                    node.Width = 160;
                    node.Height = Math.Max(26, node.Height);
                    break;
                case "TabControl":
                    node.Children = new List<StoneEngine.GUI.GuiNodeData>
                    {
                        new()
                        {
                            Type = "TabPage",
                            Name = "页一",
                            Text = "页一",
                            Width = node.Width,
                            Height = node.Height,
                        },
                    };
                    break;
            }
            if (properties.Count > 0) node.Properties = properties;
            _previewNodes[type] = node;
            return node;
        }

        // ---- 预览区 ----

        private void DrawPreviewArea()
        {
            float available = ImGuiNET.ImGui.GetContentRegionAvail().Y - 96f;
            float maxHeight = MathF.Max(140f, available * 0.75f);
            float height = Math.Clamp(_previewHeight, 120f, maxHeight);
            _previewHeight = height;

            ImGuiNET.ImGui.BeginChild("##theme_preview", new System.Numerics.Vector2(0f, height),
                ImGuiChildFlags.Borders);
            System.Numerics.Vector2 area = ImGuiNET.ImGui.GetContentRegionAvail();
            int pixelWidth = Math.Max(64, (int)area.X);
            int pixelHeight = Math.Max(64, (int)area.Y);
            // 底衬用比主题底色更暗的固定色：否则 Surface/SurfaceElevated 只差 ~10 级灰度，
            // 视觉上像"什么都没画"（用户反馈"预览无法正常渲染"主要就是对比度问题）。
            XnaColor backdrop = new(12, 13, 18, 255);
            nint texture = _controlPreview.Ensure(BuildPreviewNode(_previewType), pixelWidth, pixelHeight, backdrop);
            if (texture != 0)
            {
                ImGuiNET.ImGui.Image(texture, area);
            }
            else
            {
                ImGuiNET.ImGui.TextDisabled(_controlPreview.LastError ?? "选择控件后显示预览");
            }
            ImGuiNET.ImGui.EndChild();
        }

        private void DrawSplitter()
        {
            ImGuiNET.ImGui.InvisibleButton("##theme_split", new System.Numerics.Vector2(-1f, 6f));
            if (ImGuiNET.ImGui.IsItemHovered() || ImGuiNET.ImGui.IsItemActive())
                ImGuiNET.ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeNS);
            if (ImGuiNET.ImGui.IsItemActive())
            {
                float available = ImGuiNET.ImGui.GetContentRegionAvail().Y - 96f;
                float maxHeight = MathF.Max(140f, available * 0.75f);
                _previewHeight = Math.Clamp(_previewHeight + ImGuiNET.ImGui.GetIO().MouseDelta.Y, 120f, maxHeight);
            }
            System.Numerics.Vector2 min = ImGuiNET.ImGui.GetItemRectMin();
            System.Numerics.Vector2 max = ImGuiNET.ImGui.GetItemRectMax();
            ImGuiNET.ImGui.GetWindowDrawList().AddLine(
                new System.Numerics.Vector2(min.X, (min.Y + max.Y) * 0.5f),
                new System.Numerics.Vector2(max.X, (min.Y + max.Y) * 0.5f),
                ImGuiNET.ImGui.GetColorU32(new System.Numerics.Vector4(0.4f, 0.4f, 0.45f, 1f)), 1f);
        }

        // ---- 属性区 ----

        private void DrawPropertyPanel()
        {
            if (!ImGuiNET.ImGui.BeginChild("##theme_props", new System.Numerics.Vector2(0f, -34f),
                    ImGuiChildFlags.None))
            {
                ImGuiNET.ImGui.EndChild();
                return;
            }
            for (int group = 0; group < GroupTitles.Length; group++)
            {
                if (!ImGuiNET.ImGui.CollapsingHeader(GroupTitles[group], ImGuiTreeNodeFlags.DefaultOpen)) continue;
                for (int i = 0; i < Fields.Length; i++)
                {
                    if (Fields[i].Group != group) continue;
                    DrawColorRow(Fields[i]);
                }
                ImGuiNET.ImGui.Spacing();
            }
            DrawLayoutRow();
            DrawStatusLine();
            ImGuiNET.ImGui.EndChild();
        }

        /// <summary>标签列宽：随宽度伸缩，保证各行左端对齐且不挤压右侧控件。</summary>
        private static float LabelColumnWidth()
        {
            float rowWidth = ImGuiNET.ImGui.GetContentRegionAvail().X;
            return Math.Clamp(rowWidth * 0.42f, 88f, 150f);
        }

        /// <summary>
        /// 颜色行：色块点击弹出取色器（普通 popup，非模态）。宽布局单行、窄布局两行。
        /// </summary>
        private void DrawColorRow(in ColorField field)
        {
            ThemeColor color = field.Get(_working) ?? new ThemeColor(0, 0, 0, 255);
            var rgba = new System.Numerics.Vector4(
                color.R / 255f, color.G / 255f, color.B / 255f, color.A / 255f);
            float labelWidth = LabelColumnWidth();
            float resetWidth = ImGuiNET.ImGui.CalcTextSize("复位").X + 16f;
            float hexWidth = ImGuiNET.ImGui.CalcTextSize("#FFFFFFFF").X + 6f;
            const float swatchWidth = 48f;
            float rowWidth = ImGuiNET.ImGui.GetContentRegionAvail().X;
            bool narrow = rowWidth < swatchWidth + labelWidth + hexWidth + resetWidth + 40f;

            ImGuiNET.ImGui.ColorButton("##swatch_" + field.Key, rgba,
                ImGuiColorEditFlags.AlphaPreviewHalf | ImGuiColorEditFlags.NoTooltip,
                new System.Numerics.Vector2(swatchWidth, 20f));
            if (ImGuiNET.ImGui.IsItemHovered()) ImGuiNET.ImGui.SetTooltip(field.Affects + "\n点击取色");
            if (ImGuiNET.ImGui.IsItemClicked()) ImGuiNET.ImGui.OpenPopup("pick_" + field.Key);
            if (ImGuiNET.ImGui.BeginPopup("pick_" + field.Key))
            {
                if (ImGuiNET.ImGui.ColorPicker4("##picker_" + field.Key, ref rgba,
                        ImGuiColorEditFlags.AlphaBar | ImGuiColorEditFlags.AlphaPreviewHalf))
                {
                    field.Set(_working, new ThemeColor(Clamp(rgba.X), Clamp(rgba.Y), Clamp(rgba.Z), Clamp(rgba.W)));
                    _pendingApply = true;
                }
                ImGuiNET.ImGui.EndPopup();
            }

            ImGuiNET.ImGui.SameLine();
            ImGuiNET.ImGui.AlignTextToFramePadding();
            ImGuiNET.ImGui.TextUnformatted(field.Label);

            ImGuiNET.ImGui.SameLine();
            if (!narrow)
            {
                ImGuiNET.ImGui.SetCursorPosX(ImGuiNET.ImGui.GetCursorPosX()
                    + MathF.Max(4f, ImGuiNET.ImGui.GetContentRegionAvail().X - hexWidth - resetWidth - 12f));
                ImGuiNET.ImGui.TextDisabled(color.ToString());
                ImGuiNET.ImGui.SameLine();
            }
            if (ImGuiNET.ImGui.SmallButton("复位##" + field.Key))
            {
                field.Set(_working, field.Get(_baseline) ?? new ThemeColor(0, 0, 0, 255));
                _pendingApply = true;
            }
            if (narrow)
            {
                ImGuiNET.ImGui.TextDisabled(color.ToString());
            }
            if (ImGuiNET.ImGui.IsItemHovered()) ImGuiNET.ImGui.SetTooltip(field.Affects);
        }

        private void DrawLayoutRow()
        {
            float labelWidth = LabelColumnWidth();
            ImGuiNET.ImGui.TextUnformatted("边框粗细");
            ImGuiNET.ImGui.SameLine(labelWidth);
            ImGuiNET.ImGui.SetNextItemWidth(MathF.Max(80f, ImGuiNET.ImGui.GetContentRegionAvail().X - 4f));
            int thickness = Math.Clamp(_working.BorderThickness, 0, 8);
            if (ImGuiNET.ImGui.SliderInt("##theme_border", ref thickness, 0, 8))
            {
                _working.BorderThickness = thickness;
                _pendingApply = true;
            }
            if (ImGuiNET.ImGui.IsItemHovered()) ImGuiNET.ImGui.SetTooltip("影响所有绘制边框的控件（0 = 不画边框）");
            ImGuiNET.ImGui.Spacing();
        }

        private void DrawStatusLine()
        {
            if (_confirmReload)
            {
                ImGuiNET.ImGui.TextColored(new System.Numerics.Vector4(1f, 0.72f, 0.25f, 1f),
                    "重载会丢弃未保存改动，确认？");
                ImGuiNET.ImGui.SameLine();
                if (ImGuiNET.ImGui.SmallButton("确认重载"))
                {
                    _confirmReload = false;
                    DoReload();
                }
                ImGuiNET.ImGui.SameLine();
                if (ImGuiNET.ImGui.SmallButton("取消")) _confirmReload = false;
                return;
            }
            System.Numerics.Vector4 color = _statusError
                ? new System.Numerics.Vector4(1f, 0.45f, 0.4f, 1f)
                : new System.Numerics.Vector4(0.6f, 0.85f, 0.6f, 1f);
            ImGuiNET.ImGui.Separator();
            ImGuiNET.ImGui.TextColored(color, _status);
        }

        // ---- 底部条 ----

        private void DrawFooterBar()
        {
            const float buttonWidth = 78f;
            float spacing = ImGuiNET.ImGui.GetStyle().ItemSpacing.X;
            float groupWidth = buttonWidth * 3f + spacing * 2f;
            float available = ImGuiNET.ImGui.GetContentRegionAvail().X;
            ImGuiNET.ImGui.Separator();
            if (available > groupWidth + 8f)
                ImGuiNET.ImGui.SetCursorPosX(ImGuiNET.ImGui.GetCursorPosX() + available - groupWidth);
            if (ImGuiNET.ImGui.Button("重新加载", new System.Numerics.Vector2(buttonWidth, 0f))) ReloadFile();
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("导出", new System.Numerics.Vector2(buttonWidth, 0f))) OpenSaveDialog(true);
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("导入", new System.Numerics.Vector2(buttonWidth, 0f))) ImportTheme();
        }

        // ---- 保存对话框（自绘：目录固定 Content/themes，文件名即主题名） ----

        private EditorProject? ActiveProject => _app.Project;

        private string ThemesDir
        {
            get
            {
                EditorProject? project = ActiveProject;
                return project == null ? string.Empty : Path.Combine(project.ContentDir, "themes");
            }
        }

        private void OpenSaveDialog(bool isExport)
        {
            string dir = ThemesDir;
            if (string.IsNullOrEmpty(dir))
            {
                SetStatus("保存失败：没有打开工程。", error: true);
                return;
            }
            _saveDialogIsExport = isExport;
            _saveDialogOpen = true;
            string seed = string.IsNullOrEmpty(_working.Name) ? _saveFileName : _working.Name!;
            _saveFileName = SanitizeFileName(seed);
        }

        private void DrawSaveDialog()
        {
            if (!_saveDialogOpen) return;
            bool open = _saveDialogOpen;
            ImGuiNET.ImGui.SetNextWindowSize(new System.Numerics.Vector2(420f, 0f), ImGuiCond.Appearing);
            if (!ImGuiNET.ImGui.Begin(_saveDialogIsExport ? "导出主题" : "保存主题", ref open))
            {
                if (!open) _saveDialogOpen = false;
                ImGuiNET.ImGui.End();
                return;
            }
            try
            {
                ImGuiNET.ImGui.TextDisabled("目录：" + ThemesDir);
                ImGuiNET.ImGui.SetNextItemWidth(-1f);
                ImGuiNET.ImGui.InputText("##theme_file_name", ref _saveFileName, 96);
                bool exists = File.Exists(Path.Combine(ThemesDir, _saveFileName + ".uith"));
                if (exists)
                {
                    ImGuiNET.ImGui.TextColored(new System.Numerics.Vector4(1f, 0.72f, 0.25f, 1f),
                        "同名文件已存在：保存会覆盖（旧文件自动备份为 .bak）");
                }
                ImGuiNET.ImGui.Spacing();
                if (ImGuiNET.ImGui.Button("确定", new System.Numerics.Vector2(96f, 0f))) ConfirmSave();
                ImGuiNET.ImGui.SameLine();
                if (ImGuiNET.ImGui.Button("取消", new System.Numerics.Vector2(96f, 0f))) _saveDialogOpen = false;
            }
            finally
            {
                ImGuiNET.ImGui.End();
            }
        }

        private void ConfirmSave()
        {
            string dir = ThemesDir;
            string safe = SanitizeFileName(_saveFileName);
            if (string.IsNullOrWhiteSpace(safe))
            {
                SetStatus("保存失败：文件名非法。", error: true);
                return;
            }
            // 文件名即主题名（不再有独立的名称输入框）
            _working.Name = safe;
            _saveDialogOpen = false;
            WriteTheme(Path.Combine(dir, safe + ".uith"), register: true);
        }

        private static XnaColor ToXna(ThemeColor color)
            => new(color.R, color.G, color.B, color.A);

        // ==================== 数据操作 ====================

        private static byte Clamp(float value)
            => (byte)Math.Clamp((int)MathF.Round(value * 255f), 0, 255);

        private void SetStatus(string message, bool error = false)
        {
            _status = message;
            _statusError = error;
        }

        /// <summary>工作副本有改动时 Apply 一次（实时预览常开，无开关）。</summary>
        private void ApplyWorking()
        {
            if (!_pendingApply) return;
            _pendingApply = false;
            UITheme.Apply(_working.Clone());
        }

        /// <summary>把工作副本同步为"当前生效主题"（丢弃编辑）。</summary>
        private void SyncFromCurrentTheme()
        {
            _working = UITheme.Current.Clone();
            _baseline = UITheme.Current.Clone();
            _path = string.Empty;
            _saveFileName = SanitizeFileName(_working.Name ?? "Theme");
            SetStatus("已载入当前生效主题为工作副本。");
        }

        private void ResetWorking()
        {
            _working = _baseline.Clone();
            _pendingApply = true;
            SetStatus("已复位到载入时的基线。");
        }

        private bool Validate(out string error) => Validate(_working, out error);

        /// <summary>主题数据校验（纯函数：面板保存前与自检共用同一套规则）。</summary>
        public static bool Validate(UIThemeData data, out string error)
        {
            string name = data.Name ?? string.Empty;
            if (string.IsNullOrWhiteSpace(name))
            {
                error = "文件名不能为空（保存对话框里的文件名会作为主题名）。";
                return false;
            }
            if (name.Length > 64)
            {
                error = "名称过长（上限 64 字符）。";
                return false;
            }
            if (string.IsNullOrWhiteSpace(SanitizeFileName(name)))
            {
                error = "名称只含非法文件名字符，无法作为文件名。";
                return false;
            }
            if (data.BorderThickness < 0 || data.BorderThickness > 8)
            {
                error = "边框粗细必须在 0..8 之间。";
                return false;
            }
            error = string.Empty;
            return true;
        }

        private static string SanitizeFileName(string name)
        {
            foreach (char invalid in Path.GetInvalidFileNameChars()) name = name.Replace(invalid, '_');
            return name.Trim();
        }

        private void WriteTheme(string path, bool register)
        {
            if (!Validate(out string error))
            {
                SetStatus("保存失败：" + error, error: true);
                return;
            }
            try
            {
                string? dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                if (File.Exists(path))
                {
                    string backup = path + ".bak";
                    File.Copy(path, backup, overwrite: true);
                }
                UITheme.SaveToXml(_working, path);
                _path = path;
                _baseline = _working.Clone();
                if (register)
                {
                    GuiThemes.ResetCache();
                    _app.RefreshCatalog();
                }
                SetStatus($"已保存：{path}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                       or InvalidOperationException or NotSupportedException)
            {
                SetStatus($"保存失败：{ex.GetType().Name}: {ex.Message}", error: true);
            }
        }

        private void ReloadFile()
        {
            if (string.IsNullOrEmpty(_path))
            {
                SetStatus("重载失败：当前没有关联文件（先用保存对话框保存一次，或从内容区打开）。", error: true);
                return;
            }
            if (IsDirty)
            {
                _confirmReload = true;
                return;
            }
            DoReload();
        }

        private void DoReload()
        {
            LoadFromPath(_path, apply: true, statusPrefix: "已重载");
        }

        private void ImportTheme()
        {
            EditorProject? project = _app.Project;
            if (project == null)
            {
                SetStatus("导入失败：没有打开工程。", error: true);
                return;
            }
            string dir = Path.Combine(project.ContentDir, "themes");
            if (!Directory.Exists(dir))
            {
                SetStatus("导入失败：Content/themes 目录不存在（先保存一次生成）。", error: true);
                return;
            }
            string[] files = Directory.GetFiles(dir, "*.uith");
            if (files.Length == 0)
            {
                SetStatus("导入失败：Content/themes 下没有 .uith 文件。", error: true);
                return;
            }
            ImGuiNET.ImGui.OpenPopup("导入主题");
            if (ImGuiNET.ImGui.BeginPopup("导入主题"))
            {
                foreach (string file in files)
                {
                    string label = Path.GetFileName(file) + "###import_" + file.GetHashCode();
                    if (ImGuiNET.ImGui.MenuItem(label))
                    {
                        LoadFromPath(file, apply: true, statusPrefix: "已导入并应用");
                    }
                }
                ImGuiNET.ImGui.EndPopup();
            }
        }

        /// <summary>
        /// 从文件加载。失败只报错，不替换工作副本（保护正在编辑的内容）。
        /// </summary>
        private void LoadFromPath(string path, bool apply, string statusPrefix)
        {
            try
            {
                UIThemeData loaded = UITheme.LoadFromXml(path);
                _working = loaded.Clone();
                _baseline = loaded.Clone();
                _path = path;
                _saveFileName = SanitizeFileName(loaded.Name ?? Path.GetFileNameWithoutExtension(path));
                if (apply)
                {
                    UITheme.Apply(_working.Clone());
                    _pendingApply = false;
                }
                SetStatus($"{statusPrefix}：{path}");
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException
                                       or UnauthorizedAccessException)
            {
                SetStatus($"加载失败（当前编辑内容未改动）：{ex.GetType().Name}: {ex.Message}", error: true);
            }
            catch (Exception ex) when (ex is System.Xml.XmlException or FormatException
                                       or InvalidOperationException)
            {
                SetStatus($"加载失败：不是合法的 .uith 主题文件（{ex.Message}）。当前编辑内容未改动。", error: true);
            }
        }

        /// <summary>从"内容"区右键打开某个 .uith：载入并应用。</summary>
        public void OpenPath(string path)
        {
            LoadFromPath(path, apply: true, statusPrefix: "已打开");
        }

        /// <summary>自检：直接驱动一次单控件预览渲染，返回是否拿到纹理。</summary>
        internal bool SelfCheckPreview(string type, int width, int height, out string? error,
            out float nonBackgroundRatio)
        {
            XnaColor backdrop = new(12, 13, 18, 255);
            nint id = _controlPreview.Ensure(BuildPreviewNode(type), width, height, backdrop);
            error = _controlPreview.LastError;
            nonBackgroundRatio = id != 0
                ? _controlPreview.MeasureNonBackgroundRatio(backdrop, out _)
                : 0f;
            _controlPreview.SavePreviewPng(
                System.IO.Path.Combine(System.IO.Path.GetTempPath(), "theme_preview_" + type + ".png"));
            return id != 0;
        }

        /// <summary>释放离屏预览资源（纹理 + 桌面）。</summary>
        public void Dispose()
        {
            _controlPreview?.Dispose();
        }

        /// <summary>序列化成字符串用于脏判定（格式不稳定不影响正确性，只用于比较）。</summary>
        private static string SerializeToString(UIThemeData data)
        {
            try
            {
                var serializer = new System.Xml.Serialization.XmlSerializer(typeof(UIThemeData));
                using var writer = new StringWriter();
                serializer.Serialize(writer, data);
                return writer.ToString();
            }
            catch (InvalidOperationException)
            {
                return string.Empty;
            }
        }
    }
}
