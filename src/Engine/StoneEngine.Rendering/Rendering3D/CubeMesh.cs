using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace StoneEngine.Rendering.Rendering3D
{
    /// <summary>
    /// <b>单位立方体网格</b>（棱长 1，中心在原点，包围盒 <c>[-0.5,+0.5]^3</c>）：
    /// 24 顶点（每面 4 个<b>独立</b>顶点 ⇒ 可做平面色，不被相邻面插值污染）+ 36 索引（每面 2 个三角形）。
    /// <para>
    /// 顶点布局：面 <c>f</c> 的 4 个顶点占 <c>[f*4, f*4+4)</c>，面序与 <see cref="FaceNormals"/> 一致
    /// （+X, -X, +Y, -Y, +Z, -Z）；索引布局固定为每面 <c>(0,2,1)+(0,3,2)</c>。
    /// </para>
    /// <para>
    /// ★ 缠绕方向 = <b>从外侧看顺时针</b>（CW from outside，等价"三角形叉积法线 = 面外法线的反向"）：
    /// 这是 MonoGame/WindowsDX 的既有正面约定 —— D3D11 默认 <c>FrontCounterClockwise=false</c>，
    /// 正面 = 屏幕空间（渲染目标坐标，Y 向下）顺时针的三角形；渲染器的
    /// <c>RasterizerState.CullCounterClockwise</c>（剔除屏幕逆时针面）配本缠绕 ⇒ 外侧可见。
    /// 该性质由 ConsoleVerify N1 段（N1.1~N1.5）逐面断言钉住。
    /// </para>
    /// <para>
    /// ★ 缠绕写反的真实症状（本模块踩过，RT 像素回读实测）：面朝相机的面全部被当背面剔除，
    /// 画面只剩背向相机的<b>内壁</b>（左/右墙、底面、远墙是内壁色；近面与顶面完全缺失），
    /// 即"看到盒子里面"——不是黑屏也不是报错，极易误判为相机朝向问题。
    /// </para>
    /// <para>
    /// <b>纯数据、无 GPU 依赖</b>：可在控制台直接断言；渲染侧复用缓存数组（<see cref="Vertices"/> /
    /// <see cref="Indices"/>），不逐帧分配。
    /// </para>
    /// </summary>
    public static class CubeMesh
    {
        /// <summary>顶点数（6 面 × 4）。</summary>
        public const int VertexCount = 24;

        /// <summary>索引数（6 面 × 2 三角形 × 3）。</summary>
        public const int IndexCount = 36;

        /// <summary>三角形数（6 面 × 2）。</summary>
        public const int TriangleCount = 12;

        /// <summary>
        /// 6 个面的<b>外</b>法线（顺序 = 顶点段顺序）：+X, -X, +Y, -Y, +Z, -Z。
        /// </summary>
        public static readonly Vector3[] FaceNormals =
        {
            new Vector3( 1f,  0f,  0f),
            new Vector3(-1f,  0f,  0f),
            new Vector3( 0f,  1f,  0f),
            new Vector3( 0f, -1f,  0f),
            new Vector3( 0f,  0f,  1f),
            new Vector3( 0f,  0f, -1f),
        };

        /// <summary>
        /// 6 个面的平面色（互不相同 ⇒ 肉眼一眼能确认 3D 真的在渲染、且面朝向没画错）。
        /// </summary>
        public static readonly Color[] FaceColors =
        {
            new Color(224,  86,  86),   // +X 红
            new Color( 86, 198, 198),   // -X 青
            new Color(126, 200,  96),   // +Y 绿
            new Color(198, 110, 200),   // -Y 品红
            new Color( 92, 140, 232),   // +Z 蓝
            new Color(232, 198,  92),   // -Z 黄
        };

        // 每面的两个切向 (u, v)：满足 u × v = 面外法线（纯几何性质，与缠绕无关）；
        // 缠绕取"从外侧看顺时针"（CW from outside）⇒ 索引为 (0,2,1)+(0,3,2)（见 Build）
        private static readonly Vector3[] FaceTangentU =
        {
            new Vector3(0f, 1f, 0f),   // +X: Y × Z = +X
            new Vector3(0f, 0f, 1f),   // -X: Z × Y = -X
            new Vector3(0f, 0f, 1f),   // +Y: Z × X = +Y
            new Vector3(1f, 0f, 0f),   // -Y: X × Z = -Y
            new Vector3(1f, 0f, 0f),   // +Z: X × Y = +Z
            new Vector3(0f, 1f, 0f),   // -Z: Y × X = -Z
        };

        private static readonly Vector3[] FaceTangentV =
        {
            new Vector3(0f, 0f, 1f),
            new Vector3(0f, 1f, 0f),
            new Vector3(1f, 0f, 0f),
            new Vector3(0f, 0f, 1f),
            new Vector3(0f, 1f, 0f),
            new Vector3(1f, 0f, 0f),
        };

        private static VertexPositionColor[]? _vertices;
        private static short[]? _indices;

        /// <summary>顶点缓存（渲染侧复用，不逐帧分配）。</summary>
        public static VertexPositionColor[] Vertices => _vertices ??= Build().Vertices;

        /// <summary>索引缓存（渲染侧复用，不逐帧分配）。</summary>
        public static short[] Indices => _indices ??= Build().Indices;

        /// <summary>
        /// 生成一份网格数据（顶点 + 索引）。
        /// <para>与 <see cref="Vertices"/>/<see cref="Indices"/> 内容一致；断言侧用本方法（拿独立副本，避免被测对象被外部改动）。</para>
        /// </summary>
        public static (VertexPositionColor[] Vertices, short[] Indices) Create() => Build();

        private static (VertexPositionColor[] Vertices, short[] Indices) Build()
        {
            var verts = new VertexPositionColor[VertexCount];
            var indices = new short[IndexCount];

            for (int f = 0; f < 6; f++)
            {
                Vector3 n = FaceNormals[f];
                Vector3 u = FaceTangentU[f];
                Vector3 v = FaceTangentV[f];
                Vector3 center = n * 0.5f;                 // 面心（单位立方体 ⇒ 距原点 0.5）
                Color color = FaceColors[f];

                // 顶点槽位（u/v 平面内的正方形）：(0,0) → (1,0) → (1,1) → (0,1)
                int b = f * 4;
                verts[b + 0] = new VertexPositionColor(center - u * 0.5f - v * 0.5f, color);
                verts[b + 1] = new VertexPositionColor(center + u * 0.5f - v * 0.5f, color);
                verts[b + 2] = new VertexPositionColor(center + u * 0.5f + v * 0.5f, color);
                verts[b + 3] = new VertexPositionColor(center - u * 0.5f + v * 0.5f, color);

                // 索引 = 槽位顺序 (0,1,2)/(0,2,3) 的反序 ⇒ 从外侧看顺时针（CW from outside）：
                // 三角形叉积 = 面外法线的反向，配 MonoGame CullCounterClockwise（剔除屏幕逆时针面）外侧可见
                int ib = f * 6;
                indices[ib + 0] = (short)(b + 0);
                indices[ib + 1] = (short)(b + 2);
                indices[ib + 2] = (short)(b + 1);
                indices[ib + 3] = (short)(b + 0);
                indices[ib + 4] = (short)(b + 3);
                indices[ib + 5] = (short)(b + 2);
            }

            return (verts, indices);
        }
    }
}
