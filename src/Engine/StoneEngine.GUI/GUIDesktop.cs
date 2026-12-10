using System;
using StoneEngine.Core;
using StoneEngine.Nodes;

namespace StoneEngine.GUI
{
    /// <summary>
    /// GUI 功能节点：承载 <see cref="UIDesktop"/> 与 Transform。
    /// <para>
    /// GUI 固定在屏幕坐标系，Transform 仅保留为节点通用结构（不参与 UI 布局）；
    /// 编辑器通过 <see cref="IEditorNodePolicy"/> 锁定 Transform 属性并进入 GUI 控件编辑模式。
    /// </para>
    /// </summary>
    [OnlyAcceptComponent(typeof(UIDesktop))]
    public sealed class GUIDesktop : Node, IEditorNodePolicy
    {
        /// <summary>创建 GUI 功能节点。</summary>
        public GUIDesktop() { }

        /// <summary>创建带稳定 Guid 的 GUI 功能节点（场景/存档重建用）。</summary>
        public GUIDesktop(Guid guid) : base(guid) { }

        /// <inheritdoc />
        public string ViewportMode => EditorViewportModes.GuiControls;

        /// <inheritdoc />
        public bool IsTransformLocked => true;

        /// <inheritdoc />
        public bool IsComponentLocked(string componentTypeKey)
            => string.Equals(componentTypeKey, typeof(StoneEngine.Components.Transform).FullName,
                StringComparison.Ordinal);
    }
}
