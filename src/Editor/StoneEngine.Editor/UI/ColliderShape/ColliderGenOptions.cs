using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
// ★ 编辑器工程同样开了 UseWindowsForms ⇒ Rectangle 在 System.Drawing 与 MonoGame 之间歧义，用别名钉住。
using Rectangle = Microsoft.Xna.Framework.Rectangle;

namespace StoneEngine.Editor.UI.ColliderShape
{
    /// <summary><b>形状来源</b>（碰撞体生成器的输入通道）。</summary>
    public enum ColliderShapeSource
    {
        /// <summary>绘制尺寸（Sprite 的 Size / Text 的排版盒）。最廉价，无需像素。</summary>
        Bounds = 0,

        /// <summary>
        /// <b>紧致矩形</b>：把绘制区域收缩到非透明像素包围盒
        /// （复用 <c>SepaAtlasUtils.TrimOpaque</c>，与图集分割面板同款口径）。
        /// </summary>
        TightBounds = 1,

        /// <summary>
        /// <b>真实轮廓</b>：alpha 阈值 → 凸包 → 抽稀（需像素源；<b>Text 没有像素源</b>）。
        /// </summary>
        Outline = 2,
    }

    /// <summary><b>碰撞形状种类</b>（生成结果）。</summary>
    public enum ColliderShapeKind
    {
        /// <summary>按来源自动决定（Outline⇒多边形，其余⇒矩形）。</summary>
        Auto = 0,
        /// <summary>矩形。</summary>
        Box = 1,
        /// <summary>圆形。</summary>
        Circle = 2,
        /// <summary>多边形（凸）。</summary>
        Polygon = 3,
    }

    /// <summary>
    /// <b>碰撞体生成参数</b>（对话框的全部可调项；<see cref="ResolveKind"/> 是纯函数，可无窗口断言）。
    /// </summary>
    public sealed record ColliderGenOptions
    {
        /// <summary>形状来源（默认 <see cref="ColliderShapeSource.Bounds"/>）。</summary>
        public ColliderShapeSource Source { get; init; } = ColliderShapeSource.Bounds;

        /// <summary>目标形状（默认 <see cref="ColliderShapeKind.Auto"/>）。</summary>
        public ColliderShapeKind Shape { get; init; } = ColliderShapeKind.Auto;

        /// <summary>边缘留白（像素，可正可负；负值=内缩）。</summary>
        public float Padding { get; init; }

        /// <summary>alpha 阈值（1~255；越大越"瘦"，用于 Outline / TightBounds）。</summary>
        public int AlphaThreshold { get; init; } = 8;

        /// <summary>抽稀容差（像素，0~8；仅 Outline 有效）。</summary>
        public float RdpEpsilon { get; init; } = 1.5f;

        /// <summary>多边形顶点数上限（4~64；仅 Outline 有效，超出则继续抽稀）。</summary>
        public int MaxVertices { get; init; } = 16;

        /// <summary>
        /// <b>适配实际尺寸</b>：勾选后碰撞体按「节点世界缩放 × 精灵 <c>Scale</c>」放大/缩小，
        /// 与屏幕上看到的精灵尺寸一致（<b>默认 false</b>，opt-in）。
        /// <para>
        /// 为什么需要它：碰撞体是<b>世界单位</b>几何，而 Aether 的 Fixture 不会跟随节点缩放
        /// （<c>RigidBody2D</c> 只按镜像属性建夹具）⇒ 缩放过的节点若不勾选，碰撞体会停留在"未缩放"尺寸。
        /// </para>
        /// </summary>
        public bool MatchRenderedScale { get; init; }

        /// <summary>
        /// <b>形状解析（纯函数）</b>：<c>Auto</c> 时按来源决定——
        /// Outline⇒多边形，Bounds / TightBounds⇒矩形；显式指定的形状原样保留。
        /// </summary>
        public ColliderShapeKind ResolveKind()
        {
            if (Shape != ColliderShapeKind.Auto) return Shape;
            return Source == ColliderShapeSource.Outline ? ColliderShapeKind.Polygon : ColliderShapeKind.Box;
        }
    }

    /// <summary>
    /// <b>碰撞体生成结果</b>（对话框 → 写回之间的载体；预览与写回共用同一份，避免"预览与实际写入不一致"）。
    /// </summary>
    public sealed class ColliderGenResult
    {
        /// <summary>形状种类（已解析，非 <see cref="ColliderShapeKind.Auto"/>）。</summary>
        public ColliderShapeKind Kind { get; set; } = ColliderShapeKind.Box;

        /// <summary>矩形尺寸（像素）。</summary>
        public Vector2 BoxSize { get; set; }

        /// <summary>矩形中心偏移（像素，相对节点原点）。</summary>
        public Vector2 BoxOffset { get; set; }

        /// <summary>圆半径（像素）。</summary>
        public float CircleRadius { get; set; }

        /// <summary>圆心偏移（像素，相对节点原点）。</summary>
        public Vector2 CircleOffset { get; set; }

        /// <summary>多边形顶点（像素，<b>以图形原点为中心</b>）。</summary>
        public List<Vector2> Vertices { get; set; } = new List<Vector2>();

        /// <summary>多边形整体偏移（像素，相对节点原点）。</summary>
        public Vector2 PolygonOffset { get; set; }

        /// <summary>生成所依据的源区域（<b>纹理坐标</b>；预览用）。</summary>
        public Rectangle SourceRect { get; set; }

        /// <summary>
        /// 预览用的多边形/矩形轮廓（<b>源区域局部坐标</b>，像素）：多边形给顶点，矩形/圆给包围盒四角。
        /// 预览与写回都从这里取，避免两套算法。
        /// </summary>
        public List<Vector2> PreviewOutline { get; set; } = new List<Vector2>();

        /// <summary>数据源是否支持像素轮廓（Text 为 false）。</summary>
        public bool CanUseOutline { get; set; }

        /// <summary>顶部提示（如"由 Animator 驱动，按整张纹理近似"）；无提示为空串。</summary>
        public string Notice { get; set; } = string.Empty;
    }
}
