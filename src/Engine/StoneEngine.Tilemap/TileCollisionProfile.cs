using Microsoft.Xna.Framework;

namespace StoneEngine.Tilemap
{
    /// <summary>
    /// 瓦片碰撞形状种类。顶点均以"瓦片局部归一化坐标"定义（[0,1]×[0,1]，
    /// (0,0)=瓦片左上，(1,1)=瓦片右下，Y 向下），构建时按瓦片像素尺寸缩放。
    /// <para>
    /// 斜坡语义（Y-down 坐标，"上升"指沿该方向行进时地面升高）：
    /// <list type="bullet">
    /// <item><see cref="Slope45UpR"/>：向右上升，实心为右下三角，表面边 (0,1)→(1,0)。</item>
    /// <item><see cref="Slope45UpL"/>：向左上升（水平镜像）。</item>
    /// <item><see cref="Slope22UpR_Low"/>：向右缓坡的"低半块"，表面边 (0,1)→(1,0.5)。</item>
    /// <item><see cref="Slope22UpR_High"/>：向右缓坡的"高半块"，表面边 (0,0.5)→(1,0)。</item>
    /// <item><see cref="Slope22UpL_Low"/> / <see cref="Slope22UpL_High"/>：水平镜像。</item>
    /// </list>
    /// 22.5° 斜坡由 Low+High 两块拼接成完整缓坡（每块抬升半格）。
    /// </para>
    /// </summary>
    public enum TileCollisionShape : byte
    {
        /// <summary>实心盒（无 profile 瓦片的默认等价形状，参与 Merged 行合并）。</summary>
        Box = 0,

        /// <summary>无碰撞（碰撞层上的装饰瓦片直接跳过，不生成刚体）。</summary>
        None = 1,

        /// <summary>45° 斜坡，向右上升（实心右下三角）。</summary>
        Slope45UpR = 2,

        /// <summary>45° 斜坡，向左上升（实心左下三角）。</summary>
        Slope45UpL = 3,

        /// <summary>22.5° 缓坡（向右上升）低半块：实心三角 [(0,1),(1,0.5),(1,1)]。</summary>
        Slope22UpR_Low = 4,

        /// <summary>22.5° 缓坡（向右上升）高半块：实心四边形 [(0,0.5),(1,0),(1,1),(0,1)]。</summary>
        Slope22UpR_High = 5,

        /// <summary>22.5° 缓坡（向左上升）低半块：实心三角 [(1,1),(0,0.5),(0,1)]。</summary>
        Slope22UpL_Low = 6,

        /// <summary>22.5° 缓坡（向左上升）高半块：实心四边形 [(1,0.5),(0,0),(0,1),(1,1)]。</summary>
        Slope22UpL_High = 7,

        /// <summary>下半砖：底部半高矩形 [(0,0.5),(1,0.5),(1,1),(0,1)]。</summary>
        HalfSlab = 8,

        /// <summary>单边平台：顶部四分之一薄板 + <see cref="TileCollisionProfile.OneWay"/>=true（从下方可穿、上方可站）。</summary>
        Platform = 9,

        /// <summary>自定义凸多边形：顶点取自 <see cref="TileCollisionProfile.Vertices"/>（梯形等形状）。</summary>
        Custom = 10,
    }

    /// <summary>
    /// 单个瓦片的碰撞剖面：形状种类 + 物理材质覆盖 + 单边标志。
    /// <para>
    /// 承载于 <see cref="TilesetData.TileCollisionProfiles"/>（键 = 瓦片局部 ID，即 gid - FirstGid），
    /// 来源：TMX 导入解析（tiles[].properties 约定属性）或运行时构造；经 Setmx v7 瓦片集段持久化。
    /// 无 profile 的瓦片等价于 <see cref="TileCollisionShape.Box"/>。
    /// </para>
    /// </summary>
    public sealed class TileCollisionProfile
    {
        /// <summary>碰撞形状种类（默认实心盒）。</summary>
        public TileCollisionShape Shape { get; set; } = TileCollisionShape.Box;

        /// <summary>
        /// 单边（one-way）碰撞：仅阻挡"从上方落下"的动态体，向上穿越放行。
        /// <see cref="TileCollisionShape.Platform"/> 默认为 true，其他形状可显式开启。
        /// </summary>
        public bool OneWay { get; set; }

        /// <summary>摩擦系数覆盖；null = 继承 <c>TileMapCollision2D.Friction</c> 组件默认值。</summary>
        public float? Friction { get; set; }

        /// <summary>弹性系数覆盖；null = 继承 <c>TileMapCollision2D.Restitution</c> 组件默认值。</summary>
        public float? Restitution { get; set; }

        /// <summary>
        /// <see cref="TileCollisionShape.Custom"/> 的顶点表：瓦片局部归一化坐标 [0,1]，
        /// 限凸多边形（Aether CreatePolygon 要求凸性）。其他形状忽略此字段。
        /// </summary>
        public Vector2[]? Vertices { get; set; }

        /// <summary>创建默认剖面（实心盒，材质继承）。</summary>
        public TileCollisionProfile() { }

        /// <summary>按形状创建剖面（快捷构造）。</summary>
        public TileCollisionProfile(TileCollisionShape shape, bool oneWay = false)
        {
            Shape = shape;
            OneWay = oneWay || shape == TileCollisionShape.Platform;
        }
    }
}
