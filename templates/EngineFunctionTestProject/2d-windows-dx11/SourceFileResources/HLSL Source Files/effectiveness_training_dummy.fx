#define PS_SHADERMODEL ps_4_0

// ================================================================
// effectiveness_training_dummy.fx —— 最小可用基线：无条件反色
// 用途：作为 Sprite 自定义 Shader 链路的"绝对最小验证"。
//       不论假人当前状态（正常/受伤/无敌/HP 多少），整张精灵做底片反色，
//       肉眼立刻就能确认 shader 是否被真正应用、MainTex 采样是否正确、
//       Pass.Apply / cbuffer 刷新 / 材质绑定链路是否完整生效。
//
// 行为：
//   - RGB：输出 1.0 - src.rgb（底片反色）
//   - A  ：保留源图 alpha（透明区域仍然透明、轮廓不变）
//   - 最后乘以 input.Color（保留 Sprite.Color tint / 闪红时红白色切换）
//
// 后续：把本文件替换为描边版/其他特效版 .fx 即可切回需求功能。
// ================================================================

Texture2D    MainTex         : register(t0);
SamplerState MainTexSampler  : register(s0);

struct VSOUT
{
    float4 Position : SV_POSITION;
    float4 Color    : COLOR0;
    float2 TexCoord : TEXCOORD0;
};

float4 PS(VSOUT input) : SV_Target
{
    float4 src = MainTex.Sample(MainTexSampler, input.TexCoord);
    //过滤透明像素
    clip(src.a - 0.5f);
    // —— 最小基线：无条件反色，不依赖任何 uniform 参数 ——
    float3 inverted = 1.0f - src.rgb;
    float4 col = float4(inverted, src.a);
    col *= input.Color;
    return col;
}

technique SpriteOutline
{
    pass P0
    {
        PixelShader = compile PS_SHADERMODEL PS();
    }
}
