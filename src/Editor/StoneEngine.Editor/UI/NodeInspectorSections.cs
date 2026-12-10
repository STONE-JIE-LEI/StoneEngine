using System.Collections.Generic;
using StoneEngine.Nodes;

namespace StoneEngine.Editor.UI
{
    /// <summary>
    /// <b>节点专属检查器区块</b>：给"特殊节点"（如 <c>TileMap</c>）在其<b>节点属性</b>之后挂一段专属 UI。
    /// <para>
    /// 为什么要有这个扩展点：特殊节点的**属性/数据**编辑（图层列表与属性、瓦片集、地图信息、替换地图数据…）
    /// 属于"检查器该管的事"；而**绘制瓦片数据**属于独立编辑面板的事。
    /// 早期版本把这些全塞进瓦片地图面板 ⇒ 面板又乱又长（用户明确反馈"什么东西都往里塞"）。
    /// </para>
    /// <para>注册点：编辑器启动（<c>EditorUi</c> 构造）；实现放在各模块自己的目录里（如
    /// <c>StoneEngine.Editor/Tilemap/TileMapInspectorSection.cs</c>）。</para>
    /// </summary>
    public interface INodeInspectorSection
    {
        /// <summary>区块标题（用 <c>CollapsingHeader</c> 呈现）。</summary>
        string Title { get; }

        /// <summary>该区块是否适用于这个节点（返回 false 则整段不出现）。</summary>
        /// <param name="node">实况节点。</param>
        bool Supports(Node node);

        /// <summary>绘制区块内容。</summary>
        /// <param name="app">编辑器应用。</param>
        /// <param name="node">实况节点。</param>
        void Draw(EditorApp app, Node node);
    }

    /// <summary>节点专属检查器区块的注册表（顺序 = 注册顺序）。</summary>
    public static class NodeInspectorSections
    {
        private static readonly List<INodeInspectorSection> Sections = new();

        /// <summary>注册一段节点专属检查器区块。</summary>
        /// <param name="section">区块实现。</param>
        public static void Register(INodeInspectorSection section)
        {
            if (section != null) Sections.Add(section);
        }

        /// <summary>当前已注册的区块（自检用）。</summary>
        public static IReadOnlyList<INodeInspectorSection> Registered => Sections;

        /// <summary>把适用于该节点的区块依次画出来（在「节点属性」之后、「组件」之前调用）。</summary>
        /// <param name="app">编辑器应用。</param>
        /// <param name="node">实况节点（可为 null = 不画）。</param>
        public static void DrawAll(EditorApp app, Node? node)
        {
            if (app == null || node == null) return;
            foreach (var section in Sections)
            {
                if (!section.Supports(node)) continue;
                if (!ImGuiNET.ImGui.CollapsingHeader(section.Title, ImGuiNET.ImGuiTreeNodeFlags.DefaultOpen))
                    continue;
                section.Draw(app, node);
                ImGuiNET.ImGui.Spacing();
            }
        }
    }
}
