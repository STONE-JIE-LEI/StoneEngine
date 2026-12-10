using System;

namespace StoneEngine.Editor.SceneViewport
{
    /// <summary>编辑器当前所处的交互作用域。</summary>
    public enum EditorScopeKind
    {
        /// <summary>常规场景编辑：节点 Gizmo 可拖、节点可拾取、相机可操作。</summary>
        Scene,

        /// <summary>画布内容编辑：左键归画布（图元/手柄），节点 Gizmo 降为不可拖的轮廓。</summary>
        CanvasContent,
    }

    /// <summary>退出画布内容编辑的原因（写日志与自检断言用）。</summary>
    public enum CanvasScopeExitReason
    {
        /// <summary>按 Esc。</summary>
        UserEscape,
        /// <summary>双击画布内容区之外。</summary>
        DoubleClickBlank,
        /// <summary>选中了别的节点。</summary>
        SelectionChanged,
        /// <summary>开始 Play / 预览。</summary>
        PlayStarted,
        /// <summary>画布节点被删除。</summary>
        NodeRemoved,
        /// <summary>资产被解绑或装载失败。</summary>
        AssetUnbound,
        /// <summary>编辑面板被关闭。</summary>
        PanelClosed,
        /// <summary>代码/自检直接调用。</summary>
        Api,
    }

    /// <summary>
    /// 编辑器交互作用域（<b>唯一</b>的"当前在编辑什么"状态）。
    /// <para>
    /// 引入它的原因：此前画布同时用 <c>CanvasEditMode</c>（长期布尔）+ <c>CanvasPointerConsumed</c>（单帧标志）
    /// 表达"左键归画布"，两者是同一件事的两种说法，必然出现"作用域说归画布、本帧标志说不归"的矛盾。
    /// 现在归属由<b>状态</b>决定：<see cref="CanvasContent"/> 下左键永远归画布，
    /// <see cref="Scene"/> 下画布完全不参与拾取（进入内容编辑只能靠双击/面板按钮/Tab）。
    /// </para>
    /// <para>
    /// 与之配套的规则：场景作用域下节点 Gizmo 永远可达（安全出口）；
    /// 内容编辑作用域下节点 Gizmo 只画淡色轮廓、不可拖不可拾取（避免"想编辑图元却拖动了节点"）。
    /// </para>
    /// </summary>
    public readonly struct EditorScope
    {
        private EditorScope(EditorScopeKind kind, Guid? canvasNodeGuid)
        {
            Kind = kind;
            CanvasNodeGuid = canvasNodeGuid;
        }

        /// <summary>作用域种类。</summary>
        public EditorScopeKind Kind { get; }

        /// <summary>画布内容编辑时所属节点；场景作用域为 null。</summary>
        public Guid? CanvasNodeGuid { get; }

        /// <summary>是否处于画布内容编辑。</summary>
        public bool IsCanvasContent => Kind == EditorScopeKind.CanvasContent;

        /// <summary>常规场景编辑（默认）。</summary>
        public static readonly EditorScope Scene = new(EditorScopeKind.Scene, null);

        /// <summary>进入指定画布节点的内容编辑。</summary>
        /// <param name="nodeGuid">画布节点 Guid。</param>
        public static EditorScope CanvasContent(Guid nodeGuid)
            => new(EditorScopeKind.CanvasContent, nodeGuid);

        /// <summary>当前作用域是否属于该节点（内容编辑且 Guid 相同）。</summary>
        /// <param name="guid">待比较的节点 Guid。</param>
        public bool MatchesNode(Guid? guid)
            => IsCanvasContent && guid.HasValue && CanvasNodeGuid.HasValue && CanvasNodeGuid.Value == guid.Value;
    }
}
