using Microsoft.Xna.Framework;
using StoneEngine.Components;
using StoneEngine.Editor.Scenes;
using StoneEngine.Nodes;
using StoneEngine.Rendering;

namespace StoneEngine.Editor.SceneViewport
{
    /// <summary>
    /// 组件编辑器适配器（Gizmo Provider）：为某类组件提供「编辑视口内的可视化 + 拾取 + 拖拽」。
    /// 编辑器不认识组件，只把组件实例交给匹配的 Provider（<see cref="CanEdit"/> 分发）。
    /// 绘制在编辑器叠层（<see cref="DebugDraw.World"/> 世界空间，与引擎渲染完全分离）；
    /// 拖拽写回经编辑器数据管线（EditorApp.SetProperty → 命令栈 → 存档），组件行为仍在引擎。
    /// 由 <see cref="GizmoController"/>（调度器）逐帧驱动：收集选中节点的全部组件 → 按 Provider 分发。
    /// </summary>
    public interface IComponentGizmo
    {
        /// <summary>是否负责该组件实例（按实例类型/内容判断）。</summary>
        bool CanEdit(IComponent component);

        /// <summary>绘制组件可视化（世界空间；句柄尺寸自行按相机缩放除以 zoom 保持屏幕恒定）。</summary>
        void Draw(DebugDraw g, EditorScene scene, Node node, IComponent component, bool active);

        /// <summary>屏幕坐标是否命中本 Provider 的任一可拖拽手柄（视口拾取门控 + 拖拽开始判定）。</summary>
        bool Pick(Node node, IComponent component, Camera2D cam, Vector2 mouseScreen);

        /// <summary>开始拖拽（记录初值/锚点）。</summary>
        void BeginDrag(Node node, IComponent component, Camera2D cam, Vector2 mouseScreen);

        /// <summary>拖拽中：按鼠标增量实时更新（提交时统一入命令栈）。</summary>
        void UpdateDrag(Node node, IComponent component, Camera2D cam, Vector2 mouseScreen);

        /// <summary>拖拽结束：将最终值经 EditorApp 写入文档（撤销/存档）。</summary>
        void CommitDrag(Node node, IComponent component);

        /// <summary>
        /// 取消拖拽：<b>不写入文档、不进撤销栈</b>，把组件还原到 <see cref="BeginDrag"/> 时的初值。
        /// <para>
        /// 用于"切换编辑作用域 / 失焦 / 按 Esc"这类中断：这些场景下用户并不想提交半截拖拽。
        /// 默认实现退化为 <see cref="CommitDrag"/>（既有 Provider 无需改动即兼容）；
        /// 真正能还原的 Provider（如 TransformGizmo）覆写它。
        /// </para>
        /// </summary>
        void CancelDrag(Node node, IComponent component) => CommitDrag(node, component);
    }
}