using System;
using Microsoft.Xna.Framework;

namespace StoneEngine.Skeletal
{
    /// <summary>
    /// P3a-1 双色染色 + 四混合模式的**纯 CPU 参考实现**（无 GPU 依赖，供无头断言/文档样本；与 skeletal.fx + BlendState 逐式对应）。
    /// <para>
    /// 双色（仅当 slot.DarkColor 的 <b>RGB</b> 非白时启用；RGB 全 255 即关闭→旧路径）：
    /// <c>straight = tex.rgb * lerp(dark.rgb, light.rgb, tex.r)</c>；否则 <c>straight = tex.rgb * light.rgb</c>；
    /// <c>a = tex.a * light.a</c>。dark.a 不参与最终 RGB/alpha（只存储）。
    /// 顶点 <c>light</c> = attachment×slot.Color×Tint，A×Opacity（旧 ComposeColor）；
    /// 顶点 <c>dark</c> = slot.DarkColor×Tint（RGB/A 8 位 (a*b+127)/255；Tint 白时=slot.DarkColor 原字节；slot dark RGB 白→总为白=关闭）。
    /// </para>
    /// <para>
    /// 混合：先由 StraightRgb 得 straight，再按模式：Normal PS 输出 straight（Blend NonPremultiplied）；
    /// Additive/Multiply/Screen PS 输出 straight*a（预乘），BlendState 分别为 One/One、DestColor/InvSrcAlpha、One/InvSrcColor；
    /// alpha 通道 Additive=One/One，其余=One/InvSrcAlpha（详见 SkeletalMeshRenderer.ResolveBlendState 与 25A §4.7/§16）。
    /// </para>
    /// </summary>
    public static class SkeletalColorMath
    {
        /// <summary>shader 判定「暗色非白」的阈值：255/255=1 关闭；254/255≈0.9961 启用。</summary>
        public const float DualColorWhiteThreshold = 0.998f;

        /// <summary>双色是否启用：仅看 slot.DarkColor 的 RGB；RGB 全 255（含 ffffff80 等 A≠255）→ 关闭（旧路径）。</summary>
        public static bool IsDualColorEnabled(Color darkColor)
            => darkColor.R != 255 || darkColor.G != 255 || darkColor.B != 255;

        /// <summary>
        /// 顶点 DarkColor = slot.DarkColor × 组件 Tint（RGB/A 都做 8 位 (a*b+127)/255）。
        /// 若 slot.DarkColor 的 RGB 为白（双色关闭）→ 恒返回白（Tint 不会把关闭变成启用）。
        /// </summary>
        public static Color ComposeDarkColor(Color slotDarkColor, Color tint)
        {
            if (!IsDualColorEnabled(slotDarkColor)) return Color.White;
            return new Color(
                (int)Mul255(slotDarkColor.R, tint.R),
                (int)Mul255(slotDarkColor.G, tint.G),
                (int)Mul255(slotDarkColor.B, tint.B),
                (int)Mul255(slotDarkColor.A, tint.A));
        }

        /// <summary>assembler 用：SkeletalDrawItem.DarkColor 的 struct 默认值（全 0）视为「未设置」→ 白（旧路径）；其余原样。</summary>
        public static Color NormalizeVertexDarkColor(Color darkColor)
            => (darkColor.R == 0 && darkColor.G == 0 && darkColor.B == 0 && darkColor.A == 0) ? Color.White : darkColor;

        /// <summary>
        /// 双色/旧路径的直通 RGB 输出（0..1）。与 skeletal.fx 的 PS 对应：
        /// 若 darkRgb 非白（任一分量 &lt; 0.998）→ <c>texRgb * lerp(darkRgb, lightRgb, texR)</c>；否则 <c>texRgb * lightRgb</c>。
        /// </summary>
        public static Vector3 StraightRgb(Vector3 texRgb, float texR, Vector3 lightRgb, Vector3 darkRgb)
        {
            if (darkRgb.X < DualColorWhiteThreshold || darkRgb.Y < DualColorWhiteThreshold || darkRgb.Z < DualColorWhiteThreshold)
            {
                Vector3 mix = darkRgb + (lightRgb - darkRgb) * texR;
                return texRgb * mix;
            }
            return texRgb * lightRgb;
        }

        /// <summary>Color 便捷重载：light 顶点色/ dark 顶点 DarkColor（按 /255 归一）。</summary>
        public static Vector3 StraightRgb(Vector3 texRgb, float texR, Color light, Color dark)
            => StraightRgb(texRgb, texR, light.ToVector3(), dark.ToVector3());

        /// <summary>PS 输出 RGB：Normal 直通 straight；Additive/Multiply/Screen 预乘 straight*a（随后由 BlendState 完成混合）。</summary>
        public static Vector3 ShaderOutputRgb(SkeletalBlendMode mode, Vector3 straightRgb, float alpha)
            => mode == SkeletalBlendMode.Normal ? straightRgb : straightRgb * alpha;

        /// <summary>
        /// 参考结果 RGB（dst 为背景色 0..1）；对应上表 BlendState：
        /// Normal: straight*a + dst*(1−a)；Additive: dst + straight*a；
        /// Multiply: dst*(1−a) + dst*straight*a；Screen: straight*a + dst*(1−straight*a)。
        /// </summary>
        public static Vector3 BlendReference(SkeletalBlendMode mode, Vector3 straightRgb, float alpha, Vector3 dstRgb)
        {
            switch (mode)
            {
                case SkeletalBlendMode.Additive:
                    return dstRgb + straightRgb * alpha;
                case SkeletalBlendMode.Multiply:
                    return dstRgb * (1f - alpha) + dstRgb * straightRgb * alpha;
                case SkeletalBlendMode.Screen:
                    { Vector3 pa = straightRgb * alpha; return pa + dstRgb * (Vector3.One - pa); }
                default:
                    return straightRgb * alpha + dstRgb * (1f - alpha);
            }
        }

        /// <summary>参考结果 alpha：Additive=alpha+dstAlpha（One/One）；其余=alpha+dstAlpha*(1−alpha)（One/InvSrcAlpha）。</summary>
        public static float BlendAlphaReference(SkeletalBlendMode mode, float alpha, float dstAlpha)
            => mode == SkeletalBlendMode.Additive ? alpha + dstAlpha : alpha + dstAlpha * (1f - alpha);

        private static byte Mul255(byte a, byte b) => (byte)((a * b + 127) / 255);
    }
}
