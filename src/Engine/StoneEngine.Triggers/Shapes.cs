using Microsoft.Xna.Framework;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Nodes;
using System;

namespace StoneEngine.Triggers
{
    internal static class TriggerShapeTransform
    {
        /// <summary>本地形状点 → 世界点；scale=false 时只应用位移/旋转，不应用节点缩放。</summary>
        public static Vector2 LocalToWorld(Node owner, Vector2 local, bool scale)
        {
            if (scale) return owner.Transform.Local2DToWorld2D(local);
            var pos = owner.Transform.GetWorldPosition2D();
            float rot = owner.Transform.GetWorldRotation2D();
            return pos + Vector2.Transform(local, Matrix.CreateRotationZ(rot));
        }
    }

    /// <summary>
    /// 矩形判定框：以「中心 + 半宽半高」定义，本地中心相对节点原点（锚点 0.5,0.5，与引擎瓦片 / 相机约定一致）。
    /// </summary>
    /// <remarks>
    /// 世界矩形经节点变换合成，自动继承位移 / 旋转 / 均匀缩放；旋转后包围盒通过
    /// <see cref="GetWorldPolygon"/> 的真实顶点 AABB 计算得出。
    /// </remarks>
    public sealed class RectangleTriggerShape : ITriggerShape
    {
        /// <summary>
        /// 获取或设置形状中心相对所属节点的本地偏移（像素）。
        /// </summary>
        /// <value>本地偏移向量，默认 <see cref="Vector2.Zero"/>。</value>
        public Vector2 LocalOffset { get; set; }

        /// <summary>
        /// 世界投影是否跟随节点缩放（Trigger 场景默认 false：80×80 就是 80×80 世界像素）。
        /// </summary>
        public bool ScaleWithOwner { get; set; } = true;

        /// <summary>
        /// 获取或设置半宽（像素，本地空间，未含缩放前的原始尺寸）。
        /// </summary>
        /// <value>半宽，恒为非负数（构造时取绝对值）。</value>
        public float HalfWidth { get; set; }

        /// <summary>
        /// 获取或设置半高（像素，本地空间，未含缩放前的原始尺寸）。
        /// </summary>
        /// <value>半高，恒为非负数（构造时取绝对值）。</value>
        public float HalfHeight { get; set; }

        /// <summary>
        /// 以<b>默认尺寸</b>构造矩形判定框：中心在节点原点、全宽全高均为 <see cref="DefaultSize"/>（64 像素）。
        /// </summary>
        /// <remarks>
        /// 供「无参构造」场景使用 —— <see cref="Trigger"/> 的无参构造需要它作为默认形状，
        /// 而引擎约定组件应有无参构造以适配 <c>AddComponent&lt;T&gt;</c>（编辑器「添加组件」/ 场景资产反序列化都依赖它）。
        /// </remarks>
        public RectangleTriggerShape() : this(Vector2.Zero, DefaultSize, DefaultSize)
        {
        }

        /// <summary>默认判定框全尺寸（像素）。</summary>
        public const float DefaultSize = 64f;

        /// <summary>
        /// 以「中心偏移 + 全尺寸」构造矩形判定框。
        /// </summary>
        /// <param name="centerOffset">本地中心偏移（相对节点原点，单位像素）。</param>
        /// <param name="width">矩形全宽（像素，取绝对值）。</param>
        /// <param name="height">矩形全高（像素，取绝对值）。</param>
        /// <remarks><c>HalfWidth = |width| / 2</c>，<c>HalfHeight = |height| / 2</c>。</remarks>
        public RectangleTriggerShape(Vector2 centerOffset, float width, float height)
        {
            LocalOffset = centerOffset;
            HalfWidth = Math.Abs(width) * 0.5f;
            HalfHeight = Math.Abs(height) * 0.5f;
        }

        /// <summary>
        /// 以「中心偏移 + 半尺寸」构造矩形判定框。
        /// </summary>
        /// <param name="centerOffset">本地中心偏移（相对节点原点，单位像素）。</param>
        /// <param name="halfWidth">半宽（像素，取绝对值）。</param>
        /// <param name="halfHeight">半高（像素，取绝对值）。</param>
        /// <param name="half">占位标记，固定传 <see langword="true"/> 以区分全尺寸重载。</param>
        public RectangleTriggerShape(Vector2 centerOffset, float halfWidth, float halfHeight, bool half)
        {
            LocalOffset = centerOffset;
            HalfWidth = Math.Abs(halfWidth);
            HalfHeight = Math.Abs(halfHeight);
        }

        /// <summary>
        /// 获取该矩形在世界坐标系下的轴对齐包围盒。
        /// </summary>
        /// <param name="owner">拥有该形状的节点（提供世界变换）。</param>
        /// <returns>包含矩形四个世界顶点的最小 <see cref="RectangleF"/>（已含旋转 / 缩放）。</returns>
        public RectangleF GetWorldBounds(Node owner)
        {
            var center = owner.Transform.Local2DToWorld2D(LocalOffset);
            // 用多边形 AABB（已含旋转/缩放）作为精确包围盒
            return GetWorldPolygon(owner).GetBounds();
        }

        /// <summary>
        /// 将矩形转换为世界坐标系下的四顶点多边形。
        /// </summary>
        /// <param name="owner">拥有该形状的节点（提供世界变换）。</param>
        /// <returns>按顺时针 / 逆时针排列的 4 顶点 <see cref="PolygonF"/>。</returns>
        /// <remarks>
        /// 本地四角（<c>±HalfWidth, ±HalfHeight</c>）经 <see cref="Transform.Local2DToWorld2D"/> 变换，
        /// 继承节点的旋转与均匀缩放。
        /// </remarks>
        public PolygonF GetWorldPolygon(Node owner)
        {
            // 本地四角 → 世界坐标（可选择继承缩放；Trigger 默认按世界尺寸）
            Vector2 hx = new Vector2(HalfWidth, 0f);
            Vector2 hy = new Vector2(0f, HalfHeight);
            var p0 = TriggerShapeTransform.LocalToWorld(owner, LocalOffset - hx - hy, ScaleWithOwner);
            var p1 = TriggerShapeTransform.LocalToWorld(owner, LocalOffset + hx - hy, ScaleWithOwner);
            var p2 = TriggerShapeTransform.LocalToWorld(owner, LocalOffset + hx + hy, ScaleWithOwner);
            var p3 = TriggerShapeTransform.LocalToWorld(owner, LocalOffset - hx + hy, ScaleWithOwner);
            return new PolygonF(p0, p1, p2, p3);
        }

        /// <summary>
        /// 判断某世界坐标点是否落在矩形内（精确，含边界）。
        /// </summary>
        /// <param name="owner">拥有该形状的节点（提供世界变换）。</param>
        /// <param name="worldPoint">待测试的世界坐标点。</param>
        /// <returns>点位于矩形内则返回 <see langword="true"/>，否则 <see langword="false"/>。</returns>
        public bool ContainsWorldPoint(Node owner, Vector2 worldPoint)
        {
            return GetWorldPolygon(owner).Contains(worldPoint);
        }
    }

    /// <summary>
    /// 圆形判定框：以「中心 + 半径」定义（半径随节点均匀缩放等比变化）。
    /// </summary>
    /// <remarks>
    /// 圆形无法直接表达为原生多边形，故用正 <see cref="Segments"/> 边形近似，兼顾精度与性能。
    /// 半径在世界空间的等效大小随节点世界缩放（XY 均值）等比变化。
    /// </remarks>
    public sealed class CircleTriggerShape : ITriggerShape
    {
        /// <summary>
        /// 获取或设置形状中心相对所属节点的本地偏移（像素）。
        /// </summary>
        /// <value>本地偏移向量，默认 <see cref="Vector2.Zero"/>。</value>
        public Vector2 LocalOffset { get; set; }

        /// <summary>世界投影是否跟随节点缩放；Trigger 场景默认 false。</summary>
        public bool ScaleWithOwner { get; set; } = true;

        /// <summary>
        /// 获取或设置半径（像素，本地空间，未含缩放前的原始尺寸）。
        /// </summary>
        /// <value>半径，恒为非负数（构造时取绝对值）。</value>
        public float Radius { get; set; }

        /// <summary>
        /// 获取或设置圆近似为多边形的边数。
        /// </summary>
        /// <value>边数，默认 16；构造或检测时取 <c>Max(3, Segments)</c>。</value>
        public int Segments { get; set; } = 16;

        /// <summary>
        /// 以「中心偏移 + 半径」构造圆形判定框。
        /// </summary>
        /// <param name="centerOffset">本地中心偏移（相对节点原点，单位像素）。</param>
        /// <param name="radius">半径（像素，取绝对值）。</param>
        public CircleTriggerShape(Vector2 centerOffset, float radius)
        {
            LocalOffset = centerOffset;
            Radius = Math.Abs(radius);
        }

        /// <summary>
        /// 获取该圆在世界坐标系下的轴对齐包围盒。
        /// </summary>
        /// <param name="owner">拥有该形状的节点（提供世界变换）。</param>
        /// <returns>包含近似多边形顶点的最小 <see cref="RectangleF"/>。</returns>
        public RectangleF GetWorldBounds(Node owner)
        {
            return GetWorldPolygon(owner).GetBounds();
        }

        /// <summary>
        /// 将圆转换为世界坐标系下的正多边形近似。
        /// </summary>
        /// <param name="owner">拥有该形状的节点（提供世界变换）。</param>
        /// <returns><see cref="Segments"/> 边形的 <see cref="PolygonF"/>，顶点按角度均匀分布。</returns>
        /// <remarks>
        /// 半径随节点世界缩放等比变化（取世界缩放 XY 均值），
        /// 因此非均匀缩放下仍可得到近似正确的投影半径。
        /// </remarks>
        public PolygonF GetWorldPolygon(Node owner)
        {
            var center = TriggerShapeTransform.LocalToWorld(owner, LocalOffset, ScaleWithOwner);
            // 半径随节点世界缩放等比变化（触发器的世界尺寸模式则保持原始像素半径）
            var ws = owner.Transform.GetWorldScale2D();
            float r = ScaleWithOwner ? Radius * (ws.X + ws.Y) * 0.5f : Radius;
            int seg = Math.Max(3, Segments);
            var verts = new Vector2[seg];
            for (int i = 0; i < seg; i++)
            {
                float a = (float)(i / (double)seg * Math.PI * 2);
                verts[i] = center + new Vector2((float)Math.Cos(a) * r, (float)Math.Sin(a) * r);
            }
            return new PolygonF(verts);
        }

        /// <summary>
        /// 判断某世界坐标点是否落在圆内（精确，含边界）。
        /// </summary>
        /// <param name="owner">拥有该形状的节点（提供世界变换）。</param>
        /// <param name="worldPoint">待测试的世界坐标点。</param>
        /// <returns>点位于圆内则返回 <see langword="true"/>，否则 <see langword="false"/>。</returns>
        public bool ContainsWorldPoint(Node owner, Vector2 worldPoint)
        {
            return GetWorldPolygon(owner).Contains(worldPoint);
        }
    }

    /// <summary>
    /// 多边形判定框：以相对节点的本地顶点序列定义，世界坐标经节点变换合成。
    /// </summary>
    /// <remarks>
    /// 适合不规则区域（如斜坡触发带、扇形检测区、自定义凸 / 凹多边形区域）。
    /// 顶点顺序应保持环绕一致（顺 / 逆时针均可，由 <see cref="PolygonF"/> 内部约定处理）。
    /// </remarks>
    public sealed class PolygonTriggerShape : ITriggerShape
    {
        /// <summary>
        /// 获取或设置形状整体平移的本地中心偏移（像素）。
        /// </summary>
        /// <value>本地偏移向量，默认 <see cref="Vector2.Zero"/>；叠加在所有顶点之上。</value>
        public Vector2 LocalOffset { get; set; }

        /// <summary>世界投影是否跟随节点缩放；Trigger 场景默认 false。</summary>
        public bool ScaleWithOwner { get; set; } = true;

        /// <summary>
        /// 获取或设置本地顶点序列（相对节点原点，未含 <see cref="LocalOffset"/>；至少 3 个）。
        /// </summary>
        /// <value>顶点数组，构造后不可为 <see langword="null"/> 且长度不少于 3。</value>
        public Vector2[] LocalVertices { get; set; }

        /// <summary>
        /// 以本地顶点序列构造多边形判定框。
        /// </summary>
        /// <param name="localVertices">本地顶点数组（相对节点原点，不包括 <paramref name="centerOffset"/>），至少需要 3 个。</param>
        /// <param name="centerOffset">整体平移的本地中心偏移（默认 <see cref="Vector2.Zero"/>）。</param>
        /// <exception cref="ArgumentException">当 <paramref name="localVertices"/> 为 <see langword="null"/> 或长度小于 3 时抛出。</exception>
        public PolygonTriggerShape(Vector2[] localVertices, Vector2 centerOffset = default)
        {
            if (localVertices == null || localVertices.Length < 3)
                throw new ArgumentException("多边形判定框至少需要 3 个顶点。", nameof(localVertices));
            LocalVertices = localVertices;
            LocalOffset = centerOffset;
        }

        /// <summary>
        /// 获取该多边形在世界坐标系下的轴对齐包围盒。
        /// </summary>
        /// <param name="owner">拥有该形状的节点（提供世界变换）。</param>
        /// <returns>包含全部世界顶点的最小 <see cref="RectangleF"/>。</returns>
        public RectangleF GetWorldBounds(Node owner)
        {
            return GetWorldPolygon(owner).GetBounds();
        }

        /// <summary>
        /// 将本地多边形转换为世界坐标系下的多边形。
        /// </summary>
        /// <param name="owner">拥有该形状的节点（提供世界变换）。</param>
        /// <returns>每个顶点经 <see cref="Transform.Local2DToWorld2D"/> 变换后的 <see cref="PolygonF"/>。</returns>
        /// <remarks>
        /// 每个顶点先做 <c>localVertex + LocalOffset</c>，再经节点变换合成世界坐标，
        /// 自动继承位移 / 旋转 / 缩放。
        /// </remarks>
        public PolygonF GetWorldPolygon(Node owner)
        {
            var verts = new Vector2[LocalVertices.Length];
            for (int i = 0; i < LocalVertices.Length; i++)
            {
                verts[i] = TriggerShapeTransform.LocalToWorld(owner,
                    LocalVertices[i] + LocalOffset, ScaleWithOwner);
            }
            return new PolygonF(verts);
        }

        /// <summary>
        /// 判断某世界坐标点是否落在多边形内（精确，含边界）。
        /// </summary>
        /// <param name="owner">拥有该形状的节点（提供世界变换）。</param>
        /// <param name="worldPoint">待测试的世界坐标点。</param>
        /// <returns>点位于多边形内则返回 <see langword="true"/>，否则 <see langword="false"/>。</returns>
        public bool ContainsWorldPoint(Node owner, Vector2 worldPoint)
        {
            return GetWorldPolygon(owner).Contains(worldPoint);
        }
    }
}
