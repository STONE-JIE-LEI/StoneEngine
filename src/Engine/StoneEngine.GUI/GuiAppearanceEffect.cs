using System;
using Microsoft.Xna.Framework;

namespace StoneEngine.GUI
{
    /// <summary>GUI 外观行为效果类型。</summary>
    public enum GuiAppearanceEffectKind
    {
        /// <summary>无外观效果（默认，矩形）。</summary>
        None,
        /// <summary>圆角外轮廓：背景、边框与外层填充按圆角绘制。</summary>
        RoundedCorners,
    }

    /// <summary>
    /// GUI 外观行为效果（第一版支持圆角）。
    /// <para>
    /// 这是**控件级表现数据**，不是渲染器/主题：主题决定颜色，外观行为决定几何轮廓。
    /// 编辑器把它存进 <see cref="GuiNodeData.Properties"/>（<c>appearanceEffect</c> / <c>cornerRadius</c>），
    /// 运行时由 <see cref="GuiPropertySchema"/> 写入控件，再由绘制层统一应用。
    /// </para>
    /// <para>
    /// 半径按控件短边自动收敛：<c>min(CornerRadius, min(width,height)/2)</c>，
    /// 因此缩小控件或组合实例缩放时不会出现负半径/边缘翻转。
    /// </para>
    /// </summary>
    public sealed class GuiAppearanceEffect
    {
        /// <summary>效果类型。</summary>
        public GuiAppearanceEffectKind Kind { get; set; } = GuiAppearanceEffectKind.None;

        /// <summary>圆角弧度（设计像素；仅在 <see cref="GuiAppearanceEffectKind.RoundedCorners"/> 生效）。</summary>
        public int CornerRadius { get; set; } = 8;

        /// <summary>是否启用圆角。</summary>
        public bool IsRounded => Kind == GuiAppearanceEffectKind.RoundedCorners && CornerRadius > 0;

        /// <summary>按矩形短边收敛后的有效半径（0 = 不圆角）。</summary>
        public int EffectiveRadius(Rectangle bounds)
        {
            if (!IsRounded || bounds.Width <= 0 || bounds.Height <= 0) return 0;
            return Math.Clamp(CornerRadius, 0, Math.Min(bounds.Width, bounds.Height) / 2);
        }

        /// <summary>深拷贝（活预览/撤销/组合覆盖不共享同一效果对象）。</summary>
        public GuiAppearanceEffect Clone() => new()
        {
            Kind = Kind,
            CornerRadius = CornerRadius,
        };
    }
}
