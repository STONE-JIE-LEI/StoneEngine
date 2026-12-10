#define PS_SHADERMODEL ps_4_0

// ============================================================
// 示例游戏自定义着色器（模板自带，演示引擎 .fx 自动编译）
// 构建时自动编译为同目录 .mgfxo（Debug / Release 一视同仁）；
// 运行时可用资源管理器按 .fx 直接加载（见 docs/CodeWiki/14-resources.md）：
//   rm.Register<Effect>("grayscale", "Shaders/grayscale.fx");
//   Effect fx = rm.TryLoadEffect("grayscale");
// 作用：把贴图渲染为灰度。配合 SpriteBatch 使用——顶点着色器由
// SpriteBatch 提供，本文件只需像素着色器。
// ============================================================

Texture2D Texture : register(t0);
SamplerState TextureSampler : register(s0);

struct VertexShaderOutput
{
    float4 Position : SV_POSITION;
    float4 Color : COLOR0;
    float2 TextureCoordinates : TEXCOORD0;
};

float4 PS(VertexShaderOutput input) : SV_Target
{
    float4 src = Texture.Sample(TextureSampler, input.TextureCoordinates);
    float luma = dot(src.rgb, float3(0.299f, 0.587f, 0.114f));
    return float4(luma, luma, luma, src.a) * input.Color;
}

technique Grayscale
{
    pass P0
    {
        PixelShader = compile PS_SHADERMODEL PS();
    }
};