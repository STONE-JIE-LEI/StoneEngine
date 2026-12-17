using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Core;
using System.Text.Json.Serialization;

namespace StoneEngine.Rendering.Text
{
    /// <summary>
    /// 文本渲染配置：控制 SpriteBatch.Begin 的状态参数。
    /// 与 <see cref="Sprites.SpriteRenderConfiguration"/> 等价的设计，便于后续支持
    /// 文本特化的混合模式（如带 alpha 的发光文字用 Additive）。
    /// <para>
    /// ★ 检查器可编辑子集：<see cref="SortMode"/>（排序模式）、<see cref="Sampler"/>（采样预设）。
    /// 两者都标了 <see cref="ScenePropertyAttribute"/>，检查器里作为嵌套「渲染配置」组展开，并随场景落盘
    /// （此前是公共字段，被 JSON 序列化忽略 —— 既不显示也不保存，改了 SortMode 重开就没了）。
    /// 其余状态（混合/深度/光栅/变换矩阵）沿用引擎默认、极少需要改，且 XNA 状态对象不适合逐字段编辑，故不暴露。
    /// </para>
    /// </summary>
    public struct TextRenderConfiguration : IRenderConfiguration
    {
        /// <summary>采样预设（映射到 MonoGame 内置 <see cref="SamplerState"/>）。文本默认 LinearClamp 抗锯齿。</summary>
        public enum SamplerPreset
        {
            LinearClamp, LinearWrap, PointClamp, PointWrap, AnisotropicClamp, AnisotropicWrap
        }

        /// <summary>SpriteBatch 排序模式。默认 Deferred（批量友好）；若需要自定义 Effect 必须 Immediate。</summary>
        [SceneProperty(Category = "渲染配置", Label = "排序模式", Order = 10)]
        public SpriteSortMode SortMode { get; set; }

        /// <summary>采样预设：决定纹理缩放时的过滤/环绕方式（LinearClamp 平滑、PointClamp 像素风）。</summary>
        [SceneProperty(Category = "渲染配置", Label = "采样", Order = 20)]
        public SamplerPreset Sampler
        {
            get => _sampler;
            set { _sampler = value; SamplerState = ResolvePreset(value); }
        }
        private SamplerPreset _sampler = SamplerPreset.LinearClamp;

        /// <summary>采样器状态（由 <see cref="Sampler"/> 预设解析；亦可被代码直接赋值）。</summary>
        /// <remarks>
        /// ★ 不走场景序列化：<see cref="SamplerState"/> 是 XNA <see cref="GraphicsResource"/>，
        /// 其 <c>GraphicsDevice</c> 形成引用环，且属于运行期 flyweight（与同值预设共享实例），
        /// 落盘毫无意义还会触发 <see cref="System.Text.Json"/> 循环引用异常、连累整个场景导出失败。
        /// 它的值完全由 <see cref="Sampler"/> 预设在 setter 里解析，加载后随预设还原，无需持久化。
        /// </remarks>
        [JsonIgnore]
        public SamplerState SamplerState { get; set; }

        public BlendState BlendState;

        public DepthStencilState DepthStencilState;

        public RasterizerState RasterizerState;

        /// <summary>
        /// 自定义变换矩阵（可选）。当 TextRenderer 未从相机获取变换矩阵时
        /// （如 UI 渲染，ApplyCameraTransform = false），回退使用此矩阵。
        /// UI 文本控件设置此值为 Desktop 的 LetterBox 变换矩阵。
        /// </summary>
        public Matrix? TransformMatrix;

        /// <summary>
        /// MSDF 字体（可选）：非 null 时文本改用距离场路径渲染（任意缩放锐利）。
        /// null = 走位图字体（默认，行为不变）。
        /// </summary>
        public MsdfFont? MsdfFont;

        /// <summary>
        /// 文本超采样因子（1 = 关闭；由 TextRenderer 在持有缩放变换时自动推导，也可显式指定）。
        /// 只影响字形栅格分辨率，不影响布局/位置（见 <see cref="TextSupersample"/>）。
        /// </summary>
        public float Supersample;   // <=0：由 TextRenderer 按变换缩放自动推导

        public TextRenderConfiguration()
        {
            SortMode = SpriteSortMode.Deferred;
            SamplerState = SamplerState.LinearClamp;   // 与默认预设 LinearClamp 一致
        }

        private static SamplerState ResolvePreset(SamplerPreset p) => p switch
        {
            SamplerPreset.LinearClamp => SamplerState.LinearClamp,
            SamplerPreset.LinearWrap => SamplerState.LinearWrap,
            SamplerPreset.PointClamp => SamplerState.PointClamp,
            SamplerPreset.PointWrap => SamplerState.PointWrap,
            SamplerPreset.AnisotropicClamp => SamplerState.AnisotropicClamp,
            SamplerPreset.AnisotropicWrap => SamplerState.AnisotropicWrap,
            _ => SamplerState.LinearClamp,
        };
    }
}
