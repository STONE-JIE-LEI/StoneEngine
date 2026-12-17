using System;
using Microsoft.Xna.Framework;
using StoneEngine.GUI.Controls;

namespace StoneEngine.GUI
{
    /// <summary>设计分辨率 → 实际桌面尺寸的适配模式（<c>.gui</c> 的 <c>scaleMode</c>）。</summary>
    public enum GuiScaleMode
    {
        /// <summary>1:1 像素（默认，旧行为：设计坐标 = 桌面坐标）。</summary>
        None,
        /// <summary>等比缩放并居中（保持宽高比，多出的方向留边）。</summary>
        Fit,
        /// <summary>非等比拉伸铺满（可能变形）。</summary>
        Stretch,
    }

    /// <summary>
    /// 设计坐标 → 实际像素坐标的仿射变换（缩放 + 居中偏移）。
    /// <para>
    /// ★ 这是 <c>.gui</c> 设计与运行时/编辑器视口的**唯一**坐标契约：
    /// 运行时构建按它把控件放到实际像素；编辑器叠加层与鼠标命中按同一份变换换算，
    /// 因此"编辑器里看到的位置 == Player 里的位置"。
    /// </para>
    /// <para>纯值类型 + 纯函数（不碰 GraphicsDevice），ConsoleVerify 可直接断言。</para>
    /// </summary>
    public readonly struct GuiDesignTransform
    {
        /// <summary>
        /// 运行时与编辑器<b>唯一</b>的适配模式（2026-12-12 结构改造后 = <see cref="GuiScaleMode.None"/>，即 1:1）。
        /// <para>
        /// ★ 所有"设计画布 → 实际表面"的变换都必须用本常量，禁止就地写死 <c>Stretch</c>/<c>Fit</c>/<c>None</c>：
        /// 历史故障是三处调用点各写一套（<see cref="GuiTreeAsset.DefaultTransform"/> = Stretch、
        /// <see cref="UIDesktop.RefitToTargetSize"/> = Fit、编辑器活预览 = Stretch），
        /// 同一份资产在首建 / 尺寸变化 / 编辑器预览三种时机得到三种布局 ——
        /// 表现就是"编辑器里 UI 排得好好的，一到 Play 就变样"。
        /// </para>
        /// <para>
        /// <b>为什么是 None（1:1）</b>：UI 层已改为「呈现后叠加」（<see cref="Rendering.RenderLayer.PostPresent"/>），
        /// 由 RenderManager 在世界 blit 到呈现表面<b>之后</b>直接画上去，UI 坐标空间 == 呈现表面像素
        /// == 窗口像素。于是"设计坐标 = 屏幕像素"，缩放恒为 1：
        /// </para>
        /// <list type="bullet">
        /// <item>控件尺寸/字号是<b>真实像素</b>，编辑器视口与 Player 逐像素一致（不再"编辑器 1.02× / Player 1.5×"）；</item>
        /// <item>不存在"按 A 空间排版、按 B 空间绘制"的二次缩放，控件错位在结构上不可能发生；</item>
        /// <item>窗口尺寸变化只改<b>表面尺寸</b>，锚定（Anchor）负责随动，UI 本身永不缩放。</item>
        /// </list>
        /// <para>
        /// 与另外三层彻底解耦：相机能看到的世界 = <c>VirtualResolution</c>；渲染精度 = <c>RenderScale</c>；
        /// 窗口尺寸 = <c>PreferredBackBuffer</c>。改任何一个都不影响 UI 的像素口径。
        /// </para>
        /// </summary>
        [Obsolete("统一绘制模型：布局空间恒为设计画布，运行期不再有缩放模式（GuiScaleMode）。仅保留读取以兼容旧资产。")]
        public const GuiScaleMode RuntimeMode = GuiScaleMode.None;

        private readonly float _scaleX;
        private readonly float _scaleY;

        /// <summary>水平缩放（恒 &gt;0；default 结构也会兜底为 1）。</summary>
        public float ScaleX => _scaleX > 0f ? _scaleX : 1f;

        /// <summary>垂直缩放（恒 &gt;0）。</summary>
        public float ScaleY => _scaleY > 0f ? _scaleY : 1f;

        /// <summary>水平偏移（Fit 居中留边时非 0；只加在根控件绝对位置）。</summary>
        public float OffsetX { get; }

        /// <summary>垂直偏移。</summary>
        public float OffsetY { get; }

        /// <summary>
        /// 目标表面宽度（<see cref="Compute"/> 传入；<see cref="Identity"/> 为 0）。
        /// <para>
        /// ★ 屏幕界面（.gui）的<b>根面板</b>用它铺满整个呈现表面：
        /// "设计画布尺寸 == 窗口尺寸"是四层模型里 UI 那一层的定义（见 <see cref="RuntimeMode"/>），
        /// 子控件仍按设计像素 1:1 落位，随动交给锚定。
        /// </para>
        /// </summary>
        public int TargetWidth { get; }

        /// <summary>目标表面高度（0 = 未知，根面板退回设计尺寸）。</summary>
        public int TargetHeight { get; }

        /// <summary>创建变换。</summary>
        public GuiDesignTransform(float scaleX, float scaleY, float offsetX = 0f, float offsetY = 0f,
            int targetWidth = 0, int targetHeight = 0)
        {
            _scaleX = scaleX > 0f ? scaleX : 1f;
            _scaleY = scaleY > 0f ? scaleY : 1f;
            OffsetX = offsetX;
            OffsetY = offsetY;
            TargetWidth = targetWidth > 0 ? targetWidth : 0;
            TargetHeight = targetHeight > 0 ? targetHeight : 0;
        }

        /// <summary>单位变换（设计坐标 = 目标坐标；目标尺寸未知）。</summary>
        public static GuiDesignTransform Identity => new(1f, 1f, 0f, 0f);

        /// <summary>根面板尺寸：目标表面已知时铺满它（设计画布 == 窗口），否则按设计尺寸 × 缩放。</summary>
        public Point RootSize(int designWidth, int designHeight)
            => new(
                TargetWidth > 0 ? TargetWidth : Math.Max(1, (int)MathF.Round(designWidth * ScaleX)),
                TargetHeight > 0 ? TargetHeight : Math.Max(1, (int)MathF.Round(designHeight * ScaleY)));

        /// <summary>是否单位变换。</summary>
        public bool IsIdentity => Math.Abs(ScaleX - 1f) < 1e-6f && Math.Abs(ScaleY - 1f) < 1e-6f
                                  && Math.Abs(OffsetX) < 1e-6f && Math.Abs(OffsetY) < 1e-6f;

        /// <summary>等比缩放用的统一比例（取两轴较小者；用于手柄/阈值等"屏幕像素"换算）。</summary>
        public float UniformScale => MathF.Min(ScaleX, ScaleY);

        /// <summary>解析 <c>scaleMode</c> 文本（空/未知 = <see cref="GuiScaleMode.None"/>）。</summary>
        public static GuiScaleMode ParseMode(string? mode)
        {
            if (string.IsNullOrWhiteSpace(mode)) return GuiScaleMode.None;
            return Enum.TryParse(mode, ignoreCase: true, out GuiScaleMode parsed) &&
                   Enum.IsDefined(typeof(GuiScaleMode), parsed)
                ? parsed
                : GuiScaleMode.None;
        }

        /// <summary>格式化 <c>scaleMode</c>（None 返回空串，避免往资产里写无意义字段）。</summary>
        public static string FormatMode(GuiScaleMode mode) => mode == GuiScaleMode.None ? string.Empty : mode.ToString();

        /// <summary>
        /// 按设计尺寸与目标像素尺寸计算变换。
        /// <list type="bullet">
        /// <item>None：1:1，无偏移；</item>
        /// <item>Fit：等比缩放取 min，再在目标内居中；</item>
        /// <item>Stretch：两轴各自拉伸，无偏移。</item>
        /// </list>
        /// </summary>
        public static GuiDesignTransform Compute(int designWidth, int designHeight, int targetWidth, int targetHeight,
            GuiScaleMode mode)
        {
            if (mode == GuiScaleMode.None || designWidth < 1 || designHeight < 1
                || targetWidth < 1 || targetHeight < 1)
            {
                // ★ 1:1（None）：缩放恒为 1，但**目标尺寸照记**——根面板要铺满整个呈现表面
                //   （"设计画布 == 窗口"），子控件保持设计像素。
                return new GuiDesignTransform(1f, 1f, 0f, 0f,
                    Math.Max(0, targetWidth), Math.Max(0, targetHeight));
            }
            if (mode == GuiScaleMode.Stretch)
            {
                return new GuiDesignTransform(
                    targetWidth / (float)designWidth,
                    targetHeight / (float)designHeight,
                    0f, 0f, targetWidth, targetHeight);
            }
            float scale = MathF.Min(targetWidth / (float)designWidth, targetHeight / (float)designHeight);
            return new GuiDesignTransform(scale, scale,
                (targetWidth - designWidth * scale) * 0.5f,
                (targetHeight - designHeight * scale) * 0.5f,
                targetWidth, targetHeight);
        }

        /// <summary>
        /// 两个变换是否近似相等（避免每帧无意义地重建/重算）。
        /// <para>★ 必须比较 <see cref="TargetWidth"/>/<see cref="TargetHeight"/>：1:1（None）模式下
        /// 缩放与偏移恒为 1/0，表面尺寸变化只体现在目标尺寸上 —— 漏比就会"窗口改了、UI 不重排"。</para>
        /// </summary>
        public bool NearlyEquals(GuiDesignTransform other)
            => Math.Abs(ScaleX - other.ScaleX) < 1e-4f && Math.Abs(ScaleY - other.ScaleY) < 1e-4f
               && Math.Abs(OffsetX - other.OffsetX) < 0.5f && Math.Abs(OffsetY - other.OffsetY) < 0.5f
               && TargetWidth == other.TargetWidth && TargetHeight == other.TargetHeight;

        /// <summary>设计点 → 目标像素。</summary>
        public Vector2 ToTarget(Vector2 design)
            => new(OffsetX + design.X * ScaleX, OffsetY + design.Y * ScaleY);

        /// <summary>目标像素 → 设计点。</summary>
        public Vector2 ToDesign(Vector2 target)
            => new((target.X - OffsetX) / ScaleX, (target.Y - OffsetY) / ScaleY);

        /// <summary>设计矩形 → 目标像素矩形（四舍五入，宽高至少 1）。</summary>
        public Rectangle ToTarget(Rectangle design)
            => new(
                (int)MathF.Round(OffsetX + design.X * ScaleX),
                (int)MathF.Round(OffsetY + design.Y * ScaleY),
                Math.Max(1, (int)MathF.Round(design.Width * ScaleX)),
                Math.Max(1, (int)MathF.Round(design.Height * ScaleY)));

        /// <summary>目标像素矩形 → 设计矩形（四舍五入，宽高至少 1）。</summary>
        public Rectangle ToDesign(Rectangle target)
            => new(
                (int)MathF.Round((target.X - OffsetX) / ScaleX),
                (int)MathF.Round((target.Y - OffsetY) / ScaleY),
                Math.Max(1, (int)MathF.Round(target.Width / ScaleX)),
                Math.Max(1, (int)MathF.Round(target.Height / ScaleY)));

        /// <summary>设计长度 → 目标像素长度（手柄/阈值换算）。</summary>
        public int ToTargetLength(int designLength)
            => Math.Max(1, (int)MathF.Round(designLength * ScaleX));

        /// <summary>屏幕像素长度 → 设计长度（取两轴较小缩放，避免非等比时手柄忽大忽小）。</summary>
        public int ToDesignLength(int targetLength)
            => Math.Max(1, (int)MathF.Round(targetLength / Math.Max(0.0001f, UniformScale)));

        /// <inheritdoc/>
        public override string ToString()
            => $"scale=({ScaleX:0.###},{ScaleY:0.###}) offset=({OffsetX:0.#},{OffsetY:0.#})";
    }

    /// <summary>锚点文本读写（<c>.gui</c> 的 <c>anchor</c> → <see cref="AnchorStyles"/>）。</summary>
    public static class GuiAnchors
    {
        /// <summary>编辑器下拉的常用取值（空串 = 默认左上，与控件默认一致）。</summary>
        public static readonly string[] Presets =
        {
            string.Empty, "None", "TopLeft", "Top", "Left", "Right", "Bottom",
            "All", "Center", "CenterHorizontal", "CenterVertical",
        };

        private const AnchorStyles KnownMask =
            AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right | AnchorStyles.Bottom |
            AnchorStyles.Center | AnchorStyles.CenterHorizontal | AnchorStyles.CenterVertical;

        /// <summary>解析锚点文本；空串/未知返回 false（调用方保留控件默认）。</summary>
        public static bool TryParse(string? text, out AnchorStyles anchor)
        {
            anchor = AnchorStyles.TopLeft;
            if (string.IsNullOrWhiteSpace(text)) return false;
            if (!Enum.TryParse(text.Trim(), ignoreCase: true, out AnchorStyles parsed)) return false;
            if ((parsed & ~KnownMask) != 0) return false;
            anchor = parsed;
            return true;
        }

        /// <summary>写回文本（TopLeft 视为默认，返回空串以省略字段）。</summary>
        public static string Format(AnchorStyles anchor)
            => anchor == AnchorStyles.TopLeft ? string.Empty : anchor.ToString();

        /// <summary>下拉显示名（空串显示为「默认（左上）」）。</summary>
        public static string Label(string? value)
            => string.IsNullOrWhiteSpace(value) ? "默认（左上）" : value!;
    }
}
