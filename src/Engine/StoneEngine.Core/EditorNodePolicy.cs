namespace StoneEngine.Core
{
    /// <summary>编辑器视口模式名（功能节点通过 <see cref="IEditorNodePolicy"/> 声明）。</summary>
    public static class EditorViewportModes
    {
        /// <summary>默认 Gizmo 场景编辑。</summary>
        public const string Default = "Default";

        /// <summary>GUI 控件树编辑（屏幕坐标，不显示 Transform Gizmo）。</summary>
        public const string GuiControls = "GuiControls";

        /// <summary>瓦片地图在线编辑（复用现有 TilemapEditSession）。</summary>
        public const string Tilemap = "Tilemap";

        /// <summary>画布矢量内容编辑（CanvasNode：图元选择 / 拖拽平移）。</summary>
        public const string Canvas = "Canvas";
    }

    /// <summary>
    /// 功能节点对编辑器的通用策略：视口模式、Transform 锁定、组件属性锁定。
    /// 只影响编辑器表现，不改变运行时序列化/组件行为。
    /// </summary>
    public interface IEditorNodePolicy
    {
        /// <summary>视口编辑模式（见 <see cref="EditorViewportModes"/>）。</summary>
        string ViewportMode { get; }

        /// <summary>Transform 是否锁定（Gizmo 不显示、属性只读）。</summary>
        bool IsTransformLocked { get; }

        /// <summary>指定组件的全部属性是否锁定。</summary>
        bool IsComponentLocked(string componentTypeKey);
    }
}
