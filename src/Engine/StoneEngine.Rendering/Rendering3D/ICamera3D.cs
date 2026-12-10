using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System;
using System.Collections.Generic;

namespace StoneEngine.Rendering.Rendering3D
{
    /// <summary>
    /// <b>通用三维相机契约</b>：<see cref="Renderer3D"/> 仅依赖本接口与下面两张通用数据类型
    /// （<see cref="Mesh3D"/> / <see cref="MeshInstance3D"/>），不依赖任何具体相机实现
    /// （<see cref="Camera3D"/> 的私有/内部细节不在契约内）。
    /// <para>
    /// 实现方（如 <see cref="Camera3D"/>）负责提供：视图矩阵、投影矩阵（按渲染目标宽高比），
    /// 并把本帧要绘制的网格实例收集进输出列表；<see cref="Renderer3D"/> 负责
    /// 独立 3D RT 渲染 + 按 <see cref="Composite"/> 合成回图层链。
    /// </para>
    /// </summary>
    public interface ICamera3D
    {
        /// <summary>是否启用（禁用的相机不渲染）。</summary>
        bool Enabled { get; }

        /// <summary>是否可见（不可见的相机不渲染）。</summary>
        bool Visible { get; }

        /// <summary>3D 画面与上游累积画面的合成模式。</summary>
        Camera3DCompositeMode Composite { get; }

        /// <summary>
        /// 透明背景（opt-in）：true = 3D RT 清成透明、不遮挡下层图层内容
        /// （排到前图层时保持背后 2D 画面可见）；渲染器会把与透明背景矛盾的
        /// <see cref="Camera3DCompositeMode.Opaque"/> 自动按 <see cref="Camera3DCompositeMode.AlphaBlend"/>
        /// 合成（见 <see cref="Renderer3D.ResolveComposite"/>）。
        /// </summary>
        bool TransparentBackground { get; }

        /// <summary>本相机当前视图矩阵（世界 → 视图空间）。</summary>
        Matrix ViewMatrix { get; }

        /// <summary>
        /// 本相机当前投影矩阵。
        /// </summary>
        /// <param name="targetAspect">
        /// 渲染目标宽高比（宽/高，由渲染器按 3D RT 尺寸给出）；实现可自行覆盖
        /// （如相机显式指定了固定宽高比时忽略本参数）。
        /// </param>
        /// <returns>透视/正交投影矩阵。</returns>
        Matrix GetProjectionMatrix(float targetAspect);

        /// <summary>
        /// 收集本帧需要绘制的网格实例（世界矩阵已就绪）。
        /// <para>
        /// ★ 契约：<b>追加</b>到 <paramref name="output"/> 尾部，<b>不清空</b>列表；
        /// 调用方负责在收集前自行 Clear（渲染器的对象复用模式依赖该语义）。
        /// </para>
        /// </summary>
        /// <param name="output">输出列表（追加语义）。</param>
        void CollectDrawItems(List<MeshInstance3D> output);
    }

    /// <summary>
    /// <b>通用三维网格数据</b>：顶点（位置 + 颜色）与 16 位索引，供 <see cref="Renderer3D"/>
    /// 以 <c>DrawUserIndexedPrimitives</c> 直接绘制。纯数据、无 GPU 依赖（可在控制台断言）。
    /// <para>
    /// 约定：三角形列表（每 3 个索引一个三角形）；顶点缠绕方向<b>从外侧看为顺时针（CW from outside）</b>，
    /// 即屏幕空间（渲染目标坐标，Y 向下）为顺时针 ⇒ 与 <see cref="Renderer3D"/> 的
    /// <c>RasterizerState.CullCounterClockwise</c>（剔除屏幕逆时针面，MonoGame/WindowsDX 默认）配套，外侧可见。
    /// 自带网格（<see cref="CubeMesh"/>）遵守该约定；自定义网格须同样绕向，否则外侧面会被整体剔除
    /// （症状 = 只剩"盒子内壁"，见 <see cref="CubeMesh"/> 的说明）。
    /// </para>
    /// </summary>
    public sealed class Mesh3D
    {
        /// <summary>顶点数组（只读约定：创建后不得原地修改）。</summary>
        public VertexPositionColor[] Vertices { get; }

        /// <summary>索引数组（索引数为 3 的倍数；只读约定同上）。</summary>
        public short[] Indices { get; }

        /// <summary>顶点数。</summary>
        public int VertexCount => Vertices.Length;

        /// <summary>索引数。</summary>
        public int IndexCount => Indices.Length;

        /// <summary>三角形数（= 索引数 / 3）。</summary>
        public int TriangleCount => Indices.Length / 3;

        /// <summary>构造网格数据。</summary>
        /// <param name="vertices">顶点数组（非空）。</param>
        /// <param name="indices">索引数组（非空，且长度为 3 的倍数）。</param>
        /// <exception cref="ArgumentNullException">数组为 null。</exception>
        /// <exception cref="ArgumentException">索引数不是 3 的倍数。</exception>
        public Mesh3D(VertexPositionColor[] vertices, short[] indices)
        {
            Vertices = vertices ?? throw new ArgumentNullException(nameof(vertices));
            Indices = indices ?? throw new ArgumentNullException(nameof(indices));
            if (indices.Length == 0 || indices.Length % 3 != 0)
                throw new ArgumentException($"索引数必须是 3 的倍数（三角形列表），当前 {indices.Length}。", nameof(indices));
        }

        /// <summary>
        /// 单位立方体网格（棱长 1、中心原点，复用 <see cref="CubeMesh"/> 的缓存数组）。
        /// 便捷入口：默认 3D 场景内容与验证用它，避免逐处构造。
        /// </summary>
        public static Mesh3D UnitCube { get; } = new(CubeMesh.Vertices, CubeMesh.Indices);
    }

    /// <summary>
    /// <b>网格绘制实例</b>：一个网格 + 其世界矩阵 + 着色（渲染器逐项设置
    /// <c>BasicEffect.World</c> / <c>BasicEffect.DiffuseColor</c> 后绘制）。
    /// </summary>
    /// <param name="Mesh">网格数据（渲染器对 null 跳过，防御）。</param>
    /// <param name="World">世界矩阵（缩放/旋转/平移，行向量约定 v*M 左→右连乘）。</param>
    /// <param name="Tint">着色（与顶点色相乘；<see cref="Color.White"/> = 保留顶点原色）。</param>
    public readonly record struct MeshInstance3D(Mesh3D Mesh, Matrix World, Color Tint)
    {
        /// <summary>构造无色实例（<see cref="Color.White"/> 着色 ⇒ 保留顶点原色）。</summary>
        /// <param name="mesh">网格数据。</param>
        /// <param name="world">世界矩阵。</param>
        public MeshInstance3D(Mesh3D mesh, Matrix world)
            : this(mesh, world, Color.White)
        {
        }
    }
}
