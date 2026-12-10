using Microsoft.Xna.Framework;
using StoneEngine.Core;
using StoneEngine.Rendering;
using StoneEngine.Rendering.Canvas;
using System;

namespace StoneEngine.Editor.CanvasEdit
{
    /// <summary>
    /// 画布局部坐标 ↔ 编辑器视口像素 的变换（按 <see cref="CanvasSpaceMode"/> 分叉）。
    /// <para>
    /// 与 <see cref="CanvasRenderer"/> 的批级矩阵保持同一套语义，否则叠加层会与真实绘制错位：
    /// <list type="bullet">
    /// <item><b>World</b>：画布局部 → 节点世界矩阵 → 相机视图/呈现变换（与场景内容一起被相机带走）；</item>
    /// <item><b>Screen</b>：画布局部 → 节点世界矩阵（不乘相机；内容钉在虚拟分辨率设计空间）。</item>
    /// </list>
    /// </para>
    /// <para>
    /// 编辑器视口 RT 按虚拟分辨率渲染，因此 Screen 模式下"设计空间像素 = 视口像素"（1:1），
    /// 不需要额外的信箱换算。
    /// </para>
    /// </summary>
    public readonly struct CanvasViewTransform
    {
        private readonly Matrix _localToView;
        private readonly Matrix _viewToLocal;

        private CanvasViewTransform(Matrix localToView)
        {
            _localToView = localToView;
            _viewToLocal = SafeInvert(localToView);
        }

        /// <summary>
        /// 安全的矩阵求逆：<b>奇异矩阵（节点某轴 Scale = 0）不得返回 NaN</b>。
        /// <para>
        /// 为什么必须防：<c>Matrix.Invert</c> 对行列式 ≈ 0 的矩阵会得到 NaN/∞，
        /// 而 <c>ViewToLocal</c> 的 NaN 会一路污染拖拽坐标 → 写进 Transform → 矩阵退化
        /// → 图元"锁死在原点"且再也拖不回来（实测故障形态）。
        /// 退化时回退单位矩阵：拖拽方向会不准，但至少不会把数据写坏。
        /// </para>
        /// </summary>
        private static Matrix SafeInvert(Matrix m)
        {
            float determinant = m.M11 * m.M22 - m.M12 * m.M21;
            if (!float.IsFinite(determinant) || MathF.Abs(determinant) < 1e-6f)
            {
                System.Console.WriteLine("[Canvas] 画布变换矩阵奇异（节点 Scale 含 0？），已回退单位矩阵以免写坏坐标");
                return Matrix.Identity;
            }
            return Matrix.Invert(m);
        }

        /// <summary>画布局部 → 视口像素 的矩阵（可直接交给 DebugDraw 的变换链使用）。</summary>
        public Matrix Matrix => _localToView;

        /// <summary>
        /// 恒等变换：局部坐标就是视口像素。
        /// <para>用于 <see cref="CanvasSpaceMode.Screen"/> 的"屏幕空间工作区"参考框 ——
        /// 工作区永远画在视口 (0,0)-(W,H)，与节点位置、相机都无关。</para>
        /// </summary>
        public static CanvasViewTransform Identity => new(Matrix.Identity);

        /// <summary>构造变换。</summary>
        /// <param name="node">画布节点（取 Transform 与 Mode）。</param>
        /// <param name="camera">相机（World 模式需要；null 时退化为纯节点矩阵）。</param>
        public static CanvasViewTransform For(CanvasNode? node, ICamera2D? camera)
        {
            if (node == null) return new CanvasViewTransform(Matrix.Identity);

            var t = node.Transform;
            Vector2 pos = t?.GetWorldPosition2D() ?? Vector2.Zero;
            float rot = t?.GetWorldRotation2D() ?? 0f;
            Vector2 scale = t?.GetWorldScale2D() ?? Vector2.One;

            Matrix nodeWorld = Matrix.CreateScale(scale.X, scale.Y, 1f)
                             * Matrix.CreateRotationZ(rot)
                             * Matrix.CreateTranslation(pos.X, pos.Y, 0f);

            if (node.Mode == CanvasSpaceMode.Screen || camera == null)
                return new CanvasViewTransform(nodeWorld);

            return new CanvasViewTransform(nodeWorld * camera.GetViewToScreenMatrix());
        }

        /// <summary>画布局部坐标 → 视口像素。</summary>
        public Vector2 LocalToView(Vector2 local) => Vector2.Transform(local, _localToView);

        /// <summary>视口像素 → 画布局部坐标。</summary>
        public Vector2 ViewToLocal(Vector2 view) => Vector2.Transform(view, _viewToLocal);

        /// <summary>
        /// 屏幕像素长度换算为画布局部长度（用于"手柄恒定屏幕尺寸"与拾取容差）。
        /// 取 X/Y 两个方向的平均缩放，旋转不影响长度比例。
        /// </summary>
        public float ViewToLocalLength(float viewPixels)
        {
            float len = viewPixels / MathF.Max(0.0001f, ScaleX);
            return len;
        }

        /// <summary>变换矩阵在 X 方向的长度缩放（由矩阵基向量推导，含节点缩放与相机缩放）。</summary>
        private float ScaleX
        {
            get
            {
                var origin = Vector2.Transform(Vector2.Zero, _localToView);
                var unitX = Vector2.Transform(Vector2.UnitX, _localToView);
                return Vector2.Distance(origin, unitX);
            }
        }
    }
}
