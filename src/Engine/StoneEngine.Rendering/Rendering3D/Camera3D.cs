using Microsoft.Xna.Framework;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Rendering;
using System;
using System.Collections.Generic;
using XnaIUpdateable = Microsoft.Xna.Framework.IUpdateable;

namespace StoneEngine.Rendering.Rendering3D
{
    /// <summary>
    /// Camera3D 的 3D 场景内容与最终画面的<b>合成模式</b>：
    /// <see cref="Opaque"/> = 3D 画面整体覆盖上游累积画面（默认，适合"3D 世界在 2D 场景之后"）；
    /// <see cref="AlphaBlend"/> = 按 alpha 混合（3D 清屏色的 alpha &lt; 255 时露出 2D 画面）；
    /// <see cref="Additive"/> = 叠加发光（3D 内容加亮到 2D 画面之上）。
    /// </summary>
    public enum Camera3DCompositeMode
    {
        /// <summary>不透明覆盖（默认；相机启用「透明背景」<see cref="Camera3D.TransparentBackground"/> 时矛盾消解为 <see cref="AlphaBlend"/>）。</summary>
        Opaque,
        /// <summary>按 alpha 混合。</summary>
        AlphaBlend,
        /// <summary>叠加（Additive）。</summary>
        Additive,
    }

    /// <summary>
    /// <b>真正的透视 3D 相机组件</b>：视点位置 + 三轴欧拉姿态（朝向/俯仰/滚转）+ 视场角 +
    /// 近/远裁剪面 + 宽高比，构成完整的三维观察参数；由通用渲染器 <see cref="Renderer3D"/>
    /// 插入 <see cref="RenderManager"/> 的图层链，把 3D 渲染结果<b>合成回该图层的输出画面</b>。
    /// <para>
    /// ★ 姿态模型（替代旧版 Position/Target 两点式 LookAt 的 2D 快捷路径）：
    /// <list type="bullet">
    /// <item><see cref="Position"/> = 视点位置（3D 世界坐标，右手系 Y-up）；</item>
    /// <item><see cref="Yaw"/>/<see cref="Pitch"/>/<see cref="Roll"/> = 朝向/俯仰/滚转（单位：度），
    ///       视线方向由 yaw/pitch 决定（<see cref="GetForward"/>），滚转绕视线轴旋转 up；
    ///       三点式姿态可表达完整相机朝向（旧 LookAt 模型无法表达滚转）；</item>
    /// <item>想按"看向某点"设置姿态用 <see cref="LookAt"/>（内部换算 yaw/pitch，一步到位）。</item>
    /// </list>
    /// </para>
    /// <para>
    /// ★ 3D 内容提交（与相机<b>解耦</b>）：本相机不持有任何具体场景对象类型，内容经
    /// <see cref="Batch"/>（<see cref="MeshBatch"/>，对标 SpriteBatch 的实例化批次）提交——
    /// <c>camera.Batch.Draw(new Cube(center, size))</c> <b>一次调用 = 一个完整立方体</b>（6 面/12 三角形）；
    /// 可用 <see cref="MeshBatch.Begin"/>/<see cref="MeshBatch.End"/> 批量重建，或直接追加（内容常驻逐帧渲染）。
    /// </para>
    /// <para>
    /// ★ 排到前图层不遮挡下层（opt-in）：默认 3D RT 以<b>场景全局清屏色</b>清屏（不透明），
    /// 相机排在 2D 内容之后的图层时，其背景会整幅覆盖之前的画面——需要"只叠加 3D、不画背景"时，
    /// 把 <see cref="TransparentBackground"/> 置 true（编辑器勾选「透明背景」）：3D RT 清成透明，
    /// 未被 3D 内容覆盖的区域透出下层累积画面；合成模式自动按
    /// <see cref="Camera3DCompositeMode.AlphaBlend"/> 处理（与 Opaque 的矛盾消解，见属性说明）。
    /// </para>
    /// <para>
    /// ★ 接入方式（opt-in，三处任选其一，推荐 ①）：
    /// ① 场景初始化时 <c>node.AddComponent&lt;Camera3D&gt;()</c>——组件 Initialize 时自动幂等注册渲染器
    ///    （<see cref="Rendering3DInstaller"/>），并按 <see cref="RenderableComponent{T}.Layer"/>
    ///    参与既有图层排序（默认 <see cref="RenderLayer.Default"/>，可改 Background/Foreground/UI…）；
    /// ② 先调 <see cref="Rendering3DInstaller"/>.EnsureInstalled(game) 再挂组件；
    /// ③ 手动 <c>game.GetRenderManager&lt;RenderManager&gt;().Renderers.Add(new Renderer3D(sb))</c>。
    /// </para>
    /// <para>
    /// ★ 渲染流程（与 2D 合批，不破坏原管线）：上游图层输入 blit 到链 RT（铁律：保留累积画面）→
    /// 独立 3D RT（Depth24）以<b>场景全局清屏色</b>清色 + 清深度 → 按 <see cref="ICamera3D"/> 契约
    /// 收集内容（<see cref="CollectDrawItems"/> 追加 <see cref="Batch"/> 的实例集）并绘制 →
    /// 按 <see cref="Composite"/> 混合回链 RT → 返回链 RT 给下一图层。
    /// 3D 深度测试只发生在独立 RT 内，2D 侧的 <c>DepthStencilState.None</c> 语义不受影响。
    /// （3D RT 清屏色由渲染器读取 <c>Scene.EffectiveScreenClearColor</c>，与本相机无关——
    /// 保证 3D 场景背景与场景配置一致，不再由相机自行设置颜色。）
    /// </para>
    /// <para>
    /// ★ 收集契约（易漏的坑）：必须<b>显式</b>声明 <see cref="IRenderable{IRenderer}"/>。
    /// <see cref="IRenderable{T}"/> 是<b>不变</b>泛型（无 <c>out</c>），继承
    /// <see cref="RenderableComponent{T}"/>(<see cref="Renderer3D"/>) 只给出 <c>IRenderable&lt;Renderer3D&gt;</c>，
    /// <b>不会</b>自动成为 <c>IRenderable&lt;IRenderer&gt;</c>；
    /// 而 <see cref="RenderManager"/> 的收集器按 <c>IRenderable&lt;IRenderer&gt;</c> 过滤 ⇒ 漏声明会被静默剔除
    /// （组件 Enabled/Visible 全为 true、渲染器也已注册，但逐帧收集根本收不到它，画面什么都没有，且无任何报错）。
    /// 同款约定见 <c>ParticleSystem</c> / <c>TileMapRenderer</c> / <c>PostProcessingPass</c>。
    /// </para>
    /// <para>
    /// 已知边界：同一时刻多个 Camera3D 实例按收集顺序依次合成（后者覆盖前者的 3D 内容）；
    /// 相机姿态用 3D 世界坐标（不走 2D 节点 Transform）。
    /// </para>
    /// </summary>
    public sealed class Camera3D : RenderableComponent<Renderer3D>, ICamera3D, IRenderable<IRenderer>, IUpdatableSettings, IUpdatableDriver
    {
        /// <summary>
        /// public 无参构造（编辑五层模型 / AddComponent&lt;T&gt; 契约）：
        /// 默认内容 = <b>1 个位于原点的单位立方体</b>（经 <see cref="Batch"/> 提交，挂上组件即见东西）。
        /// </summary>
        public Camera3D()
        {
            Batch.Begin();
            Batch.Draw(new Cube(Vector3.Zero, 1f));
            Batch.End();
        }

        // ==================== 3D 相机参数 ====================

        /// <summary>视点位置（3D 世界坐标；右手系 Y-up）。</summary>
        [SceneProperty(Category = "Camera3D", Label = "相机位置")]
        public Vector3 Position { get; set; } = new Vector3(0f, 2f, 6f);

        /// <summary>
        /// 朝向角（度）：绕世界 +Y 轴的偏航角。180° = 面向 -Z（默认，配合默认 <see cref="Pitch"/>
        /// 等效旧版"从 (0,2,6) 看向原点"）。
        /// </summary>
        [SceneProperty(Category = "Camera3D", Label = "朝向(Yaw)", Min = -360.0, Max = 360.0, Step = 1.0)]
        public float Yaw { get; set; } = 180f;

        /// <summary>
        /// 俯仰角（度）：正 = 抬头、负 = 低头。默认 -18.434948° ≈ 从 (0,2,6) 俯视原点。
        /// <para>视图矩阵计算时被限位到 ±85°（<see cref="MaxPitch"/> 的度数），防止视线与 up 平行导致矩阵退化。</para>
        /// </summary>
        [SceneProperty(Category = "Camera3D", Label = "俯仰(Pitch)", Min = -85.0, Max = 85.0, Step = 1.0)]
        public float Pitch { get; set; } = -18.434948f;

        /// <summary>滚转角（度）：绕视线轴旋转画面（0 = up 恒为世界 +Y）。</summary>
        [SceneProperty(Category = "Camera3D", Label = "滚转(Roll)", Min = -180.0, Max = 180.0, Step = 1.0)]
        public float Roll { get; set; } = 0f;

        /// <summary>垂直视场角（度）。</summary>
        [SceneProperty(Category = "Camera3D", Label = "视场角", Min = 10.0, Max = 90.0, Step = 1.0)]
        public float FieldOfView { get; set; } = 45f;

        /// <summary>近裁剪面距离。</summary>
        [SceneProperty(Category = "Camera3D", Label = "近平面", Min = 0.01, Max = 10.0, Step = 0.1)]
        public float NearPlane { get; set; } = 0.1f;

        /// <summary>远裁剪面距离。</summary>
        [SceneProperty(Category = "Camera3D", Label = "远平面", Min = 1.0, Max = 1000.0, Step = 1.0)]
        public float FarPlane { get; set; } = 100f;

        /// <summary>
        /// 投影宽高比（宽/高）。
        /// <para><b>0（默认）= 自动</b>：使用渲染目标（3D RT）的实际宽高比；
        /// &gt; 0 = 固定值（如 16f/9f），忽略渲染目标实际比例。</para>
        /// </summary>
        [SceneProperty(Category = "Camera3D", Label = "宽高比(0=自动)", Min = 0.0, Max = 10.0, Step = 0.01)]
        public float AspectRatio { get; set; } = 0f;

        /// <summary>3D 画面与 2D 累积画面的合成模式。</summary>
        [SceneProperty(Category = "Camera3D", Label = "合成模式")]
        public Camera3DCompositeMode Composite { get; set; } = Camera3DCompositeMode.Opaque;

        /// <summary>
        /// <b>透明背景</b>（opt-in，默认 false = 现有行为）：true 时 3D RT 清成<b>完全透明</b>
        /// （不画背景色），未被 3D 内容覆盖的区域透出之前图层累积的 2D 画面
        /// ⇒ 相机排到靠后图层时不再用清屏色整幅遮挡后面的内容。
        /// <para>
        /// ★ 合成模式配合：透明背景与 <see cref="Camera3DCompositeMode.Opaque"/>（整体覆盖）语义矛盾，
        /// 渲染器会把它自动按 <see cref="Camera3DCompositeMode.AlphaBlend"/> 处理
        /// （<c>AlphaBlend</c> / <c>Additive</c> 不受影响：前者本就透出下层，后者把 3D 内容叠加到下层之上）。
        /// </para>
        /// </summary>
        [SceneProperty(Category = "Camera3D", Label = "透明背景")]
        public bool TransparentBackground { get; set; } = false;

        // ==================== 输入控制（opt-in，默认关闭） ====================

        /// <summary>
        /// 是否启用 WASD 自由相机控制（默认 <b>false</b> ⇒ 与旧行为完全一致，向后兼容）。
        /// <para>
        /// 启用后（每帧由 <see cref="Update"/> 读取引擎输入门面 <see cref="Input"/>）：
        /// <list type="bullet">
        /// <item>W / S = 沿相机视线<b>水平</b>方向前进 / 后退（俯仰不改变行进方向）；</item>
        /// <item>A / D = 沿相机右方向左 / 右平移；</item>
        /// <item>Q / E = 沿世界 Y 轴下降 / 上升；</item>
        /// <item>按住<b>鼠标右键</b>拖拽 = 旋转视角（<see cref="Yaw"/> 随鼠标 X、<see cref="Pitch"/> 随鼠标 Y，
        ///       pitch 限位 ±85° 防翻转；<see cref="Roll"/> 不参与输入控制，可代码/编辑器设置）。
        /// </item>
        /// </list>
        /// 键盘走引擎预置轴动作（"Horizontal"/"Vertical"，GamePlay 上下文）；Q/E 与右键直读设备状态。
        /// 输入系统未注册（<see cref="Input"/> 空）时全部查询安全返回 0/false ⇒ 自动退化为静止相机。
        /// </para>
        /// </summary>
        [SceneProperty(Category = "Camera3D", Label = "启用WASD控制")]
        public bool EnableInput { get; set; } = false;

        /// <summary>WASD 平面移动速度（世界单位/秒）。</summary>
        [SceneProperty(Category = "Camera3D", Label = "移动速度", Min = 0.1, Max = 100.0, Step = 0.5)]
        public float MoveSpeed { get; set; } = 8f;

        /// <summary>右键旋转灵敏度（弧度/像素）。</summary>
        [SceneProperty(Category = "Camera3D", Label = "视角灵敏度", Min = 0.0001, Max = 0.02, Step = 0.0001)]
        public float LookSensitivity { get; set; } = 0.003f;

        /// <summary>Q/E 升降速度（世界单位/秒）。</summary>
        [SceneProperty(Category = "Camera3D", Label = "升降速度", Min = 0.1, Max = 100.0, Step = 0.5)]
        public float RiseSpeed { get; set; } = 6f;

        // ==================== 3D 内容提交（实例化批次） ====================

        /// <summary>
        /// 本相机的 3D 内容提交批次（<see cref="MeshBatch"/>，对标 SpriteBatch 的实例化网格批）。
        /// <para>
        /// ★ <b>一次调用绘制一个完整立方体</b>：<c>Batch.Draw(new Cube(center, size))</c>
        /// （6 面 / 12 三角形，自动装配世界矩阵与网格）；
        /// 批量提交：<c>Batch.Begin(); Draw×N; Batch.End();</c>（Begin 清空重建）；
        /// 内容常驻、逐帧渲染；逐帧重建（自驱动动画）时每帧 Begin/Draw/End 即可。
        /// </para>
        /// <para>构造即带 1 个默认立方体（原点、棱长 1）；<see cref="MeshBatch.Begin"/>/<see cref="MeshBatch.Clear"/> 可清空。</para>
        /// <para>暂不进 <c>[SceneProperty]</c>（容器属性编辑属 P2 容器树编辑器范围），以代码 / 场景资产方式配置。</para>
        /// </summary>
        public MeshBatch Batch { get; } = new MeshBatch();

        // ==================== 生命周期 ====================

        /// <summary>初始化：默认可见、默认渲染在 <see cref="RenderLayer.Default"/>，并确保渲染器已幂等注册。</summary>
        protected override void InitializeCore()
        {
            base.InitializeCore();   // Component.Initialize()：Enabled = true
            Visible = true;
            if (Layer == null) Layer = RenderLayer.Default;
            TryEnsureRendererInstalled();
        }

        /// <summary>场景可用时再次尝试注册渲染器（双时机兜底，幂等）。</summary>
        protected internal override void OnEnteredSceneOwner()
        {
            base.OnEnteredSceneOwner();
            TryEnsureRendererInstalled();
        }

        private void TryEnsureRendererInstalled()
        {
            var game = MountNode?.OwnerScene?.Game;
            if (game == null) return;
            try { Rendering3DInstaller.EnsureInstalled(game); }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[Camera3D] 渲染器注册失败：{ex.Message}");
            }
        }

        // ==================== ICamera3D 契约实现 ====================

        /// <summary>本相机当前视图矩阵（由 <see cref="Position"/> 与 yaw/pitch/roll 姿态推导）。</summary>
        public Matrix ViewMatrix => CreateViewMatrix(Position,
            MathHelper.ToRadians(Yaw), MathHelper.ToRadians(Pitch), MathHelper.ToRadians(Roll));

        /// <summary>
        /// 本相机当前投影矩阵：<see cref="AspectRatio"/> &gt; 0 时用固定宽高比，否则用
        /// <paramref name="targetAspect"/>（渲染目标实际宽高比）。
        /// </summary>
        /// <param name="targetAspect">渲染目标宽高比（宽/高；非法值由 <see cref="CreateProjectionMatrix"/> 防护）。</param>
        public Matrix GetProjectionMatrix(float targetAspect)
        {
            float aspect = AspectRatio > 0f ? AspectRatio : targetAspect;
            return CreateProjectionMatrix(FieldOfView, aspect, NearPlane, FarPlane);
        }

        /// <summary>
        /// 收集本帧的绘制项：把内容批次（<see cref="Batch"/>）当前实例集<b>按提交顺序</b>追加进输出
        /// （提交顺序 = 绘制顺序）。
        /// <para>★ 追加语义：不清空 <paramref name="output"/>（调用方负责 Clear，见 <see cref="ICamera3D"/> 契约）。</para>
        /// </summary>
        /// <param name="output">输出列表（追加）。</param>
        public void CollectDrawItems(List<MeshInstance3D> output)
        {
            if (output == null) return;
            var instances = Batch.Instances;
            for (int i = 0; i < instances.Count; i++)
            {
                output.Add(instances[i]);
            }
        }

        // ==================== 矩阵纯函数（无 GPU 依赖，ConsoleVerify 可直接断言） ====================

        /// <summary>pitch 限位（±85°，弧度）：防止视线越过天顶/地面导致 up 平行视线、矩阵退化。</summary>
        public const float MaxPitch = 85f * MathF.PI / 180f;

        /// <summary>
        /// 由 yaw/pitch（弧度）生成单位前向量（右手系 Y-up）：
        /// yaw=0,pitch=0 ⇒ (0,0,1)；yaw=+90° ⇒ +X（视角右转）。
        /// </summary>
        public static Vector3 GetForward(float yaw, float pitch)
            => new(MathF.Cos(pitch) * MathF.Sin(yaw), MathF.Sin(pitch), MathF.Cos(pitch) * MathF.Cos(yaw));

        /// <summary>
        /// 相机右方向 = forward × up（XNA 约定）。水平移动时 D 键沿此方向（<see cref="ApplyCameraInput"/> 的
        /// 单一真源），与画面右侧对齐（场景默认相机朝 -Z 时 right = +X，即屏幕右）。
        /// </summary>
        public static Vector3 GetRight(float yaw, float pitch)
            => Vector3.Normalize(Vector3.Cross(GetForward(yaw, pitch), Vector3.Up));

        /// <summary>
        /// 从当前位置/注视点提取 (yaw, pitch)（<see cref="GetForward"/> 的逆运算，弧度）。
        /// 位置与目标重合时退化为 (0,0)。供 <see cref="LookAt"/> 等"看向某点"场景使用。
        /// </summary>
        public static (float Yaw, float Pitch) ExtractYawPitch(Vector3 position, Vector3 target)
        {
            var dir = target - position;
            if (dir.LengthSquared() < 1e-12f) return (0f, 0f);
            dir.Normalize();
            float yaw = MathF.Atan2(dir.X, dir.Z);
            float pitch = MathF.Asin(MathHelper.Clamp(dir.Y, -1f, 1f));
            return (yaw, pitch);
        }

        /// <summary>pitch 限位到 ±<see cref="MaxPitch"/>（弧度）。</summary>
        public static float ClampPitch(float pitch) => MathHelper.Clamp(pitch, -MaxPitch, MaxPitch);

        /// <summary>
        /// 完整姿态视图矩阵（弧度入参）：视线 = <see cref="GetForward"/>(yaw,pitch)；
        /// up = 世界 +Y <b>绕视线轴旋转 roll</b>（roll=0 时退化为经典 up=+Y）。
        /// <para>
        /// ★ pitch 入参先经 <see cref="ClampPitch"/> 限位（±85°）——防止俯仰到 ±90° 时
        /// 视线与 up 平行、叉积退化导致矩阵全零（画面全黑，难排查）。
        /// </para>
        /// </summary>
        /// <param name="position">视点位置。</param>
        /// <param name="yaw">朝向角（弧度）。</param>
        /// <param name="pitch">俯仰角（弧度，内部限位 ±85°）。</param>
        /// <param name="roll">滚转角（弧度；绕视线轴旋转 up）。</param>
        public static Matrix CreateViewMatrix(Vector3 position, float yaw, float pitch, float roll)
        {
            Vector3 forward = GetForward(yaw, ClampPitch(pitch));
            Vector3 up = roll == 0f
                ? Vector3.Up
                : Vector3.Transform(Vector3.Up, Matrix.CreateFromAxisAngle(forward, roll));
            return Matrix.CreateLookAt(position, position + forward, up);
        }

        /// <summary>
        /// 透视投影矩阵：垂直 FOV（度）→ 弧度；对 fov / aspect / near / far 做边界防护
        /// （非法输入回退安全值，避免 NaN/退化矩阵进入 GPU——表现为画面全黑，难排查）。
        /// </summary>
        /// <param name="fieldOfViewDegrees">垂直视场角（度；限位 1~179，非法回退 45）。</param>
        /// <param name="aspect">宽高比（宽/高；非法（≤0/NaN）回退 1）。</param>
        /// <param name="near">近裁剪面（≤0/NaN 回退 0.1）。</param>
        /// <param name="far">远裁剪面（须 &gt; near，否则回退 near+1）。</param>
        public static Matrix CreateProjectionMatrix(float fieldOfViewDegrees, float aspect, float near, float far)
        {
            float fovDeg = float.IsFinite(fieldOfViewDegrees) ? MathHelper.Clamp(fieldOfViewDegrees, 1f, 179f) : 45f;
            float safeAspect = float.IsFinite(aspect) && aspect > 0f ? aspect : 1f;
            float safeNear = float.IsFinite(near) && near > 0f ? near : 0.1f;
            float safeFar = float.IsFinite(far) && far > safeNear ? far : safeNear + 1f;

            float fov = fovDeg * MathF.PI / 180f;
            return Matrix.CreatePerspectiveFieldOfView(fov, safeAspect, safeNear, safeFar);
        }

        // ==================== 姿态编辑 / 自由相机数学（纯函数，ConsoleVerify N2 段断言） ====================

        /// <summary>
        /// 一步设置姿态使相机看向 <paramref name="target"/>（保持位置与滚转不变；pitch 受 ±85° 限位）。
        /// 位置与目标重合时姿态不变（安全退化，不抛）。
        /// </summary>
        /// <param name="target">注视点（3D 世界坐标）。</param>
        public void LookAt(Vector3 target)
        {
            if ((target - Position).LengthSquared() < 1e-12f) return;
            var (yaw, pitch) = ExtractYawPitch(Position, target);
            Yaw = MathHelper.ToDegrees(yaw);
            Pitch = MathHelper.ToDegrees(ClampPitch(pitch));
        }

        /// <summary>
        /// 鼠标增量应用（纯函数，弧度）：鼠标右移（deltaX &gt; 0）⇒ 视角右转 ⇒ yaw 减小；
        /// 鼠标上移（deltaY &lt; 0）⇒ 抬头 ⇒ pitch 增大。
        /// <para>
        /// yaw 为<b>持久状态角</b>（非从两点反推），线性加减在任何工作点（含 ±π 附近）语义一致，
        /// 不存在旧版"跨 atan2 边界翻向"的问题；结果经 <see cref="MathHelper.WrapAngle"/> 归一化防精度累积。
        /// pitch 经 <see cref="ClampPitch"/> 限位。
        /// </para>
        /// </summary>
        /// <param name="yaw">当前朝向（弧度）。</param>
        /// <param name="pitch">当前俯仰（弧度）。</param>
        /// <param name="deltaX">鼠标 X 增量（像素）。</param>
        /// <param name="deltaY">鼠标 Y 增量（像素）。</param>
        /// <param name="sensitivity">灵敏度（弧度/像素）。</param>
        /// <returns>更新后的 (yaw, pitch)（弧度）。</returns>
        public static (float Yaw, float Pitch) ApplyLookDelta(float yaw, float pitch,
            float deltaX, float deltaY, float sensitivity)
        {
            float newYaw = MathHelper.WrapAngle(yaw - deltaX * sensitivity);
            float newPitch = ClampPitch(pitch - deltaY * sensitivity);
            return (newYaw, newPitch);
        }

        /// <summary>
        /// 计算一帧的 WASD 平面移动增量（纯函数）：
        /// 前向量投影到水平面（俯仰不改变行进方向）后归一化，与右向量组合，再整体归一化
        /// ⇒ 斜向按 W+A 不会比单键快。vertical=+1 前进、horizontal=+1 右移。
        /// </summary>
        public static Vector3 ComputeMoveDelta(Vector3 forward, Vector3 right,
            float horizontal, float vertical, float speed, float dt)
        {
            Vector3 fFlat = new(forward.X, 0f, forward.Z);
            if (fFlat.LengthSquared() > 1e-8f) fFlat.Normalize();
            Vector3 move = fFlat * vertical + right * horizontal;
            if (move.LengthSquared() <= 1e-8f) return Vector3.Zero;
            move.Normalize();
            return move * (speed * dt);
        }

        // ==================== XnaIUpdateable（每帧应用自由相机输入） ====================

        /// <summary>Update 顺序（数值小者先执行；与 Node 组件排序一致）。</summary>
        public int UpdateOrder { get; set; }

        /// <inheritdoc cref="XnaIUpdateable.UpdateOrderChanged"/>
        public event EventHandler<EventArgs>? UpdateOrderChanged;

        /// <summary>
        /// 每帧更新：<see cref="EnableInput"/> 开启时应用自由相机输入；关闭时<b>惰性</b>
        /// （不产生任何状态变化——姿态/位置/内容全部由外部代码显式控制）。
        /// </summary>
        void IUpdatableDriver.Update(GameTime gameTime)
        {
            if (!Enabled) return;
            if (EnableInput)
                ApplyCameraInput(Math.Max(0f, gameTime.GetDeltaTime()));
        }

        /// <summary>
        /// 应用一帧自由相机输入（<see cref="EnableInput"/> 开启时由 <see cref="Update"/> 调用）。
        /// <para>
        /// 顺序：① 右键旋转（<see cref="ApplyLookDelta"/> 直接更新 <see cref="Yaw"/>/<see cref="Pitch"/>
        /// 状态角，pitch 限位）→ ② WASD 平面移动（用可能已旋转的 forward/right 作基准，只改
        /// <see cref="Position"/> ⇒ 姿态角天然保持——平移保持朝向由结构保证）→ ③ Q/E 世界 Y 升降。
        /// </para>
        /// <para>
        /// ★ 不按右键时绝不改姿态角 ⇒ 外部直接设置 Position/Yaw/Pitch/Roll 的写法不受输入控制干扰。
        /// </para>
        /// </summary>
        private void ApplyCameraInput(float dt)
        {
            // ① 鼠标右键拖拽旋转（状态角直接更新：yaw/pitch 为权威状态，工作点无关）
            if (Input.GetMouseButton(MouseCode.Right))
            {
                var delta = Input.MouseDelta;
                var (yaw, pitch) = ApplyLookDelta(
                    MathHelper.ToRadians(Yaw), MathHelper.ToRadians(Pitch),
                    delta.X, delta.Y, LookSensitivity);
                Yaw = MathHelper.ToDegrees(yaw);
                Pitch = MathHelper.ToDegrees(pitch);
            }

            // ② WASD 平面移动（保持朝向：只改 Position，姿态角不动；用可能已旋转的 forward/right）
            float horizontal = Input.GetAxis("Horizontal");   // D=+1 右
            float vertical = Input.GetAxis("Vertical");       // W=+1 前
            if (horizontal != 0f || vertical != 0f)
            {
                float yawRad = MathHelper.ToRadians(Yaw);
                float pitchRad = MathHelper.ToRadians(Pitch);
                Vector3 forward = GetForward(yawRad, pitchRad);
                Vector3 right = GetRight(yawRad, pitchRad);   // 单一真源（不再内联叉积，防两套公式漂移）
                Vector3 delta = ComputeMoveDelta(forward, right, horizontal, vertical, MoveSpeed, dt);
                Position += delta;
            }

            // ③ Q/E 世界 Y 升降（E 升 Q 降）
            // ★ C# 铁律：Vector3 属性的 .Y += dy 会改副本（CS1612）⇒ 必须整体取临时变量再写回
            float rise = 0f;
            if (Input.GetKey(KeyCode.E)) rise += 1f;
            if (Input.GetKey(KeyCode.Q)) rise -= 1f;
            if (rise != 0f)
            {
                float dy = rise * RiseSpeed * dt;
                var posRise = Position; posRise.Y += dy; Position = posRise;
            }
        }
    }
}
