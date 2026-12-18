using System;
using ImGuiNET;
using StoneEngine.Editor.Scenes;
using StoneEngine.SceneAssets;

namespace StoneEngine.Editor.UI
{
    /// <summary>
    /// 默认（场景）视口右键菜单：无选中时是建节点 / 视口缩放；选中节点时是节点编辑操作。
    /// <para>GUI 控件编辑、画布内容编辑与运行态不走这里（它们各有自己的右键菜单或不应编辑）。</para>
    /// </summary>
    internal static class SceneViewportContextMenu
    {
        public const string PopupId = "##scene_viewport_ctx";

        /// <summary>当前是否允许打开默认视口的快捷菜单。</summary>
        public static bool CanOpen(EditorApp app)
            => app.Document != null
               && !app.IsPlaying
               && !app.IsPlayBuilding
               && !app.GuiEditMode
               && !app.IsCanvasContentScope
               && !app.TileEditMode;

        /// <summary>绘制菜单内容。由 <see cref="ViewportPanel"/> 的 BeginPopup 调用。</summary>
        /// <param name="app">编辑器应用。</param>
        /// <param name="clickedWorld">右键落点的世界坐标（新建几何节点时用于落位）。</param>
        public static void Draw(EditorApp app, Microsoft.Xna.Framework.Vector3 clickedWorld)
        {
            if (!CanOpen(app))
            {
                ImGuiNET.ImGui.CloseCurrentPopup();
                return;
            }

            SceneNodeData? selected = app.FindSelectedDocNode();
            if (selected != null)
            {
                NodeAddMenu.DrawSubmenu(app, "添加子节点", selected.Guid, selected.Name, clickedWorld);
                ImGuiNET.ImGui.Separator();

                if (ImGuiNET.ImGui.MenuItem("复制"))
                    app.CopySelectedNode();
                if (ImGuiNET.ImGui.MenuItem("原地复制"))
                    app.DuplicateSelectedNode();
                if (ImGuiNET.ImGui.MenuItem("粘贴", "", false, app.CanPasteNode))
                    app.PasteNode();
                if (ImGuiNET.ImGui.IsItemHovered())
                    ImGuiNET.ImGui.SetTooltip("粘贴到当前选中节点下（作为最后一个子节点）");
                if (ImGuiNET.ImGui.MenuItem("剪切"))
                    app.CutSelectedNode();
                if (ImGuiNET.ImGui.IsItemHovered())
                    ImGuiNET.ImGui.SetTooltip("复制到节点剪贴板后删除当前节点；可用「粘贴」恢复");

                ImGuiNET.ImGui.Separator();
                if (ImGuiNET.ImGui.MenuItem("聚焦到节点", "F"))
                    app.FocusSelected();
                ImGuiNET.ImGui.Separator();
                if (ImGuiNET.ImGui.MenuItem("删除节点", "Del"))
                    app.RemoveNode(selected.Guid);
                return;
            }

            NodeAddMenu.DrawSubmenu(app, "添加节点", null, "Root", clickedWorld);
            if (ImGuiNET.ImGui.MenuItem("粘贴到根节点", "", false, app.CanPasteNode))
                app.PasteNode();

            ImGuiNET.ImGui.Separator();
            if (ImGuiNET.ImGui.MenuItem("视口放大 10%"))
                app.ZoomViewportBy(1.1f);
            if (ImGuiNET.ImGui.MenuItem("视口缩小 10%"))
                app.ZoomViewportBy(0.9f);
            float zoom = app.ViewportZoom;
            if (ImGuiNET.ImGui.MenuItem("重置视口缩放（100%）", "", false, MathF.Abs(zoom - 1f) > 0.001f))
                app.ResetViewportZoom();
        }
    }
}
