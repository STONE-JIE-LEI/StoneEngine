#define VS_SHADERMODEL vs_4_0
#define PS_SHADERMODEL ps_4_0

// ============================================================
// StoneEngine 内置文本基础着色器（Text Basic Shader）
// ============================================================
// 职责：保证文本渲染基础（描边 / 阴影 / 发光 / 正常填充），
// 是引擎级基础渲染保证，与用户自定义着色器无关、不可被移除。
//
// 两种工作模式（由 TextRenderer 调度）：
//  1) 直通模式（1 + 0，无自定义着色器）：
//     本着色器直接绑定到 SpriteBatch，采样字体图集纹理（t0 由
//     SpriteBatch.DrawString 自动绑定为当前字形图集页）。
//  2) 叠加模式（1 + 1，存在用户自定义着色器）：
//     第一遍由用户自定义着色器把文本渲染到中间 RenderTarget；
//     第二遍本着色器以该 RT 为输入（t0），在屏幕空间计算
//     描边 / 阴影 / 发光后合成输出。用户着色器决定文本的
//     "基础外观"（颜色映射/扭曲/溶解……），内置着色器保证
//     基础效果始终叠加在最终画面上，无法被覆盖。
//
// 偏移采样约定：描边厚度 / 阴影偏移 / 发光扩散均以【屏幕像素】为
// 单位，通过 ddx/ddy 屏幕空间导数换算 UV 步长，因此：
//  - 不依赖 CPU 端传入图集/RT 尺寸；
//  - 同一参数在任意字体后端（SpriteFont / FontStashSharp）下
//    视觉一致；
//  - 世界文本随相机缩放时效果等比缩放（符合直觉）。
//
// 混合约定：输出预乘 alpha RGB（与 BlendState.AlphaBlend 匹配，
// 两种字体后端的图集均为预乘 alpha 白色字形）。
// ============================================================

Texture2D Texture : register(t0);
SamplerState TextureSampler : register(s0);

cbuffer TextFxCB : register(b0)
{
    float4 EffectSwitch;   // x = 描边启用, y = 阴影启用, z = 发光启用, w = 渐变启用
    float4 OutlineColor4;  // 描边颜色（A 为强度 [0,1]）
    float4 ShadowColor4;   // 阴影颜色（A 为不透明度 [0,1]）
    float4 GlowColor4;     // 发光颜色（A 为强度基数 [0,1]）
    float4 EffectParams;   // x = 描边厚度(px), y = 阴影偏移X(px), z = 阴影偏移Y(px), w = 发光扩散半径(px)
    float4 EffectParams2;  // x = 发光强度, yzw = 保留
    float4 GradientColorStart;  // 渐变起始色 RGBA
    float4 GradientColorEnd;    // 渐变结束色 RGBA
    float4 GradientParams;      // x = 角度(rad), y = boxMinX(screen px), z = boxMinY(screen px), w = boxMaxX(screen px)
    float4 GradientParams2;     // x = boxMaxY(screen px), yzw = 保留
};

struct VertexShaderOutput
{
    float4 Position : SV_POSITION;
    float4 Color : COLOR0;
    float2 TextureCoordinates : TEXCOORD0;
};

float SampleAlpha(float2 uv)
{
    return Texture.Sample(TextureSampler, uv).a;
}

// 8 方向环形采样，返回最大 alpha（描边/发光核）
float RingMaxAlpha(float2 uv, float2 pxUV, float radiusPx)
{
    float a = 0;
    [unroll]
    for (int k = 0; k < 8; k++)
    {
        float ang = k * 0.785398163; // PI / 4
        float2 dir = float2(cos(ang), sin(ang));
        a = max(a, SampleAlpha(uv - dir * radiusPx * pxUV));
    }
    return a;
}

float4 PS(VertexShaderOutput input) : SV_Target
{
    // —— 屏幕像素 → UV 步长（在任何分支之前计算导数，SM4 要求）——
    float2 duvdx = ddx(input.TextureCoordinates);
    float2 duvdy = ddy(input.TextureCoordinates);
    float2 pxUV = float2(length(duvdx), length(duvdy));

    float4 src = Texture.Sample(TextureSampler, input.TextureCoordinates);

    // —— 快速路径：全部效果关闭时等价于 SpriteBatch 默认像素着色器 ——
    // （引擎内部调度下此路径通常不会被走到——无效果时 TextRenderer 直接
    //   走默认管线不绑定本着色器；保留是为了保证手动绑定时行为正确。）
    if (EffectSwitch.x < 0.5 && EffectSwitch.y < 0.5 && EffectSwitch.z < 0.5 && EffectSwitch.w < 0.5)
    {
        return src * input.Color;
    }

    float fillA = src.a;          // 字形覆盖度（两种字体后端均以 A 通道存储）
    float inner = 1.0 - fillA;    // 字形内部掩码：效果只在字形外部可见

    // ========== 阴影：字形按偏移量的拷贝（叠在最底层） ==========
    float shadowA = 0;
    if (EffectSwitch.y > 0.5)
    {
        float2 off = float2(EffectParams.y, EffectParams.z) * pxUV;
        shadowA = SampleAlpha(input.TextureCoordinates - off) * ShadowColor4.a * inner;
    }

    // ========== 发光：双环（半径 r 与 r/2）最大 alpha 衰减 ==========
    float glowA = 0;
    if (EffectSwitch.z > 0.5)
    {
        float r = max(EffectParams.w, 0.5);
        float ring = max(RingMaxAlpha(input.TextureCoordinates, pxUV, r),
                         RingMaxAlpha(input.TextureCoordinates, pxUV, r * 0.5));
        // 内环权重较高（贴近字形更亮），外环衰减
        glowA = saturate(ring * GlowColor4.a * EffectParams2.x) * inner;
    }

    // ========== 描边：厚度半径环形最大 alpha ==========
    float outlineA = 0;
    if (EffectSwitch.x > 0.5)
    {
        float t = max(EffectParams.x, 0.5);
        float ring = RingMaxAlpha(input.TextureCoordinates, pxUV, t);
        if (t > 1.5) ring = max(ring, RingMaxAlpha(input.TextureCoordinates, pxUV, t * 0.5));
        outlineA = ring * OutlineColor4.a * inner;
    }

    // ========== 渐变填充色计算 ==========
    // 渐变在屏幕空间中计算：CPU 端传入文本块的屏幕空间包围盒，
    // PS 端根据像素在包围盒内沿方向的投影比例 lerp 两端颜色。
    float3 fillTint = input.Color.rgb;
    float fillAlpha = fillA * input.Color.a;  // 修复：原代码遗漏 input.Color.a（Opacity 在效果路径不生效）
    if (EffectSwitch.w > 0.5)
    {
        float angle = GradientParams.x;
        float2 dir = float2(sin(angle), cos(angle));  // 0=向下, PI/2=向右
        float2 boxMin = float2(GradientParams.y, GradientParams.z);
        float2 boxMax = float2(GradientParams.w, GradientParams2.x);
        float2 range = boxMax - boxMin;
        float denom = dot(range, dir);
        float t = abs(denom) > 0.0001 ? saturate(dot(input.Position.xy - boxMin, dir) / denom) : 0.0;
        float4 gradColor = lerp(GradientColorStart, GradientColorEnd, t);
        fillTint = gradColor.rgb;
        fillAlpha = fillA * input.Color.a * gradColor.a;
    }

    // ========== 合成（自底向上：阴影 → 发光 → 描边 → 填充）==========
    // 输出预乘 alpha：每项 rgb 已乘自身 alpha，与 AlphaBlend(One, InvSrcAlpha) 匹配。
    float3 rgb = 0;
    float a = 0;

    rgb += ShadowColor4.rgb * shadowA;   a = max(a, shadowA);
    rgb += GlowColor4.rgb * glowA;       a = max(a, glowA);
    rgb += OutlineColor4.rgb * outlineA; a = max(a, outlineA);

    // 填充层：src.rgb 已预乘覆盖度，乘渐变色或顶点色
    rgb += src.rgb * fillTint;
    a = max(a, fillAlpha);

    return float4(rgb, a);
}

technique TextBasic
{
    pass P0
    {
        PixelShader = compile PS_SHADERMODEL PS();
    }
};
