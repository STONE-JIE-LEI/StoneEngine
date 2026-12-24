using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace StoneEngine.Skeletal
{
    /// <summary>
    /// 骨骼网格顶点：位置（世界空间，z=0）+ 直通 alpha 顶点色（light）+ 图集 UV + 双色暗色 DarkColor（P3a-1）。
    /// <para>
    /// 布局：Position(Vector3)@0、Color@12（COLOR0）、TexCoord(Vector2)@16、DarkColor@24（COLOR1），stride = 28。
    /// Color 是最终 light tint（slot × attachment × 组件 Tint × Opacity，见 SkeletalVertexAssembler.ComposeColor）；
    /// DarkColor 是 slot.DarkColor × Tint（白=双色关闭/旧路径；见 SkeletalColorMath.ComposeDarkColor）。
    /// </para>
    /// </summary>
    public struct SkeletalVertex : IVertexType
    {
        /// <summary>世界空间位置（z = 0）。</summary>
        public Vector3 Position;
        /// <summary>light 顶点色（直通 alpha，配合 PS 输出 tex.rgb * Color.rgb / tex.a * Color.a）。</summary>
        public Color Color;
        /// <summary>图集 UV（原点页左上、+u 右、+v 下）。</summary>
        public Vector2 TexCoord;
        /// <summary>双色暗色（COLOR1）；RGB 全 255（白）= 双色关闭（旧路径）。alpha 不参与着色。默认白。</summary>
        public Color DarkColor;

        /// <summary>默认构造（兼容数组/泛型初始化）：DarkColor 设为白（双色关闭）。</summary>
        public SkeletalVertex()
        {
            Position = default;
            Color = Color.White;
            TexCoord = default;
            DarkColor = Color.White;
        }

        /// <summary>旧 P1/P2 构造（DarkColor=白 → 旧路径，逐字节不变）。</summary>
        public SkeletalVertex(Vector3 position, Vector2 texCoord, Color color)
            : this(position, texCoord, color, Color.White)
        {
        }

        /// <summary>P3a-1 构造（含双色暗色）。</summary>
        public SkeletalVertex(Vector3 position, Vector2 texCoord, Color color, Color darkColor)
        {
            Position = position;
            TexCoord = texCoord;
            Color = color;
            DarkColor = darkColor;
        }

        /// <summary>顶点步长（字节）：3*4 + 4 + 2*4 + 4 = 28。</summary>
        public const int SizeInBytes = 28;

        /// <summary>手写顶点声明：POSITION0@0、COLOR0@12、TEXCOORD0@16、COLOR1@24（与 skeletal.fx 输入签名一致）。</summary>
        public static readonly VertexDeclaration Layout = new VertexDeclaration(
            new VertexElement(0, VertexElementFormat.Vector3, VertexElementUsage.Position, 0),
            new VertexElement(12, VertexElementFormat.Color, VertexElementUsage.Color, 0),
            new VertexElement(16, VertexElementFormat.Vector2, VertexElementUsage.TextureCoordinate, 0),
            new VertexElement(24, VertexElementFormat.Color, VertexElementUsage.Color, 1));

        /// <inheritdoc />
        public VertexDeclaration VertexDeclaration => Layout;
    }
}
