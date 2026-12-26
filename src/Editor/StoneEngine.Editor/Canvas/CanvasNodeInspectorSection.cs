using ImGuiNET;
using Microsoft.Xna.Framework;
using StoneEngine.Editor.UI;
using StoneEngine.Editor.UI.PropertyEditors;
using StoneEngine.Nodes;
using StoneEngine.Rendering.Canvas;
using System;

namespace StoneEngine.Editor.CanvasEdit
{
    /// <summary>
    /// 画布节点的检查器区块 = <b>完整的画布编辑面板</b>：摘要 / 工具 / 吸附 / 图层图元列表 / 图元属性 / 引用节点。
    /// <para>
    /// <b>为什么在检查器而不是独立窗口</b>：画布的编辑对象就在视口里，编辑时必须"看着内容改内容"。
    /// 独立窗口把视线拆成两处，而检查器本来就在右侧、与视口并列 ——
    /// 于是形态定为「检查器给控件 + 视口内直接拖」。
    /// </para>
    /// <para>
    /// 窄栏排版约定：数值一律「标签在上 / 控件占满整行」（并排会被裁）；
    /// 动作按钮用等宽按钮组分行；列表行内不放按钮（操作统一在列表下方）。
    /// </para>
    /// </summary>
    public sealed class CanvasNodeInspectorSection : INodeInspectorSection
    {
        private PropertyFieldHost? _propertyFields;
        private string _lastHint = string.Empty;
        private string _status = string.Empty;
        private bool _statusOk = true;

        /// <summary>九宫格自定义切分面板是否打开（独立 window，非 modal）。</summary>
        private bool _nineSliceOpen;
        private string? _nineSliceShapeId;
        private int _nineSliceDragEdge = -1;   // 0 左 1 上 2 右 3 下

        /// <summary>"放弃未保存改动"的两步确认：第一次点击只点亮按钮，4 秒内再点才真丢。</summary>
        private bool _confirmDiscard;
        private double _discardDeadline;

        /// <inheritdoc/>
        public string Title => "矢量内容";

        /// <inheritdoc/>
        public bool Supports(Node node) => node is CanvasNode;

        /// <inheritdoc/>
        public void Draw(EditorApp app, Node node)
        {
            if (node is not CanvasNode canvas) return;

            var session = app.GetOrCreateCanvasSession(canvas.Guid);
            if (_propertyFields == null)
            {
                PropertyDrawerRegistry registry = PropertyDrawerRegistry.CreateDefault();
                registry.Register(new NineSliceCutField());
                registry.Register(new NineSliceCenterField());
                _propertyFields = new PropertyFieldHost(
                    "CanvasInspector",
                    registry,
                    new EditorPropertyEditorServices(app));
            }
            var asset = session.Asset;

            if (asset == null)
            {
                ImGuiNET.ImGui.TextDisabled(string.IsNullOrWhiteSpace(canvas.ShapeAssetName)
                    ? "未绑定矢量内容：在「节点属性 → 矢量内容」里选择资产，或点下面的「新建」"
                    : $"资产《{canvas.ShapeAssetName}》未装载（文件缺失或解析失败，详见日志）");
                if (ImGuiNET.ImGui.Button("新建矢量内容")) app.CreateCanvasAssetFor(canvas.Guid);
                return;
            }

            int shapeCount = 0;
            foreach (var _ in asset.EnumerateAll()) shapeCount++;

            DrawHeader(app, session, asset, canvas, shapeCount);
            DrawActions(app, session, canvas);

            // ★ 顺序按使用频率：操作（保存/导出）→ 添加 → 列表 → 属性 →（低频）吸附 → 引用节点
            //   标题就是折叠头：正文必须包在 if 里，否则"点箭头什么都没收起来"（旧实现的实测反馈）
            if (EditorUiKit.SectionHeader("添加图元"))
            {
                DrawAddShape(session, asset);
                EditorUiKit.SectionEnd(true);
            }

            if (EditorUiKit.SectionHeader("图层与图元", shapeCount))
            {
                DrawLayerAndShapeList(session, asset);
                EditorUiKit.SectionEnd(true);
            }

            if (EditorUiKit.SectionHeader("图元属性"))
            {
                DrawSelectedShapeProperties(app, session);
                EditorUiKit.SectionEnd(true);
            }

            if (EditorUiKit.SectionHeader("吸附", -1, defaultOpen: false))
            {
                DrawSnapSettings(app);
                EditorUiKit.SectionEnd(true);
            }

            if (EditorUiKit.SectionHeader("历史", -1, defaultOpen: false))
            {
                DrawHistory(app);
                EditorUiKit.SectionEnd(true);
            }

            DrawReferencedNodes(app, canvas);

            DrawNineSliceScissorPanel(app, session);

            if (!string.IsNullOrEmpty(_status))
                EditorUiKit.StatusLine(_status, _statusOk);
        }

        // ===== 头部摘要：只读事实 =====
        // 画布空间等可编辑属性一律留在「节点属性」区（同一属性出现两个入口只会两处不同步）。

        private void DrawHeader(EditorApp app, CanvasEditSession session, CanvasShapeAsset asset, CanvasNode canvas, int shapeCount)
        {
            string dirty = session.IsDirty ? "（未保存）" : string.Empty;
            ImGuiNET.ImGui.TextDisabled($"资产：{asset.Name}{dirty}");

            string activeLayer = asset.Layers.Count > 0
                ? asset.Layers[Math.Clamp(session.ActiveLayerIndex, 0, asset.Layers.Count - 1)].Name
                : "-";
            // 工作区域 = 内容包围盒（节点实际占多大）；导出尺寸 = 真正写出的像素尺寸。
            // 两者分开显示：内容尺寸变了但导出没变，就说明差异来自"空内容兜底值"或内边距。
            string content = canvas.TryGetContentBounds(out var bounds) ? $"{bounds.Width:0}×{bounds.Height:0}" : "空";
            var bake = canvas.ActualBakeSize;
            string selection = session.SelectedCount <= 1
                ? string.Empty
                : $" · 已选 {session.SelectedCount}";
            ImGuiNET.ImGui.TextDisabled(
                $"图层 {asset.Layers.Count}（{activeLayer}）· 图元 {shapeCount}{selection} · 内容 {content} · 导出 {bake.X}×{bake.Y}");

            bool editing = app.Scope.MatchesNode(canvas.Guid);
            if (editing)
            {
                if (EditorUiKit.FullWidthButton("退出内容编辑（Esc）"))
                    app.ExitCanvasContent(SceneViewport.CanvasScopeExitReason.Api);
            }
            else
            {
                if (EditorUiKit.FullWidthButton("在视口中编辑内容"))
                {
                    _lastHint = string.Empty;
                    if (!app.EnterCanvasContent(canvas.Guid, out string reason)) _lastHint = reason;
                }
                ImGuiNET.ImGui.TextDisabled("也可双击视口内的画布内容进入");
            }
            if (!string.IsNullOrEmpty(_lastHint))
                ImGuiNET.ImGui.TextDisabled(_lastHint);
        }

        // ===== 操作：主操作唯一 / 次操作成组 / 危险操作隔离 =====

        private void DrawActions(EditorApp app, CanvasEditSession session, CanvasNode canvas)
        {
            if (!EditorUiKit.SectionHeader("操作")) return;

            // 主操作（唯一强调色）：保存。高频、无损。
            // 运行期锁定 .cvsh 保存（磁盘资产）。
            bool canvasSaveLocked = app.IsPlaying;
            if (canvasSaveLocked) ImGuiNET.ImGui.BeginDisabled();
            if (EditorUiKit.PrimaryButton(session.IsDirty ? "保存改动" : "保存"))
            {
                string? error = session.Save();
                _status = error ?? "已保存到 .cvsh";
                _statusOk = error == null;
                _confirmDiscard = false;
            }
            if (canvasSaveLocked) ImGuiNET.ImGui.EndDisabled();

            // 次操作（等宽成组，不抢主按钮注意力）：预览 / 导出 / 取名字
            int action = EditorUiKit.ButtonGroup(new[] { "预览烘焙", "导出 PNG", "复制纹理名" }, 3);
            switch (action)
            {
                case 0:
                    if (app.FindLiveNode(canvas.Guid) is CanvasNode livePreview)
                        app.RequestCanvasBake(livePreview.Canvas, CanvasBakeMode.Preview);
                    _status = "预览中：下一帧烘焙（实底）并打开纹理查看器";
                    _statusOk = true;
                    break;
                case 1:
                    if (app.IsPlaying)
                    {
                        _status = "运行时预览：不导出（会写 Content/Exports）";
                        _statusOk = false;
                        break;
                    }
                    if (app.FindLiveNode(canvas.Guid) is CanvasNode liveExport)
                        app.RequestCanvasBake(liveExport.Canvas, CanvasBakeMode.Export);
                    _status = "导出中：下一帧写入 Content/Exports/（透明底）并注册资产名";
                    _statusOk = true;
                    break;
                case 2:
                    {
                        // 导出产物就是一张纹理：给名字 + 打开查看器，比"替你新建节点"可靠（节点挂载交给用户决定）
                        string exportName = app.CanvasExportAssetName(canvas.Canvas);
                        ImGuiNET.ImGui.SetClipboardText(exportName);
                        _status = $"已复制纹理名：{exportName}（粘到 Sprite / 控件 的纹理属性里即可）";
                        _statusOk = true;
                        break;
                    }
            }

            ImGuiNET.ImGui.TextDisabled("纹理名：" + app.CanvasExportAssetName(canvas.Canvas));
            string? lastExport = app.LastCanvasExportPath;
            if (!string.IsNullOrEmpty(lastExport))
                ImGuiNET.ImGui.TextDisabled("上次导出：" + lastExport);

            // 危险操作：与上面隔开、红色、两步确认（误点一次不会丢改动）
            ImGuiNET.ImGui.Separator();
            if (_confirmDiscard && ImGuiNET.ImGui.GetTime() > _discardDeadline) _confirmDiscard = false;
            if (EditorUiKit.DangerButton(_confirmDiscard ? "确认放弃？再点一次" : "放弃未保存改动"))
            {
                if (_confirmDiscard)
                {
                    session.Discard();
                    _confirmDiscard = false;
                    _status = "已放弃未保存改动（已从 .cvsh 重读）";
                    _statusOk = true;
                }
                else
                {
                    _confirmDiscard = true;
                    _discardDeadline = ImGuiNET.ImGui.GetTime() + 4.0;
                    _status = "再点一次确认放弃（4 秒内有效）";
                    _statusOk = false;
                }
            }
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip("丢弃尚未写回 .cvsh 的改动，不可撤销");

            EditorUiKit.SectionEnd(true);
        }

        // ===== 工具：新增图元 + 图层 =====

        private void DrawAddShape(CanvasEditSession session, CanvasShapeAsset asset)
        {
            // 合并为一个按钮：点开才列种类（13 个按钮平铺会把面板撑爆）
            float width = ImGuiNET.ImGui.GetContentRegionAvail().X;
            if (ImGuiNET.ImGui.Button("＋ 添加图元", new System.Numerics.Vector2(width, 0f)))
                ImGuiNET.ImGui.OpenPopup("canvas_add_shape");

            if (ImGuiNET.ImGui.BeginPopup("canvas_add_shape"))
            {
                for (int i = 0; i < CanvasShapeFactory.Labels.Length; i++)
                {
                    if (ImGuiNET.ImGui.MenuItem(CanvasShapeFactory.Labels[i]))
                        AddShapeAt(session, i, Microsoft.Xna.Framework.Vector2.Zero);
                }
                ImGuiNET.ImGui.EndPopup();
            }
        }

        /// <summary>
        /// 按种类在指定局部位置添加图元（检查器走原点；右键菜单走鼠标位置）。
        /// </summary>
        private void AddShapeAt(CanvasEditSession session, int kind, Microsoft.Xna.Framework.Vector2 center)
        {
            var shape = CanvasShapeFactory.Create(kind, center);
            if (shape == null) return;
            session.AddShape(shape);
            _status = $"已添加 {CanvasShapeFactory.Labels[kind]}";
            _statusOk = true;
        }

        /// <summary>锚点种类开关（写 <see cref="CanvasEdit.CanvasSnapEngine.ActiveAnchors"/>）。</summary>
        private void AnchorToggle(string label, CanvasEdit.CanvasSnapEngine.SnapAnchor kind)
        {
            var descriptor = new PropertyFieldDescriptor
            {
                Key = "canvas.snap.anchor." + kind, Label = label, ValueType = typeof(bool),
                Kind = PropertyFieldKind.Bool,
            };
            var binding = new DelegatePropertyBinding<bool>(
                descriptor,
                () => (CanvasEdit.CanvasSnapEngine.ActiveAnchors & kind) != 0,
                on => CanvasEdit.CanvasSnapEngine.ActiveAnchors = on
                    ? CanvasEdit.CanvasSnapEngine.ActiveAnchors | kind
                    : CanvasEdit.CanvasSnapEngine.ActiveAnchors & ~kind,
                commitPolicy: FieldCommitPolicy.DraftOnly,
                stateTargetKey: "Canvas/Snap/anchor/" + kind);
            _propertyFields!.Draw(binding, new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.TableRowValueOnly,
                InlineCheckboxLabel = label,
                ShowClearButton = false,
                ShowRevertOverrideButton = false,
            });
        }

        private void DrawSnapSettings(EditorApp app)
        {
            var snapDesc = new PropertyFieldDescriptor
            {
                Key = "canvas.snap.enabled", Label = "启用吸附", ValueType = typeof(bool),
                Kind = PropertyFieldKind.Bool,
            };
            var snapBinding = new DelegatePropertyBinding<bool>(
                snapDesc, () => app.Flags.CanvasSnapEnabled,
                v => app.Flags.CanvasSnapEnabled = v,
                commitPolicy: FieldCommitPolicy.DraftOnly,
                stateTargetKey: "Canvas/Snap/enabled");
            _propertyFields!.Draw(snapBinding, new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.TableRowValueOnly,
                InlineCheckboxLabel = "启用吸附",
                ShowClearButton = false, ShowRevertOverrideButton = false,
            });

            DrawFloatRaw("网格步长（0 = 关闭）", () => app.Flags.CanvasGridStep, v => app.Flags.CanvasGridStep = v, 1f, 0f, 256f);
            DrawFloatRaw("吸附阈值（屏幕像素）", () => app.Flags.CanvasSnapThresholdPx, v => app.Flags.CanvasSnapThresholdPx = v, 0.5f, 1f, 64f);

            var anchorDesc = new PropertyFieldDescriptor
            {
                Key = "canvas.snap.anchors", Label = "拖动时显示吸附锚点", ValueType = typeof(bool),
                Kind = PropertyFieldKind.Bool,
            };
            var anchorBinding = new DelegatePropertyBinding<bool>(
                anchorDesc, () => app.Flags.ShowCanvasSnapAnchors,
                v => app.Flags.ShowCanvasSnapAnchors = v,
                commitPolicy: FieldCommitPolicy.DraftOnly,
                stateTargetKey: "Canvas/Snap/anchors");
            _propertyFields!.Draw(anchorBinding, new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.TableRowValueOnly,
                InlineCheckboxLabel = "拖动时显示吸附锚点",
                ShowClearButton = false, ShowRevertOverrideButton = false,
            });

            // 锚点种类收进一个弹窗：6 个复选框平铺会把面板占满，且它们是"一组状态"而非 6 个独立设置
            float anchorWidth = ImGuiNET.ImGui.GetContentRegionAvail().X;
            if (ImGuiNET.ImGui.Button("锚点行为", new System.Numerics.Vector2(anchorWidth, 0f)))
                ImGuiNET.ImGui.OpenPopup("canvas_anchor_behavior");
            if (ImGuiNET.ImGui.BeginPopup("canvas_anchor_behavior"))
            {
                ImGuiNET.ImGui.TextDisabled("哪些锚点参与吸附 / 显示");
                AnchorToggle("四角", CanvasEdit.CanvasSnapEngine.SnapAnchor.Corners);
                AnchorToggle("四边中点", CanvasEdit.CanvasSnapEngine.SnapAnchor.EdgeMidpoints);
                AnchorToggle("中心（含圆心）", CanvasEdit.CanvasSnapEngine.SnapAnchor.Center);
                AnchorToggle("端点", CanvasEdit.CanvasSnapEngine.SnapAnchor.Endpoints);
                AnchorToggle("顶点", CanvasEdit.CanvasSnapEngine.SnapAnchor.Vertices);
                AnchorToggle("线段中点", CanvasEdit.CanvasSnapEngine.SnapAnchor.SegmentMidpoints);
                ImGuiNET.ImGui.EndPopup();
            }
        }

        // ===== 图层与图元列表 =====

        /// <summary>列表里正在被拖拽的图元 Id（拖拽排序用；同一时刻只有一个）。</summary>
        private static string? _dragShapeId;

        private void DrawLayerAndShapeList(CanvasEditSession session, CanvasShapeAsset asset)
        {
            for (int li = 0; li < asset.Layers.Count; li++)
            {
                CanvasShapeLayer layer = asset.Layers[li];
                ImGuiNET.ImGui.PushID("imp_layer_" + li);

                bool isActive = session.ActiveLayerIndex == li;
                string header = $"图层 {li + 1} · {layer.Name}    {layer.Shapes.Count} 个图元"
                    + (layer.Visible ? string.Empty : "（已隐藏）");

                ImGuiTreeNodeFlags flags = ImGuiTreeNodeFlags.OpenOnArrow
                    | ImGuiTreeNodeFlags.DefaultOpen
                    | ImGuiTreeNodeFlags.SpanAvailWidth;
                if (isActive) flags |= ImGuiTreeNodeFlags.Selected;

                bool open = ImGuiNET.ImGui.TreeNodeEx(header, flags);
                if (ImGuiNET.ImGui.IsItemClicked(ImGuiNET.ImGuiMouseButton.Left) && !isActive)
                    session.ActiveLayerIndex = li;
                if (ImGuiNET.ImGui.IsItemHovered())
                    ImGuiNET.ImGui.SetTooltip(isActive ? "当前编辑图层：新增图元落到这里" : "点击设为当前编辑图层");

                if (open)
                {
                    bool visible = layer.Visible;
                    if (ImGuiNET.ImGui.Checkbox("可见", ref visible))
                    {
                        int target = li;
                        bool next = visible;
                        session.CommitEdit("切换图层可见", () => asset.Layers[target].Visible = next);
                    }
                    ImGuiNET.ImGui.SameLine();
                    bool locked = layer.Locked;
                    if (ImGuiNET.ImGui.Checkbox("锁定", ref locked))
                    {
                        int target = li;
                        bool next = locked;
                        session.CommitEdit("切换图层锁定", () => asset.Layers[target].Locked = next);
                    }

                    if (layer.Shapes.Count == 0) ImGuiNET.ImGui.TextDisabled("（空图层）");

                    // ★ 编组聚合：按"首个成员出现的位置"把整组作为一棵子树输出，
                    //   组内成员不再在平铺列表里重复出现（否则同一个图元会显示两次）。
                    var emittedGroups = new HashSet<string>(StringComparer.Ordinal);
                    for (int si = 0; si < layer.Shapes.Count; si++)
                    {
                        CanvasShape shape = layer.Shapes[si];
                        string? groupId = shape.GroupId;
                        if (string.IsNullOrEmpty(groupId))
                        {
                            DrawShapeRow(session, shape, si, li);
                            continue;
                        }
                        if (!emittedGroups.Add(groupId!)) continue;
                        DrawGroupNode(session, layer, li, groupId!, si);
                    }

                    ImGuiNET.ImGui.TreePop();
                }

                ImGuiNET.ImGui.PopID();
                if (li < asset.Layers.Count - 1) ImGuiNET.ImGui.Separator();
            }

            ImGuiNET.ImGui.Separator();
            float layerBtnWidth = ImGuiNET.ImGui.GetContentRegionAvail().X;
            if (ImGuiNET.ImGui.Button("＋ 图层", new System.Numerics.Vector2(layerBtnWidth, 0f)))
                session.AddLayer($"Layer{asset.Layers.Count}");

            bool hasSelection = session.SelectedShape != null;
            if (!hasSelection) ImGuiNET.ImGui.BeginDisabled();
            int op = EditorUiKit.ButtonGroup(new[] { "上移", "下移", "删除", "复制" }, 3);
            if (!hasSelection) ImGuiNET.ImGui.EndDisabled();

            switch (op)
            {
                case 0: session.MoveShape(session.SelectedShapeId, -1); break;
                case 1: session.MoveShape(session.SelectedShapeId, +1); break;
                case 2: session.RemoveSelectedShapes(); break;
                case 3: session.DuplicateSelection(); break;
            }

            bool multi = session.SelectedCount > 0;
            bool canGroup = session.SelectedCount > 1;
            if (!multi) ImGuiNET.ImGui.BeginDisabled();
            int batchOp = EditorUiKit.ButtonGroup(new[] { "粘贴", "编组", "解组", "隐藏", "锁定" }, 3);
            if (!multi) ImGuiNET.ImGui.EndDisabled();

            switch (batchOp)
            {
                case 0: session.PasteClipboard(); break;
                case 1: if (canGroup) session.GroupSelected(); break;
                case 2: session.UngroupSelected(); break;
                case 3: session.SetSelectedVisible(false); break;
                case 4: session.SetSelectedLocked(true); break;
            }
        }

        /// <summary>
        /// 编组节点：折叠/展开 + 添删成员 + 组内成员列表（成员行同样支持拖拽排序）。
        /// </summary>
        private void DrawGroupNode(CanvasEditSession session, CanvasShapeLayer layer, int layerIndex,
            string groupId, int firstIndex)
        {
            var members = new List<CanvasShape>();
            foreach (CanvasShape shape in layer.Shapes)
            {
                if (string.Equals(shape.GroupId, groupId, StringComparison.Ordinal)) members.Add(shape);
            }
            if (members.Count == 0) return;

            bool anySelected = false;
            foreach (CanvasShape m in members)
            {
                if (session.SelectedShapeIds.Contains(m.Id)) { anySelected = true; break; }
            }

            ImGuiNET.ImGui.PushID("grp_" + groupId);
            ImGuiTreeNodeFlags flags = ImGuiTreeNodeFlags.OpenOnArrow
                | ImGuiTreeNodeFlags.DefaultOpen
                | ImGuiTreeNodeFlags.SpanAvailWidth;
            if (anySelected) flags |= ImGuiTreeNodeFlags.Selected;

            bool open = ImGuiNET.ImGui.TreeNodeEx($"组 {ShortGroupId(groupId)} · {members.Count} 个图元", flags);
            // 点组标题 = **始终**重新选中整组（不再依赖 anySelected：
            // 退出再进入内容编辑后选中集可能残留/失效，加判断会导致"点不动"——实测反馈）。
            if (ImGuiNET.ImGui.IsItemClicked(ImGuiNET.ImGuiMouseButton.Left))
                session.SelectGroupOf(members[0].Id);
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip("编组：点标题选中全组；展开后可增删成员、拖动成员调整顺序");

            if (open)
            {
                if (ImGuiNET.ImGui.SmallButton("选中整组")) session.SelectGroupOf(members[0].Id);
                ImGuiNET.ImGui.SameLine();
                if (ImGuiNET.ImGui.SmallButton("加入选中"))
                {
                    // 把当前选中的"非本组成员"并进来（一次撤销单元）
                    var ids = new List<string>(session.SelectedShapeIds);
                    session.CommitEdit("编组加入成员", () =>
                    {
                        foreach (CanvasShape shape in layer.Shapes)
                        {
                            if (ids.Contains(shape.Id)) shape.GroupId = groupId;
                        }
                    });
                }
                ImGuiNET.ImGui.SameLine();
                if (ImGuiNET.ImGui.SmallButton("移出选中"))
                {
                    var ids = new List<string>(session.SelectedShapeIds);
                    session.CommitEdit("编组移出成员", () =>
                    {
                        foreach (CanvasShape shape in layer.Shapes)
                        {
                            if (string.Equals(shape.GroupId, groupId, StringComparison.Ordinal) && ids.Contains(shape.Id))
                                shape.GroupId = null;
                        }
                    });
                }
                ImGuiNET.ImGui.SameLine();
                if (ImGuiNET.ImGui.SmallButton("解组"))
                {
                    session.CommitEdit("解组", () =>
                    {
                        foreach (CanvasShape shape in layer.Shapes)
                        {
                            if (string.Equals(shape.GroupId, groupId, StringComparison.Ordinal)) shape.GroupId = null;
                        }
                    });
                }

                for (int si = 0; si < layer.Shapes.Count; si++)
                {
                    CanvasShape shape = layer.Shapes[si];
                    if (!string.Equals(shape.GroupId, groupId, StringComparison.Ordinal)) continue;
                    DrawShapeRow(session, shape, si, layerIndex);
                }

                ImGuiNET.ImGui.TreePop();
            }
            ImGuiNET.ImGui.PopID();
        }

        /// <summary>组 Id 的短显示（前 4 位，够区分且不占宽度）。</summary>
        private static string ShortGroupId(string groupId)
            => groupId.Length <= 4 ? groupId : groupId.Substring(0, 4);

        /// <summary>
        /// 单条图元行：点击选中（Ctrl/Shift 加选）、可拖动排序（放到目标行 = 插到它前面）。
        /// </summary>
        private void DrawShapeRow(CanvasEditSession session, CanvasShape shape, int index, int layerIndex)
        {
            ImGuiNET.ImGui.PushID(shape.Id);

            bool selected = session.SelectedShapeIds.Contains(shape.Id);
            string title = $"{index + 1}. {KindLabel(shape)}  {shape.Name}".TrimEnd();
            if (EditorUiKit.ListRow(title, ShapeSummary(shape), selected, ShapeTooltip(shape)))
            {
                if (ImGuiNET.ImGui.GetIO().KeyCtrl || ImGuiNET.ImGui.GetIO().KeyShift) session.ToggleSelect(shape.Id);
                else session.SelectOnly(shape.Id);
            }

            // 拖拽排序：拖动源只带"当前图元 Id"，落点接受后按目标索引插入（一次撤销单元）
            if (ImGuiNET.ImGui.BeginDragDropSource())
            {
                _dragShapeId = shape.Id;
                ImGuiNET.ImGui.SetDragDropPayload("CANVAS_SHAPE", IntPtr.Zero, 0);
                ImGuiNET.ImGui.TextUnformatted(title);
                ImGuiNET.ImGui.EndDragDropSource();
            }
            if (ImGuiNET.ImGui.BeginDragDropTarget())
            {
                // AcceptDragDropPayload 在本绑定里返回裸指针 ⇒ 局部 unsafe 块里判空
                bool accepted;
                unsafe
                {
                    ImGuiPayload* payload = ImGuiNET.ImGui.AcceptDragDropPayload("CANVAS_SHAPE");
                    accepted = payload != null;
                }
                if (accepted && !string.IsNullOrEmpty(_dragShapeId)
                    && !string.Equals(_dragShapeId, shape.Id, StringComparison.Ordinal))
                {
                    session.ReorderShape(_dragShapeId, layerIndex, index);
                    _dragShapeId = null;
                }
                ImGuiNET.ImGui.EndDragDropTarget();
            }

            ImGuiNET.ImGui.PopID();
        }

        // ===== 选中图元属性 =====

        /// <summary>
        /// 历史面板：最近 N 条撤销命令（栈顶 = 下一次 Undo 会撤掉的那条）。
        /// <para>
        /// 点击某条 = **连续 Undo 到该条之后**（不做索引跳转：命令栈语义就是逐条回退，
        /// 跳转会绕过中间命令的副作用）。
        /// </para>
        /// </summary>
        private static void DrawHistory(EditorApp app)
        {
            List<string> undo = app.Commands.UndoLabels;
            List<string> redo = app.Commands.RedoLabels;

            if (undo.Count == 0 && redo.Count == 0)
            {
                ImGuiNET.ImGui.TextDisabled("（无可撤销操作）");
                return;
            }

            ImGuiNET.ImGui.TextDisabled($"可撤销 {undo.Count} 条（点条目 = 连续撤销）");
            const int maxRows = 8;
            int shown = Math.Min(maxRows, undo.Count);
            for (int i = 0; i < shown; i++)
            {
                if (ImGuiNET.ImGui.Selectable($"{i + 1}. {undo[i]}##canvas_hist_{i}"))
                {
                    for (int k = 0; k <= i; k++) app.Commands.Undo();
                    break;
                }
            }
            if (undo.Count > maxRows)
                ImGuiNET.ImGui.TextDisabled($"… 还有 {undo.Count - maxRows} 条更早的操作");

            if (redo.Count > 0)
            {
                ImGuiNET.ImGui.TextDisabled($"可重做 {redo.Count} 条");
                if (ImGuiNET.ImGui.SmallButton($"重做：{redo[0]}")) app.Commands.Redo();
            }
        }

        private void DrawSelectedShapeProperties(EditorApp app, CanvasEditSession session)
        {
            var shape = session.SelectedShape;
            if (shape == null)
            {
                ImGuiNET.ImGui.TextDisabled("在「图层与图元」里选一个图元，或用上方按钮添加。");
                return;
            }

            ImGuiNET.ImGui.PushID("imp_prop_" + shape.Id);

            // 顶点编辑提示（只在支持的类型上出现：折线 / 多边形 / 曲线）
            if (CanvasVertexEdit.Supports(shape))
                ImGuiNET.ImGui.TextDisabled("顶点：双击边=插入，Alt+点顶点=删除，拖顶点=移动");

            var nameDesc = new PropertyFieldDescriptor
            {
                Key = "canvas.name", Label = "名称", ValueType = typeof(string),
                Kind = PropertyFieldKind.String, MaxLength = 64,
            };
            var nameBinding = new CanvasPropertyBinding<string>(
                session, nameDesc, () => shape.Name ?? string.Empty, v => shape.Name = v);
            _propertyFields!.Draw(nameBinding, new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.MutedStacked,
                MaxLengthOverride = 64,
                ShowClearButton = false, ShowRevertOverrideButton = false,
            });

            var visibleDesc = new PropertyFieldDescriptor
            {
                Key = "canvas.visible", Label = "可见", ValueType = typeof(bool),
                Kind = PropertyFieldKind.Bool,
            };
            var visibleBinding = new CanvasCommitBinding<bool>(
                session, visibleDesc, () => shape.Visible, v => shape.Visible = v, "切换可见");
            _propertyFields!.Draw(visibleBinding, new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.InspectorStacked,
                InlineCheckboxLabel = "可见",
                ShowClearButton = false, ShowRevertOverrideButton = false,
            });

            var colorDesc = new PropertyFieldDescriptor
            {
                Key = "canvas.color", Label = "颜色",
                ValueType = typeof(Microsoft.Xna.Framework.Color), Kind = PropertyFieldKind.Color,
            };
            var colorBinding = new CanvasPropertyBinding<Microsoft.Xna.Framework.Color>(
                session, colorDesc, () => shape.Color, v => shape.Color = v);
            _propertyFields!.Draw(colorBinding, new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.InspectorStacked,
                ColorLayout = ColorRowLayout.SwatchPopupRow,
                ResetValue = Microsoft.Xna.Framework.Color.White,
                ShowClearButton = false, ShowRevertOverrideButton = false,
            });

            DrawGeometry(app, session, shape);
            DrawStyle(session, shape);
            DrawRotation(session, shape);

            if (shape is CanvasTextCommand text)
            {
                ImGuiNET.ImGui.SeparatorText("文本");
                var contentDesc = new PropertyFieldDescriptor
                {
                    Key = "canvas.text", Label = "内容", ValueType = typeof(string),
                    Kind = PropertyFieldKind.String, MaxLength = 256,
                };
                var contentBinding = new CanvasPropertyBinding<string>(
                    session, contentDesc, () => text.Text ?? string.Empty, v => text.Text = v);
                _propertyFields!.Draw(contentBinding, new PropertyFieldOptions
                {
                    RowStyle = FieldRowStyle.MutedStacked,
                    MaxLengthOverride = 256,
                    ShowClearButton = false, ShowRevertOverrideButton = false,
                });
                DrawFloat(session, "字号", () => text.FontSize, v => text.FontSize = v, 0.5f, 512f);
            }

            ImGuiNET.ImGui.PopID();
        }

        private void DrawGeometry(EditorApp app, CanvasEditSession session, CanvasShape shape)
        {
            ImGuiNET.ImGui.SeparatorText("几何");

            switch (shape)
            {
                case CanvasLineCommand line:
                    DrawVector(session, "起点", () => line.Start, v => line.Start = v);
                    DrawVector(session, "终点", () => line.End, v => line.End = v);
                    ImGuiNET.ImGui.TextDisabled($"长度 {Vector2.Distance(line.Start, line.End):0.##}");
                    break;

                case CanvasRectangleCommand rect:
                    DrawRect(session, () => rect.Rect, v => rect.Rect = v);
                    break;

                case CanvasRoundedRectangleCommand rounded:
                    DrawRect(session, () => rounded.Rect, v => rounded.Rect = v);
                    DrawFloat(session, "圆角半径", () => rounded.CornerRadius, v => rounded.CornerRadius = v, 0.5f, 4096f);
                    break;

                case CanvasCircleCommand circle:
                    DrawVector(session, "圆心", () => circle.Center, v => circle.Center = v);
                    DrawFloat(session, "半径", () => circle.Radius, v => circle.Radius = v, 0.5f, 100000f);
                    break;

                case CanvasEllipseCommand ellipse:
                    DrawVector(session, "圆心", () => ellipse.Center, v => ellipse.Center = v);
                    DrawFloat(session, "半轴 X", () => ellipse.RadiusX, v => ellipse.RadiusX = v, 0.5f, 100000f);
                    DrawFloat(session, "半轴 Y", () => ellipse.RadiusY, v => ellipse.RadiusY = v, 0.5f, 100000f);
                    break;

                case CanvasArcCommand arc:
                    DrawVector(session, "弧心", () => arc.Center, v => arc.Center = v);
                    DrawFloat(session, "半轴 X", () => arc.Radius.X, v => arc.Radius = new Vector2(v, arc.Radius.Y), 0.5f, 100000f);
                    DrawFloat(session, "半轴 Y", () => arc.Radius.Y, v => arc.Radius = new Vector2(arc.Radius.X, v), 0.5f, 100000f);
                    DrawFloat(session, "起始角", () => arc.StartAngle, v => arc.StartAngle = v, 1f, 360f);
                    DrawFloat(session, "扫掠角", () => arc.SweepAngle, v => arc.SweepAngle = v, 1f, 360f);
                    break;

                case CanvasTextCommand text:
                    DrawVector(session, "位置", () => text.Position, v => text.Position = v);
                    break;

                case CanvasCurveCommand curve:
                    ImGuiNET.ImGui.TextDisabled($"途经点 {curve.Points.Length} 个（视口内拖顶点）");
                    DrawFloat(session, "张力", () => curve.Tension, v => curve.Tension = v, 0.01f, 1f);
                    break;

                case CanvasPolylineCommand polyline:
                    ImGuiNET.ImGui.TextDisabled($"顶点 {polyline.Points.Length} 个（视口内拖顶点）");
                    break;

                case CanvasPolygonCommand polygon:
                    ImGuiNET.ImGui.TextDisabled($"顶点 {polygon.Points.Length} 个（视口内拖顶点）");
                    break;

                case CanvasBezierCommand bezier:
                    ImGuiNET.ImGui.TextDisabled($"控制点 {bezier.ControlPoints?.Length ?? 0} 个（视口内拖控制点）");
                    break;

                case CanvasSectorCommand sector:
                    DrawVector(session, "圆心", () => sector.Center, v => sector.Center = v);
                    DrawFloat(session, "半径", () => sector.Radius, v => sector.Radius = v, 0.5f, 100000f);
                    DrawFloat(session, "内半径（0 = 实心）", () => sector.InnerRadius, v => sector.InnerRadius = v, 0.5f, 100000f);
                    DrawFloat(session, "起始角", () => sector.StartAngle, v => sector.StartAngle = v, 1f, 360f);
                    DrawFloat(session, "扫掠角", () => sector.SweepAngle, v => sector.SweepAngle = v, 1f, 360f);
                    break;

                case CanvasImageCommand image:
                    DrawTexturePicker(app, session, image);
                    DrawRect(session, () => image.Destination, v => image.Destination = v);
                    {
                        var flipHDesc = new PropertyFieldDescriptor
                        {
                            Key = "canvas.flipH", Label = "水平翻转", ValueType = typeof(bool),
                            Kind = PropertyFieldKind.Bool,
                        };
                        var flipHBinding = new CanvasCommitBinding<bool>(
                            session, flipHDesc,
                            () => (image.Effects & Microsoft.Xna.Framework.Graphics.SpriteEffects.FlipHorizontally) != 0,
                            v => SetFlipH(image, v), "水平翻转");
                        _propertyFields!.Draw(flipHBinding, new PropertyFieldOptions
                        {
                            RowStyle = FieldRowStyle.InspectorStacked,
                            InlineCheckboxLabel = "水平翻转",
                            ShowClearButton = false, ShowRevertOverrideButton = false,
                        });
                        var flipVDesc = new PropertyFieldDescriptor
                        {
                            Key = "canvas.flipV", Label = "垂直翻转", ValueType = typeof(bool),
                            Kind = PropertyFieldKind.Bool,
                        };
                        var flipVBinding = new CanvasCommitBinding<bool>(
                            session, flipVDesc,
                            () => (image.Effects & Microsoft.Xna.Framework.Graphics.SpriteEffects.FlipVertically) != 0,
                            v => SetFlipV(image, v), "垂直翻转");
                        _propertyFields!.Draw(flipVBinding, new PropertyFieldOptions
                        {
                            RowStyle = FieldRowStyle.InspectorStacked,
                            InlineCheckboxLabel = "垂直翻转",
                            ShowClearButton = false, ShowRevertOverrideButton = false,
                        });
                    }
                    // 九宫格放在最后：它是"纹理怎么切"，不是旋转/翻转这类纹理自身变换
                    DrawNineSliceRule(app, session, image);
                    break;
            }
        }

        /// <summary>
        /// 图元旋转（绕<b>自身包围盒中心</b>）：滑杆 + 数值，-180..180 度。
        /// 归一化到 (-180,180] 避免"361 度"这种等价但难看的值。
        /// </summary>
        private void DrawRotation(CanvasEditSession session, CanvasShape shape)
        {
            ImGuiNET.ImGui.SeparatorText("旋转");

            // 旋转属性控件（滑杆）+ 关联功能按钮「归零」：按钮按规则贴右侧、占整行 25%
            float rowWidth = ImGuiNET.ImGui.GetContentRegionAvail().X;
            float sliderWidth = MathF.Max(80f, rowWidth * 0.72f);
            var rotationDesc = new PropertyFieldDescriptor
            {
                Key = "canvas.rotation", Label = "旋转", ValueType = typeof(float),
                Kind = PropertyFieldKind.Float, Min = -180, Max = 180, Step = 1,
            };
            var rotationBinding = new CanvasPropertyBinding<float>(
                session, rotationDesc, () => shape.Rotation, v => shape.Rotation = NormalizeAngle(v));
            _propertyFields!.DrawValueOnly(rotationBinding, new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.TableRowValueOnly,
                ExplicitControlWidth = sliderWidth,
                NumericMode = NumericFieldMode.Slider,
                FormatOverride = "%.1f°",
                ShowClearButton = false, ShowRevertOverrideButton = false,
            });

            if (EditorUiKit.PropertyAction("归零", rowWidth))
                session.CommitProperty("旋转归零", s => s.Rotation = 0f);

            ImGuiNET.ImGui.TextDisabled($"中心 ({shape.RotationCenter.X:0.#},{shape.RotationCenter.Y:0.#}) · 顺时针为正 · 也可拖视口旋转手柄");
        }

        /// <summary>角度归一化到 (-180, 180]。</summary>
        private static float NormalizeAngle(float degrees)
        {
            if (!float.IsFinite(degrees)) return 0f;
            float d = degrees % 360f;
            if (d > 180f) d -= 360f;
            if (d <= -180f) d += 360f;
            return d;
        }

        private void DrawStyle(CanvasEditSession session, CanvasShape shape)
        {
            ImGuiNET.ImGui.SeparatorText("样式");

            switch (shape)
            {
                case CanvasLineCommand line:
                    DrawFloat(session, "线宽", () => line.Thickness, v => line.Thickness = v, 0.1f, 64f);
                    break;
                case CanvasRectangleCommand rect:
                    ToggleFill(session, rect.Filled, v => rect.Filled = v);
                    DrawFloat(session, "线宽", () => rect.Thickness, v => rect.Thickness = v, 0.1f, 64f);
                    break;
                case CanvasRoundedRectangleCommand rounded:
                    ToggleFill(session, rounded.Filled, v => rounded.Filled = v);
                    DrawFloat(session, "线宽", () => rounded.Thickness, v => rounded.Thickness = v, 0.1f, 64f);
                    break;
                case CanvasCircleCommand circle:
                    ToggleFill(session, circle.Filled, v => circle.Filled = v);
                    DrawFloat(session, "线宽", () => circle.Thickness, v => circle.Thickness = v, 0.1f, 64f);
                    break;
                case CanvasEllipseCommand ellipse:
                    ToggleFill(session, ellipse.Filled, v => ellipse.Filled = v);
                    DrawFloat(session, "线宽", () => ellipse.Thickness, v => ellipse.Thickness = v, 0.1f, 64f);
                    break;
                case CanvasCurveCommand curve:
                    DrawFloat(session, "线宽", () => curve.Thickness, v => curve.Thickness = v, 0.1f, 64f);
                    break;
                case CanvasArcCommand arc:
                    DrawFloat(session, "线宽", () => arc.Thickness, v => arc.Thickness = v, 0.1f, 64f);
                    break;
                case CanvasBezierCommand bezier:
                    DrawFloat(session, "线宽", () => bezier.Thickness, v => bezier.Thickness = v, 0.1f, 64f);
                    break;
                case CanvasSectorCommand sector:
                    ToggleFill(session, sector.Filled, v => sector.Filled = v);
                    DrawFloat(session, "线宽", () => sector.Thickness, v => sector.Thickness = v, 0.1f, 64f);
                    break;
                case CanvasPolylineCommand polyline:
                    DrawFloat(session, "线宽", () => polyline.Thickness, v => polyline.Thickness = v, 0.1f, 64f);
                    break;
                case CanvasPolygonCommand polygon:
                    ToggleFill(session, polygon.Filled, v => polygon.Filled = v);
                    DrawFloat(session, "线宽", () => polygon.Thickness, v => polygon.Thickness = v, 0.1f, 64f);
                    break;
                default:
                    ImGuiNET.ImGui.TextDisabled("（该图元无样式项）");
                    break;
            }
        }

        // ===== 引用节点 =====

        private void DrawReferencedNodes(EditorApp app, CanvasNode live)
        {
            var referenced = live.EnumerateReferencedNodes().ToList();
            if (referenced.Count == 0) return;

            if (!EditorUiKit.SectionHeader("引用节点（只读）", referenced.Count)) return;

            foreach (var child in referenced)
            {
                bool isSprite = child.GetComponent<StoneEngine.Rendering.Sprites.Sprite>() != null;
                string kind = isSprite ? "Sprite" : "Text";
                if (EditorUiKit.ListRow($"{kind}  {child.Name}", string.Empty, false,
                        "引用节点走自己的渲染器：在层级面板编辑；不写入 .cvsh"))
                {
                    app.SelectNode(child.Guid);
                }
            }

            if (ImGuiNET.ImGui.Button("对齐到画布之后"))
            {
                int count = live.AlignReferencedNodeOrdering();
                _status = $"已把 {count} 个引用节点排到画布之后";
                _statusOk = true;
            }
            EditorUiKit.SectionEnd(true);
        }

        // ===== 小工具 =====

        /// <summary>窄栏数值控件（Canvas）：标签在上、控件占满整行；MutedStacked 行+PreviewThenPush 手势括号。</summary>
        private void DrawFloat(CanvasEditSession session, string label,
            Func<float> get, Action<float> set, float step, float max)
        {
            var descriptor = new PropertyFieldDescriptor
            {
                Key = "canvas." + label,
                Label = label,
                ValueType = typeof(float),
                Kind = PropertyFieldKind.Float,
                Min = -max,
                Max = max,
                Step = step,
            };
            var binding = new CanvasPropertyBinding<float>(session, descriptor, get, set);
            _propertyFields!.Draw(binding, new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.MutedStacked,
                NumericMode = NumericFieldMode.Drag,
                NumericStepOverride = step,
                FormatOverride = "%.3f",
                ShowBoolYesNoSuffix = false,
                ShowClearButton = false,
                ShowRevertOverrideButton = false,
            });
        }

        /// <summary>无会话的简单数值控件（吸附参数用）。</summary>
        private void DrawFloatRaw(string label, Func<float> get, Action<float> set,
            float step, float min, float max)
        {
            var descriptor = new PropertyFieldDescriptor
            {
                Key = "canvas.snap." + label, Label = label, ValueType = typeof(float),
                Kind = PropertyFieldKind.Float, Min = min, Max = max, Step = step,
            };
            var binding = new DelegatePropertyBinding<float>(
                descriptor, get, set, commitPolicy: FieldCommitPolicy.DraftOnly,
                stateTargetKey: "Canvas/Snap/" + label);
            _propertyFields!.Draw(binding, new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.MutedStacked,
                ExplicitControlWidth = -1f,
                NumericStepOverride = step,
                FormatOverride = "%.3f",
                ShowClearButton = false, ShowRevertOverrideButton = false,
            });
        }

        private void DrawVector(CanvasEditSession session, string label,
            Func<Vector2> get, Action<Vector2> set)
        {
            var descriptor = new PropertyFieldDescriptor
            {
                Key = "canvas." + label,
                Label = label,
                ValueType = typeof(Vector2),
                Kind = PropertyFieldKind.Vector2,
                Min = 0,
                Max = 0,
            };
            var binding = new CanvasPropertyBinding<Vector2>(session, descriptor, get, set);
            _propertyFields!.DrawValueOnly(binding, new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.InspectorStacked,
                ExplicitControlWidth = -1f,
                VectorLayout = VectorRowLayout.LabeledAboveComponents,
                VectorStepOverride = 0.5,
                VectorFormatOverride = "%.3f",
                ShowClearButton = false,
                ShowRevertOverrideButton = false,
            });
        }

        /// <summary>矩形四值（X/Y/宽/高），浮点 RectangleF；宽高沿用 [0,100000] 夹取。</summary>
        private void DrawRect(CanvasEditSession session,
            Func<StoneEngine.Core.RectangleF> get, Action<StoneEngine.Core.RectangleF> set)
        {
            var descriptor = new PropertyFieldDescriptor
            {
                Key = "canvas.rect",
                Label = string.Empty,
                ValueType = typeof(StoneEngine.Core.RectangleF),
                Kind = PropertyFieldKind.Rectangle,
                Min = 0,
                Max = 0,
            };
            var binding = new CanvasPropertyBinding<StoneEngine.Core.RectangleF>(session, descriptor, get, set);
            _propertyFields!.DrawValueOnly(binding, new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.InspectorStacked,
                ExplicitControlWidth = -1f,
                VectorLayout = VectorRowLayout.LabeledAboveComponents,
                ComponentLabelsOverride = new[] { "X", "Y", "宽", "高" },
                ComponentRanges = new Dictionary<int, (double Min, double Max)>
                {
                    [2] = (0d, 100000d),
                    [3] = (0d, 100000d),
                },
                VectorStepOverride = 0.5,
                VectorFormatOverride = "%.3f",
                ShowClearButton = false,
                ShowRevertOverrideButton = false,
            });
        }

        private void ToggleFill(CanvasEditSession session, bool current, Action<bool> set)
        {
            var descriptor = new PropertyFieldDescriptor
            {
                Key = "canvas.fill", Label = "填充", ValueType = typeof(bool),
                Kind = PropertyFieldKind.Bool,
            };
            var binding = new CanvasCommitBinding<bool>(session, descriptor, () => current, set, "切换填充");
            _propertyFields!.Draw(binding, new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.InspectorStacked,
                InlineCheckboxLabel = "填充",
                ShowClearButton = false, ShowRevertOverrideButton = false,
            });
        }

        /// <summary>
        /// 九宫格自定义切分面板：在纹理预览上**直接拖四条分割线**，或手输像素。
        /// <para>
        /// 独立 window（非 modal）——符合项目铁律：不锁 ImGui 输入，拖线时仍能看视口里的实时效果。
        /// 四边宽度以<b>源纹理像素</b>计，钳制保证 left+right ≤ 宽-1、top+bottom ≤ 高-1。
        /// </para>
        /// </summary>
        private void DrawNineSliceScissorPanel(EditorApp app, CanvasEditSession session)
        {
            if (!_nineSliceOpen) return;

            var image = session.Asset?.FindShape(_nineSliceShapeId) as CanvasImageCommand;
            if (session == null || image == null)
            {
                _nineSliceOpen = false;
                return;
            }

            // ★ 内联在检查器里，不开独立 window：
            //   ① 独立 window 从"检查器的 child 内部"Begin/End 会触发 ImGui 的 Missing EndChild 断言（实测崩溃）；
            //   ② 浮窗盖在视口上时，画布输入层拿不到"被 UI 挡住"的信号，会穿透去编辑图元。
            ImGuiNET.ImGui.SeparatorText("九宫格切分");
            if (ImGuiNET.ImGui.Button("关闭切分面板##nine_close")) _nineSliceOpen = false;
            ImGuiNET.ImGui.SameLine();
            ImGuiNET.ImGui.TextDisabled(string.IsNullOrEmpty(image.TextureName) ? "（无纹理）" : image.TextureName!);

            var nine = image.NineSlice;
            int texW = image.Texture?.Width ?? Math.Max(1, (int)MathF.Round(image.Destination.Width));
            int texH = image.Texture?.Height ?? Math.Max(1, (int)MathF.Round(image.Destination.Height));
            ImGuiNET.ImGui.TextDisabled($"源纹理 {texW}×{texH} px（分割线宽以源像素计）");

            // —— 预览 + 拖线 ——
            float maxW = MathF.Max(120f, ImGuiNET.ImGui.GetContentRegionAvail().X);
            float scale = MathF.Min(1f, MathF.Min(maxW / texW, 260f / texH));
            var size = new System.Numerics.Vector2(texW * scale, texH * scale);
            System.Numerics.Vector2 origin = ImGuiNET.ImGui.GetCursorScreenPos();
            ImGuiNET.ImGui.InvisibleButton("##nine_preview", size);
            bool active = ImGuiNET.ImGui.IsItemActive();
            bool hovered = ImGuiNET.ImGui.IsItemHovered();

            var dl = ImGuiNET.ImGui.GetWindowDrawList();
            nint handle = app.GetTextureHandle(image.TextureName);
            if (handle != 0)
                dl.AddImage(handle, origin, origin + size, System.Numerics.Vector2.Zero, System.Numerics.Vector2.One);
            else
                dl.AddRectFilled(origin, origin + size, 0xFF202020);

            float L = nine.Left * scale, T = nine.Top * scale;
            float R = (texW - nine.Right) * scale, B = (texH - nine.Bottom) * scale;
            uint lineColor = 0xFFFF9A40;   // 橙
            dl.AddRect(origin, origin + size, 0xFF808080);
            dl.AddLine(origin + new System.Numerics.Vector2(L, 0), origin + new System.Numerics.Vector2(L, size.Y), lineColor, 1.5f);
            dl.AddLine(origin + new System.Numerics.Vector2(R, 0), origin + new System.Numerics.Vector2(R, size.Y), lineColor, 1.5f);
            dl.AddLine(origin + new System.Numerics.Vector2(0, T), origin + new System.Numerics.Vector2(size.X, T), lineColor, 1.5f);
            dl.AddLine(origin + new System.Numerics.Vector2(0, B), origin + new System.Numerics.Vector2(size.X, B), lineColor, 1.5f);

            if (hovered || active)
            {
                System.Numerics.Vector2 m = ImGuiNET.ImGui.GetMousePos() - origin;
                if (ImGuiNET.ImGui.IsMouseClicked(ImGuiNET.ImGuiMouseButton.Left))
                {
                    float dL = MathF.Abs(m.X - L), dR = MathF.Abs(m.X - R);
                    float dT = MathF.Abs(m.Y - T), dB = MathF.Abs(m.Y - B);
                    float best = MathF.Min(MathF.Min(dL, dR), MathF.Min(dT, dB));
                    if (best <= 8f)
                        _nineSliceDragEdge = best == dL ? 0 : best == dR ? 2 : best == dT ? 1 : 3;
                }

                if (active && _nineSliceDragEdge >= 0 && ImGuiNET.ImGui.IsMouseDragging(ImGuiNET.ImGuiMouseButton.Left))
                {
                    int sx = Math.Clamp((int)MathF.Round(m.X / scale), 0, texW);
                    int sy = Math.Clamp((int)MathF.Round(m.Y / scale), 0, texH);
                    int l = nine.Left, t = nine.Top, r = nine.Right, b = nine.Bottom;
                    switch (_nineSliceDragEdge)
                    {
                        case 0: l = Math.Clamp(sx, 0, texW - r - 1); break;
                        case 2: r = Math.Clamp(texW - sx, 0, texW - l - 1); break;
                        case 1: t = Math.Clamp(sy, 0, texH - b - 1); break;
                        case 3: b = Math.Clamp(texH - sy, 0, texH - t - 1); break;
                    }
                    image.NineSlice = new StoneEngine.Rendering.NineSliceBorder(l, t, r, b);
                    session.MarkDirty();
                    TrackGesture(session);   // 拖完一次只留一个撤销单元
                }
                if (ImGuiNET.ImGui.IsMouseReleased(ImGuiNET.ImGuiMouseButton.Left)) _nineSliceDragEdge = -1;
            }

            ImGuiNET.ImGui.TextDisabled("拖动橙色分割线，或在下面直接输像素");
            int curL = image.NineSlice.Left, curT = image.NineSlice.Top;
            int curR = image.NineSlice.Right, curB = image.NineSlice.Bottom;

            void DrawCut(string key, string label, int max, Func<int> get)
            {
                var descriptor = new PropertyFieldDescriptor
                {
                    Key = "canvas.nineSlice.cut." + key, Label = label, ValueType = typeof(int),
                    Kind = PropertyFieldKind.Int, Min = 0, Max = max, Step = 0.5,
                    CustomDrawerKey = NineSliceCutField.DrawerKey,
                };
                var binding = new CanvasPropertyBinding<int>(
                    session, descriptor, get,
                    v =>
                    {
                        StoneEngine.Rendering.NineSliceBorder b = image.NineSlice;
                        image.NineSlice = key switch
                        {
                            "left" => new StoneEngine.Rendering.NineSliceBorder(v, b.Top, b.Right, b.Bottom),
                            "top" => new StoneEngine.Rendering.NineSliceBorder(b.Left, v, b.Right, b.Bottom),
                            "right" => new StoneEngine.Rendering.NineSliceBorder(b.Left, b.Top, v, b.Bottom),
                            _ => new StoneEngine.Rendering.NineSliceBorder(b.Left, b.Top, b.Right, v),
                        };
                    });
                _propertyFields!.DrawValueOnly(binding, new PropertyFieldOptions
                {
                    RowStyle = FieldRowStyle.TableRowValueOnly,
                    ShowClearButton = false,
                    ShowRevertOverrideButton = false,
                });
            }
            // 四边输入保留旧 DragInt 的「控件 + 右侧标签」外观（NineSliceCutField），
            // 范围仍按对边动态约束；CanvasPropertyBinding 在激活/失焦时各推一条「拖拽图元」快照。
            DrawCut("left", "左", texW - curR - 1, () => image.NineSlice.Left);
            DrawCut("top", "上", texH - curB - 1, () => image.NineSlice.Top);
            DrawCut("right", "右", texW - curL - 1, () => image.NineSlice.Right);
            DrawCut("bottom", "下", texH - curT - 1, () => image.NineSlice.Bottom);

            float resetWidth = ImGuiNET.ImGui.GetContentRegionAvail().X;
            if (ImGuiNET.ImGui.Button("重置为默认 1/3", new System.Numerics.Vector2(resetWidth, 0f)))
            {
                var def = DefaultThird(image);
                session.CommitProperty("重置九宫格（1/3）", s => ((CanvasImageCommand)s).NineSlice = def);
                RememberNineSliceRule(session, image);
            }
        }

        /// <summary>四边宽度 + 中央模式（宽度以<b>源纹理像素</b>为单位）。</summary>
        private void DrawNineSliceRule(EditorApp app, CanvasEditSession session, CanvasImageCommand image)
        {
            ImGuiNET.ImGui.SeparatorText("九宫格");
            ImGuiNET.ImGui.TextDisabled("四边宽度（源纹理像素，0 = 该边不保留）");

            void DrawEdge(string key)
            {
                var descriptor = new PropertyFieldDescriptor
                {
                    Key = "canvas.nineSlice." + key, Label = string.Empty, ValueType = typeof(int),
                    Kind = PropertyFieldKind.Int, Min = 0, Max = 512, Step = 0.5,
                };
                var binding = new CanvasPropertyBinding<int>(
                    session, descriptor,
                    () => key switch
                    {
                        "left" => image.NineSlice.Left,
                        "top" => image.NineSlice.Top,
                        "right" => image.NineSlice.Right,
                        _ => image.NineSlice.Bottom,
                    },
                    v =>
                    {
                        StoneEngine.Rendering.NineSliceBorder b = image.NineSlice;
                        image.NineSlice = key switch
                        {
                            "left" => new StoneEngine.Rendering.NineSliceBorder(v, b.Top, b.Right, b.Bottom),
                            "top" => new StoneEngine.Rendering.NineSliceBorder(b.Left, v, b.Right, b.Bottom),
                            "right" => new StoneEngine.Rendering.NineSliceBorder(b.Left, b.Top, v, b.Bottom),
                            _ => new StoneEngine.Rendering.NineSliceBorder(b.Left, b.Top, b.Right, v),
                        };
                        RememberNineSliceRule(session, image);
                    });
                _propertyFields!.DrawValueOnly(binding, new PropertyFieldOptions
                {
                    RowStyle = FieldRowStyle.TableRowValueOnly,
                    ExplicitControlWidth = -1f,
                    NumericStepOverride = 0.5f,
                    ShowClearButton = false, ShowRevertOverrideButton = false,
                });
            }
            // 四边沿用旧的满宽无标签 DragInt（0.5 步进、0..512）；各自手势只生成一条「拖拽图元」快照。
            DrawEdge("left");
            DrawEdge("top");
            DrawEdge("right");
            DrawEdge("bottom");

            // 中央填充：三个模式做成一行按钮（自定义 Drawer 保留 ButtonGroup 外观；
            // CanvasCommitBinding.ExecuteImmediate → CommitProperty 保留单条「切换中央填充」快照）。
            var centerDesc = new PropertyFieldDescriptor
            {
                Key = "canvas.nineSlice.center", Label = "中央填充", ValueType = typeof(int),
                Kind = PropertyFieldKind.Int, Min = 0, Max = 2, Step = 1,
                CustomDrawerKey = NineSliceCenterField.DrawerKey,
            };
            var centerBinding = new CanvasCommitBinding<int>(
                session, centerDesc,
                () => (int)image.NineSliceCenter,
                v => image.NineSliceCenter = (StoneEngine.Rendering.NineSliceCenterMode)v,
                "切换中央填充");
            _propertyFields!.DrawValueOnly(centerBinding, new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.TableRowValueOnly,
                ShowClearButton = false,
                ShowRevertOverrideButton = false,
            });

            var b = image.NineSlice;
            ImGuiNET.ImGui.TextDisabled($"水平 {b.Horizontal}px · 垂直 {b.Vertical}px（目标 {image.Destination.Width:0}×{image.Destination.Height:0}）");

            float openWidth = ImGuiNET.ImGui.GetContentRegionAvail().X;
            if (ImGuiNET.ImGui.Button("自定义切分…", new System.Numerics.Vector2(openWidth, 0f)))
            {
                _nineSliceOpen = true;
                _nineSliceShapeId = image.Id;
            }
        }

        /// <summary>
        /// 切换纹理时**连带切换九宫格规则**：旧纹理的规则存入资产记忆表，新纹理有记录就恢复，
        /// 没有就默认按 1/3 切（并把这份默认值也记下来，下次同一张图直接用）。
        /// </summary>
        private void SwitchTexture(EditorApp app, CanvasEditSession session, CanvasImageCommand image, string? newName)
        {
            CanvasShapeAsset? asset = session.Asset;
            string? oldName = image.TextureName;
            if (asset != null && !string.IsNullOrEmpty(oldName))
                asset.NineSliceRules[oldName!] = image.NineSlice;

            session.CommitProperty("设置纹理", s => ((CanvasImageCommand)s).TextureName = newName);
            ReloadCanvasTextures(app, session);

            var live = session.Asset?.FindShape(image.Id) as CanvasImageCommand;
            if (live == null || asset == null || string.IsNullOrEmpty(newName)) return;

            if (asset.NineSliceRules.TryGetValue(newName!, out var rule))
            {
                session.CommitProperty("切换九宫格规则", s => ((CanvasImageCommand)s).NineSlice = rule);
            }
            else
            {
                var def = DefaultThird(live);
                asset.NineSliceRules[newName!] = def;
                session.CommitProperty("九宫格默认切分", s => ((CanvasImageCommand)s).NineSlice = def);
            }
        }

        /// <summary>默认切分：四边各取纹理的 1/3（3×3 均分）。</summary>
        private static StoneEngine.Rendering.NineSliceBorder DefaultThird(CanvasImageCommand image)
        {
            int texW = image.Texture?.Width ?? Math.Max(3, (int)MathF.Round(image.Destination.Width));
            int texH = image.Texture?.Height ?? Math.Max(3, (int)MathF.Round(image.Destination.Height));
            int dstW = Math.Max(3, (int)MathF.Round(image.Destination.Width));
            int dstH = Math.Max(3, (int)MathF.Round(image.Destination.Height));

            // 取"源纹理"与"目标矩形"里较小的那个来算 1/3：
            // 否则宽纹理（如 1024）切 1/3 = 341，左右加起来 682 直接超过 515 的目标宽，
            // NineSliceDrawer.Validate 会判定非法并降级为整图拉伸（看起来"没切"）。
            int w = Math.Min(texW, dstW);
            int h = Math.Min(texH, dstH);
            int l = Math.Max(1, w / 3), t = Math.Max(1, h / 3);
            return new StoneEngine.Rendering.NineSliceBorder(l, t, l, t);
        }

        /// <summary>把当前四边宽度记到"纹理 → 规则"表里（换纹理再换回来能恢复）。</summary>
        private static void RememberNineSliceRule(CanvasEditSession session, CanvasImageCommand image)
        {
            if (session.Asset == null || string.IsNullOrEmpty(image.TextureName)) return;
            session.Asset.NineSliceRules[image.TextureName!] = image.NineSlice;
        }

        private void DrawTexturePicker(EditorApp app, CanvasEditSession session, CanvasImageCommand image)
        {
            var choices = new List<PropertyChoice> { new(string.Empty, "（无纹理）") };
            var textures = app.Catalog?.Textures;
            if (textures != null)
            {
                foreach (var entry in textures)
                    choices.Add(new PropertyChoice(entry.Name, entry.DisplayName));
            }
            var descriptor = new PropertyFieldDescriptor
            {
                Key = "canvas.texture", Label = "纹理", ValueType = typeof(string),
                Kind = PropertyFieldKind.Choice, Choices = choices,
            };
            var binding = new DelegatePropertyBinding<string>(
                descriptor,
                () => image.TextureName ?? string.Empty,
                _ => { },
                executeCommitted: (_, after, _) =>
                {
                    string next = after ?? string.Empty;
                    if (string.Equals(next, image.TextureName ?? string.Empty, StringComparison.Ordinal)) return;
                    // SwitchTexture 自己提交「设置纹理」+ 九宫格规则命令并重载纹理；不再叠加通用命令。
                    SwitchTexture(app, session, image, next.Length == 0 ? null : next);
                },
                commitPolicy: FieldCommitPolicy.ExecuteImmediate,
                stateTargetKey: $"Canvas/{session.NodeGuid:N}/{session.SelectedShapeId ?? string.Empty}/texture");
            _propertyFields!.Draw(binding, new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.MutedStacked,
                ExplicitControlWidth = -1f,
                EmptyChoiceLabel = "（无纹理）",
                ShowClearButton = false,
                ShowRevertOverrideButton = false,
            });

            if (image.Texture == null && !string.IsNullOrEmpty(image.TextureName))
                ImGuiNET.ImGui.TextDisabled($"纹理未装载，显示占位框：{image.TextureName}");
        }

        private static void ReloadCanvasTextures(EditorApp app, CanvasEditSession session)
        {
            var asset = session.Asset;
            if (asset == null) return;
            var rm = app.GetService<StoneEngine.Core.IResourceManager>();
            if (rm != null) StoneEngine.SceneAssets.SceneCanvasBinder.BindTextures(rm, asset, null);
        }

        private static void SetFlipH(CanvasImageCommand image, bool flip)
        {
            image.Effects = flip
                ? (image.Effects | Microsoft.Xna.Framework.Graphics.SpriteEffects.FlipHorizontally)
                : (image.Effects & ~Microsoft.Xna.Framework.Graphics.SpriteEffects.FlipHorizontally);
        }

        private static void SetFlipV(CanvasImageCommand image, bool flip)
        {
            image.Effects = flip
                ? (image.Effects | Microsoft.Xna.Framework.Graphics.SpriteEffects.FlipVertically)
                : (image.Effects & ~Microsoft.Xna.Framework.Graphics.SpriteEffects.FlipVertically);
        }

        /// <summary>把"开始编辑 → 结束编辑"映射成一次撤销单元（必须紧贴控件调用）。</summary>
        private static void TrackGesture(CanvasEditSession session)
        {
            if (ImGuiNET.ImGui.IsItemActivated()) session.BeginGesture();
            if (ImGuiNET.ImGui.IsItemDeactivatedAfterEdit()) session.EndGesture();
        }

        private static string KindLabel(CanvasShape shape) => shape switch
        {
            CanvasLineCommand => "线",
            CanvasRectangleCommand => "矩形",
            CanvasRoundedRectangleCommand => "圆角",
            CanvasCircleCommand => "圆",
            CanvasArcCommand => "圆弧",
            CanvasBezierCommand => "贝塞尔",
            CanvasSectorCommand => "扇形",
            CanvasCurveCommand => "曲线",
            CanvasPolylineCommand => "折线",
            CanvasEllipseCommand => "椭圆",
            CanvasPolygonCommand => "多边形",
            CanvasTextCommand => "文本",
            CanvasImageCommand => "纹理",
            _ => "图元",
        };

        private static string ShapeSummary(CanvasShape shape) => shape switch
        {
            CanvasLineCommand line => $"{Vector2.Distance(line.Start, line.End):0}px",
            CanvasRectangleCommand rect => $"{rect.Rect.Width:0}×{rect.Rect.Height:0}",
            CanvasRoundedRectangleCommand rounded => $"{rounded.Rect.Width:0}×{rounded.Rect.Height:0}",
            CanvasCircleCommand circle => $"r={circle.Radius:0}",
            CanvasEllipseCommand ellipse => $"{ellipse.RadiusX:0}×{ellipse.RadiusY:0}",
            CanvasTextCommand text => text.Text ?? string.Empty,
            CanvasImageCommand image => image.TextureName ?? "（无纹理）",
            CanvasSectorCommand sector => $"r={sector.Radius:0} {sector.SweepAngle:0}°",
            _ => string.Empty,
        };

        private static string ShapeTooltip(CanvasShape shape)
        {
            var b = shape.GetLocalBounds();
            return $"{KindLabel(shape)}\n包围盒 ({b.X:0.#},{b.Y:0.#}) {b.Width:0.#}×{b.Height:0.#}";
        }
    }
}
