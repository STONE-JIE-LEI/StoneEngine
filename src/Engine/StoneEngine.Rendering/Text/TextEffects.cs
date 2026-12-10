using Microsoft.Xna.Framework;
using StoneEngine.Core;
using System.Text.Json.Serialization;

namespace StoneEngine.Rendering.Text
{
    /// <summary>
    /// 文本基础特效配置（描边 / 阴影 / 发光 / 渐变）。
    /// 由引擎内置文本基础着色器（<c>shaders_sources/text.mgfxo</c>）消费，
    /// <see cref="TextRenderer"/> 会在渲染时自动把这些参数写入内置着色器——
    /// 内置着色器保证文本渲染基础，不可被移除或覆盖。
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item>长度单位（厚度/偏移/扩散）均为【屏幕像素】，通过着色器屏幕空间导数
    ///       换算采样偏移，与字体后端（SpriteFont / FontStashSharp）无关。</item>
    /// <item>所有效果叠加在字形外部（<c>inner = 1 - coverage</c> 掩码），
    ///       不改变字形本身的填充颜色。</item>
    /// <item>颜色 A 通道含义：描边=不透明度、阴影=不透明度、发光=强度基数、
    ///       渐变=与 Opacity 相乘的不透明度。</item>
    /// <item>★ 每个字段都标了 <see cref="ScenePropertyAttribute"/>，检查器里作为
    ///       <c>Text.Effects</c> 的<b>嵌套对象</b>展开逐项编辑，并随场景 JSON 落盘
    ///       （<c>Category</c> 只作排序用，<c>Order</c> 保证按 描边→阴影→发光→渐变 成组）。</item>
    /// </list>
    /// </remarks>
    public class TextEffects
    {
        // ==================== 描边 ====================

        /// <summary>是否启用描边。</summary>
        [SceneProperty(Category = "特效", Order = 10, Label = "启用描边")]
        public bool OutlineEnabled { get; set; }

        /// <summary>描边颜色。A = 描边不透明度 [0,1]。</summary>
        [SceneProperty(Category = "特效", Order = 11, Label = "描边颜色")]
        public Color OutlineColor { get; set; } = new Color(0, 0, 0, 255);

        /// <summary>描边厚度（屏幕像素，建议 1~3）。&gt;1.5px 时着色器自动加采内环使边缘平滑。</summary>
        [SceneProperty(Category = "特效", Order = 12, Label = "描边厚度", Min = 0, Max = 8, Step = 0.1)]
        public float OutlineThickness { get; set; } = 1f;

        // ==================== 阴影 ====================

        /// <summary>是否启用阴影。</summary>
        [SceneProperty(Category = "特效", Order = 20, Label = "启用阴影")]
        public bool ShadowEnabled { get; set; }

        /// <summary>阴影颜色。A = 阴影不透明度 [0,1]。</summary>
        [SceneProperty(Category = "特效", Order = 21, Label = "阴影颜色")]
        public Color ShadowColor { get; set; } = new Color(0, 0, 0, 128);

        /// <summary>阴影偏移（屏幕像素，正 X 向右、正 Y 向下）。</summary>
        [SceneProperty(Category = "特效", Order = 22, Label = "阴影偏移")]
        public Vector2 ShadowOffset { get; set; } = new Vector2(2f, 2f);

        // ==================== 发光 ====================

        /// <summary>是否启用发光。</summary>
        [SceneProperty(Category = "特效", Order = 30, Label = "启用发光")]
        public bool GlowEnabled { get; set; }

        /// <summary>发光颜色。A = 发光强度基数 [0,1]。</summary>
        [SceneProperty(Category = "特效", Order = 31, Label = "发光颜色")]
        public Color GlowColor { get; set; } = new Color(255, 220, 120, 255);

        /// <summary>发光扩散半径（屏幕像素，建议 2~8）。着色器在半径 r 与 r/2 处双环采样。</summary>
        [SceneProperty(Category = "特效", Order = 32, Label = "发光扩散半径", Min = 0, Max = 24, Step = 0.5)]
        public float GlowSpread { get; set; } = 4f;

        /// <summary>发光强度倍率 [0,+]。与 GlowColor.A 相乘后饱和。</summary>
        [SceneProperty(Category = "特效", Order = 33, Label = "发光强度", Min = 0, Max = 8, Step = 0.1)]
        public float GlowIntensity { get; set; } = 1f;

        // ==================== 渐变 ====================

        /// <summary>是否启用渐变填充。启用后字形填充色从 <see cref="GradientColorStart"/> 到 <see cref="GradientColorEnd"/> 线性插值。</summary>
        [SceneProperty(Category = "特效", Order = 40, Label = "启用渐变")]
        public bool GradientEnabled { get; set; }

        /// <summary>渐变起始颜色（方向 <see cref="GradientAngle"/> 的起点侧）。A 通道 = 该端不透明度 [0,1]，与 Opacity 相乘。</summary>
        [SceneProperty(Category = "特效", Order = 41, Label = "渐变起始色")]
        public Color GradientColorStart { get; set; } = Color.White;

        /// <summary>渐变结束颜色（方向 <see cref="GradientAngle"/> 的终点侧）。A 通道 = 该端不透明度 [0,1]，与 Opacity 相乘。</summary>
        [SceneProperty(Category = "特效", Order = 42, Label = "渐变结束色")]
        public Color GradientColorEnd { get; set; } = new Color(100, 149, 237);

        /// <summary>
        /// 渐变方向角度（度）。0 = 从上到下，90 = 从左到右，45 = 左上到右下。
        /// <para>角度在屏幕空间中定义；文本旋转时渐变方向不跟随旋转。</para>
        /// </summary>
        [SceneProperty(Category = "特效", Order = 43, Label = "渐变角度", Min = -360, Max = 360, Step = 1)]
        public float GradientAngle { get; set; } = 0f;

        // ==================== 辅助 ====================

        /// <summary>
        /// 是否启用了任意效果。全关时 TextRenderer 走默认管线（不绑定内置着色器），保持批量性能。
        /// <para>★ 只读派生值，<b>不参与序列化</b>（写进 JSON 是噪音，读回来也赋不进去）。</para>
        /// </summary>
        [JsonIgnore]
        public bool AnyEnabled => OutlineEnabled || ShadowEnabled || GlowEnabled || GradientEnabled;

        /// <summary>创建一份相同配置的副本（避免多个 Text 共享同一实例时互相干扰）。</summary>
        public TextEffects Clone() => new TextEffects
        {
            OutlineEnabled = OutlineEnabled,
            OutlineColor = OutlineColor,
            OutlineThickness = OutlineThickness,
            ShadowEnabled = ShadowEnabled,
            ShadowColor = ShadowColor,
            ShadowOffset = ShadowOffset,
            GlowEnabled = GlowEnabled,
            GlowColor = GlowColor,
            GlowSpread = GlowSpread,
            GlowIntensity = GlowIntensity,
            GradientEnabled = GradientEnabled,
            GradientColorStart = GradientColorStart,
            GradientColorEnd = GradientColorEnd,
            GradientAngle = GradientAngle,
        };

        /// <summary>便捷预设：黑色 1px 描边 + 半透明右下阴影（适合放在复杂背景上的正文）。</summary>
        public static TextEffects OutlineAndShadow 
        {
            get
            {
                return new TextEffects
                {
                    OutlineEnabled = true,
                    OutlineThickness = 1f,
                    ShadowEnabled = true,
                    ShadowOffset = new Vector2(2f, 2f),
                };
            }
        }

        /// <summary>便捷预设：金色发光（适合标题/得分）。</summary>
        public static TextEffects Glow
        {
            get
            {
                return new TextEffects
                {
                    GlowEnabled = true,
                    GlowSpread = 5f,
                    GlowIntensity = 1.2f,
                };
            }
        }

        /// <summary>便捷预设：白→蓝垂直渐变（适合标题/得分数字）。</summary>
        public static TextEffects GradientWhiteToBlue
        {
            get
            {
                return new TextEffects
                {
                    GradientEnabled = true,
                    GradientColorStart = Color.White,
                    GradientColorEnd = new Color(70, 130, 230),
                    GradientAngle = 0f,
                };
            }
        }

        /// <summary>便捷预设：金→橙水平渐变（适合横幅文字）。</summary>
        public static TextEffects GradientGoldHorizontal
        {
            get
            {
                return new TextEffects
                {
                    GradientEnabled = true,
                    GradientColorStart = new Color(255, 215, 0),
                    GradientColorEnd = new Color(255, 140, 0),
                    GradientAngle = 90f,
                };
            }
        }
    }
}
