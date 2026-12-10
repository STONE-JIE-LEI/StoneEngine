#define VS_SHADERMODEL vs_4_0
#define PS_SHADERMODEL ps_4_0

#define MAX_LIGHTS 64  // 设置一个最大的光源数量

#define None 0   //无衰减
#define ADAPTIVE 1  //光源自身定义衰减行为
#define LINEAR 2  // 线性衰减
#define SMOOTHSTEP 3  // 平滑衰减
#define QUADRATIC 4   // 二次衰减

#define POINT_LIGHT 1   //点光源
#define TEXTURE_LIGHT 2 //纹理光源
#define SPOT_LIGHT 3    //聚光灯/探照灯光源
#define DIRECTIONAL_LIGHT 4  //平行光源

#define SHADOW_OFF 0         //阴影关闭
#define SHADOW_RADIAL 1      //径向光阴影（点光/纹理光/聚光：向光源位置步进）
#define SHADOW_DIRECTIONAL 2 //平行光阴影（所有像素沿同一方向步进）

Texture2D Texture : register(t0);
SamplerState TextureSampler : register(s0);

Texture2D GoboAtlas : register(t1);
SamplerState GoboAtlasSamplerState : register(s1);

// ========== 真实法线贴图（屏幕空间，可选）==========
//  约定：RGB = (NormalWorld + 1.0) * 0.5 ；默认蓝底 Color(128,128,255) 表示"无真实法线"（N=(0,0,1)）
//  当当前像素与默认蓝底偏差显著 (> eps) 时使用真实法线，否则回退到 pseudoN（Albedo 梯度伪法线）
Texture2D NormalMapTex : register(t2);
SamplerState NormalMapSamplerState : register(s2);

// ========== 自发光贴图（屏幕空间，可选）==========
//  RGB = 直接发光颜色；默认黑底表示无自发光
//  Shader 在光照计算完成后加色叠加 emissive（finalRGB = screenColor * accumLight + emissive），
//  因此自发光区域始终是亮的，即使环境光很暗（霓虹/LED效果）。
Texture2D EmissiveMapTex : register(t3);
SamplerState EmissiveMapSamplerState : register(s3);

// ========== 屏幕空间遮挡遮罩（动态阴影，可选）==========
//  约定：A 通道 = 遮挡覆盖率（0 = 无遮挡，1 = 完全遮挡），RGB 仅用于调试可视化。
//  由 Light2DRenderer 每帧从 ShadowCasterRegistry 自动烘焙（与 Albedo 同 viewMatrix，像素严格对齐）；
//  也可由用户通过 Light2DRenderer.OcclusionTexture 完全接管。
//  阴影算法：像素着色器内从当前像素向光源"步进采样"遮罩（几何级数布点 + IGN 抖动），
//  配合半影柔度参数在光源处扇形展开，得到带真实半影的 2D 动态阴影。
Texture2D OcclusionTex : register(t4);
SamplerState OcclusionSampler : register(s4);

// 注意：HLSL cbuffer 中数组元素按 16 字节对齐。
// 为避免 MonoGame EffectParameter 传递时错位，所有数组统一使用 float4/int4。
// 重要空间约定：CPU 端已将所有光源量转换到【屏幕空间】，与 pixelCoord/SV_POSITION 一致。
//   - LightPositions: 屏幕像素坐标 (origin 左上)
//   - LightScales:    屏幕像素半径 (世界半径 * Zoom)
//   - LightSinCos:    屏幕空间旋转角 (worldRot - camera.Rotation)
//   - Directions:     屏幕空间方向 (世界方向经 Rz(-camera.Rotation) 旋转)
//   - ShadowGlobalParams.xy: 当前 pass 的屏幕尺寸（像素），与 pixelCoord / OcclusionTex 空间一致
cbuffer LightCB : register(b0)
{
    float4 LightGlobalParams;    // x = 实际光源数量, y = 是否启用环境光 (0.0或1.0), z = 阴影步进最大步数(性能护栏), w = 累积光上限(Legacy=1, HDR=64)
    float4 AmbientLightColor;    //环境光颜色
    float4 ShadowGlobalParams;   // x = 屏幕宽(像素), y = 屏幕高(像素), z = 阴影采样间距预算(像素, 0=禁用阴影), w = 平行光步进距离(像素)
    float4 AOGlobalParams;        // x = AO 半径(px), y = AO 强度(0~1), z = AO 启用(0/1), w = AO tap 数
    float4 ShadowSelfParams;      // x = 遮挡体接影模式, y = 判定"像素在遮挡体内"的覆盖率阈值, z = 伪法线强度(0=关闭, 默认), w = 保留
    float4 LightCodes[MAX_LIGHTS];         // x 分量存储光源类型
    float4 LightPositions[MAX_LIGHTS];     // xy 分量存储屏幕空间位置 (像素坐标)
    float4 LightSinCos[MAX_LIGHTS];        // xy 分量存储屏幕空间 cos/sin(rotation)
    float4 LightScales[MAX_LIGHTS];        // xy 分量存储屏幕空间半径/缩放 (像素)
    float4 LightColors[MAX_LIGHTS];        // rgba
    float4 LightIntensities[MAX_LIGHTS];   // x 分量存储强度
    float4 LightAttenuationTypes[MAX_LIGHTS]; // x 分量存储衰减模式
    float4 GoboUVOffsets[MAX_LIGHTS];      // xy 分量存储 UV 偏移
    float4 GoboUVScales[MAX_LIGHTS];       // xy 分量存储 UV 缩放
    float4 GoboIntensities[MAX_LIGHTS];    // x 分量存储强度
    float4 GoboFeathers[MAX_LIGHTS];       // x 分量存储羽化
    float4 GoboUVScalesExtra[MAX_LIGHTS];  // xy 分量存储额外 UV 缩放
    float4 GoboUVOffsetsExtra[MAX_LIGHTS]; // xy 分量存储额外 UV 偏移
    float4 OuterAngles[MAX_LIGHTS];        // x 分量存储外角余弦
    float4 InnerAngles[MAX_LIGHTS];        // x 分量存储内角余弦
    float4 Directions[MAX_LIGHTS];         // xy 分量存储屏幕空间方向
    float4 LightShadowParams[MAX_LIGHTS];  // x = 阴影模式(0=关/1=径向/2=平行), y = 阴影不透明度(0~1), z = 半影柔度(0~1, 相对光源半径), w = 阴影密度(0~1, Beer-Lambert 吸收率)
};

struct VertexShaderOutput
{
    float4 Position : SV_POSITION;
    float4 Color : COLOR0;
    float2 TextureCoordinates : TEXCOORD0;
};

float4 SampleGobo(uint lightIndex, float2 uv)
{
    float2 uvExtra = uv * GoboUVScalesExtra[lightIndex].xy + GoboUVOffsetsExtra[lightIndex].xy;
    float2 atlasUV = GoboUVOffsets[lightIndex].xy + uvExtra * GoboUVScales[lightIndex].xy;
    return GoboAtlas.Sample(GoboAtlasSamplerState, atlasUV);
}

float CalculateAttenuation(int type, float min, float max, float factor)
{
    float atten = 1.0 - factor; // ADAPTIVE 默认线性衰减
    if (type == None)
    {
        atten = 1.0f; // 无衰减
    }
    else if (type == LINEAR)
    {
        atten = 1.0f - factor; // 线性衰减
    }
    else if (type == SMOOTHSTEP)
    {
        atten = 1.0f - smoothstep(min, max, factor); // 平滑过渡衰减
    }
    else if (type == QUADRATIC)
    {
        float diff = 1.0f - factor;
        atten = diff * diff;
    }
    return atten;
}

float3 CalculateContribution(float4 color, float intensity, float attenuation)
{
    return color.rgb * intensity * attenuation;
}

// ========== 动态阴影：屏幕空间步进采样遮挡遮罩（无漏光版） ==========
//
//  旧实现的两大致命缺陷（画面上直接表现为"光穿透遮挡物"）：
//   ① 几何级数布点 t = tStart·ratio^(s/steps)：采样在"靠近像素"处极密、在"靠近光源"处极疏，
//      远端间距约 marchLen·(1 - ratio^(-1/steps))，典型手电筒半径下可达 ~80px，
//      远大于 32px 瓦片厚度——整堵墙会完整落在两个相邻采样点之间 → 一次都没采到 → 漏光。
//   ② 覆盖率取平均 occlusion = Σa/steps：即便侥幸命中（48 步中命中 1~2 步），
//      平均之后只剩 ~2% 的遮蔽量 → 视觉上依然等于"光全穿过去了"。
//
//  新实现（两条硬保证）：
//   ① 均匀步长 + 自适应步数 steps = clamp(ceil(marchLen/stepPx), 8, maxSteps)，
//      采样间距恒 ≈ stepPx（Soft 默认 6px）。数学上"厚度 ≥ 步长的遮挡体必定被至少一个采样命中"
//      → 任何厚度大于 ShadowStepPixels 的遮挡体都不会漏光。
//   ② min 累积 vis = min(vis, 1 - a·strength)：沿途只要有一个采样被完全遮挡，
//      该光源在此像素的贡献直接归零，不会被其余未遮挡采样"稀释"回接近全亮。
//   ③ 半影：沿光线垂直方向做对称双侧采样（确定性、不使用帧序号 → 无逐帧闪烁噪点），
//      展开半径随步进距离线性增长（面积光近似：越靠近光源半影越宽）。
//   ④ 遮挡体接影模式（ShadowSelfParams.x，由 Light2DRenderer.OccluderShadowMode 控制）：
//      CastOnly=遮挡体只投影不接影（默认，本体全亮，阴影落到下一面墙近沿被截断）；
//      ExcludeSelf=仅免自阴影；ReceiveAll=旧版遮挡体也接影。
//      侧采样比主采样略淡（PenumbraSideWeight），形成"核心全黑 + 边缘半影带"的观感。

// Interleaved Gradient Noise（逐像素伪随机，用于打散规则采样网格造成的条带）
// 注意：不再传入帧序号做动画——min 累积下逐帧改变采样点会导致阴影边缘闪烁。
float InterleavedGradientNoise(float2 pixelPos)
{
    return frac(52.9829189f * frac(dot(pixelPos, float2(0.06711056f, 0.00583715f))));
}

// 采样遮挡遮罩（designPos 为屏幕空间像素坐标；A 通道 = 遮挡覆盖率）。
// 用 SampleLevel 而非 Sample：动态循环内的隐式梯度指令未定义（X3595），且遮罩 RT 无 mipmap，Level 0 语义等价。
float SampleOcclusion(float2 designPos)
{
    return OcclusionTex.SampleLevel(OcclusionSampler, designPos / ShadowGlobalParams.xy, 0).a;
}

// 环境光遮蔽（AO）：以 golden-angle 圆盘在屏幕空间多 tap 采样 OcclusionRT，
// 返回可见度 ao（1=无遮蔽，0=完全遮蔽）。仅乘进环境光基项（ambient*ao），
// 逐灯贡献与自发光加色不受影响 → 物理正确：AO 只代表"环境光被几何遮挡"，不压暗直接受光面/自发光。
// 仅在 AOGlobalParams.z>=0.5（启用）时生效；否则返回 1（无遮蔽）。
float SampleAO(float2 pixelCoord)
{
    if (AOGlobalParams.z < 0.5f) return 1.0f;
    float radius = AOGlobalParams.x;
    float strength = AOGlobalParams.y;
    int taps = (int)max(AOGlobalParams.w, 1.0f);
    float occ = 0.0f;
    // golden angle = 2.39996323 rad，螺旋均匀填充圆盘，避免规则网格导致的环形伪影
    const float GoldenAngle = 2.39996323f;
    [loop]
    for (int i = 0; i < taps; i++)
    {
        float fi = (float)i;
        float ang = fi * GoldenAngle;
        float r = (fi + 0.5f) / (float)taps;   // 0..1 半径分布
        float2 off = float2(cos(ang), sin(ang)) * radius * r;
        occ += SampleOcclusion(pixelCoord + off);
    }
    occ /= (float)taps;
    // strength 控制压暗幅度：ao = 1 - occ*strength
    return saturate(1.0f - occ * strength);
}

// 半影侧向采样的权重：半影带比阴影核心略淡，形成"核心全黑 + 边缘半影带"的层次
static const float PenumbraSideWeight = 0.7f;
// 半影尺度系数：光源"影响半径"远大于物理发光面半径，直接用会把半影撑得过宽
// （表现为墙边出现大范围暗晕），故统一乘此系数收窄。
static const float PenumbraScale = 0.35f;
// 半影展开的绝对上限（相对步进长度），杜绝长距离步进下出现夸张暗晕
static const float PenumbraMaxRatio = 0.25f;
// 起始偏移(像素)：跳过像素自身，避免表面自阴影噪点
static const float ShadowTraceStart = 2.0f;
// 自遮挡判定阈值：起始像素的遮挡覆盖率 ≥ 此值即认为像素位于某遮挡体"体内"
static const float ShadowSelfCoverageThreshold = 0.5f;

// 通用光线步进：从 pixelPos 沿 dir 步进 marchLen 像素，返回可见度（1=全亮，0=全黑）。
//   dir        指向光源的单位方向（屏幕空间）
//   lightSize  光源尺度（屏幕像素），仅用于换算半影展开宽度
//   softness   半影柔度 0~1；strength 阴影不透明度 0~1；density 阴影密度/吸收率 0~1(Beer-Lambert)
float TraceShadow(float2 pixelPos, float2 dir, float marchLen, float lightSize, float softness, float strength, float density)
{
    float span = marchLen - ShadowTraceStart;
    if (span <= 1.0f) return 1.0f;

    // 采样间距预算(像素) —— 决定"最薄可捕获遮挡体"：厚度 ≥ 此值的遮挡体必然被命中
    float stepPx = max(ShadowGlobalParams.z, 1.0f);
    // 步数上限（性能护栏，由 LightGlobalParams.z 传入）
    float maxSteps = max(LightGlobalParams.z, 8.0f);
    float steps = clamp(ceil(span / stepPx), 8.0f, maxSteps);
    float dt = span / steps;

    // 起始抖动：逐像素伪随机（不随帧变化），打散规则网格在阴影边缘产生的条带
    float jitter = InterleavedGradientNoise(pixelPos);
    float2 perp = float2(-dir.y, dir.x);          // 垂直光线方向（半影展开用）
    // 半影展开半径：随"遮挡体靠近光源"而变宽（面积光近似），并做绝对上限裁切
    float penumbra = min(saturate(softness) * lightSize * PenumbraScale,
                         marchLen * PenumbraMaxRatio);

    float transmittance = 1.0f;

    // ④ 遮挡体接影模式（ShadowSelfParams.x：0=ReceiveAll / 1=ExcludeSelf / 2=CastOnly）：
    //   CastOnly（只投影不接影，默认）：起始像素位于遮挡体内 → 该光源在此像素无阴影衰减，
    //     直接返回全亮。阴影只落在非遮挡体表面（地面/角色），落到下一面墙近沿处被自然截断；
    //     同时彻底消除掠射角下"光线反复出入同墙相邻瓦片"造成的墙内残留条纹。
    //   ExcludeSelf（免自阴影）：走出自身前的采样不累积透光率，走出后再遇遮挡体照常累积。
    //   ReceiveAll（旧版）：遮挡体也正常接收阴影（含被自身投影）。
    // 判定阈值由 CPU 端传入（ShadowSelfParams.y），未传时回退到本地常量。
    float selfThreshold = ShadowSelfParams.y > 0.001f ? ShadowSelfParams.y : ShadowSelfCoverageThreshold;
    float occluderMode = ShadowSelfParams.x;
    bool insideOccluder = SampleOcclusion(pixelPos) >= selfThreshold;
    if (occluderMode >= 1.5f && insideOccluder) return 1.0f;
    bool skipSelf = occluderMode >= 0.5f && occluderMode < 1.5f && insideOccluder;

    [loop]
    for (float s = 0.0f; s < steps; s++)
    {
        float t = ShadowTraceStart + (s + jitter) * dt;
        float2 p = pixelPos + dir * t;
        float cov = SampleOcclusion(p);

        if (skipSelf)
        {
            // 仍在自身体内：不累积、不做半影侧采样（省 ALU）；首次走出即恢复正常累积
            if (cov >= selfThreshold) continue;
            skipSelf = false;
        }

        // 半影：垂线方向双侧对称采样（面积光近似：光斑边缘向两侧同时展开）。
        // 不再做左右交替单侧采样——交替命中会在掠射角下画出周期性条纹（波形伪影）。
        float spread = penumbra * (t / max(marchLen, 1e-3f));
        if (spread > 0.75f)
        {
            float sideA = SampleOcclusion(p + perp * spread);
            float sideB = SampleOcclusion(p - perp * spread);
            cov = max(cov, max(sideA, sideB) * PenumbraSideWeight);
        }

        // Beer-Lambert 透光率累积：每层遮挡体按 (coverage × density) 比例吸收光；
        //   density=1 时退化为旧 min 行为(命中即全黑)；density<1 时薄墙/前排仅部分挡光，多层越深越暗。
        transmittance *= 1.0f - saturate(cov * density);
        if (transmittance <= 0.001f) break;        // 已完全吸收，提前退出省下后续采样
    }
    // 最终可见度：以 strength 作为透明度混合 1→transmittance（strength=1 等同旧行为）。
    return saturate(1.0f - (1.0f - transmittance) * strength);
}

// 径向光（点光/纹理光/聚光）阴影：从当前像素向光源位置步进，检测途中遮挡。
// lightRadius = 光源屏幕像素半径（决定半影展开尺度）。
// 返回 1 = 无遮挡（全亮），0 = 完全遮挡（乘以阴影不透明度后衰减该光源贡献）。
float CalculateRadialShadow(uint lightIndex, float2 pixelPos, float2 lightPos, float lightRadius)
{
    if (LightShadowParams[lightIndex].x < 0.5f || ShadowGlobalParams.z < 1.0f) return 1.0f;

    float2 delta = lightPos - pixelPos;
    float dist = length(delta);
    if (dist < 1e-4f) return 1.0f;
    float2 dir = delta / dist;

    return TraceShadow(pixelPos, dir, dist, lightRadius,
                       LightShadowParams[lightIndex].z, saturate(LightShadowParams[lightIndex].y),
                       saturate(LightShadowParams[lightIndex].w));
}

// 平行光阴影：所有像素沿同一方向步进（影子彼此平行，如日光/月光）。
// dirToLight = 指向光源的屏幕空间单位方向；步进距离由 ShadowGlobalParams.w 全局配置。
float CalculateDirectionalShadow(uint lightIndex, float2 pixelPos, float2 dirToLight)
{
    if (LightShadowParams[lightIndex].x < 1.5f || ShadowGlobalParams.z < 1.0f) return 1.0f;

    float marchLen = max(ShadowGlobalParams.w, 4.0f);
    return TraceShadow(pixelPos, dirToLight, marchLen, marchLen,
                       LightShadowParams[lightIndex].z, saturate(LightShadowParams[lightIndex].y),
                       saturate(LightShadowParams[lightIndex].w));
}

float4 PS(VertexShaderOutput input) : SV_Target
{
    float4 screenColor = Texture.Sample(TextureSampler, input.TextureCoordinates);

    float2 pixelCoord = input.Position.xy;
    // CPU 端已将所有光源量 (LightPositions/LightScales/LightSinCos/Directions)
    // 通过 camera.WorldToScreen / Zoom / Rz(-camRot) 统一转换到屏幕空间。
    // 因此此处直接使用 pixelCoord 作为光照计算的坐标，无需额外变换。
    float2 worldPixelCoord = pixelCoord;

    // 如果启用环境光，则计算环境光颜色强度
    float ambientEnabled = LightGlobalParams.y;
    float3 ambient = ambientEnabled > 0.5f ? AmbientLightColor.rgb : 0.0f;

    // ========== 逐像素真实法线 / Albedo 梯度伪法线 二选一 ==========
    //  优先级：如果 NormalMapTex 不是默认蓝底 → 用真实 N（完整球面/砖块逐像素法线，方向旋转差异明显！）
    //        否则（默认蓝底的区域：无法线的 Sprite）→ 默认使用平面法线 (0,0,1)；
    //        只有显式把 PseudoNormalStrength (ShadowSelfParams.z) 设为 >0 时才启用伪法线。
    //  ★ 伪法线默认关闭（2026-12-03）：ddx/ddy 取的是"画上去的明暗"，不是几何。
    //    旧实现硬编码 10 倍，木纹/砖石这类细节贴图会被逐像素解读成凹凸 → NdotL 剧烈跳变；
    //    叠加 max(0,dot) 后光斑边缘约 13% 像素直接归零 → 成片黑色噪点，平行光（无 0.25 环境底）更明显。
    //    实测数据见 .workbuddy/memory/2026-12-03.md。
    float3 packedNormal = NormalMapTex.Sample(NormalMapSamplerState, input.TextureCoordinates).rgb;
    float3 realN = packedNormal * 2.0 - 1.0;
    // 默认蓝底偏差 < 0.04 判定为"无真实法线"（Color(128,128,255) = (0.502, 0.502, 1.000)）
    float defaultDist = length(packedNormal - float3(0.5019608f, 0.5019608f, 1.0f));
    // 伪法线强度（CPU 端 PseudoNormalStrength，0 = 关闭）。用无分支写法：strength=0 时 grad 恒为 0，
    // pseudoN 精确等于 (0,0,1)；同时避免把 ddx/ddy 放进条件分支（梯度指令在发散流中结果未定义）。
    float pseudoStrength = max(ShadowSelfParams.z, 0.0f);
    float lum = dot(screenColor.rgb, float3(0.299f, 0.587f, 0.114f));
    float2 pseudoGrad = float2(ddx(lum), ddy(lum)) * pseudoStrength;
    float3 pseudoN = normalize(float3(pseudoGrad, 1.0f));
    float3 N = defaultDist > 0.04f ? normalize(realN) : pseudoN;
    // =====================================================

    float3 accumLight = ambient * SampleAO(worldPixelCoord);
    int effectiveCount = min((int)LightGlobalParams.x, MAX_LIGHTS);

    [loop]
    for (int i = 0; i < effectiveCount; i++)
    {
        if (accumLight.r >= 1.0 && accumLight.g >= 1.0 && accumLight.b >= 1.0)
        {
            break; // 亮度已饱和，无需继续计算
        }
        int lightCode = (int)LightCodes[i].x;

        if (lightCode == POINT_LIGHT)
        {
            float2 radii = LightScales[i].xy;
            if (radii.x <= 1e-3f || radii.y <= 1e-3f) { continue; }
            float2 delta = worldPixelCoord - LightPositions[i].xy;
            float cosR = LightSinCos[i].x, sinR = LightSinCos[i].y;
            float2 local = float2(delta.x * cosR + delta.y * sinR, delta.y * cosR - delta.x * sinR);
            float2 ratio = local / radii;
            float distSq = dot(ratio, ratio);
            float dist = sqrt(distSq);
            if (distSq >= 1.0f) { continue; }
            float attenuation = CalculateAttenuation((int)LightAttenuationTypes[i].x, 0.0f, 1.0f, dist);
            float3 toLight = normalize(float3(-delta / radii.x, 0.5f));
            float NdotL = max(0.0f, dot(N, toLight));
            float attenWithLambert = attenuation * (0.25f + 0.75f * NdotL);
            // 动态阴影：步进采样遮挡遮罩（位于出范围早退之后，光照范围外的像素零成本）
            attenWithLambert *= CalculateRadialShadow(i, worldPixelCoord, LightPositions[i].xy, max(radii.x, radii.y));
            accumLight += CalculateContribution(LightColors[i], LightIntensities[i].x, attenWithLambert);
        }
        else if (lightCode == TEXTURE_LIGHT)
        {
            float2 radii = LightScales[i].xy;
            if (radii.x <= 1e-3f || radii.y <= 1e-3f) { continue; }
            float2 delta = worldPixelCoord - LightPositions[i].xy;
            float cosR = LightSinCos[i].x, sinR = LightSinCos[i].y;
            float2 local = float2(delta.x * cosR + delta.y * sinR, delta.y * cosR - delta.x * sinR);
            float2 ratio = local / radii;
            float distSq = dot(ratio, ratio);
            float dist = sqrt(distSq);
            if (distSq >= 1.0f + GoboFeathers[i].x) { continue; }
            float baseAttenuation = CalculateAttenuation((int)LightAttenuationTypes[i].x, 0.0f, 1.0f, dist);
            float3 baseAtten = CalculateContribution(LightColors[i], LightIntensities[i].x, baseAttenuation);
            float2 uv = ratio * 0.5f + 0.5f;
            float4 goboColor = SampleGobo(i, uv);
            float goboIntensity = goboColor.r;
            float feather = GoboFeathers[i].x;
            float edgeFactor = 1.0f;
            if (distSq > 1.0f)
            {
                edgeFactor = CalculateAttenuation((int)LightAttenuationTypes[i].x, 0.0f, 1.0f, dist) * (1.0f / feather);
                edgeFactor = saturate(edgeFactor);
            }
            float finalGobo = goboIntensity * GoboIntensities[i].x * edgeFactor;
            // 动态阴影：与点光同款径向步进
            float shadowMul = CalculateRadialShadow(i, worldPixelCoord, LightPositions[i].xy, max(radii.x, radii.y));
            accumLight += baseAtten * finalGobo * shadowMul;
        }
        else if (lightCode == SPOT_LIGHT)
        {
            float2 radii = LightScales[i].xy;
            if (radii.x <= 1e-3f || radii.y <= 1e-3f) { continue; }
            float outerRad = radii.x;
            float innerRad = radii.y;
            float2 delta = worldPixelCoord - LightPositions[i].xy;
            float worldDist = length(delta);
            if (worldDist >= outerRad) { continue; }
            float distFactor = saturate((worldDist - innerRad) / (outerRad - innerRad));
            float distAtt = CalculateAttenuation((int)LightAttenuationTypes[i].x, 0.0f, 1.0f, distFactor);
            float2 spotDir = normalize(LightSinCos[i].xy);
            float2 toPixel;
            if (worldDist < 1e-4f) { toPixel = spotDir; }
            else { toPixel = delta / worldDist; }
            float cosAngle = dot(toPixel, spotDir);
            float outerCos = OuterAngles[i].x;
            float innerCos = InnerAngles[i].x;
            if (cosAngle < outerCos) { continue; }
            float angleAtt = saturate((cosAngle - outerCos) / (innerCos - outerCos));
            float finalAtt = distAtt * angleAtt;
            float3 spotToLight3d = normalize(float3(-delta / outerRad, 0.45f));
            float NdotL_spot = max(0.0f, dot(N, spotToLight3d));
            float finalAttWithLambert = finalAtt * (0.3f + 0.7f * NdotL_spot);
            // 动态阴影：步进上界 = 外半径（锥形范围外已在上方早退，零成本）
            finalAttWithLambert *= CalculateRadialShadow(i, worldPixelCoord, LightPositions[i].xy, outerRad);
            accumLight += CalculateContribution(LightColors[i], LightIntensities[i].x, finalAttWithLambert);
        }
        else if (lightCode == DIRECTIONAL_LIGHT)
        {
            // 平行光：无距离、无半径，只依赖 Directions + Intensity + 法线 N
            float2 L_xy = normalize(Directions[i].xy);
            float3 L_travel = normalize(float3(L_xy.x, L_xy.y, -0.55f));
            float3 L = -L_travel; // 表面→光源
            float NdotL = max(0.0f, dot(N, L));
            float3 contrib = LightColors[i].rgb * LightIntensities[i].x * NdotL;
            // 动态阴影：所有像素沿 -L 方向平行步进（影子彼此平行）
            contrib *= CalculateDirectionalShadow(i, worldPixelCoord, -L_xy);
            accumLight += contrib;
        }
    }
    // 上限由 CPU 按工作流给：Legacy=1（8bit LDR 必然截断，提前钳制避免无意义累加）；
    // HDR=64（HalfVector4 保留 >1 的高光，交给 OutputTransform 的 tonemap 压回可显示范围）。
    accumLight = min(accumLight, max(LightGlobalParams.w, 1.0f)); // 限制最大亮度防止曝光
    float3 finalRGB = screenColor.rgb * accumLight;

    // ========== 自发光加色：不受光照影响，黑暗中依然发亮（霓虹/LED 效果）==========
    float3 emissive = EmissiveMapTex.Sample(EmissiveMapSamplerState, input.TextureCoordinates).rgb;
    finalRGB += emissive;

    return float4(finalRGB, screenColor.a);
}

technique LightRendering
{
    pass P0
    {
        PixelShader = compile PS_SHADERMODEL PS();
    }
};
