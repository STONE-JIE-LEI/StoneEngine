using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Rendering.Sprites;

namespace StoneEngine.Rendering.Lighting.Shadows
{
    /// <summary>
    /// 阴影投射体：一个能把自身剪影烘焙到屏幕空间遮挡遮罩（OcclusionRT）的物件，
    /// 参与所有启用阴影的光源（<see cref="ILight2D.CastsShadow"/>）的动态阴影计算。
    /// 实现此接口的组件应参照 <see cref="Sprite"/> 的模式：启用（Mount + Enabled / OnEnable）时
    /// 注册到 <see cref="ShadowCasterRegistry"/>，禁用/销毁（OnDisable / Disposing）时注销。
    /// </summary>
    public interface IShadowCaster
    {
        /// <summary>
        /// 用作遮挡剪影的纹理。<b>遮挡形状由其 A 通道决定</b>（烘焙时以 AlphaBlend 绘制，
        /// 覆盖率在遮罩 A 通道累加），半透明贴图（树叶/铁丝网）天然产生带洞阴影。
        /// 为 null 时该物件被烘焙跳过。
        /// </summary>
        Texture2D OccluderTexture { get; }

        /// <summary>是否可见（不可见时不会被烘焙进遮挡遮罩）。</summary>
        bool Visible { get; }

        /// <summary>
        /// 返回该物件的绘制参数（与 Albedo 绘制 SubmitRenderCall 使用的 dest / pos / scale
        /// / origin / sourceRect / rot / effects / depth 完全一致），确保遮挡遮罩像素与
        /// Albedo 像素严格对齐，不会错位。
        /// </summary>
        NormalBakeDrawParams GetDrawParams();
    }
}
