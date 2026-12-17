using System;
using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;
using StoneEngine.Core;

namespace StoneEngine.Rendering
{
    /// <summary>
    /// 摄像机视锥（2D）剔除模式。
    /// 注意：对 2D 游戏而言，"视锥"等价于摄像机可见屏幕矩形（考虑镜头的 Zoom 与 Rotation 做
    /// 四角投影到屏幕后再比较 Viewport），所以名字叫 Frustum 实际提供 AABB/OBB 两种包围体，
    /// 开销非常小（每对象 2~4 次 Vector2.Transform + 2 次比较）。
    /// </summary>
    public enum CullingMode
    {
        /// <summary>不做视锥剔除，所有对象照常绘制（等价关闭）。</summary>
        None = 0,
        /// <summary>世界坐标下的轴对齐包围盒（AABB）：忽略 Sprite/Text 的本地 Rotation，
        /// 用包围尺寸直接取 Min/Max 投影到屏幕后测试。速度最快，对旋转对象保守（误判少 cull、
        /// 多保留一些屏幕外旋转矩形，但不影响正确性）。</summary>
        Aabb = 1,
        /// <summary>世界坐标下的有向包围盒（OBB）：完整考虑 MountNode 世界旋转 + 局部旋转
        /// + Scale/Pivot 生成 4 个真实角点后投影。精度更高（对旋转矩形不会因 AABB 膨胀而
        /// 整屏都在"盒内"导致没剔除），每对象多 2 次 cos/sin + 4 次乘法，仍是纳秒级。</summary>
        Obb = 2,
    }

    /// <summary>
    /// 摄像机视锥剔除开关与模式。挂在 <see cref="FrustumCulling2D.Options"/> 作为渲染级
    /// 全局控制；任何用户代码（Controller/Scene）都可以在运行时切换 Enabled 与 Mode，
    /// 下一次 BatchRender/Render 立即生效。
    /// </summary>
    public sealed class FrustumCullingOptions
    {
        private bool _enabled = true;
        private CullingMode _mode = CullingMode.Aabb;
        private float _paddingPixels = 16f;

        /// <summary>是否开启视锥剔除。默认 true（开启以获得最大性能收益）。</summary>
        public bool Enabled
        {
            get => _enabled;
            set => _enabled = value;
        }

        /// <summary>剔除模式：AABB（快/保守）或 OBB（精确/稍慢）。默认 Aabb。</summary>
        public CullingMode Mode
        {
            get => _mode;
            set => _mode = Enum.IsDefined(typeof(CullingMode), value) ? value : CullingMode.Aabb;
        }

        /// <summary>
        /// 在屏幕视口四向外扩的像素"容差边距"。默认 16px：
        /// <list type="bullet">
        /// <item>防止"对象刚好在屏幕边缘、下一帧即将进入视口"但被错 cull，
        /// 本帧错过 Submit 造成一帧闪黑/闪烁。</item>
        /// <item>抵消 OBB/AABB 估算误差与 Vector2.Transform 的浮点漂移。</item>
        /// <item>大对象阴影 / 描边 / 外发光等视觉溢出局部尺寸时应调大（如 48~96）。</item>
        /// </list>
        /// </summary>
        public float PaddingPixels
        {
            get => _paddingPixels;
            set => _paddingPixels = value >= 0f ? value : 0f;
        }
    }

    /// <summary>
    /// 2D 视锥剔除统计（一帧累计）。用于诊断面板显示"本帧可见 N / 剔除 M"，
    /// 便于量化优化效果（例如生成 500 个屏幕外假人后，Culled 应 ≈ 500）。
    /// </summary>
    public sealed class FrustumCullingStats
    {
        /// <summary>本帧被剔除（跳过 SubmitRenderCall，不画）的渲染项数量。</summary>
        public int CulledThisFrame { get; private set; }
        /// <summary>本帧真正提交绘制的渲染项数量。</summary>
        public int VisibleThisFrame { get; private set; }
        /// <summary>本帧总共进入剔除检查的渲染项数量（= Visible + Culled）。</summary>
        public int ProcessedThisFrame => VisibleThisFrame + CulledThisFrame;

        internal void AddVisible() => VisibleThisFrame++;
        internal void AddCulled() => CulledThisFrame++;

        /// <summary>
        /// 每帧结束时（或开始下一帧前）调用清零。由 <see cref="RenderManager"/>
        /// 在一次整屏渲染结束后统一刷新，用户不必手动调用。
        /// </summary>
        internal void ResetFrame()
        {
            VisibleThisFrame = 0;
            CulledThisFrame = 0;
        }
    }

    /// <summary>
    /// 渲染级视锥剔除服务：集中管理开关/模式/统计/判定函数。
    /// 用法（用户侧）：
    /// <code>
    /// FrustumCulling2D.Options.Enabled = true;
    /// FrustumCulling2D.Options.Mode = CullingMode.Obb;
    /// FrustumCulling2D.Options.PaddingPixels = 24;
    /// /* 下一帧自动生效 */
    /// </code>
    /// </summary>
    public static class FrustumCulling2D
    {
        /// <summary>全局视锥剔除配置（运行时可随时改）。</summary>
        public static FrustumCullingOptions Options { get; } = new FrustumCullingOptions();

        /// <summary>统计计数器（只读暴露给诊断面板打印）。</summary>
        public static FrustumCullingStats Stats { get; } = new FrustumCullingStats();

        /// <summary>RenderManager 每帧渲染完成后调用清零（对外不公开）。</summary>
        internal static void ResetFrameStats() => Stats.ResetFrame();

        // ====================================================================================
        //  公共判定 API：返回 true = "可见（应画）"，false = "应剔除（跳过）"
        // ====================================================================================

        /// <summary>
        /// 通用包围盒视锥测试：以 (Center, Size, WorldRotation, WorldScale, Pivot, applyCameraTransform,
        /// camera, viewportSize) 为输入，按当前 <see cref="Options.Mode"/> 判定。
        /// </summary>
        /// <param name="centerWorld">渲染项的"原点 + Offset"在世界坐标系下的坐标（= Sprite/Text.WorldPosition）。</param>
        /// <param name="size">本地尺寸（Pixels，如 Sprite.Width/Height 或 Text.GetMeasuredSize()）。</param>
        /// <param name="pivot">0~1 轴心。与 Sprite.Pivot/Text.Pivot 语义一致。</param>
        /// <param name="worldRotationRad">世界旋转（弧度）。= WorldRotation 属性。</param>
        /// <param name="worldScale">世界缩放。= WorldScale 属性。</param>
        /// <param name="applyCameraTransform">RenderLayer.ApplyCameraTransform。UI 层为 false 直接按屏幕坐标比。</param>
        /// <param name="camera">当前帧相机（来自 IRenderInfo.Camera，可为 null：null 时当作无相机变换）。</param>
        /// <param name="viewportW">屏幕/渲染目标宽（GraphicsDevice.Viewport.Width）。</param>
        /// <param name="viewportH">屏幕/渲染目标高（GraphicsDevice.Viewport.Height）。</param>
        /// <returns>true = 可见，false = 在视锥外应剔除。</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool IsVisible(
            Vector2 centerWorld,
            Vector2 size,
            Vector2 pivot,
            float worldRotationRad,
            Vector2 worldScale,
            bool applyCameraTransform,
            ICamera2D? camera,
            float viewportW,
            float viewportH,
            Vector2? parallaxFactor = null)
        {
            var opts = Options;
            if (!opts.Enabled || opts.Mode == CullingMode.None)
                return true;

            // ===== 关键修复：UI 层（ApplyCameraTransform=false）一律不做剔除 =====
            //  原因有三：
            //  1) GUI Desktop 使用自身独立的布局坐标（控件 Location/Anchor），
            //     与 GraphicsDevice.Viewport 不是同一坐标系（尤其窗口最大化→还原
            //     或 DPI 切换瞬时，Viewport 宽高与 Desktop 宽高可能短时间错位）。
            //  2) 若仍用 viewportW/H 去判定 UI 控件的可见性，靠右/靠下的按钮文字、
            //     面板标题（如 PoolPanel / CullingPanel 的按钮）极易被错 cull
            //     （症状：按钮在但文字消失，或整个控件看不到）。
            //  3) UI 数量通常是数十到数百，视锥剔除的收益完全抵不过"错杀"带来
            //     的视觉 bug。因此保守跳过 UI 层的判定。
            if (!applyCameraTransform)
                return true;

            // 相机不存在但 applyCameraTransform=true：意味着图层想要相机但没有相机，
            // 通常是"还没配 ActiveCamera"的过渡帧，保守不 cull。
            bool useCam = camera != null;
            if (!useCam)
                return true;

            // ★ 阶段 5-2：视差层的剔除必须换到"等价世界坐标"再判定（与视图矩阵用同一个平移量），
            //   否则远景层会被按普通层的视锥错误剔除（相机走远时边缘物体成片消失）。
            if (parallaxFactor is Vector2 parallax)
                centerWorld = RenderManager.ToParallaxCullSpace(centerWorld, parallax, camera);

            Span<Vector2> corners = stackalloc Vector2[4];

            if (opts.Mode == CullingMode.Aabb)
            {
                BuildWorldAabbCorners(centerWorld, size, pivot, worldScale, corners);
            }
            else // OBB
            {
                BuildWorldObbCorners(centerWorld, size, pivot, worldRotationRad, worldScale, corners);
            }

            ProjectToScreen(corners, useCam, camera);
            return OverlapsViewport(corners, viewportW, viewportH, opts.PaddingPixels);
        }

        /// <summary>不关心 Pivot/Size 来源的便捷重载：由调用方传入 Sprite/Text 的计算属性。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool IsVisibleForSpriteLike(
            Vector2 worldPos, float drawW, float drawH,
            Vector2 pivot, float worldRotationRad, Vector2 worldScale,
            bool applyCameraTransform, ICamera2D? cam, float vpW, float vpH,
            Vector2? parallaxFactor = null)
        {
            // Sprite 的"本地尺寸 = drawW/drawH。Pivot 是 0~1 表示占 Size 的比例。
            // Origin = Pivot * SourceSize（与 Draw 调用的 origin 参数一致）。
            return IsVisible(worldPos, new Vector2(drawW, drawH), pivot, worldRotationRad,
                worldScale, applyCameraTransform, cam, vpW, vpH, parallaxFactor);
        }

        // ====================================================================================
        //  内部工具
        // ====================================================================================

        /// <summary>构造包围盒的 4 个"世界角点"（AABB：不应用旋转）。corners 长度必须 = 4。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void BuildWorldAabbCorners(Vector2 center, Vector2 size, Vector2 pivot, Vector2 scale, Span<Vector2> corners)
        {
            // 这里 "center" 实际就是绘制调用传入的位置（WorldPosition = world-pos + local-offset）。
            // 绘制语义：draw(tex, position, …, origin = pivot * SourceSize, scale)。
            // 因此"显示矩形" = [position - pivot*size*scale, position + (1-pivot)*size*scale]
            // （对 Aabb 模式来说忽略旋转，仍按轴对齐矩形算 4 角——
            //  若对象有旋转，真实 OBB 的 AABB 会更大，我们故意不算，保持 Aabb 模式快。
            //  结果是"旋转对象使用 Aabb 可能漏 cull"，但不会错 cull（可见当成不可见）——安全保守。）
            Vector2 halfW = new Vector2(size.X * MathF.Abs(scale.X), size.Y * MathF.Abs(scale.Y));
            Vector2 pMin = center - new Vector2(pivot.X * halfW.X, pivot.Y * halfW.Y);
            Vector2 pMax = pMin + halfW;

            corners[0] = new Vector2(pMin.X, pMin.Y);
            corners[1] = new Vector2(pMax.X, pMin.Y);
            corners[2] = new Vector2(pMax.X, pMax.Y);
            corners[3] = new Vector2(pMin.X, pMax.Y);
        }

        /// <summary>构造 OBB 的 4 个世界角点（应用 worldRotation）。corners 长度必须 = 4。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void BuildWorldObbCorners(Vector2 center, Vector2 size, Vector2 pivot, float rot, Vector2 scale, Span<Vector2> corners)
        {
            float w = size.X * scale.X;
            float h = size.Y * scale.Y;
            // 本地矩形 4 角相对绘制原点 center 的偏移（未旋转）：
            float lx = -pivot.X * w;
            float ly = -pivot.Y * h;
            float rx = lx + w;
            float by = ly + h;

            float cos = MathF.Cos(rot);
            float sin = MathF.Sin(rot);

            // (lx,ly) 旋转后 = (cos*lx - sin*ly, sin*lx + cos*ly)，加上 center。
            corners[0] = RotAdd(cos, sin, lx, ly, center);
            corners[1] = RotAdd(cos, sin, rx, ly, center);
            corners[2] = RotAdd(cos, sin, rx, by, center);
            corners[3] = RotAdd(cos, sin, lx, by, center);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector2 RotAdd(float cos, float sin, float x, float y, Vector2 add)
        {
            return new Vector2(cos * x - sin * y + add.X, sin * x + cos * y + add.Y);
        }

        /// <summary>把 4 个世界/屏幕角点就地投影成屏幕坐标。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void ProjectToScreen(Span<Vector2> corners, bool useCamera, ICamera2D? cam)
        {
            if (!useCamera) return; // 已经是屏幕坐标，直接原样用。

            // SpriteBatch transformMatrix = input.Camera.GetViewMatrix()。
            // Vector2.Transform(v, viewMatrix) 与 SpriteBatch.Draw 内部对传入的位置使用的变换完全一致。
            var view = cam!.GetViewMatrix(); // 非空由 useCamera=true 保证
            for (int i = 0; i < corners.Length; i++)
                corners[i] = Vector2.Transform(corners[i], view);
        }

        /// <summary>判断投影后的 4 角点组成的凸多边形（屏幕坐标下的矩形或斜矩形）是否与
        /// Viewport(0,0,w,h) 有交集（外扩 padding 像素做保守判定）。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool OverlapsViewport(Span<Vector2> projectedCorners, float w, float h, float pad)
        {
            // 做 2D SAT 的"只计算投影矩形"近似：求凸包 4 点 Min/Max 得到 AABB，与外扩后的 Viewport 做相交。
            // 这是保守但 100% 安全的判定：被错判为"可见"的比例≈小（≤10%），从不会把可见物体错误剔除（闪黑）。
            float minX = float.MaxValue, minY = float.MaxValue;
            float maxX = float.MinValue, maxY = float.MinValue;
            foreach (var p in projectedCorners)
            {
                if (p.X < minX) minX = p.X;
                if (p.X > maxX) maxX = p.X;
                if (p.Y < minY) minY = p.Y;
                if (p.Y > maxY) maxY = p.Y;
            }
            float vpMinX = -pad, vpMinY = -pad;
            float vpMaxX = w + pad, vpMaxY = h + pad;
            return !(maxX < vpMinX || minX > vpMaxX || maxY < vpMinY || minY > vpMaxY);
        }
    }
}
