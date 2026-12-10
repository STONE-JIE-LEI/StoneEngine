// Color Grading 后处理（程序化，无需 LUT 资产）。
// 用法：SpriteBatch 提供顶点着色器，本 .fx 只写像素着色器。
// 输入 t0 = 上一个后处理效果的输出（全分辨率）。
// 本 pass 只做调色：曝光 / 对比度 / 饱和度 / 色调 / 暗角。
// （泛光合成已由 BloomEffect 的 Composite 技术负责——各效果职责独立，互不感知。）

Texture2D SceneTex : register(t0);
SamplerState SceneSampler : register(s0);

cbuffer GradeCB : register(b0)
{
    // x=曝光, y=对比度, z=饱和度, w=暗角强度(0~1)
    float4 GradeParams;
    // rgb=色调乘色, w=未用
    float4 TintColor;
};

struct VertexShaderOutput
{
    float4 Position : SV_POSITION;
    float4 Color : COLOR0;
    float2 TextureCoordinates : TEXCOORD0;
};

float4 PS(VertexShaderOutput input) : SV_Target
{
    float2 uv = input.TextureCoordinates;
    float3 color = SceneTex.Sample(SceneSampler, uv).rgb;

    // 曝光
    color *= GradeParams.x;

    // 对比度（围绕 0.5 中点）
    color = (color - 0.5f) * GradeParams.y + 0.5f;

    // 饱和度（灰度 <-> 原色）
    float lum = dot(color, float3(0.299f, 0.587f, 0.114f));
    color = lerp(float3(lum, lum, lum), color, GradeParams.z);

    // 色调
    color *= TintColor.rgb;

    // 暗角（径向，中心 1、四角随 Vignette 减弱）
    float2 d = uv - 0.5f;
    float vig = saturate(1.0f - dot(d, d) * (GradeParams.w * 2.0f));
    color *= vig;

    // 不做 saturate：HDR 链里超过 1 的高光是有效信息，必须留给 OutputTransform 的 tonemap 处理。
    // Legacy 链写入 8bit RT 时由硬件自然截断，与旧行为等价。
    return float4(max(color, 0.0f), 1.0f);
}

technique ColorGrade
{
    pass P0
    {
        PixelShader = compile ps_4_0 PS();
    }
}
