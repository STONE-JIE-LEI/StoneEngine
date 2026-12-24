// ============================================================
// StoneEngine.Skeletal — 内置骨骼网格着色器（纯自研）
// ------------------------------------------------------------
// 用途：SkeletalMeshRenderer 用 DrawUserIndexedPrimitives 提交
//       的 2D 骨骼网格（Region/Mesh 四边形或三角形）。
// 约定：
//   - 顶点: POSITION0 float3（世界空间，z=0）、COLOR0（light 直通 alpha tint）、
//     TEXCOORD0（页 UV：原点左上、+u 右、+v 下）、COLOR1（DarkColor：双色暗色，RGB）。
//   - 矩阵：与引擎一致的行向量约定（Vector2.Transform(v, M) == v * M）：
//     VS 先乘 View 再乘 Projection；C# 端传入的 View/Projection 与 Camera2D 同源。
//   - 双色染色（P3a-1）：仅当顶点 DarkColor 的 RGB 非白（任一分量 < 0.998）时：
//       straight = tex.rgb * lerp(DarkColor.rgb, Color.rgb, tex.r)
//     否则（默认白 = 关闭）：straight = tex.rgb * Color.rgb（旧路径）。
//     a = tex.a * Color.a；DarkColor.a 不参与。
//   - 混合（P3a-1，与 C# BlendState 配套；BlendParams.x = 0 Normal / 1 Additive / 2 Multiply / 3 Screen）：
//     Normal：输出 (straight, a)，BlendState.NonPremultiplied（旧路径，逐字节不变）；
//     Additive / Multiply / Screen：输出 (straight * a, a)（预乘），由每段 BlendState 完成：
//       Additive: Color One/One, Alpha One/One；
//       Multiply: Color DestinationColor/InverseSourceAlpha, Alpha One/InverseSourceAlpha；
//       Screen:   Color One/InverseSourceColor, Alpha One/InverseSourceAlpha。
//     颜色已由 CPU 烘焙进 light 顶点色（slot × attachment × 组件 Tint × Opacity）；
//     DarkColor 顶点 = slot.DarkColor × 组件 Tint（Tint 白=slot.DarkColor 原字节）。
// 编译：EngineBuiltin（mgfxc /Profile:DirectX_11）→ skeletal.mgfxo → EmbeddedResource。
// ============================================================
#define VS_SHADERMODEL vs_4_0
#define PS_SHADERMODEL ps_4_0

cbuffer SkeletalParams : register(b0)
{
    float4x4 View;
    float4x4 Projection;
    float4 BlendParams; // x: 0=Normal, 1=Additive, 2=Multiply, 3=Screen（yzw 保留=0）
};

Texture2D MainTex : register(t0);
SamplerState MainTexSampler : register(s0);

struct VertexShaderInput
{
    float4 Position : POSITION0;
    float4 Color : COLOR0;
    float2 TexCoord : TEXCOORD0;
    float4 DarkColor : COLOR1;
};

struct VertexShaderOutput
{
    float4 Position : SV_POSITION;
    float4 Color : COLOR0;
    float2 TexCoord : TEXCOORD0;
    float4 DarkColor : COLOR1;
};

VertexShaderOutput VS(VertexShaderInput input)
{
    VertexShaderOutput o;
    // 行向量：先 View（世界→设计空间），再 Projection（设计→裁剪空间）。
    float4 p = mul(float4(input.Position.xyz, 1.0f), View);
    o.Position = mul(p, Projection);
    o.Color = input.Color;
    o.TexCoord = input.TexCoord;
    o.DarkColor = input.DarkColor;
    return o;
}

float4 PS(VertexShaderOutput input) : SV_Target
{
    float4 tex = MainTex.Sample(MainTexSampler, input.TexCoord);
    float3 lightRgb = input.Color.rgb;
    float3 straight;
    // 双色关闭（DarkColor RGB 白 = 255）：旧路径；8 位 254 也算启用（< 0.998）。
    if (input.DarkColor.r < 0.998f || input.DarkColor.g < 0.998f || input.DarkColor.b < 0.998f)
    {
        straight = tex.rgb * lerp(input.DarkColor.rgb, lightRgb, tex.r);
    }
    else
    {
        straight = tex.rgb * lightRgb;
    }
    float a = tex.a * input.Color.a;
    float3 rgb = straight;
    // Additive / Multiply / Screen：PS 预乘（BlendState 为 One/One、DestColor/InvSrcAlpha、One/InvSrcColor）。
    if (BlendParams.x > 0.5f) rgb *= a;
    return float4(rgb, a);
}

technique SkeletalNormal
{
    pass P0
    {
        VertexShader = compile vs_4_0 VS();
        PixelShader = compile ps_4_0 PS();
    }
}
