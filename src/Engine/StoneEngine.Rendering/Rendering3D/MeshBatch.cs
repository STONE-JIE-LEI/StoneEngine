using Microsoft.Xna.Framework;
using System.Collections.Generic;

namespace StoneEngine.Rendering.Rendering3D
{
    /// <summary>
    /// <b>实例化网格批次</b>（对标 <c>SpriteBatch</c> 的批量提交模式）：<c>Begin</c> → <c>Draw</c> × N → <c>End</c>，
    /// 逐项提交同构几何的实例（网格 + 世界矩阵 [+ 颜色]），由 3D 渲染器（<see cref="Renderer3D"/>）
    /// 逐帧一次性消费 <see cref="Instances"/> 批量绘制。
    /// <para>
    /// ★ <b>首要入口</b>：<see cref="Draw(Cube)"/> —— <b>一次调用即提交一个完整立方体</b>
    /// （6 面 / 12 三角形；网格 = <see cref="Mesh3D.UnitCube"/>，世界矩阵 = <see cref="Cube.GetWorldMatrix"/>），
    /// 无需手工拆分三角形或组装顶点。
    /// </para>
    /// <para>
    /// ★ 与 <c>SpriteBatch</c> 的差异（有意为之）：SpriteBatch 在 <c>End</c> 时 flush 到 GPU；
    /// 本批次的实例是<b>相机常驻内容</b>——<c>Draw</c> 即刻生效（<see cref="Instances"/> 可见），
    /// <c>Begin</c> 承担"开新批 = 清空重建"职责，<c>End</c> 仅作批次收尾标记。
    /// 因此支持两种用法：
    /// <list type="bullet">
    /// <item><b>一次性提交（内容常驻）</b>：<c>Begin(); Draw×N; End();</c> —— 提交一次，逐帧渲染，直到下次 Begin/Clear；</item>
    /// <item><b>逐帧重提交（动态内容）</b>：每帧 <c>Begin(); Draw×N; End();</c> —— 每帧重建全部实例（自驱动动画等）。</item>
    /// </list>
    /// （未 Begin 直接 <c>Draw</c> 也可用：追加到当前内容；若在逐帧循环里追加而不重建，请自行 <see cref="Clear"/> 防增长。）
    /// </para>
    /// <para>
    /// <b>纯数据、无 GPU 依赖</b>（可在控制台直接断言）：本类只维护 <see cref="MeshInstance3D"/> 列表，
    /// 不接触图形设备；GPU 侧绘制发生在 <see cref="Renderer3D"/>（独立 3D RT + BasicEffect）。
    /// 提交顺序 = 绘制顺序（后提交者后绘制，与引擎图层内"节点树前序"叠放规则一致）。
    /// </para>
    /// <para>非线程安全（与 SpriteBatch 一致），仅在主线程使用。</para>
    /// </summary>
    public sealed class MeshBatch
    {
        private readonly List<MeshInstance3D> _instances = new();
        private bool _inBatch;

        /// <summary>当前已提交的实例集（渲染器逐帧消费；只读视图，勿外部修改）。</summary>
        public IReadOnlyList<MeshInstance3D> Instances => _instances;

        /// <summary>当前已提交的实例数量。</summary>
        public int InstanceCount => _instances.Count;

        /// <summary>是否处于 <see cref="Begin"/> 与 <see cref="End"/> 之间。</summary>
        public bool IsInBatch => _inBatch;

        /// <summary>
        /// 被跳过的非法提交计数（诊断用，只增不清）：退化/非有限立方体（棱长非正或含 NaN/∞）、
        /// null 网格。用于排查"提交了却没画出来"。
        /// </summary>
        public int SkippedInstanceCount { get; private set; }

        /// <summary>
        /// 开始新批次：<b>清空</b>上一批实例并进入批次状态。
        /// （重复调用 = 重新开始，安全；与 <see cref="End"/> 配对使用，但不强制配对。）
        /// </summary>
        public void Begin()
        {
            _instances.Clear();
            _inBatch = true;
        }

        /// <summary>
        /// 结束批次（对称收尾标记；对已提交实例无额外操作——内容自 <c>Draw</c> 起即生效并保持到
        /// 下一次 <see cref="Begin"/>/<see cref="Clear"/>）。未 <see cref="Begin"/> 时调用是安全空操作。
        /// </summary>
        public void End()
        {
            _inBatch = false;
        }

        /// <summary>清空当前全部实例（不影响 <see cref="IsInBatch"/> 状态）。</summary>
        public void Clear()
        {
            _instances.Clear();
        }

        /// <summary>
        /// <b>提交一个完整立方体</b>（一次调用 = 一个立方体实例）：网格为 6 面/12 三角形的
        /// 单位立方体（<see cref="Mesh3D.UnitCube"/>），世界矩阵 = <see cref="Cube.GetWorldMatrix"/>。
        /// 退化/非有限立方体（<see cref="Cube.IsEmpty"/> 或含 NaN/∞）跳过并计入
        /// <see cref="SkippedInstanceCount"/>（不抛）。
        /// </summary>
        /// <param name="cube">立方体（中心 + 棱长）。</param>
        public void Draw(Cube cube)
        {
            Draw(cube, Color.White);
        }

        /// <summary>
        /// 提交一个完整立方体并着色（一次性调用）。颜色与网格自带的 6 面平面色<b>相乘</b>
        /// （<c>Color.White</c> = 保留原面色）。
        /// </summary>
        /// <param name="cube">立方体（中心 + 棱长）。</param>
        /// <param name="tint">着色（与顶点色相乘）。</param>
        public void Draw(Cube cube, Color tint)
        {
            if (!IsDrawable(cube))
            {
                SkippedInstanceCount++;
                return;
            }

            _instances.Add(new MeshInstance3D(Mesh3D.UnitCube, cube.GetWorldMatrix(), tint));
        }

        /// <summary>
        /// 提交一个带旋转的完整立方体（一次调用）：旋转为绕过中心的轴角
        /// （<see cref="Cube.CreateWorldMatrix"/>，缩放 → 旋转 → 平移）。
        /// </summary>
        /// <param name="cube">立方体（中心 + 棱长）。</param>
        /// <param name="rotationAxis">旋转轴（世界坐标，无需归一化；零向量 = 不旋转）。</param>
        /// <param name="angleRadians">旋转角（弧度）。</param>
        public void Draw(Cube cube, Vector3 rotationAxis, float angleRadians)
        {
            Draw(cube, rotationAxis, angleRadians, Color.White);
        }

        /// <summary>提交一个带旋转的完整立方体并着色（一次调用）。</summary>
        /// <param name="cube">立方体（中心 + 棱长）。</param>
        /// <param name="rotationAxis">旋转轴（世界坐标，无需归一化；零向量 = 不旋转）。</param>
        /// <param name="angleRadians">旋转角（弧度）。</param>
        /// <param name="tint">着色（与顶点色相乘）。</param>
        public void Draw(Cube cube, Vector3 rotationAxis, float angleRadians, Color tint)
        {
            if (!IsDrawable(cube))
            {
                SkippedInstanceCount++;
                return;
            }

            var world = Cube.CreateWorldMatrix(cube.Center, cube.Size, rotationAxis, angleRadians);
            _instances.Add(new MeshInstance3D(Mesh3D.UnitCube, world, tint));
        }

        /// <summary>
        /// 泛化提交：任意网格 + 世界矩阵（逃生舱口；立方体快捷入口见 <see cref="Draw(Cube)"/>）。
        /// null / 空网格跳过并计入 <see cref="SkippedInstanceCount"/>（不抛）。
        /// </summary>
        /// <param name="mesh">网格数据。</param>
        /// <param name="world">世界矩阵（行向量约定 <c>v*M</c>）。</param>
        public void Draw(Mesh3D mesh, Matrix world)
        {
            Draw(mesh, world, Color.White);
        }

        /// <summary>泛化提交：任意网格 + 世界矩阵 + 着色。</summary>
        /// <param name="mesh">网格数据。</param>
        /// <param name="world">世界矩阵（行向量约定 <c>v*M</c>）。</param>
        /// <param name="tint">着色（与顶点色相乘）。</param>
        public void Draw(Mesh3D mesh, Matrix world, Color tint)
        {
            if (mesh == null || mesh.VertexCount == 0 || mesh.TriangleCount == 0)
            {
                SkippedInstanceCount++;
                return;
            }

            _instances.Add(new MeshInstance3D(mesh, world, tint));
        }

        /// <summary>可绘制判定：棱长为正且中心/棱长全部有限（NaN/∞ 会产生退化矩阵，不可提交）。</summary>
        private static bool IsDrawable(Cube cube)
            => cube.Size > 0f && float.IsFinite(cube.Size)
            && float.IsFinite(cube.X) && float.IsFinite(cube.Y) && float.IsFinite(cube.Z);
    }
}
