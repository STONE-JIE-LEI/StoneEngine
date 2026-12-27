using System;
using NumVec2 = System.Numerics.Vector2;
using System.Collections.Generic;
using System.Linq;
using ImGuiNET;
using StoneEngine.Editor.Data;
using StoneEngine.SceneAssets;

namespace StoneEngine.Editor.UI
{
    /// <summary>
    /// 层级面板：上部是「组合场景树」（根场景 + 各层子场景，点击切换活动场景），
    /// 下部是<b>当前活动场景</b>的节点树，支持选择、右键添加子节点/删除节点。
    /// 所有结构变更都经 EditorApp 走到「改文档 → 命令栈 + 重建场景」。
    /// </summary>
    public sealed class HierarchyPanel
    {
        /// <summary>ImGui 拖放负载类型（同一面板内拖节点）。</summary>
        private const string PayloadType = "DSH_HIER_NODE";

        /// <summary>当前正在拖动的节点 Guid（负载数据走静态字段，零拷贝）。</summary>
        private Guid? _dragNodeGuid;

        /// <summary>拖放负载用的固定缓冲（4 字节；内容无意义，只用来让 ImGui 认为"有负载"）。</summary>
        private static readonly nint _dragPayloadPtr = System.Runtime.InteropServices.Marshal.AllocHGlobal(sizeof(int));

        private readonly EditorApp _app;
        private string _search = string.Empty;

        public HierarchyPanel(EditorApp app)
        {
            _app = app;
        }

        public void Draw()
        {
            // 默认布局：停靠在视口底部（宽全幅、高 300px；仅首次生效，用户拖动后写入 imgui.ini 不再覆盖）
            var vp = ImGuiNET.ImGui.GetMainViewport();
            const float panelH = 300f;
            float statusH = 24f;

            // 关闭按钮（窗口 ×）命中后回写视图标志，下一帧不再绘制（与顶部菜单「视图」开关同步）
            bool open = _app.Flags.ShowHierarchy;
            if (!ImGuiNET.ImGui.Begin("层级", ref open))
            {
                if (!open) _app.Flags.ShowHierarchy = false;
                ImGuiNET.ImGui.End();
                return;
            }

            _app.HierarchyFocused |= ImGuiNET.ImGui.IsWindowFocused(
                ImGuiFocusedFlags.RootAndChildWindows)
                || (ImGuiNET.ImGui.IsWindowHovered()
                    && ImGuiNET.ImGui.IsMouseClicked(ImGuiMouseButton.Left));
            try
            {
                var workspace = _app.Workspace;
                if (workspace == null)
                {
                    ImGuiNET.ImGui.TextDisabled("未打开场景");
                    return;
                }

                // 顶部工具行：搜索 + 新建节点；对齐 Unity / Godot 层级面板的常见布局。
                float toolbarWidth = ImGuiNET.ImGui.GetContentRegionAvail().X;
                EditorUiKit.SearchBox("##hier_search", ref _search, "搜索节点", MathF.Max(60f, toolbarWidth - 38f));
                ImGuiNET.ImGui.SameLine(0f, 6f);
                if (ImGuiNET.ImGui.Button("+", new NumVec2(28f, 0f)))
                    ImGuiNET.ImGui.OpenPopup("##hier_add_root");
                EditorUiKit.TopTip("新建节点");
                if (ImGuiNET.ImGui.BeginPopup("##hier_add_root"))
                {
                    NodeAddMenu.DrawItems(_app, null, "Root");
                    ImGuiNET.ImGui.EndPopup();
                }
                ImGuiNET.ImGui.Spacing();

                DrawSceneTree(workspace);
                ImGuiNET.ImGui.Separator();
                DrawNodeTree(workspace);
            }
            finally
            {
                // 异常安全：无论正文是否抛异常都配对 End（防止 cimgui "Missing End()" 断言崩溃）
                ImGuiNET.ImGui.End();
                if (!open) _app.Flags.ShowHierarchy = false; // × 关闭 → 同步视图标志
            }
        }

        // ==================== 组合场景树 ====================

        /// <summary>
        /// 场景列表：按图的层深缩进展示，点击切换活动场景；标出未落盘/缺失/禁用状态与脏标记。
        /// </summary>
        private void DrawSceneTree(SceneWorkspace workspace)
        {
            var viewNodes = _app.ViewNodes().ToList();
            int sceneCount = viewNodes.Count;
            bool focusedView = _app.ActiveTab is { IsSharedSubSceneTab: true };
            bool disabledView = _app.IsViewRootDisabled;
            if (!focusedView && _app.EditorPreviewLevelScene is { } previewLevel)
            {
                ImGuiNET.ImGui.TextColored(EditorUiTheme.Info, previewLevel.Name);
                EditorUiKit.TopTip("预览关卡");
                ImGuiNET.ImGui.SameLine(0f, 8f);
            }
            ImGuiNET.ImGui.TextDisabled("场景");
            EditorUiKit.TopTip(focusedView ? "当前子场景" : (sceneCount > 1 ? "组合场景" : "场景"));
            ImGuiNET.ImGui.SameLine(0f, 5f);
            ImGuiNET.ImGui.TextColored(EditorUiTheme.TextMuted, sceneCount.ToString());
            EditorUiKit.TopTip("场景数量");
            if (disabledView)
            {
                ImGuiNET.ImGui.SameLine(0f, 8f);
                ImGuiNET.ImGui.TextColored(EditorUiTheme.Warning, "已禁用");
                EditorUiKit.TopTip("该子场景已被父组合禁用");
            }
            if (workspace.HasUnsavedChanges)
            {
                ImGuiNET.ImGui.SameLine(0f, 8f);
                ImGuiNET.ImGui.TextColored(EditorUiTheme.Warning, $"{workspace.DirtyCount} 未保存");
                EditorUiKit.TopTip("未保存改动的场景数");
            }

            int baseDepth = _app.ViewRoot?.Depth ?? 0;
            foreach (var node in viewNodes)
            {
                ImGuiNET.ImGui.PushID("scene_" + node.Depth + "_" + node.PathLabel);

                string indent = new string(' ', Math.Max(0, node.Depth - baseDepth) * 2);
                string label = indent + node.DisplayName;
                if (node.IsMissing) label += "   [文件缺失]";
                else if (!node.Enabled) label += "   [已禁用]";
                if (workspace.IsDirty(node)) label += "  *";

                bool active = ReferenceEquals(workspace.ActiveNode, node);
                if (ImGuiNET.ImGui.Selectable(label, active))
                    _app.SetActiveScene(node);

                // 拖拽场景行 → 视口标签栏（同文件聚焦 / 不同文件新开）
                if (node.FilePath != null && ImGuiNET.ImGui.BeginDragDropSource())
                {
                    StoneEngine.Editor.Scenes.SceneTabDragDrop.SetSource(node.FilePath);
                    ImGuiNET.ImGui.EndDragDropSource();
                }

                // ★ 与场景面板<b>同一个</b>右键菜单（SceneContextMenu 只定义一份）——
                //   两个面板各写一半正是上一轮"改了 A 面板忘了 B"的成因。
                if (ImGuiNET.ImGui.BeginPopupContextItem("##scene_ctx_hierarchy"))
                {
                    SceneContextMenu.DrawMenu(_app, workspace, node);
                    ImGuiNET.ImGui.EndPopup();
                }

                if (ImGuiNET.ImGui.IsItemHovered())
                {
                    string path = node.FilePath ?? node.ReferencedPath ?? "（未落盘）";
                    ImGuiNET.ImGui.SetTooltip(
                        $"{node.PathLabel}\n{path}\nOrder={node.Order}  Enabled={node.Enabled}" +
                        (node.IsMissing ? "\n引用的场景文件不存在" : ""));
                }

                ImGuiNET.ImGui.PopID();
            }

            var warnings = _app.SceneGraphWarnings;
            if (warnings.Count > 0)
            {
                ImGuiNET.ImGui.TextColored(EditorUiTheme.Warning, $"警告 {warnings.Count}");
                EditorUiKit.TopTip(string.Join("\n", warnings));
            }
        }

        // ==================== 活动场景的节点树 ====================

        private void DrawNodeTree(SceneWorkspace workspace)
        {
            var document = workspace.ActiveDocument;
            bool filtering = !string.IsNullOrWhiteSpace(_search);

            // —— 根节点 Root（只读容器，不可选中/删除/重命名）——
            ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, new System.Numerics.Vector4(0.5f, 0.5f, 0.5f, 1f));
            ImGuiNET.ImGui.PushID("__root__");
            bool rootOpen = ImGuiNET.ImGui.TreeNodeEx(document.Root.Name ?? "Root",
                ImGuiTreeNodeFlags.OpenOnArrow | ImGuiTreeNodeFlags.OpenOnDoubleClick | ImGuiTreeNodeFlags.SpanAvailWidth | ImGuiTreeNodeFlags.DefaultOpen);
            ImGuiNET.ImGui.PopID();
            ImGuiNET.ImGui.PopStyleColor();

            if (rootOpen)
            {
                // 快照：删除/添加节点会在绘制回调中即时修改 Root.Children，
                // 直接 foreach 会抛「集合已修改」并跳过 End() → cimgui "Missing End()" 断言
                int visibleCount = 0;
                foreach (var node in document.Root.Children.ToList())
                {
                    if (filtering && !NodeMatchesFilter(node, _search)) continue;
                    visibleCount++;
                    DrawNode(node);
                }
                if (filtering && visibleCount == 0)
                {
                    ImGuiNET.ImGui.TextDisabled("无匹配节点");
                }

                // —— 空白区落点：拖到列表下方 = 移到根节点末尾（把节点从子层"拖出来"最顺手的方式）——
                var avail = ImGuiNET.ImGui.GetContentRegionAvail();
                if (avail.Y > 4f)
                {
                    ImGuiNET.ImGui.InvisibleButton("##hier_blank_drop",
                        new NumVec2(MathF.Max(1f, avail.X), avail.Y));
                    if (ImGuiNET.ImGui.BeginDragDropTarget())
                    {
                        ImGuiNET.ImGui.AcceptDragDropPayload(PayloadType);
                        // 模板拖到空白区 = 在根下实例化
                        ImGuiNET.ImGui.AcceptDragDropPayload(StoneEngine.Editor.Scenes.NodeTemplateDragDrop.PayloadId);
                        if (StoneEngine.Editor.Scenes.NodeTemplateDragDrop.PendingAssetName is { Length: > 0 } blankTemplate)
                        {
                            if (ImGuiNET.ImGui.IsMouseReleased(ImGuiMouseButton.Left))
                            {
                                _app.InstantiateTemplate(blankTemplate, null, null);
                                StoneEngine.Editor.Scenes.NodeTemplateDragDrop.Clear();
                            }
                        }
                        bool hasDrag = _dragNodeGuid.HasValue;
                        if (hasDrag)
                        {
                            ImGuiNET.ImGui.GetWindowDrawList().AddRectFilled(
                                ImGuiNET.ImGui.GetItemRectMin(), ImGuiNET.ImGui.GetItemRectMax(), 0x2240A0FFu);
                            ImGuiNET.ImGui.SetTooltip("放到这里：移到根节点末尾（最前）");
                        }
                        if (hasDrag && ImGuiNET.ImGui.IsMouseReleased(ImGuiNET.ImGuiMouseButton.Left))
                            _app.MoveNodeToRootEnd(_dragNodeGuid!.Value);
                        ImGuiNET.ImGui.EndDragDropTarget();
                    }
                }

                // 拖拽会话结束（鼠标已松开）⇒ 清空拖动源，避免"松手后还粘着"
                if (ImGuiNET.ImGui.IsMouseReleased(ImGuiNET.ImGuiMouseButton.Left))
                    _dragNodeGuid = null;

                ImGuiNET.ImGui.TreePop();
            }
        }

        /// <summary>搜索过滤：自身名字命中，或任一后代命中（用于保留路径）。</summary>
        private static bool NodeMatchesFilter(SceneNodeData node, string query)
        {
            if (node == null) return false;
            if (!string.IsNullOrEmpty(node.Name)
                && node.Name.IndexOf(query.Trim(), StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
            if (node.Children == null) return false;
            foreach (SceneNodeData child in node.Children)
                if (NodeMatchesFilter(child, query)) return true;
            return false;
        }

        private void DrawNode(SceneNodeData node)
        {
            ImGuiNET.ImGui.PushID(node.Guid.ToString("N"));
            bool filtering = !string.IsNullOrWhiteSpace(_search);
            if (filtering && !NodeMatchesFilter(node, _search))
            {
                ImGuiNET.ImGui.PopID();
                return;
            }

            // ★ 图层类型过滤的编辑流程落点：该节点的可渲染组件被其所在图层过滤 ⇒ 置灰 + 不可选中。
            //   对象仍保留在场景与列表中（不隐藏，避免"对象消失"的困惑）；悬停提示说明原因与修复方式。
            bool filtered = _app.IsNodeRenderFiltered(node.Guid);
            if (filtered)
                ImGuiNET.ImGui.BeginDisabled();

            var flags = ImGuiTreeNodeFlags.OpenOnArrow | ImGuiTreeNodeFlags.OpenOnDoubleClick | ImGuiTreeNodeFlags.SpanAvailWidth;
            if (_app.SelectedNodeGuid == node.Guid)
                flags |= ImGuiTreeNodeFlags.Selected;

            // 实例根加 [模板] 后缀：一眼区分"普通节点"与"模板实例根"（字体只有中英 ASCII）
            SceneNodeData? instanceRoot = _app.FindInstanceRoot(node.Guid);
            bool isInstanceRoot = instanceRoot != null && instanceRoot.Guid == node.Guid;
            SceneNodeData? referenceRoot = EditorApp.ReferenceRootOf(node);
            bool isReferenceRoot = referenceRoot != null && ReferenceEquals(referenceRoot, node);
            string treeLabel = (node.Name ?? "Node")
                + (isInstanceRoot ? "  [模板]" : "")
                + (isReferenceRoot ? "  [引用]" : "");
            bool open = ImGuiNET.ImGui.TreeNodeEx(treeLabel, flags);
            // 悬停检测须紧跟 item（禁用态需 AllowWhenDisabled 才能触发）
            bool nodeHovered = ImGuiNET.ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled);

            // ==================== 拖放：自由拖拽改叠放次序 / 改父子关系 ====================
            // 交互（与主流编辑器一致）：拖起来 → 贴目标行的上沿=插到它前面、下沿=插到它后面、
            // 落在行中间=成为它的子节点；拖到面板空白处=移到根节点末尾。
            // 源数据用静态字段传（零拷贝，同一面板内拖放），ImGui 的 payload 只负责"拖拽会话"本身。
            if (ImGuiNET.ImGui.BeginDragDropSource())
            {
                _dragNodeGuid = node.Guid;
                ImGuiNET.ImGui.SetDragDropPayload(PayloadType, _dragPayloadPtr, sizeof(int));
                ImGuiNET.ImGui.TextUnformatted("移动 " + (node.Name ?? "Node"));
                ImGuiNET.ImGui.EndDragDropSource();
            }
            if (ImGuiNET.ImGui.BeginDragDropTarget())
            {
                ImGuiNET.ImGui.AcceptDragDropPayload(PayloadType);
                if (_dragNodeGuid is Guid dragGuid && dragGuid != node.Guid)
                {
                    var rmin = ImGuiNET.ImGui.GetItemRectMin();
                    var rmax = ImGuiNET.ImGui.GetItemRectMax();
                    float rel = (ImGuiNET.ImGui.GetIO().MousePos.Y - rmin.Y) / MathF.Max(1f, rmax.Y - rmin.Y);
                    var zone = NodeOrdering.DropZoneOf(rel);
                    var dl = ImGuiNET.ImGui.GetWindowDrawList();
                    if (zone == NodeOrdering.NodeDropZone.MakeChild)
                    {
                        dl.AddRectFilled(rmin, rmax, 0x5540A0FFu);              // 半透明高亮 = 成为子节点
                        dl.AddRect(rmin, rmax, 0xFF40C0FFu, 0f, ImGuiNET.ImDrawFlags.None, 1.5f);
                    }
                    else
                    {
                        float y = zone == NodeOrdering.NodeDropZone.InsertBefore ? rmin.Y : rmax.Y;
                        dl.AddLine(new NumVec2(rmin.X, y), new NumVec2(rmax.X, y), 0xFF40C0FFu, 2.5f);
                    }
                    if (ImGuiNET.ImGui.IsMouseReleased(ImGuiNET.ImGuiMouseButton.Left))
                        _app.MoveNodeByDrop(dragGuid, node.Guid, zone);
                }
                ImGuiNET.ImGui.EndDragDropTarget();
            }

            // 选择（左键单击；右键留给上下文菜单）。
            // SelectNode 会把本节点所属场景设为活动场景 —— 组合场景下这是跨场景选择的关键一步。
            if (ImGuiNET.ImGui.IsItemClicked(ImGuiNET.ImGuiMouseButton.Left))
                _app.SelectNode(node.Guid);

            // 右键上下文菜单
            if (ImGuiNET.ImGui.IsItemClicked(ImGuiMouseButton.Right))
                ImGuiNET.ImGui.OpenPopup("node_ctx");

            if (ImGuiNET.ImGui.BeginPopup("node_ctx"))
            {
                if (ImGuiNET.ImGui.MenuItem("聚焦到节点", "F"))
                {
                    _app.SelectNode(node.Guid);
                    _app.FocusSelected();
                }
                ImGuiNET.ImGui.Separator();
                if (ImGuiNET.ImGui.MenuItem("另存为模板…"))
                {
                    _app.SelectNode(node.Guid);
                    _app.RequestSaveNodeAsTemplate(node.Guid);
                }
                if (_app.CanCreateNodeReference(out _) && ImGuiNET.ImGui.MenuItem("引用父场景节点…"))
                {
                    _app.SelectNode(node.Guid);
                    _app.RequestNodeReference();
                }
                if (isReferenceRoot)
                {
                    if (ImGuiNET.ImGui.MenuItem("定位到父场景节点"))
                        _app.LocateReferenceTarget(referenceRoot!);
                    if (ImGuiNET.ImGui.MenuItem("移除引用"))
                        _app.RemoveNode(node.Guid);
                    if (ImGuiNET.ImGui.IsItemHovered())
                        ImGuiNET.ImGui.SetTooltip("仅移除此引用节点，父场景节点不受影响");
                }
                if (instanceRoot != null)
                {
                    if (ImGuiNET.ImGui.MenuItem("打开模板"))
                    {
                        string? templatePath = _app.ResolveTemplatePath(instanceRoot.TemplateAsset ?? string.Empty);
                        if (templatePath != null) _app.OpenTemplateTab(templatePath, focus: true);
                    }
                    int overrideCount = instanceRoot.TemplateOverrides?.Count ?? 0;
                    if (ImGuiNET.ImGui.MenuItem("还原全部覆盖", "", false, overrideCount > 0))
                        _app.RevertAllTemplateOverrides(instanceRoot.Guid);
                    if (ImGuiNET.ImGui.IsItemHovered())
                        ImGuiNET.ImGui.SetTooltip($"还原 {overrideCount} 项覆盖");
                    if (ImGuiNET.ImGui.MenuItem("拆离实例"))
                        _app.UnpackInstance(instanceRoot.Guid);
                    if (ImGuiNET.ImGui.IsItemHovered())
                        ImGuiNET.ImGui.SetTooltip("把整个实例转成普通节点：保留当前值，之后不再跟随模板更新");
                }
                ImGuiNET.ImGui.Separator();
                NodeAddMenu.DrawSubmenu(_app, "新建节点", node.Guid, node.Name);
                ImGuiNET.ImGui.Separator();
                // ★ 叠放次序：列表**越靠下越靠前**（覆盖上面的）。次序值 = 面板位置，重排后自动规整。
                bool hasSiblings = _app.NodeSiblingCount(node.Guid) > 1;
                if (ImGuiNET.ImGui.MenuItem("前移一层", "", false, hasSiblings))
                    _app.MoveNodeOrder(node.Guid, +1);
                if (ImGuiNET.ImGui.MenuItem("后移一层", "", false, hasSiblings))
                    _app.MoveNodeOrder(node.Guid, -1);
                if (ImGuiNET.ImGui.MenuItem("置于最前", "", false, hasSiblings))
                    _app.MoveNodeOrder(node.Guid, +1, toExtreme: true);
                if (ImGuiNET.ImGui.MenuItem("置于最后", "", false, hasSiblings))
                    _app.MoveNodeOrder(node.Guid, -1, toExtreme: true);
                if (ImGuiNET.ImGui.IsItemHovered())
                    ImGuiNET.ImGui.SetTooltip("层级列表越靠下越靠前；子节点始终位于父节点的槽位内");
                ImGuiNET.ImGui.Separator();
                if (ImGuiNET.ImGui.MenuItem("删除节点", "Del"))
                    _app.RemoveNode(node.Guid);
                ImGuiNET.ImGui.EndPopup();
            }

            if (open)
            {
                // 子节点同样快照，避免右键删除子节点时集合被修改
                foreach (var child in node.Children.ToList())
                {
                    if (filtering && !NodeMatchesFilter(child, _search)) continue;
                    DrawNode(child);
                }

                ImGuiNET.ImGui.TreePop();
            }

            if (filtered)
            {
                if (nodeHovered)
                {
                    ImGuiNET.ImGui.SetTooltip("该对象的图层会过滤其类型 —— 不会被渲染\n" +
                                              "修复：在图层面板放宽该层过滤（清空白名单 = 不过滤），" +
                                              "或在检查器把「图层」改到可接受它的层");
                }
                ImGuiNET.ImGui.EndDisabled();
            }
            else if (nodeHovered && referenceRoot != null)
            {
                ImGuiNET.ImGui.SetTooltip(
                    $"父场景节点引用（目标 {referenceRoot.ReferenceNodeGuid?.ToString()[..8]}）\n" +
                    "只在本子场景内生效：改属性/删子节点/销毁都只作用于这里的克隆，\n" +
                    "父场景与其它子场景完全不受影响");
            }
            else if (nodeHovered && instanceRoot != null)
            {
                int overrides = instanceRoot.TemplateOverrides?.Count ?? 0;
                ImGuiNET.ImGui.SetTooltip(isInstanceRoot
                    ? $"模板实例根\n模板：{instanceRoot.TemplateAsset}\n覆盖：{overrides} 项\n右键可「打开模板」或「拆离实例」"
                    : $"属于模板实例《{instanceRoot.TemplateAsset}》\n（模板更新会同步到此节点；右键实例根可拆离）");
            }

            // 拖入模板资产 = 在该节点下实例化
            if (ImGuiNET.ImGui.BeginDragDropTarget())
            {
                try
                {
                    ImGuiNET.ImGui.AcceptDragDropPayload(StoneEngine.Editor.Scenes.NodeTemplateDragDrop.PayloadId);
                    if (StoneEngine.Editor.Scenes.NodeTemplateDragDrop.PendingAssetName is { Length: > 0 } dragged)
                    {
                        ImGuiNET.ImGui.GetWindowDrawList().AddRectFilled(
                            ImGuiNET.ImGui.GetItemRectMin(), ImGuiNET.ImGui.GetItemRectMax(), 0x3340A0FFu);
                        ImGuiNET.ImGui.SetTooltip("松开：把模板实例化为该节点的子节点");
                        if (ImGuiNET.ImGui.IsMouseReleased(ImGuiMouseButton.Left))
                        {
                            _app.InstantiateTemplate(dragged, node.Guid, null);
                            StoneEngine.Editor.Scenes.NodeTemplateDragDrop.Clear();
                        }
                    }
                }
                finally
                {
                    ImGuiNET.ImGui.EndDragDropTarget();
                }
            }

            ImGuiNET.ImGui.PopID();
        }
    }
}
