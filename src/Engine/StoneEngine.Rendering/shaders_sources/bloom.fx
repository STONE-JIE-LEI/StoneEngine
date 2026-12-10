// Bloom 后处理（LDR 近似，不升级主 RT 格式）：
//  - BrightPass：从全分辨率"已打光场景 RT"阈值提取亮部（带 soft knee）到 1/2 分辨率。
//  - Blur：可分离高斯模糊，方向由 uniform BlurDir.xy 控制（(1,0)=水平、(0,1)=垂直），
//          BlurDir.z = 半径缩放（受 BloomRadius 影响）。多 mip 逐级降采样 + 模糊 + 上采样累加，
//          形成宽而柔的泛光（级数由 PostFXQuality 决定：Low=1/Med=2/High=3）。
// 用法：SpriteBatch 提供顶点着色器，本 .fx 只写像素着色器；每个 technique 单独 Begin/End。

Texture2D SceneTex : register(t0);
SamplerState SceneSampler : register(s0);

// Composite 技术用：半分辨率泛光合成 RT（BrightPass/Blur 链的输出 mip[0]）
Texture2D BloomTex : register(t1);
SamplerState BloomSampler : register(s1);

cbuffer BloomCB : register(b0)
{
    // x = 亮度阈值(0~1)，y = soft knee 宽度，zw = 未用（BrightPass 用）
    float4 BloomParams;
    // xy = 模糊方向（单位向量），z = 半径缩放（texel 步长倍率），w = 未用（Blur 用）
    float4 BlurDir;
    // xy = 当前源 RT 的 texel 尺寸（1/width, 1/height），用于模糊步进（Blur 用）
    float4 Texel;
    // x = 泛光叠加强度，yzw = 未用（Composite 用）
    float4 CompositeParams;
};

struct VertexShaderOutput
{
    float4 Position : SV_POSITION;
    float4 Color : COLOR0;
    float2 TextureCoordinates : TEXCOORD0;
};

float luma(float3 c)
{
    return dot(c, float3(0.299f, 0.587f, 0.114f));
}

// ---------- BrightPass：软阈值提取亮部 ----------
float4 BrightPass_PS(VertexShaderOutput input) : SV_Target
{
    float3 c = SceneTex.Sample(SceneSampler, input.TextureCoordinates).rgb;
    float l = luma(c);
    float threshold = BloomParams.x;
    float knee = max(BloomParams.y, 1e-4f);

    // soft knee（Unity 风格）：阈值附近平滑过渡，避免硬边带。
    float rq = clamp(l - threshold + knee, 0.0f, 2.0f * knee);
    rq = rq * rq / (4.0f * knee);
    float t = max(rq, l - threshold);
    float contrib = t / max(l, 1e-4f);
    return float4(c * contrib, 1.0f);
}

// ---------- Blur：9-tap 可分离高斯 ----------
static const float GW0 = 0.227027f;
static const float GW1 = 0.1945946f;
static const float GW2 = 0.1216216f;
static const float GW3 = 0.054054f;
static const float GW4 = 0.016216f;

float4 Blur_PS(VertexShaderOutput input) : SV_Target
{
    float2 uv = input.TextureCoordinates;
    // 步长 = 方向 * texel * 半径缩放（coarser mip 的 texel 更大 → 屏幕空间模糊更宽）
    float2 step = BlurDir.xy * Texel.xy * max(BlurDir.z, 0.01f);

    float3 sum = SceneTex.Sample(SceneSampler, uv).rgb * GW0;
    sum += SceneTex.Sample(SceneSampler, uv + step * 1.0f).rgb * GW1;
    sum += SceneTex.Sample(SceneSampler, uv - step * 1.0f).rgb * GW1;
    sum += SceneTex.Sample(SceneSampler, uv + step * 2.0f).rgb * GW2;
    sum += SceneTex.Sample(SceneSampler, uv - step * 2.0f).rgb * GW2;
    sum += SceneTex.Sample(SceneSampler, uv + step * 3.0f).rgb * GW3;
    sum += SceneTex.Sample(SceneSampler, uv - step * 3.0f).rgb * GW3;
    sum += SceneTex.Sample(SceneSampler, uv + step * 4.0f).rgb * GW4;
    sum += SceneTex.Sample(SceneSampler, uv - step * 4.0f).rgb * GW4;
    return float4(sum, 1.0f);
}

// ---------- Composite：原图 + 泛光×强度 ----------
// t0 = 全分辨率原图（本效果的 Source）；t1 = 半分辨率泛光 RT（mip[0]），
// 线性采样即完成上采样。输出 scene + bloom*intensity —— Bloom 效果的最终输出。
float4 Composite_PS(VertexShaderOutput input) : SV_Target
{
    float2 uv = input.TextureCoordinates;
    float3 scene = SceneTex.Sample(SceneSampler, uv).rgb;
    float3 bloom = BloomTex.Sample(BloomSampler, uv).rgb;
    return float4(scene + bloom * CompositeParams.x, 1.0f);
}

technique BrightPass
{
    pass P0
    {
        PixelShader = compile ps_4_0 BrightPass_PS();
    }
}

technique Blur
{
    pass P0
    {
        PixelShader = compile ps_4_0 Blur_PS();
    }
}

technique Composite
{
    pass P0
    {
        PixelShader = compile ps_4_0 Composite_PS();
    }
}
