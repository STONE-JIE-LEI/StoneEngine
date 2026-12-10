#define PS_SHADERMODEL ps_4_0

// ============================================================================
//  输出变换（OutputTransform）：HDR 线性场景 → tonemap → sRGB 编码 → LDR
//
//  为什么单独一个 pass 而不是塞进后处理链尾：
//    后处理（Bloom/ColorGrading）是用户可增删的可选链；tonemap 在 HDR 模式下是
//    **强制步骤**（超过 1 的高光必须被压回可显示范围）。两者混在一起会让"关掉后处理"
//    顺带关掉 tonemap，画面直接过曝。
//
//  链路位置：PostProcessing(250) 之后、UI(300) 之前。
//  UI 拿到的是已经编码好的 LDR 纹理，因此 UI/文字不会被曝光/曲线影响。
// ============================================================================

Texture2D Texture : register(t0);
SamplerState TextureSampler : register(s0);

cbuffer TonemapCB : register(b0)
{
    // x = exposure（默认 1）
    // y = mode（0=Off / 1=Reinhard / 2=ACES）
    // z = 是否做 Linear→sRGB 编码（1=做；当目标本身是 sRGB RT 时传 0）
    // w = 保留
    float4 TonemapParams;
};

struct VertexShaderOutput
{
    float4 Position : SV_POSITION;
    float4 Color : COLOR0;
    float2 TextureCoordinates : TEXCOORD0;
};

// 线性 → sRGB（IEC 61966-2-1 分段曲线，硬件 sRGB RT 不可用时的软件兜底）
float3 LinearToSrgb(float3 c)
{
    c = saturate(c);
    float3 lo = c * 12.92f;
    float3 hi = 1.055f * pow(max(c, 0.0f), 1.0f / 2.4f) - 0.055f;
    return lerp(hi, lo, step(c, 0.0031308f));
}

// Reinhard：柔和肩部，2D 场景最稳，不会把中间调压脏
float3 TonemapReinhard(float3 c)
{
    return c / (1.0f + c);
}

// ACES 近似（Narkowicz 2015）：更电影化的高光滚降，饱和保持更好
float3 TonemapAces(float3 x)
{
    const float a = 2.51f, b = 0.03f, c = 2.43f, d = 0.59f, e = 0.14f;
    return saturate((x * (a * x + b)) / (x * (c * x + d) + e));
}

float4 PS(VertexShaderOutput input) : SV_Target
{
    float3 color = Texture.Sample(TextureSampler, input.TextureCoordinates).rgb;

    // 曝光在曲线之前：先把场景的中灰摆到合适位置，再由曲线压高光
    color *= max(TonemapParams.x, 0.0f);

    int mode = (int)TonemapParams.y;
    if (mode == 1)      color = TonemapReinhard(color);
    else if (mode == 2) color = TonemapAces(color);
    else                color = saturate(color);   // Off：仅防止 NaN / 负值

    if (TonemapParams.z > 0.5f) color = LinearToSrgb(color);

    return float4(color, 1.0f);
}

technique Tonemap
{
    pass P0
    {
        PixelShader = compile PS_SHADERMODEL PS();
    }
};
