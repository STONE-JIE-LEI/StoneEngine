using System;
using System.Globalization;
using Color = Microsoft.Xna.Framework.Color;

namespace StoneEngine.Core
{
    /// <summary>
    /// <see cref="RenderingSettings"/> 的可序列化快照：工程（.smgproj）与构建清单（game.json）共用。
    /// <para>
    /// 为什么需要它：<see cref="RenderingSettings"/> 是运行时单例，无法直接落盘。没有这份快照时，
    /// 编辑器里用 <c>--linear</c> 调好的画面在 F5 构建出的 Player 里会退回默认 Legacy ——
    /// "编辑器视口与构建产物不一致"的根因。
    /// </para>
    /// <para>
    /// 枚举以<b>字符串</b>存储（不是数字）：后续增删枚举值不会让旧工程/旧包静默读错档位。
    /// </para>
    /// </summary>
    public sealed class RenderingSettingsSnapshot
    {
        /// <summary>色彩工作流：<c>SrgbLegacy</c> / <c>Linear</c>。</summary>
        public string ColorSpace { get; set; } = nameof(ColorSpaceMode.SrgbLegacy);

        /// <summary>是否启用 HDR 场景链（仅 Linear 生效）。</summary>
        public bool HdrEnabled { get; set; } = true;

        /// <summary>输出 tonemap 曲线：<c>Off</c> / <c>Reinhard</c> / <c>Aces</c>。</summary>
        public string Tonemap { get; set; } = nameof(TonemapMode.Reinhard);

        /// <summary>曝光倍数（tonemap 之前乘上去）。</summary>
        public float Exposure { get; set; } = 1f;

        /// <summary>渲染分辨率模式：<c>Native</c> / <c>Scale</c> / <c>FixedHeight</c>（旧文件缺字段 → Native）。</summary>
        public string RenderResolutionMode { get; set; } = RenderResolutionMath.ModeNative;

        /// <summary>Scale 模式渲染比例（0.25–4.0，默认 1.0）。</summary>
        public float RenderResolutionScale { get; set; } = 1f;

        /// <summary>FixedHeight 模式渲染高度（≥180，默认 720）；宽度按窗口宽高比推导。</summary>
        public int RenderResolutionHeight { get; set; } = 720;

        /// <summary>是否启用模板缓冲（阶段 4）。</summary>
        public bool StencilEnabled { get; set; }

        // ★ 2026-12-12 移除 CameraStackEnabled（死字段：写盘但无消费者）。旧文件里的该键会被忽略。

        /// <summary>平行光阴影步进距离（屏幕像素）。</summary>
        public int DirectionalShadowDistance { get; set; } = 512;

        /// <summary>是否启用环境光。</summary>
        public bool AmbientLightEnabled { get; set; }

        /// <summary>环境光颜色：<c>"R,G,B"</c>（0~255，如 <c>"25,25,25"</c>）。</summary>
        public string AmbientLightColor { get; set; } = "25,25,25";

        /// <summary>伪法线强度（0 = 关闭）。</summary>
        public float PseudoNormalStrength { get; set; }

        /// <summary>阴影质量：<c>Soft</c>/<c>Hard</c>/<c>Disabled</c>。</summary>
        public string ShadowQuality { get; set; } = "Soft";

        /// <summary>从运行时设置生成快照（所见即所得）。</summary>
        public static RenderingSettingsSnapshot From(RenderingSettings settings)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            var snapshot = new RenderingSettingsSnapshot
            {
                ColorSpace = settings.ColorSpace.ToString(),
                HdrEnabled = settings.HdrEnabled,
                Tonemap = settings.Tonemap.ToString(),
                Exposure = settings.Exposure,
                RenderResolutionMode = settings.RenderResolutionMode,
                RenderResolutionScale = settings.RenderResolutionScale,
                RenderResolutionHeight = settings.RenderResolutionHeight,
                StencilEnabled = settings.StencilEnabled,
                DirectionalShadowDistance = settings.DirectionalShadowDistance,
                AmbientLightEnabled = settings.AmbientLightEnabled,
                AmbientLightColor = ColorToText(settings.AmbientLightColor),
                PseudoNormalStrength = settings.PseudoNormalStrength,
                ShadowQuality = string.IsNullOrWhiteSpace(settings.ShadowQuality) ? "Soft" : settings.ShadowQuality,
            };
            snapshot.NormalizeRenderResolution();
            return snapshot;
        }

        /// <summary>深拷贝（工程 / 清单各自持有独立实例）。</summary>
        public RenderingSettingsSnapshot Clone() => (RenderingSettingsSnapshot)MemberwiseClone();

        /// <summary>应用到运行时设置。非法/缺失的枚举值回退到安全默认（Legacy / Reinhard）。</summary>
        public void ApplyTo(RenderingSettings settings)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            settings.ColorSpace = ParseEnum(ColorSpace, ColorSpaceMode.SrgbLegacy);
            settings.HdrEnabled = HdrEnabled;
            settings.Tonemap = ParseEnum(Tonemap, TonemapMode.Reinhard);
            settings.Exposure = Exposure > 0f ? Exposure : 1f;
            settings.RenderResolutionMode = RenderResolutionMode;
            settings.RenderResolutionScale = RenderResolutionScale;
            settings.RenderResolutionHeight = RenderResolutionHeight;
            settings.NormalizeRenderResolution();
            settings.StencilEnabled = StencilEnabled;
            settings.DirectionalShadowDistance = DirectionalShadowDistance >= 4 ? DirectionalShadowDistance : 512;
            settings.AmbientLightEnabled = AmbientLightEnabled;
            settings.AmbientLightColor = ParseColor(AmbientLightColor, new Color(25, 25, 25));
            settings.PseudoNormalStrength = PseudoNormalStrength >= 0f ? PseudoNormalStrength : 0f;
            settings.ShadowQuality = NormalizeShadowQuality(ShadowQuality);
        }

        /// <summary>归一化渲染分辨率三字段（与 <see cref="RenderingSettings.NormalizeRenderResolution"/> 同规则）。</summary>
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

        /// <summary>阴影质量档位名归一化：未知/缺失值回退 Soft（避免旧工程写入非法字符串）。</summary>
        public static string NormalizeShadowQuality(string? text)
            => text switch
            {
                "Hard" => "Hard",
                "Disabled" => "Disabled",
                _ => "Soft",
            };

        private static string ColorToText(Color c) => $"{c.R},{c.G},{c.B}";

        private static Color ParseColor(string? text, Color fallback)
        {
            if (string.IsNullOrWhiteSpace(text)) return fallback;
            var parts = text.Split(',');
            if (parts.Length != 3
                || !byte.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out byte r)
                || !byte.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out byte g)
                || !byte.TryParse(parts[2].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out byte b))
                return fallback;
            return new Color(r, g, b);
        }

        private static T ParseEnum<T>(string? text, T fallback) where T : struct, Enum
            => Enum.TryParse(text, ignoreCase: true, out T value) ? value : fallback;
    }
}
