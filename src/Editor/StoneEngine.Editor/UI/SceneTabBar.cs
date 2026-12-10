using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using ImGuiNET;
using StoneEngine.Editor.Scenes;

namespace StoneEngine.Editor.UI
{
    /// <summary>
    /// 场景标签栏：画在<b>视口窗口内部顶部</b>（不新建窗口 ⇒ 用户现有 imgui.ini 停靠不需要迁移）。
    /// <para>
    /// ★ ImGui 铁律（本仓库踩过的坑）：
    /// <list type="bullet">
    /// <item><c>BeginTabItem</c> 返回 false 时<b>绝不能</b>调 <c>EndTabItem</c>（与 <c>BeginCombo</c> 同类错误）。</item>
    /// <item>标签 ID 用 <c>###</c> 后缀钉死：否则两个同名场景（不同目录）会共用 ID，关闭一个会关错。</item>
    /// <item>脏标记用 <c>UnsavedDocument</c>（原生小圆点），不用几何符号 —— 字体图集只有中文+ASCII。</item>
    /// </list>
    /// </para>
    /// <para>
    /// ★ 交互在<b>结束整条标签栏之后</b>才落地（关闭/切换都会重建场景，不能在遍历标签的过程中做）。
    /// </para>
    /// </summary>
    internal sealed class SceneTabBar
    {
        private readonly EditorApp _app;

        /// <summary>暂存右键菜单里"把该标签设为入口"的请求（菜单在遍历内，动作必须在遍历外）。</summary>
        private SceneTab? _pendingSetEntry;

        public SceneTabBar(EditorApp app)
        {
            _app = app ?? throw new ArgumentNullException(nameof(app));
        }

        public void Draw()
        {
            IReadOnlyList<SceneTab> tabs = _app.Tabs;
            if (tabs.Count == 0)
            {
                DrawEmptyState();
                return;
            }

            SceneTab? focusRequest = _app.ConsumeTabFocusRequest();
            bool hadFocusRequest = focusRequest != null;
            SceneTab? selectedByImGui = null;
            SceneTab? requestActivate = null;
            SceneTab? requestClose = null;
            string? requestOpen = null;

            const ImGuiTabBarFlags barFlags = ImGuiTabBarFlags.Reorderable
                                              | ImGuiTabBarFlags.FittingPolicyScroll
                                              | ImGuiTabBarFlags.NoCloseWithMiddleMouseButton;

            bool barOpen = ImGuiNET.ImGui.BeginTabBar("##scene_tabs", barFlags);
            if (barOpen)
            {
                // 快照：菜单/拖放会在遍历中请求关闭，直接 foreach 原集合会抛"集合已修改"
                foreach (SceneTab tab in tabs.ToList())
                {
                    ImGuiNET.ImGui.PushID(tab.Id);

                    ImGuiTabItemFlags itemFlags = ImGuiTabItemFlags.None;
                    if (tab.IsDirty) itemFlags |= ImGuiTabItemFlags.UnsavedDocument;
                    if (ReferenceEquals(tab, focusRequest)) itemFlags |= ImGuiTabItemFlags.SetSelected;

                    // 显示体只取前面部分，### 之后是稳定 ID
                    string disabledMark = _app.IsTabSceneDisabled(tab) ? "  [已禁用]" : "";
                    string label = (tab.IsPinned ? "[入口] " : "") + tab.Title + disabledMark + "###tab_" + tab.Id;
                    bool closable = !tab.IsPinned;
                    // ★ 本版本 ImGui.NET 只有 (label, ref p_open, flags) 一个重载（没有不带 p_open 的）。
                    //   固定标签也传 p_open：关闭被点中时把它"按回去"并提示，而不是让标签消失。
                    bool open = true;
                    bool visible = ImGuiNET.ImGui.BeginTabItem(label, ref open, itemFlags);

                    if (!open)
                    {
                        if (closable)
                        {
                            // 关闭按钮命中：真实关闭延后到标签栏结束（遍历中删标签会破坏 ImGui 状态）
                            requestClose = tab;
                        }
                        else
                        {
                            _app.ShowToast("入口场景常驻，不能关闭；请先在工程设置里更改入口场景", 3.5f);
                        }
                    }

                    if (visible)
                    {
                        selectedByImGui = tab;
                        if (ImGuiNET.ImGui.IsItemClicked(ImGuiMouseButton.Left) && !ReferenceEquals(tab, _app.ActiveTab))
                            requestActivate = tab;
                        if (ImGuiNET.ImGui.IsItemHovered())
                            ImGuiNET.ImGui.SetTooltip(TooltipFor(tab));

                        DrawTabContextMenu(tab, closable);

                        // 拖放落点：拖到某个标签上 = 同文件聚焦 / 不同文件在末尾新开
                        AcceptSceneDrop(ref requestOpen);
                        ImGuiNET.ImGui.EndTabItem();
                    }

                    ImGuiNET.ImGui.PopID();
                }

                // 标签栏空白区不单独做落点：ImGui 不允许在 BeginTabBar 内放非标签 item，
                // 而 EndTabBar 之后已换行 ⇒ 空白区落点留给 P2（用 BeginDragDropTargetCustom + 栏矩形）。
                ImGuiNET.ImGui.EndTabBar();
            }

            // ===== 延时动作（顺序：打开 > 关闭 > 激活 > 入口迁移）=====
            if (requestOpen is { Length: > 0 })
            {
                _app.OpenSceneTab(requestOpen, focus: true);
            }
            if (requestClose != null)
            {
                _app.CloseTab(requestClose);
            }
            else if (requestActivate != null)
            {
                _app.ActivateTab(requestActivate);
            }
            else if (!hadFocusRequest && selectedByImGui != null && !ReferenceEquals(selectedByImGui, _app.ActiveTab))
            {
                // ★ 跟随 ImGui 自己的选中态：单击标签必须直接切换。
                //   `IsItemClicked` 在部分路径（点到标签内部绘制区）可能不成立，只靠它会出现"点一下没反应、
                //   再点一下才切"的错觉。程序化聚焦的那一帧（有 focusRequest）跳过，避免把刚切过去的标签又切回来。
                _app.ActivateTab(selectedByImGui);
            }

            if (_pendingSetEntry != null)
            {
                SceneTab target = _pendingSetEntry;
                _pendingSetEntry = null;
                var root = target.Workspace?.Root;
                if (root != null) _app.SetEntryScene(root);
                else _app.ShowToast("该标签没有可用的场景根，无法设为入口", 3.5f);
            }

            if (SceneTabDragDrop.PendingScenePath != null
                && ImGuiNET.ImGui.IsMouseReleased(ImGuiMouseButton.Left))
            {
                SceneTabDragDrop.Clear();
            }
        }

        /// <summary>没有标签时的空态（不画标签栏，给最少的可用出口）。</summary>
        private void DrawEmptyState()
        {
            ImGuiNET.ImGui.TextDisabled("（没有打开的场景标签）");
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("新建场景…"))
                _app.NewScene();
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("打开工程…"))
                _app.OpenProject();
            ImGuiNET.ImGui.Separator();
        }

        private static string TooltipFor(SceneTab tab)
        {
            string path = tab.CanonicalPath ?? "（纯内存文档，尚未落盘）";
            string state = tab.LoadState switch
            {
                TabLoadState.Missing => "\n状态：文件缺失",
                TabLoadState.Error => "\n状态：装载失败（" + (tab.LoadError ?? "未知错误") + "）",
                _ => string.Empty,
            };
            string shared = tab.IsSharedSubSceneTab
                ? "\n共享视图：与父组合标签是同一份数据（不是副本）"
                : string.Empty;
            return $"{path}{state}{shared}\n撤销栈：{tab.Commands.UndoLabels.Count} 步 · 未保存：{(tab.IsDirty ? "是" : "否")}";
        }

        private void DrawTabContextMenu(SceneTab tab, bool closable)
        {
            if (!ImGuiNET.ImGui.BeginPopupContextItem("##tab_ctx")) return;
            try
            {
                if (ImGuiNET.ImGui.MenuItem("关闭", "Ctrl+W", false, closable))
                    _app.CloseTab(tab);
                if (ImGuiNET.ImGui.MenuItem("关闭其它标签", "", false, _app.Tabs.Count(t => !t.IsPinned) > 1))
                    _app.CloseOtherTabs(tab);
                if (ImGuiNET.ImGui.MenuItem("关闭右侧标签", "", false, IsAnyClosableToRight(tab)))
                    _app.CloseTabsToRight(tab);
                ImGuiNET.ImGui.Separator();
                if (ImGuiNET.ImGui.MenuItem("复制路径", "", false, tab.CanonicalPath != null))
                    ImGuiNET.ImGui.SetClipboardText(tab.CanonicalPath!);
                if (ImGuiNET.ImGui.MenuItem("在文件资源管理器中打开", "", false, tab.CanonicalPath != null))
                    RevealInExplorer(tab.CanonicalPath!);
                ImGuiNET.ImGui.Separator();
                if (ImGuiNET.ImGui.MenuItem(tab.IsPinned ? "[入口] 当前入口场景" : "设为入口场景",
                        "", tab.IsPinned, !tab.IsPinned && tab.CanonicalPath != null))
                {
                    _pendingSetEntry = tab;
                }
                if (tab.IsPinned && ImGuiNET.ImGui.IsItemHovered())
                    ImGuiNET.ImGui.SetTooltip("入口场景常驻在标签栏首位，不可关闭。\n要更换请对目标标签执行「设为入口场景」。");
            }
            finally
            {
                ImGuiNET.ImGui.EndPopup();
            }
        }

        private bool IsAnyClosableToRight(SceneTab anchor)
        {
            int index = -1;
            for (int i = 0; i < _app.Tabs.Count; i++)
            {
                if (ReferenceEquals(_app.Tabs[i], anchor)) { index = i; break; }
            }
            if (index < 0) return false;
            for (int i = index + 1; i < _app.Tabs.Count; i++)
                if (!_app.Tabs[i].IsPinned) return true;
            return false;
        }

        /// <summary>接受"场景文件 → 标签栏"的拖放；返回是否命中。</summary>
        private static bool AcceptSceneDrop(ref string? requestOpen)
        {
            if (!ImGuiNET.ImGui.BeginDragDropTarget()) return false;
            try
            {
                // ★ 与 HierarchyPanel 同款：payload 只为"拖拽会话"存在，真实路径走静态字段（零拷贝）。
                ImGuiNET.ImGui.AcceptDragDropPayload(SceneTabDragDrop.PayloadId);
                if (SceneTabDragDrop.PendingScenePath is not { Length: > 0 } path) return false;
                ImGuiNET.ImGui.GetWindowDrawList().AddRectFilled(
                    ImGuiNET.ImGui.GetItemRectMin(), ImGuiNET.ImGui.GetItemRectMax(), 0x3340A0FFu);
                ImGuiNET.ImGui.SetTooltip("松开：在标签页打开《" + Path.GetFileName(path) + "》");
                if (ImGuiNET.ImGui.IsMouseReleased(ImGuiMouseButton.Left))
                    requestOpen = path;
                return true;
            }
            finally
            {
                ImGuiNET.ImGui.EndDragDropTarget();
            }
        }

        private static void RevealInExplorer(string path)
        {
            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"")
                {
                    UseShellExecute = true,
                });
            }
            catch (Exception ex)
            {
                StoneEngine.Core.DebugLog.Warn("[标签] 打开资源管理器失败：" + ex.Message);
            }
        }
    }
}
