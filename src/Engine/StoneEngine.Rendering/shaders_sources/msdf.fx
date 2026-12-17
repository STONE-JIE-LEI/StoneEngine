// =============================================================================
//  MSDF 文本着色器（Multi-channel Signed Distance Field）
//  编译：构建期自动 shaders_sources/*.fx → .mgfxo（tools/StoneEngine.Shaders）。
//
//  ★ 关键约束（与 text.fx 同款）：**只声明 PixelShader，不写 VertexShader**。
//    MonoGame 的 SpriteBatch 用自己的内置顶点着色器 + 顶点声明来画精灵；
//    自定义 effect 若自带 VS，顶点声明不匹配 ⇒ 整批被丢弃（实测：零像素、无异常）。
//    矩阵（MatrixTransform）由 SpriteBatch 内置 VS 应用，本文件不需要它。
//
//  参数：Texture / TextureSampler（SpriteBatch 自动绑定 t0/s0）
//        MsdfPxRange（0 = 用屏幕空间导数自适配，推荐）、MsdfThreshold（默认 0.5）
// =============================================================================

#define PS_SHADERMODEL ps_4_0

Texture2D Texture : register(t0);
SamplerState TextureSampler : register(s0);

float MsdfPxRange = 0;
float MsdfThreshold = 0.5;

struct VertexShaderOutput
{
    float4 Position : SV_POSITION;
    float4 Color : COLOR0;
    float2 TextureCoordinates : TEXCOORD0;
};

// 三通道中位数：MSDF 的核心（单通道距离场会在尖角处变圆）
float Median3(float3 v)
{
    return max(min(v.r, v.g), min(max(v.r, v.g), v.b));
}

float4 PS(VertexShaderOutput input) : SV_Target
{
    float3 sample3 = Texture.Sample(TextureSampler, input.TextureCoordinates).rgb;
    float sd = Median3(sample3) - MsdfThreshold;

    // 屏幕空间导数：把"纹理距离"换算成"屏幕像素距离"，缩放时自动保持 1px 过渡带。
    // 这是 MSDF 能做到任意缩放锐利的关键（不需要按字号重建图集）。
    float w = fwidth(sd);
    float alpha = saturate(sd / max(w, 1e-6) + 0.5);

    // MsdfPxRange 非 0 时做显式缩放（需要固定过渡带宽的场景，例如描边）。
    if (MsdfPxRange > 0)
    {
        float range = MsdfPxRange * max(w, 1e-6);
        alpha = saturate(sd / max(range, 1e-6) + 0.5);
    }

    // 输出预乘 alpha（与 BlendState.AlphaBlend 匹配）
    return float4(input.Color.rgb * alpha, input.Color.a * alpha);
}

technique MSDFText
{
    pass P0
    {
        PixelShader = compile PS_SHADERMODEL PS();
    }
}
