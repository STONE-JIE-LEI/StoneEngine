using Color = Microsoft.Xna.Framework.Color;

namespace StoneEngine.Core
{
    /// <summary>色彩工作流模式。</summary>
    public enum ColorSpaceMode
    {
        /// <summary>历史行为：纹理按 sRGB 编码值直接参与光照/混合（gamma 空间运算，LDR 8bit）。</summary>
        SrgbLegacy = 0,

        /// <summary>
        /// 线性工作流：纹理采样由硬件解码为线性（<c>SurfaceFormat.ColorSRgb</c>），
        /// 场景链在 HalfVector4 线性空间合成，输出前 tonemap + sRGB 编码。
        /// </summary>
        Linear = 1,
    }

    /// <summary>输出端色调映射曲线（仅线性/HDR 模式生效）。</summary>
    public enum TonemapMode
    {
        /// <summary>不做曲线压缩，只做 sRGB 编码（高光会硬切，仅调试用）。</summary>
        Off = 0,

        /// <summary>Reinhard：<c>c / (1 + c)</c>，柔和、低对比，适合大多数 2D 场景。</summary>
        Reinhard = 1,

        /// <summary>ACES 近似：更电影化的肩部与饱和保持，适合需要强高光的场景。</summary>
        Aces = 2,
    }

    /// <summary>
    /// 渲染基础设施的引擎级开关（色彩空间 / HDR / 模板 / 相机栈）。
    /// <para>
    /// <b>全部默认关闭</b>：默认值等价于历史行为，任何新能力都必须显式开启。
    /// 放在 <c>StoneEngine.Core</c> 是因为资源加载（纹理解码）与渲染两侧都要读它，
    /// 放到 Rendering 会让 Resources 反向依赖渲染层，形成循环。
    /// </para>
    /// <para>
    /// 注意：<see cref="ColorSpace"/> 是<b>启动期</b>决策（决定 RT 格式与纹理解码方式），
    /// 运行期切换需要重建整条渲染链，当前版本不支持热切换。
    /// </para>
    /// </summary>
    public sealed class RenderingSettings
    {
        /// <summary>当前生效的设置（进程级单例；引擎启动前设置）。</summary>
        public static RenderingSettings Current { get; set; } = new RenderingSettings();

        /// <summary>色彩工作流（默认 <see cref="ColorSpaceMode.SrgbLegacy"/>）。</summary>
        public ColorSpaceMode ColorSpace { get; set; } = ColorSpaceMode.SrgbLegacy;

        /// <summary>
        /// 是否启用 HDR 场景链（HalfVector4）。仅当 <see cref="ColorSpace"/> = Linear 时生效；
        /// 关闭时线性链退化为 8bit LDR（仍有正确的 sRGB 解码，但高光会被截断）。
        /// </summary>
        public bool HdrEnabled { get; set; } = true;

        /// <summary>输出端 tonemap 曲线（默认 Reinhard）。</summary>
        public TonemapMode Tonemap { get; set; } = TonemapMode.Reinhard;

        /// <summary>曝光倍数（tonemap 之前乘到颜色上；1 = 不调整）。</summary>
        public float Exposure { get; set; } = 1f;

        /// <summary>
        /// <b>渲染分辨率模式</b>（task-20）：<c>Native</c>（默认，= 实际窗口表面）/ <c>Scale</c>（按比例）/
        /// <c>FixedHeight</c>（固定高度，宽度按窗口宽高比推导）。只作用于世界层离屏 RT，UI 仍按窗口原生像素绘制。
        /// <para>渲染分辨率随 .smgproj / game.json 的 <c>rendering</c> 节点持久化；旧文件缺字段 → Native。</para>
        /// </summary>
        public string RenderResolutionMode { get; set; } = RenderResolutionMath.ModeNative;

        /// <summary>
        /// <c>Scale</c> 模式下的渲染比例（0.25–4.0；默认 1.0）。随窗口 resize 跟随。
        /// 例如 0.5 = 世界层按窗口一半分辨率渲染后放大；2.0 = 超采样。
        /// </summary>
        public float RenderResolutionScale { get; set; } = 1f;

        /// <summary>
        /// <c>FixedHeight</c> 模式下的渲染高度（≥180；默认 720）。宽度 = 高度 × 窗口宽高比（自动推导）；
        /// 窗口 resize 时渲染目标保持该高度（渲染密度随窗口变）。非法值回退 Native。
        /// </summary>
        public int RenderResolutionHeight { get; set; } = 720;

        /// <summary>是否启用模板缓冲（阶段 4；默认关闭）。</summary>
        public bool StencilEnabled { get; set; }

        // ★ 2026-12-12 移除 CameraStackEnabled：它曾写进 .smgproj / game.json，却**没有任何消费者**
        //   （渲染栈分派只看 Scenes.EnumerateStackCameras()，即相机自身的 ParticipatesInStack）。
        //   一个「改了没效果」的配置项比没有更糟：会让人误以为能全局关闭相机栈。
        //   旧工程里的该字段在反序列化时被忽略，不会报错。

        /// <summary>
        /// 平行光阴影的步进距离（屏幕像素，默认 512）：决定影子能被多远的遮挡体截断。
        /// 归到全局设置（而不是渲染器实例字段）是为了让它能随工程保存、并写进 game.json，
        /// 否则编辑器里调好的影子长度在 Player 里会退回默认值。
        /// </summary>
        public int DirectionalShadowDistance { get; set; } = 512;

        /// <summary>
        /// 是否启用环境光（每像素均匀叠加的加法项）。默认 false —— 与 <c>Light2DRenderer</c> 旧默认值一致，
        /// 避免无光源场景（UI 主菜单等）被环境光污染。
        /// </summary>
        public bool AmbientLightEnabled { get; set; }

        /// <summary>环境光颜色（默认深灰 (25,25,25)）。仅当 <see cref="AmbientLightEnabled"/> 时有意义。</summary>
        public Color AmbientLightColor { get; set; } = new Color(25, 25, 25);

        /// <summary>
        /// 伪法线强度（默认 0 = 关闭）。Albedo 亮度梯度伪造凹凸感；细节贴图上 >0 会产生黑噪点。
        /// 归全局设置是为了随工程保存、写进 game.json，否则 Player 退回默认。
        /// </summary>
        public float PseudoNormalStrength { get; set; }

        /// <summary>
        /// 阴影质量档位名（<c>Soft</c>/<c>Hard</c>/<c>Disabled</c>，默认 Soft）。
        /// ★ 用字符串而非枚举：<c>ShadowQuality</c> 枚举定义在 Rendering 层，而本类在 Core —— Core 不能反向依赖 Rendering；
        ///   与快照里 ColorSpace/Tonemap 存字符串同构（未知值回退 Soft）。
        /// </summary>
        public string ShadowQuality { get; set; } = "Soft";

        /// <summary>是否走线性工作流。</summary>
        public bool IsLinear => ColorSpace == ColorSpaceMode.Linear;

        /// <summary>是否走 HDR 场景链（线性 + 显式开启）。</summary>
        public bool IsHdrScene => IsLinear && HdrEnabled;

        /// <summary>恢复默认（Legacy / 关闭所有新能力）。</summary>
        public void ResetToLegacy()
        {
            ColorSpace = ColorSpaceMode.SrgbLegacy;
            HdrEnabled = true;
            Tonemap = TonemapMode.Reinhard;
            Exposure = 1f;
            RenderResolutionMode = RenderResolutionMath.ModeNative;
            RenderResolutionScale = 1f;
            RenderResolutionHeight = 720;
            StencilEnabled = false;
            DirectionalShadowDistance = 512;
            AmbientLightEnabled = false;
            AmbientLightColor = new Color(25, 25, 25);
            PseudoNormalStrength = 0f;
            ShadowQuality = "Soft";
        }

        /// <summary>
        /// 归一化渲染分辨率三字段（Mode 非法 → Native；Scale 归一化；FixedHeight 高度非法 → Native 回退并复位 720）。
        /// Snapshot.ApplyTo / 构建保存 / 测试共用的唯一规则入口。
        /// </summary>
        public void NormalizeRenderResolution()
        {
            string mode = RenderResolutionMath.NormalizeMode(RenderResolutionMode);
            float scale = RenderResolutionMath.NormalizeScale(RenderResolutionScale);
            int height = RenderResolutionMath.NormalizeFixedHeight(RenderResolutionHeight);
            if (mode == RenderResolutionMath.ModeFixedHeight && height <= 0)
                mode = RenderResolutionMath.ModeNative;
            RenderResolutionMode = mode;
            RenderResolutionScale = scale;
            RenderResolutionHeight = height > 0 ? height : 720;
        }
    }
}
