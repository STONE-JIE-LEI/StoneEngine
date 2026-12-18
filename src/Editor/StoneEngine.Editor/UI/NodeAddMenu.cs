using System;
using ImGuiNET;
using StoneEngine.Editor.Scenes;
using XnaVector3 = Microsoft.Xna.Framework.Vector3;

namespace StoneEngine.Editor.UI
{
    /// <summary>
    /// 「新建节点」菜单项（层级面板 / 视口右键共用）：2D 几何预设、普通节点与完整节点类型对话框。
    /// <para>路径：新建节点 → 2D → 圆形 / 椭圆 / 三角形 / 矩形 / 正方形 / 圆角矩形 / 菱形 / 线段。</para>
    /// </summary>
    internal static class NodeAddMenu
    {
        /// <summary>在已有菜单/弹窗内画一个子菜单（层级右键「新建节点」、视口「添加节点 / 添加子节点」）。</summary>
        public static void DrawSubmenu(EditorApp app, string label, Guid? parentGuid, string parentLabel,
            XnaVector3? worldPosition = null)
        {
            if (ImGuiNET.ImGui.BeginMenu(label))
            {
                DrawItems(app, parentGuid, parentLabel, worldPosition);
                ImGuiNET.ImGui.EndMenu();
            }
        }

        /// <summary>直接画菜单项（用于按钮弹出的菜单，或调用方已经 BeginMenu 的情况）。</summary>
        public static void DrawItems(EditorApp app, Guid? parentGuid, string parentLabel,
            XnaVector3? worldPosition = null)
        {
            bool canEdit = app.Document != null && !app.IsPlaying && !app.IsPlayBuilding;

            if (ImGuiNET.ImGui.BeginMenu("2D"))
            {
                foreach (GeometryNodePreset preset in GeometryNodePresets.All)
                {
                    if (ImGuiNET.ImGui.MenuItem(preset.Label, "", false, canEdit))
                        app.AddGeometryNode(parentGuid, preset.Kind, worldPosition);
                    if (ImGuiNET.ImGui.IsItemHovered())
                        ImGuiNET.ImGui.SetTooltip(
                            $"新建「{preset.Label}」几何节点（{preset.Width}×{preset.Height} 白色形状）。\n" +
                            "可在 Sprite 组件里改颜色、缩放、旋转与图层顺序。");
                }
                ImGuiNET.ImGui.EndMenu();
            }

            if (ImGuiNET.ImGui.MenuItem("普通节点", "", false, canEdit))
                app.AddNode(parentGuid, null, null);

            if (ImGuiNET.ImGui.MenuItem("更多节点类型…", "", false, canEdit))
                NodeCreateDialog.Request(app, parentGuid, parentLabel);
        }
    }
}
