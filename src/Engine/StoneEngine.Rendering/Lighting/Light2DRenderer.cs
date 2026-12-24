//using Assimp;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Core;
using StoneEngine.Nodes;
using StoneEngine.Rendering.Lighting.Shadows;
using StoneEngine.Rendering.Sprites;
using StoneEngine.Rendering.Targets;
using System;
using System.Linq;

namespace StoneEngine.Rendering.Lighting
{
    /// <summary>
    /// 2D 光照渲染器：把 Albedo 贴图叠加动态光源（点光/纹理光/聚光/平行光）+ 环境光 + 自发光，
    /// 并支持屏幕空间动态阴影（步进采样遮挡遮罩）。
    /// <para>
    /// Ambient（环境光）的特殊处理：Shader 里 ambient 是起始加法项，它不衰减、不被阴影阻挡、
    /// 乘进最终颜色。但 RenderManager 只会在"场景里有至少一个 ILight2D 组件"时才调
    /// BatchRender——如果场景没有任何光源实例，ambient 也没机会被乘进去。
    /// 为解决此问题，Light2DRenderer 内部私有持有一个 <see cref="AmbientVirtualLight"/>
    /// 组件（实现 ILight2D），在 SceneChanged 事件时自动挂到当前 Scene 的 hidden node 上。
    /// 它走正路进 Lighting bucket → RenderGroup → BatchRender，唯一作用是保证
    /// BatchRender 被调到、shader dispatch 一次、ambient uniform 正确乘进 Albedo。
    /// </para>
    /// </summary>
    public class Light2DRenderer : IRenderer, IDisposable
    {
        private readonly SpriteBatch _spriteBatch;
        private readonly GraphicsDevice _graphicsDevice;
        private readonly EffectArrayParameterCollection _basicParams;
        private readonly EffectArrayParameterCollection _lightParams;
        private Effect _lightEffect;
        private Texture2DAtlas<int> _atlas;
        private Texture2D _defaultNormalMap; // 1×1 蓝底 (128,128,255) = 默认平面法线 N=(0,0,1)
        private RenderTarget2D _normalRT;    // 屏幕空间法线 RT（框架自动管理尺寸）
        private Texture2D _defaultEmissiveMap; // 1×1 黑色 = 无自发光
        private RenderTarget2D _emissiveRT;    // 屏幕空间自发光 RT（框架自动管理尺寸）
        private Texture2D _defaultOcclusionMap; // 1×1 透明 = 无遮挡（阴影禁用时的占位绑定）
        private RenderTarget2D _occlusionRT;   // 屏幕空间遮挡遮罩 RT（动态阴影，框架自动管理尺寸）

        // ---------- 阴影内部状态 ----------
        private int _shadowLightCount;                                        // 本帧启用阴影的光源总数（决定是否烘焙遮挡 RT）
        private int _shadowSlotsUsed;                                         // 已分配的阴影槽位数（上限内先到先得）
        private readonly int[] _goboKeys = new int[MaximumLights];            // 各光源槽位对应的 Gobo 图集键
        private readonly bool[] _goboSlots = new bool[MaximumLights];         // 各光源槽位是否持有 Gobo

        // ---------- Ambient 私有虚拟光源 ----------
        // Light2DRenderer 不挂在 Scene 的 Node 上（纯 IRenderer 接口），
        // 所以自己构造一个 hidden node + 一个 AmbientVirtualLight 组件，
        // 在 SceneChanged 时自动加到当前 Scene，让 ambient 也能被 RenderManager 收集进 Lighting bucket。
        private readonly EngineGame _game;
        private Node? _ambientHostNode;
        private AmbientVirtualLight? _ambientVirtualLight;
        private Scene? _lastRegisteredScene;

        public const short MaximumLights = 64;

        /// <summary>单帧允许投射阴影的最大光源数（超出部分自动降级为无阴影，防止步进采样成本失控）。</summary>
        public const short MaximumShadowLights = 16;

        // ---------- AO（环境光遮蔽，光照阶段特性，本模块自持配置）----------
        // AO 不是后处理 Pass：参数写进 light.fx（AOGlobalParams），在 shader 里只乘进环境光基项。
        // 复用 OcclusionRT（与动态阴影共用），启用时解耦烘焙门控自动触发烘焙。
        private AmbientOcclusionSettings _aoSettings = new AmbientOcclusionSettings();

        /// <summary>
        /// 环境光遮蔽（AO）配置（本渲染器自持，直接改写即实时生效）。
        /// <c>Enabled==true</c> 时把 OcclusionRT 复用为屏幕空间 AO 采样源，
        /// 在 light.fx 里仅乘进环境光基项（物理正确：不压暗直接受光面 / 自发光）。
        /// 需配合 <see cref="AmbientLightEnabled"/>=true 且环境光色非纯黑才可见（AO 只影响环境光）。
        /// </summary>
        public AmbientOcclusionSettings AOSettings => _aoSettings;

        /// <summary>硬阴影档位的遮挡步进最大步数（性能护栏）。</summary>
        /// <remarks>
        /// 步进采用均匀步长：步数 = clamp(ceil(步进距离 / <see cref="HardShadowStepPixels"/>), 8, 本值)。
        /// 步数是"上限"，实际步数由步进距离与采样间距预算共同决定——距离越近步数越少，零额外成本。
        /// </remarks>
        public const int HardShadowSteps = 48;

        /// <summary>软阴影档位的遮挡步进最大步数（性能护栏）。</summary>
        /// <remarks>
        /// 默认 96 步：在大光源半径下仍能保持 <see cref="SoftShadowStepPixels"/> 的采样间距，
        /// 从而稳定捕获标准瓦片墙（32px）乃至更薄的遮挡体。
        /// </remarks>
        public const int SoftShadowSteps = 96;

        /// <summary>
        /// 硬阴影档位的采样间距上限（屏幕像素）。<b>这是"不漏光"的关键参数</b>：
        /// 步进为均匀布点，任意厚度 ≥ 此值的遮挡体必然被至少一个采样命中。
        /// 默认 10px —— 足以覆盖 32px 及以上的瓦片墙；若场景存在更薄的遮挡体（栏杆、细柱），
        /// 调小本值或改用 Soft 档。
        /// </summary>
        public const float HardShadowStepPixels = 10f;

        /// <summary>
        /// 软阴影档位的采样间距上限（屏幕像素）。默认 6px，可可靠捕获 8px 量级的细遮挡体。
        /// 每减半一次，步进采样成本翻倍，请按场景最薄遮挡体的厚度取值的 1/2 ~ 1/4。
        /// </summary>
        public const float SoftShadowStepPixels = 6f;

        public Light2DRenderConfiguration RenderConfiguration { get; set; }

        /// <summary>
        /// 是否启用环境光（每像素均匀叠加的加法项；不衰减、不被阴影阻挡）。
        /// <para>
        /// <b>默认值 = false</b>（2026-09 修复：旧系统下场景无光源会直接跳过 Lighting pass，
        /// Ambient 从来没实际生效过；现在 AmbientVirtualLight 保证 Lighting pass 被调到，
        /// 如果默认值再是 true，所有没显式关 Ambient 的无光源场景（比如 UI 主菜单、
        /// 关卡 SubScene 本身没光源）都会被暗色环境光污染，出现"用户没加光源但画面
        /// 发灰/变暗"的反直觉现象）。显式需要环境光的场景（比如室内、夜晚、TileMap 演示）
        /// 应在其 Initialize 里显式打开：<c>Light2DRenderer.AmbientLightEnabled = true</c>。
        /// </para>
        /// <para>
        /// 设为 false 时会同步把 ambient virtual light 的 Enabled 置 false，
        /// 让 CollectRenderablesFromScene 过滤掉它 → 没有任何光源 + Ambient=false 时
        /// BatchRender 真正完全不执行。
        /// </para>
        /// </summary>
        public bool AmbientLightEnabled
        {
            get => StoneEngine.Core.RenderingSettings.Current.AmbientLightEnabled;
            set
            {
                var settings = StoneEngine.Core.RenderingSettings.Current;
                if (settings.AmbientLightEnabled == value) return;
                settings.AmbientLightEnabled = value;
                // 同步 ambient virtual light 的可见性：让 RenderManager 的 CollectRenderablesFromScene
                // 能正确过滤掉我们自己创建的虚拟光（Enabled=false 的 Component 不会被收集）
                if (_ambientVirtualLight != null)
                    _ambientVirtualLight.Enabled = value;
            }
        }

        /// <summary>
        /// 环境光颜色。仅当 <see cref="AmbientLightEnabled"/>=true 时有意义。
        /// 默认深灰色底（约 10% 亮度），显式需要的场景自行调成白天/夜间/风格色。
        /// </summary>
        public Color AmbientLightColor
        {
            get => StoneEngine.Core.RenderingSettings.Current.AmbientLightColor;
            set => StoneEngine.Core.RenderingSettings.Current.AmbientLightColor = value;
        }

        /// <summary>
        /// 阴影渲染质量档位（默认 <see cref="ShadowQuality.Soft"/>）。
        /// 决定 light.fx 中遮挡遮罩的采样间距预算与最大步数：
        /// <see cref="ShadowQuality.Hard"/> = 间距 <see cref="HardShadowStepPixels"/>px / 上限 <see cref="HardShadowSteps"/> 步、
        /// <see cref="ShadowQuality.Soft"/> = 间距 <see cref="SoftShadowStepPixels"/>px / 上限 <see cref="SoftShadowSteps"/> 步、
        /// <see cref="ShadowQuality.Disabled"/> = 不步进（完全不烘焙遮挡 RT，零 GPU 成本）。
        /// 注意：场景中没有任何启用阴影的光源或没有可见遮挡体时，即使选 Soft/Hard 也不会产生步进成本。
        /// </summary>
        public ShadowQuality ShadowQuality
        {
            get => Enum.TryParse(StoneEngine.Core.RenderingSettings.Current.ShadowQuality,
                out Shadows.ShadowQuality q) ? q : Shadows.ShadowQuality.Soft;
            set => StoneEngine.Core.RenderingSettings.Current.ShadowQuality = value.ToString();
        }

        /// <summary>
        /// 诊断：最近一次烘焙的遮挡遮罩（A 通道 = 遮挡覆盖度）。
        /// 未启用阴影 / 尚未渲染过时为 null。用于导出排查"多出来的阴影"。
        /// </summary>
        public RenderTarget2D? DebugOcclusionTarget => _occlusionRT;

        /// <summary>
        /// 诊断：最近一次烘焙的法线贴图 / 自发光贴图（排查光照异常用，可能为 null）。
        /// </summary>
        public RenderTarget2D? DebugNormalTarget => _normalRT;

        /// <summary>
        /// 平行光阴影的步进距离（屏幕像素；决定平行光影子能被多远的遮挡体截断，默认 512）。
        /// <para>
        /// 实际值存放于 <see cref="StoneEngine.Core.RenderingSettings.DirectionalShadowDistance"/>：
        /// 它是"工程级渲染设置"，必须能随 .smgproj 保存并写进 game.json，
        /// 否则编辑器里调好的影子长度在 Player 里会退回默认值（实测的视口/构建不一致之一）。
        /// </para>
        /// </summary>
        public int DirectionalShadowDistance
        {
            get => StoneEngine.Core.RenderingSettings.Current.DirectionalShadowDistance;
            set => StoneEngine.Core.RenderingSettings.Current.DirectionalShadowDistance = Math.Max(4, value);
        }

        /// <summary>
        /// 遮挡体判定的覆盖率阈值（0~1，默认 0.5）：起始像素的遮挡覆盖率 ≥ 此值即认为像素
        /// 位于某遮挡体"体内"，配合 <see cref="OccluderShadowMode"/> 使用。
        /// 调低会让更柔和的遮挡边缘也被视为"遮挡体本体"，调高则只有实心遮挡体享受接影豁免。
        /// </summary>
        public const float OccluderCoverageThreshold = 0.5f;

        /// <summary>
        /// 遮挡体接影模式（默认 <see cref="OccluderShadowMode.CastOnly"/>，推荐）：
        /// <list type="bullet">
        /// <item><see cref="OccluderShadowMode.CastOnly"/>：遮挡体只投影不接影——本体始终保持受光，
        ///       阴影只落在地面/角色等非遮挡体表面，落到下一面墙的近沿处被自然"截断"。
        ///       俯视角 2D 的常规观感（墙体按实体柱处理），同时彻底消除掠射角下
        ///       墙体内的残留自阴影条纹。</item>
        /// <item><see cref="OccluderShadowMode.ExcludeSelf"/>：仅免自阴影，遮挡体仍会被
        ///       更靠近光源的其他遮挡体投影（光线掠过同墙相邻瓦片时可能残留条纹）。</item>
        /// <item><see cref="OccluderShadowMode.ReceiveAll"/>：旧版行为，遮挡体也正常接收阴影。</item>
        /// </list>
        /// </summary>
        public OccluderShadowMode OccluderShadowMode { get; set; } = OccluderShadowMode.CastOnly;

        /// <summary>
        /// 伪法线强度（**默认 0 = 关闭**）：某区域没有真实法线贴图（默认蓝底）时，
        /// 是否用 Albedo 的亮度梯度伪造凹凸感。
        /// <para>
        /// 关闭时 N 恒为平面法线 (0,0,1)，光照只随光源位置、方向与衰减变化。
        /// 照片类贴图（木纹、砖石、手绘背景）必须保持关闭：纹理明暗会被逐像素解读成"凹凸"，
        /// 在低亮度区（光斑衰减边缘、平行光背光面）产生成片黑色噪点
        /// —— 实测木地板贴图在旧硬编码强度 10 下，光斑边缘 13.04% 的像素 NdotL 被归零。
        /// </para>
        /// <para>
        /// 需要轻微方向感时再 opt-in：1~2 可给纯色/像素风 Sprite 一点体积感，&gt;3 会在细节贴图上
        /// 重新出现明显逐像素噪点。真正需要凹凸请给 Sprite 配法线贴图（走真实法线路径）。
        /// </para>
        /// </summary>
        public float PseudoNormalStrength
        {
            get => StoneEngine.Core.RenderingSettings.Current.PseudoNormalStrength;
            set => StoneEngine.Core.RenderingSettings.Current.PseudoNormalStrength = value;
        }

        /// <summary>
        /// 屏幕空间法线贴图（可选，覆盖默认自动烘焙）。
        /// 像素 RGB=(N+1)/2，蓝底 (128,128,255) = 无法线，shader 会回落到
        /// <see cref="PseudoNormalStrength"/>（默认 0 → 平面法线）。
        /// 不设置时：框架会在内部维护一张与 BackBuffer 同尺寸的 NormalRT，
        /// 每帧从 <see cref="NormalBakeRegistry"/> 收集所有 Sprite 的 NormalMap 自动烘焙。
        /// 设置后：完全使用用户提供的这张贴图（不再执行自动烘焙，但仍会执行 <see cref="BakeNormalMap"/>）。
        /// </summary>
        public Texture2D NormalMapTexture { get; set; }

        /// <summary>
        /// 屏幕空间自发光贴图（可选，覆盖默认自动烘焙）。
        /// 像素 RGB = 直接发光颜色，黑色 = 不发光。
        /// 不设置时：框架会在内部维护一张与 BackBuffer 同尺寸的 EmissiveRT，
        /// 每帧从 <see cref="EmissiveBakeRegistry"/> 收集所有 Sprite 的 EmissiveMap 自动烘焙。
        /// 设置后：完全使用用户提供的这张贴图（不再执行自动烘焙，但仍会执行 <see cref="BakeEmissiveMap"/>）。
        /// </summary>
        public Texture2D EmissiveMapTexture { get; set; }

        /// <summary>
        /// 调试用：获取当前帧最终使用的屏幕空间法线贴图（自动烘焙的 _normalRT，或用户设置的 NormalMapTexture）。
        /// 可能为 null（打光前访问或未设置）。注意：若为内部 RT，请勿 Dispose。
        /// </summary>
        public Texture2D DebugCurrentNormalMap { get; private set; }

        /// <summary>
        /// 调试用：获取当前帧最终使用的屏幕空间自发光贴图（自动烘焙的 _emissiveRT，或用户设置的 EmissiveMapTexture）。
        /// 可能为 null（打光前访问或未设置）。注意：若为内部 RT，请勿 Dispose。
        /// </summary>
        public Texture2D DebugCurrentEmissiveMap { get; private set; }

        /// <summary>
        /// 屏幕空间遮挡遮罩（可选，覆盖默认自动烘焙，动态阴影用）。
        /// <b>遮罩语义：A 通道 = 遮挡覆盖率（0 = 无遮挡，1 = 完全遮挡）</b>，shader 步进采样时读取 A 通道，
        /// RGB 仅作调试可视化。不设置时：框架会在内部维护一张与当前 pass 屏幕同尺寸的 OcclusionRT，
        /// 每帧从 <see cref="ShadowCasterRegistry"/> 收集所有 <see cref="IShadowCaster"/> 的剪影自动烘焙。
        /// 设置后：完全使用用户提供的这张贴图（不再执行自动烘焙，但仍会执行 <see cref="BakeOccluders"/>）。
        /// </summary>
        public Texture2D OcclusionTexture { get; set; }

        /// <summary>
        /// 调试用：获取当前帧最终使用的屏幕空间遮挡遮罩（自动烘焙的 _occlusionRT，或用户设置的 OcclusionTexture）。
        /// 可能为 null（阴影未启用或打光前访问）。注意：若为内部 RT，请勿 Dispose。
        /// </summary>
        public Texture2D DebugCurrentOcclusionMap { get; private set; }

        /// <summary>
        /// 每次 Light 渲染前回调（法线）。
        /// 如果 NormalMapTexture 未显式设置（自动烘焙模式）：回调在自动烘焙完成后调用，
        /// 场景可以在此叠加额外的法线绘制。
        /// 如果 NormalMapTexture 已显式设置：回调直接在传入的 RT 上画，由场景完全负责。
        /// 参数：(SpriteBatch, GraphicsDevice, ICamera2D)
        /// </summary>
        public Action<SpriteBatch, GraphicsDevice, ICamera2D> BakeNormalMap;

        /// <summary>
        /// 每次 Light 渲染前回调（自发光）。
        /// 如果 EmissiveMapTexture 未显式设置（自动烘焙模式）：回调在自动烘焙完成后调用，
        /// 场景可以在此叠加额外的自发光绘制。
        /// 如果 EmissiveMapTexture 已显式设置：回调直接在传入的 RT 上画，由场景完全负责。
        /// 参数：(SpriteBatch, GraphicsDevice, ICamera2D)
        /// </summary>
        public Action<SpriteBatch, GraphicsDevice, ICamera2D> BakeEmissiveMap;

        /// <summary>
        /// 每次 Light 渲染前回调（遮挡遮罩，动态阴影用）。
        /// 如果 OcclusionTexture 未显式设置（自动烘焙模式）：回调在 ShadowCasterRegistry 烘焙完成后调用，
        /// 场景可以在此叠加自定义遮挡体（如瓦片地图实心块、任意多边形——可用 SpriteBatchExpansion.FillPolygon 直接绘制）。
        /// 绘制约定：遮罩清屏为透明 (0,0,0,0)，遮挡覆盖率写入 A 通道（SpriteBatch 默认 AlphaBlend 即按覆盖率累加）。
        /// 如果 OcclusionTexture 已显式设置：回调直接在传入的 RT 上画，由场景完全负责。
        /// 注意：viewMatrix（相机变换）需自行从 camera.GetViewMatrix() 获取。
        /// 参数：(SpriteBatch, GraphicsDevice, ICamera2D)
        /// </summary>
        public Action<SpriteBatch, GraphicsDevice, ICamera2D> BakeOccluders;

        internal Light2DRenderer(SpriteBatch spriteBatch, EngineGame game)
        {
            _spriteBatch = spriteBatch;
            _graphicsDevice = spriteBatch.GraphicsDevice;
            _game = game;

            // 订阅 SceneChanged + LightRegistry.Changed 两个事件，两者任意一个触发时都重新同步：
            //   —— SceneChanged：切换/进出场景 → 需要在新 Scene 里重新挂 ambient virtual light
            //   —— LightRegistry.Changed：出现第 1 盏灯/最后一盏灯被销毁 → 需要在 A ↔ B/C 之间切换
            //     A 类（LightRegistry.Any=false）→ 不挂 virtual light → Lighting bucket 为空
            //       → RenderManager 跳过 Light2DRenderer → 完全按旧行为（未被光照染色）返回 Input
            //     B/C 类 → 挂 virtual light → Lighting bucket 非空 → BatchRender 被调用
            //       → 内部的三分类 guard 再决定是否 return Input
            game.SceneStackChanged += OnReevaluateVirtualLight;
            LightRegistry.Changed += OnReevaluateVirtualLight;
            // 构造函数时当前场景可能已经加载好（RenderManager 构造发生在 EngineGame.Initialize 期间，
            // 此时 DemoScene/MainScene 通常已经 Push 进来）——立刻同步一次。
            ReevaluateAmbientVirtualLight();

            // 创建 1×1 默认蓝底法线贴图（= 平面法线 (0,0,1)）
            _defaultNormalMap = new Texture2D(_graphicsDevice, 1, 1);
            _defaultNormalMap.SetData(new[] { new Color(128, 128, 255) });
            // 创建 1×1 默认黑色自发光贴图（= 无自发光）
            _defaultEmissiveMap = new Texture2D(_graphicsDevice, 1, 1);
            _defaultEmissiveMap.SetData(new[] { Color.Black });
            // 创建 1×1 默认透明遮挡贴图（= 无遮挡，阴影禁用/无遮挡体时绑定，保证 t4 槽位有效）
            _defaultOcclusionMap = new Texture2D(_graphicsDevice, 1, 1);
            _defaultOcclusionMap.SetData(new[] { Color.Transparent });
            _basicParams = new EffectArrayParameterCollection()
            {
                // 使用 float4 对齐 HLSL cbuffer 的 16 字节数组元素
                ["LightCodes"] = new EffectArrayParameter<Vector4>(MaximumLights),
                ["LightPositions"] = new EffectArrayParameter<Vector4>(MaximumLights),
                ["LightSinCos"] = new EffectArrayParameter<Vector4>(MaximumLights),
                ["LightScales"] = new EffectArrayParameter<Vector4>(MaximumLights),
                ["LightColors"] = new EffectArrayParameter<Vector4>(MaximumLights),
                ["LightIntensities"] = new EffectArrayParameter<Vector4>(MaximumLights),
                ["LightAttenuationTypes"] = new EffectArrayParameter<Vector4>(MaximumLights)
            };
            RenderConfiguration = new Light2DRenderConfiguration()
            {
                SortMode = SpriteSortMode.Immediate,
                BlendState = BlendState.Opaque,
                SamplerState = SamplerState.LinearClamp
            };
            _atlas = new Texture2DAtlas<int>(_graphicsDevice);
            _lightParams = new EffectArrayParameterCollection()
            {
                //TextureLight参数
                ["GoboUVOffsets"] = new EffectArrayParameter<Vector4>(MaximumLights),
                ["GoboUVScales"] = new EffectArrayParameter<Vector4>(MaximumLights),
                ["GoboIntensities"] = new EffectArrayParameter<Vector4>(MaximumLights),
                ["GoboFeathers"] = new EffectArrayParameter<Vector4>(MaximumLights),
                ["GoboUVScalesExtra"] = new EffectArrayParameter<Vector4>(MaximumLights),
                ["GoboUVOffsetsExtra"] = new EffectArrayParameter<Vector4>(MaximumLights),
                //SpotLight参数
                ["OuterAngles"] = new EffectArrayParameter<Vector4>(MaximumLights),
                ["InnerAngles"] = new EffectArrayParameter<Vector4>(MaximumLights),
                //DirectionalLight参数
                ["Directions"] = new EffectArrayParameter<Vector4>(MaximumLights),
                //动态阴影参数（全部光源类型共用；x=模式, y=不透明度, z=半影柔度）
                ["LightShadowParams"] = new EffectArrayParameter<Vector4>(MaximumLights)
            };
        }

        internal void SetLightEffect(Effect effect)
        {
            _lightEffect = effect;
        }

        /// <summary>
        /// 把"美术在 sRGB 里选的灯色/环境光"转到当前工作空间：
        /// Legacy = 直通（历史行为）；线性 = 解码为线性辐亮度。
        /// 不转换会让灯色在线性空间偏亮、且叠加后色相偏移。
        /// </summary>
        private static Vector4 ToWorkingColor(Color color)
        {
            Vector4 v = color.ToVector4();
            if (!StoneEngine.Core.RenderingSettings.Current.IsLinear) return v;
            return new Vector4(SrgbToLinear(v.X), SrgbToLinear(v.Y), SrgbToLinear(v.Z), v.W);
        }

        /// <summary>sRGB 编码值 → 线性值（IEC 61966-2-1）。</summary>
        private static float SrgbToLinear(float c)
        {
            if (c <= 0f) return 0f;
            if (c >= 1f) return 1f;
            return c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);
        }

        // ---------- Ambient virtual light 生命周期 ----------
        //
        // 核心设计（严格按 2026-09 用户中文设计的三分类）：
        //
        //   A. LightRegistry.Any == false → 场景中"连一盏灯组件都没声明过"
        //      → 不挂 ambient virtual light → Lighting bucket 为空
        //      → RenderManager 根本不调 Light2DRenderer.BatchRender
        //      → 画面 = 原始 Albedo（MainScene/纯 UI 场景/旧行为完全一致，零成本零副作用）
        //
        //   B. LightRegistry.Any == true，但传入 BatchRender 的 lights 中 real 灯全部 disabled/invisible
        //      → 需要 Light2DRenderer 自己判断：AmbientLightEnabled ? 继续 : return Input
        //
        //   C. LightRegistry.Any == true，且至少 1 盏 enabled/visible real light
        //      → 正常走 Lighting pass

        private void OnReevaluateVirtualLight(object? sender, EventArgs e)
        {
            ReevaluateAmbientVirtualLight();
        }

        /// <summary>
        /// 根据「当前活动 Scene 是否为空 + 当前场景（含子场景）是否声明过灯
        /// （<see cref="LightRegistry.AnyInScene"/>，按场景归属判定，不受 KeepInMemory
        /// 缓存场景的残留注册影响）」决定 ambient virtual light 的存在与否：
        ///   - 当前场景一盏灯都没挂（A 类）→ 摘掉 virtual light（若存在）。
        ///   - 当前场景声明过 ≥1 盏灯（B/C 类）→ 挂 virtual light（若未挂）。
        /// 幂等，可反复调用。
        /// </summary>
        private void ReevaluateAmbientVirtualLight()
        {
            Scene? current = _game.Scenes.Current;
            // ★ 按场景判定（不能用全局 Any）：Pop(KeepInMemory) 后瓦片演示场景被缓存，
            //   它的 SpotLight 仍在全局注册表里；若用全局 Any，主场景（无灯）会被误判成 B/C，
            //   ambient virtual light 被错误挂上。AnyInScene 沿灯的 MountNode 爬到所属树根比对，
            //   缓存场景的灯不会被算到主场景头上。
            bool needVirtual = current != null && LightRegistry.AnyInScene(current);

            // ——— Case 1：不需要 virtual light（A 类）———
            if (!needVirtual)
            {
                // 已摘掉就返回；否则摘掉当前挂的那个
                if (_ambientHostNode != null && _lastRegisteredScene != null)
                {
                    try { _lastRegisteredScene.RemoveNode(_ambientHostNode); } catch { }
                    ((StoneEngine.Core.IEngineDisposable)_ambientHostNode).Dispose();
                }
                _ambientHostNode = null;
                _ambientVirtualLight = null;
                _lastRegisteredScene = null;
                return;
            }

            // ——— Case 2：需要 virtual light，但 current 就是上次挂过的且 node 仍在 → 仅同步 Enabled ———
            if (_lastRegisteredScene == current && _ambientHostNode != null)
            {
                if (_ambientVirtualLight != null && _ambientVirtualLight.Enabled != AmbientLightEnabled)
                    _ambientVirtualLight.Enabled = AmbientLightEnabled;
                return;
            }

            // ——— Case 3：换了新 Scene / 之前没挂过 → 先清旧再挂新 ———
            if (_ambientHostNode != null && _lastRegisteredScene != null)
            {
                try { _lastRegisteredScene.RemoveNode(_ambientHostNode); } catch { }
                ((StoneEngine.Core.IEngineDisposable)_ambientHostNode).Dispose();
            }

            _ambientHostNode = current!.CreateNode("__Light2DRenderer.AmbientHost__");
            _ambientVirtualLight = new AmbientVirtualLight
            {
                Enabled = AmbientLightEnabled,  // 跟随 AmbientLightEnabled 的当前值（全局设置）
                Layer   = RenderLayer.Lighting,   // 必须在 Lighting layer 才能进正确的 bucket
                Visible = true                    // CollectRenderablesFromScene 需要 Visible=true 才能收集到
            };
            _ambientHostNode.Components.Add(_ambientVirtualLight);
            // 注意：Scene.CreateNode 内部已执行 Root.AddChild（NodeTree.CreateNode → Root.AddChild），
            // 这里不能再调 current.AddNode(_ambientHostNode)——否则同一节点被添加两次
            // （AddChildInternal 会先摘旧父再挂回，虽然不崩但属于无意义的树突变）。

            _lastRegisteredScene = current;
        }

        /// <summary>清理 ambient virtual light：订阅取消 + hidden node 从当前 Scene 移除 + 资源释放。</summary>
        private void CleanupAmbientVirtualLight()
        {
            if (_game != null)
            {
                _game.SceneStackChanged -= OnReevaluateVirtualLight;
            }
            LightRegistry.Changed -= OnReevaluateVirtualLight;

            if (_ambientHostNode != null)
            {
                if (_lastRegisteredScene != null)
                {
                    try { _lastRegisteredScene.RemoveNode(_ambientHostNode); } catch { }
                }
                ((StoneEngine.Core.IEngineDisposable)_ambientHostNode).Dispose();
                _ambientHostNode = null;
                _ambientVirtualLight = null;
                _lastRegisteredScene = null;
            }
        }

        public IRenderInfo? Render(ILight2D light, GameTime gameTime, IRenderInfo? input)
        {
            return BatchRender([light], gameTime, input);
        }

        /// <summary>
        /// 本次绘制的渲染上下文（阶段 3）：相机/帧序号从 input 读取并透传给输出。
        /// ★ 不再粘滞缓存：多相机栈轮换时，沿用上一相机会让本相机拿到错误矩阵。
        /// </summary>
        private StoneEngine.Core.ICamera2D? _currentCamera;
        private int _currentFrameIndex;

        /// <summary>上游输入纹理（透传，不填本层 RT 以免自引用）。</summary>
        private Texture2D? _upstreamTexture;

        /// <summary>
        /// 无有效光源且环境光关闭时的正确透传：上游图层纹理作为本层输出交回下游。
        /// ★ 不能直接 return input —— input.OutputTarget 是本层刚被 RenderManager Clear 的空 RT，
        /// 下游 PostProcessing/OutputTransform/后续图层若以它为输入会得到整屏空白（2026-12-22 全关灯后图层消失根因）。
        /// </summary>
        private IRenderInfo? PassThroughLighting(IRenderInfo? input)
        {
            if (input?.InputTexture is RenderTarget2D srcRT)
                return new RenderInfo(_graphicsDevice, srcRT, srcRT, input.Camera,
                    input.ViewMatrix, input.ProjectionMatrix, input.FrameIndex);
            return input;
        }

        public IRenderInfo? BatchRender(IEnumerable<ILight2D> lights, GameTime gameTime, IRenderInfo? input)
        {
            _currentCamera = input?.Camera;
            _currentFrameIndex = input?.FrameIndex ?? 0;
            _upstreamTexture = input?.InputTexture;
            // 2026-12-22：RenderingSettingsSnapshot.ApplyTo / 工程恢复直接改 Current.AmbientLightEnabled，绕过属性 setter；
            // 在入口同步虚拟环境光的 Enabled，避免“环境光已开但虚拟光仍禁用（或反之）”的陈旧状态。
            if (_ambientVirtualLight != null && _ambientVirtualLight.Enabled != AmbientLightEnabled)
                _ambientVirtualLight.Enabled = AmbientLightEnabled;
            // ==================== 用户设计的三分类守卫（2026-09-03 修正版） ====================
            //
            //  A. 场景中没有任何一盏灯 → 不启用光照（RenderManager 层面就不会调到本方法：
            //     ambient virtual light 只在 LightRegistry.AnyInScene(当前场景)==true 时才挂载，
            //     A 类场景 Lighting bucket 为空 → BatchRender 不被调用 → 画面 = 原始 Albedo）。
            //
            //  B. 场景至少声明过一盏灯，但全部 disabled/invisible（RM 收集时已过滤，
            //     传入集合里只剩 ambient virtual light）→ 依据 AmbientLightEnabled：
            //          开 → 继续执行（仅渲染环境光覆盖层，无 per-light 贡献）
            //          关 → return Input（虚拟光 Enabled=false 不会被收集，通常根本不会进本方法）
            //
            //  C. 至少一盏灯 enabled/visible → 正常光照。
            //
            // 注：不要在这里用全局 LightRegistry.Any 判断 A 类——Pop(KeepInMemory) 缓存场景的灯
            //     仍留在全局注册表，会把无灯的主场景误判成 B/C；且 Render(ILight2D) 单灯直调路径
            //     传入的灯可能未挂载（不在注册表），全局判断会错误跳过。集合本身就是判定依据。
            // ==================================================================================

            // 统计 real 灯（排除虚拟光）：realCount=集合中的灯数；
            // effectiveRealCount=其中 Enabled+Visible 的（RM 收集时已过滤，这里再判一次作兜底）
            int realCount = 0;
            int effectiveRealCount = 0;
            foreach (var l in lights)
            {
                if (l is AmbientVirtualLight) continue;
                realCount++;
                var comp = l as StoneEngine.Components.Component;
                bool isEnabled = comp == null || comp.Enabled;
                if (l.Visible && isEnabled)
                    effectiveRealCount++;
            }

            // A 类 / B 类(ambient 关)：集合里没有任何 real 灯且环境光关闭 → 跳过光照
            // B 类(ambient 开)：realCount==0 && AmbientLightEnabled==true → 继续执行 ambient 覆盖层
            // C 类：realCount>0 → 正常光照
            // 2026-12-22 修复：必须用 effectiveRealCount（Enabled+Visible）而不是 realCount。
            // 旧逻辑在“存在灯组件但全部禁用/隐藏 + 环境光关”时：realCount>0 绕过早退 → light.fx 以 0 盏灯渲染 →
            // accumLight=0 把当前图层覆盖成黑色 → 光源之后的所有图层全部黑掉/不显示。
            // 无有效灯且环境光关时必须**原样透传上游纹理**（不能 return input：input.OutputTarget 是刚 Clear 的空 RT）。
            if (effectiveRealCount == 0 && !AmbientLightEnabled) return PassThroughLighting(input);

            if (input?.InputTexture == null) return input;
            ICamera2D camera = input?.Camera;

            // ========== 预烘焙屏幕空间法线贴图（Light 渲染前） ==========
            Texture2D finalNormalTex = BakeNormalRenderTarget(camera);
            // ========== 预烘焙屏幕空间自发光贴图（Light 渲染前） ==========
            Texture2D finalEmissiveTex = BakeEmissiveRenderTarget(camera);
            // ========== 预烘焙屏幕空间遮挡遮罩（动态阴影，Light 渲染前） ==========
            // 仅在质量档位非 Disabled 且本帧存在启用阴影的光源时才烘焙（否则跳过，零成本）。
            // ★ 帧序号由主链统一提供（_currentFrameIndex from input.FrameIndex），不再各自 ++。
            _shadowLightCount = 0;
            _shadowSlotsUsed = 0;
            foreach (var shadowCandidate in lights)
            {
                if (shadowCandidate is AmbientVirtualLight) continue;
                if (!shadowCandidate.Visible) continue;
                if (shadowCandidate is StoneEngine.Components.Component shadowComp && !shadowComp.Enabled) continue;
                if (shadowCandidate.CastsShadow) { _shadowLightCount++; }
            }
            bool shadowEnabled = ShadowQuality != ShadowQuality.Disabled && _shadowLightCount > 0;
            // AO 复用同一张 OcclusionRT：只要阴影启用【或】AO 启用，都需要烘焙遮挡遮罩（否则跳过，零成本）。
            bool aoNeeded = _aoSettings.Enabled;
            bool needOcclusion = shadowEnabled || aoNeeded;
            Texture2D finalOcclusionTex = needOcclusion
                ? BakeOcclusionRenderTarget(camera, input.InputTexture.Width, input.InputTexture.Height)
                : _defaultOcclusionMap;

            // 预提取相机参数：所有光源变换统一转换到屏幕空间
            // （NormalBake / EmissiveBake 已经使用 viewMatrix 绘制到屏幕空间 RT，
            //  光照计算也必须在屏幕空间进行，否则 Zoom / Rotation 会出现错位）
            float camZoom = 1.0f;
            float camRot = 0.0f;
            float camCosR = 1.0f;
            float camSinR = 0.0f;
            if (camera != null)
            {
                camZoom = camera.Zoom;
                camRot = camera.Rotation;
                camCosR = MathF.Cos(camRot);
                camSinR = MathF.Sin(camRot);
            }

            int index = 0;
            foreach (var light in lights)
            {
                // ★ 关键修复（2026-09-03 全黑屏 bug）：
                //   AmbientVirtualLight 绝不能占用 effect 槽数！
                //   RenderManager 的 RenderableOrderComparer 第 4 键用对象引用哈希做 tie-break，
                //   虚拟光与 real light（同 Layer / 同 Renderer / 同 Order）的相对顺序不确定——
                //   一旦虚拟光排到 index 0，而 LightGlobalParams.x = effectiveRealCount（不含虚拟光），
                //   shader 循环只读 index 0 = 虚拟光（lightCode=0 无贡献）→ 全屏只剩 ambient。
                //   在瓦片演示（Ambient=Black）里表现为"进入场景画面全黑"。
                //   修复：虚拟光在写槽循环里直接 continue，不写任何数组槽位，
                //   保证 槽位序号 == real 灯计数 == LightGlobalParams.x，三者严格一致。
                if (light is AmbientVirtualLight) continue;
                // 兜底：Render(单灯直调) 或节点禁用未及时重收集时，disabled/invisible 的灯不得占 shader 槽位。
                if (!light.Visible) continue;
                if (light is StoneEngine.Components.Component lightComp && !lightComp.Enabled) continue;

                int lightCode = light switch
                {
                    PointLight => 1,
                    TextureLight => 2,
                    SpotLight => 3,
                    DirectionalLight => 4,
                    _ => -1
                };

                //设置基础参数
                _basicParams.Get<EffectArrayParameter<Vector4>>("LightCodes")[index] = new Vector4(lightCode, 0, 0, 0);
                _basicParams.Get<EffectArrayParameter<Vector4>>("LightColors")[index] = ToWorkingColor(light.FinalColor);
                _basicParams.Get<EffectArrayParameter<Vector4>>("LightIntensities")[index] = new Vector4(light.Intensity, 0, 0, 0);
                _basicParams.Get<EffectArrayParameter<Vector4>>("LightAttenuationTypes")[index] = new Vector4((int)light.AttenuationType, 0, 0, 0);

                //如果光源实现了ITransform2DRenderable接口，则设置位置、旋转、缩放
                // 注意：统一将世界空间量转换到屏幕空间，与 pixelCoord / bakeRT 空间一致
                if (light is ITransform2DRenderable transform2DRenderable)
                {
                    Vector2 worldPos = transform2DRenderable.WorldPosition;
                    // 光照烘焙发生在虚拟分辨率 RT（设计空间）上：显式视图矩阵变换（非窗口像素）。
                    Vector2 screenPos = camera != null
                        ? Vector2.Transform(worldPos, camera.GetViewMatrix())
                        : worldPos;
                    _basicParams.Get<EffectArrayParameter<Vector4>>("LightPositions")[index] = new Vector4(screenPos.X, screenPos.Y, 0, 0);

                    float worldRot = transform2DRenderable.WorldRotation;
                    // 屏幕空间旋转 = 世界旋转 - 相机旋转（相机 viewMatrix 的旋转是 Rz(camRot)，逆变换需要 -camRot）
                    float screenRot = worldRot - camRot;
                    _basicParams.Get<EffectArrayParameter<Vector4>>("LightSinCos")[index] = new Vector4(MathF.Cos(screenRot), MathF.Sin(screenRot), 0, 0);

                    Vector2 worldScale = transform2DRenderable.WorldScale;
                    // 屏幕空间半径 = 世界半径 * Zoom
                    Vector2 screenScale = worldScale * camZoom;
                    _basicParams.Get<EffectArrayParameter<Vector4>>("LightScales")[index] = new Vector4(screenScale.X, screenScale.Y, 0, 0);
                }

                //光源自己写入自定义数据（DirectionalLight 在这里写入 Directions[i]，下面会再修正到屏幕空间）
                light.WriteToEffect(_lightParams, index);

                // 动态阴影参数：x = 模式（0=关 / 1=径向 / 2=平行）, y = 不透明度, z = 半影柔度, w = 阴影密度。
                // 超过 MaximumShadowLights 上限的光源自动降级为无阴影（前 N 盏生效），防止步进采样成本失控。
                int shadowMode = 0;
                if (shadowEnabled && light.CastsShadow && _shadowSlotsUsed < MaximumShadowLights)
                {
                    _shadowSlotsUsed++;
                    shadowMode = lightCode == 4 ? 2 : 1; // DirectionalLight 走平行步进，其余走径向步进
                }
                _lightParams.Get<EffectArrayParameter<Vector4>>("LightShadowParams")[index] =
                    new Vector4(shadowMode, light.ShadowStrength, light.ShadowSoftness, light.ShadowDensity);

                // DirectionalLight：将世界方向旋转到屏幕空间（与屏幕空间 pseudoN / realN 对齐）
                if (lightCode == 4 && light is DirectionalLight dirLight)
                {
                    Vector2 worldDir = dirLight.Direction;
                    // 方向向量应用逆相机旋转：Rz(-camRot) * worldDir
                    float screenDirX = worldDir.X * camCosR + worldDir.Y * camSinR;
                    float screenDirY = -worldDir.X * camSinR + worldDir.Y * camCosR;
                    _lightParams.Get<EffectArrayParameter<Vector4>>("Directions")[index] = new Vector4(screenDirX, screenDirY, 0, 0);
                }

                int hashCode = light.GetHashCode();
                if (lightCode == 2 && light is TextureLight textureLight)
                {
                    _atlas.TrySet(hashCode, textureLight.GoboTexture);
                }
                else
                {
                    _atlas.Remove(hashCode);
                    _lightParams.Get<EffectArrayParameter<Vector4>>("GoboUVOffsets")[index] = Vector4.Zero;
                    _lightParams.Get<EffectArrayParameter<Vector4>>("GoboUVScales")[index] = Vector4.Zero;
                }
                // 记录本槽位的图集键（Gobo UV 回填按光源槽位索引进行，而非图集键的遍历序号）
                _goboSlots[index] = lightCode == 2 && light is TextureLight tl && tl.GoboTexture != null;
                _goboKeys[index] = hashCode;
                index++;
            }

            //设置公共参数
            _lightEffect.Parameters["Texture"]?.SetValue(input?.InputTexture);
            // 设置屏幕空间法线贴图（优先级：用户显式 NormalMapTexture > 内部烘焙 NormalRT > 默认 1×1 蓝底）
            _lightEffect.Parameters["NormalMapTex"]?.SetValue(finalNormalTex ?? _defaultNormalMap);
            // 设置屏幕空间自发光贴图（优先级：用户显式 EmissiveMapTexture > 内部烘焙 EmissiveRT > 默认 1×1 黑底）
            _lightEffect.Parameters["EmissiveMapTex"]?.SetValue(finalEmissiveTex ?? _defaultEmissiveMap);
            // 设置屏幕空间遮挡遮罩（优先级：用户显式 OcclusionTexture > 内部烘焙 OcclusionRT > 默认 1×1 透明）
            _lightEffect.Parameters["OcclusionTex"]?.SetValue(finalOcclusionTex ?? _defaultOcclusionMap);

            // LightGlobalParams.x = 有效 real 灯数（shader 循环上界使用 min(此值, MAX_LIGHTS)，
            // 不包括 ambient virtual light，因为它 lightCode=0 不进任何 shader 贡献分支；
            // y = ambientEnabled；z = 阴影步进最大步数；w = 保留
            float shadowMaxSteps = ShadowQuality == ShadowQuality.Hard ? HardShadowSteps : SoftShadowSteps;
            // w = 累积光上限：Legacy 用 1（8bit LDR 必然截断，提前钳制）；HDR 用 64（保留高光给 tonemap）。
            float accumulationCap = StoneEngine.Core.RenderingSettings.Current.IsHdrScene ? 64f : 1f;
            var globalParams = new Vector4(effectiveRealCount, AmbientLightEnabled ? 1.0f : 0.0f, shadowMaxSteps, accumulationCap);
            _lightEffect.Parameters["LightGlobalParams"]?.SetValue(globalParams);
            _lightEffect.Parameters["AmbientLightColor"]?.SetValue(ToWorkingColor(AmbientLightColor));

            // 阴影全局参数：xy = 当前 pass 的屏幕尺寸（= 输入纹理尺寸，即虚拟分辨率 RT，
            // 与 pixelCoord / 遮挡 RT 像素严格 1:1），z = 采样间距预算(像素)（0 = shader 内零成本跳过阴影），
            // w = 平行光步进距离
            // ★ z 是"间距预算"而非步数：shader 内按 clamp(ceil(步进距离 / z), 8, 最大步数) 自适应取步数，
            //   保证采样间距恒 ≈ z → 任何厚度 ≥ z 的遮挡体必然被命中，杜绝"光穿透遮挡物"。
            var inputTex = input?.InputTexture;
            float shadowStepPixels = shadowEnabled
                ? (ShadowQuality == ShadowQuality.Hard ? HardShadowStepPixels : SoftShadowStepPixels)
                : 0f;
            // 平行光步进距离（设计分辨率像素）。
            // ★ 不做 camZoom 换算：这里拿到的是"当前渲染用的相机"，编辑器视口下是自由编排相机、
            //   运行/预览下才是游戏主相机。用视口缩放去缩放它，会让"视口缩放"本身改变世界空间的影子长度，
            //   反而与 Player 更不一致。正确的方向是让视口能用主相机渲染（另案处理），不是在这里补偿。
            var shadowGlobalParams = new Vector4(inputTex.Width, inputTex.Height, shadowStepPixels, DirectionalShadowDistance);
            _lightEffect.Parameters["ShadowGlobalParams"]?.SetValue(shadowGlobalParams);

            // 阴影接影模式参数：x = 遮挡体接影模式（0=ReceiveAll / 1=ExcludeSelf / 2=CastOnly），
            // y = 遮挡体判定覆盖率阈值（与 shader 内 ShadowSelfCoverageThreshold 常量一致），
            // z = 伪法线强度（0 = 关闭，见 PseudoNormalStrength），w = 保留。
            // 注意：z 必须无条件写入（不受 shadowEnabled 影响）—— 它是光照参数，与阴影开关无关。
            float occluderMode = shadowEnabled ? (float)OccluderShadowMode : 0f;
            var shadowSelfParams = new Vector4(occluderMode, OccluderCoverageThreshold,
                MathHelper.Clamp(PseudoNormalStrength, 0f, 16f), 0f);
            _lightEffect.Parameters["ShadowSelfParams"]?.SetValue(shadowSelfParams);

            // AO 全局参数：x=半径(px) y=强度(0~1) z=启用(0/1) w=tap数。
            // 复用 ShadowGlobalParams.xy 为屏幕尺寸（AO 半径与 OcclusionRT 同处 VR 像素空间，与 pixelCoord 1:1）。
            float aoRadius = aoNeeded ? _aoSettings.Radius : 0f;
            float aoStrength = aoNeeded ? _aoSettings.Strength : 0f;
            float aoEnabled = aoNeeded ? 1.0f : 0.0f;
            float aoTaps = aoNeeded ? _aoSettings.TapCount : 0f;
            var aoGlobalParams = new Vector4(aoRadius, aoStrength, aoEnabled, aoTaps);
            _lightEffect.Parameters["AOGlobalParams"]?.SetValue(aoGlobalParams);

            //设置基础数组参数
            _lightEffect.Parameters["LightCodes"]?.SetValue(_basicParams.Get<EffectArrayParameter<Vector4>>("LightCodes").GetArray());
            _lightEffect.Parameters["LightPositions"]?.SetValue(_basicParams.Get<EffectArrayParameter<Vector4>>("LightPositions").GetArray());
            _lightEffect.Parameters["LightSinCos"]?.SetValue(_basicParams.Get<EffectArrayParameter<Vector4>>("LightSinCos").GetArray());
            _lightEffect.Parameters["LightScales"]?.SetValue(_basicParams.Get<EffectArrayParameter<Vector4>>("LightScales").GetArray());
            _lightEffect.Parameters["LightColors"]?.SetValue(_basicParams.Get<EffectArrayParameter<Vector4>>("LightColors").GetArray());
            _lightEffect.Parameters["LightIntensities"]?.SetValue(_basicParams.Get<EffectArrayParameter<Vector4>>("LightIntensities").GetArray());
            _lightEffect.Parameters["LightAttenuationTypes"]?.SetValue(_basicParams.Get<EffectArrayParameter<Vector4>>("LightAttenuationTypes").GetArray());

            if (_atlas.Build())
            {
                // 按光源槽位索引回填 UV 变换（而非图集键的遍历序号）：
                // Dictionary.Keys 的顺序不保证与光源枚举顺序一致（尤其发生过 Remove 后），
                // 按槽位记录的键逐一查询可彻底避免 Gobo UV 与光源错位。
                for (int i = 0; i < index; i++)
                {
                    if (!_goboSlots[i]) continue;
                    UVTransform uvTransform = _atlas.GetUVTransform(_goboKeys[i]);
                    _lightParams.Get<EffectArrayParameter<Vector4>>("GoboUVOffsets")[i] = new Vector4(uvTransform.UVOffset.X, uvTransform.UVOffset.Y, 0, 0);
                    _lightParams.Get<EffectArrayParameter<Vector4>>("GoboUVScales")[i] = new Vector4(uvTransform.UVScale.X, uvTransform.UVScale.Y, 0, 0);
                }
            }

            //设置自定义数组参数
            foreach (var kv in _lightParams)
            {
                kv.Value.Apply(_lightEffect, kv.Key);
            }

            if (_atlas.IsValid())
            {
                _lightEffect.Parameters["GoboAtlas"]?.SetValue(_atlas.AtlasTexture);
            }
            // ★★ 遮挡图采样器必须显式钳位（t4）。
            //   MonoGame 的 GraphicsDevice.SamplerStates[4] 默认是 LinearWrap，而 SpriteBatch.Begin 只设置
            //   SamplerStates[0]。阴影步进从像素沿光线走 marchLen(默认 512px)，一旦越过遮挡图边界，
            //   Wrap 会把<b>对侧</b>的遮挡物环绕采样回来 —— 表现为"一个球投出两条关于物体对称的影子"
            //   （Direction=(0,1) 时上下各一条；改成斜向时两条一起转向）。Clamp 后越界一律取边缘，
            //   不再产生镜像。
            _graphicsDevice.SamplerStates[4] = SamplerState.LinearClamp;

            _spriteBatch.Begin(RenderConfiguration.SortMode, RenderConfiguration.BlendState, RenderConfiguration.SamplerState, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveDepthStencilState, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveRasterizerState, _lightEffect);
            _spriteBatch.Draw(input?.InputTexture, _graphicsDevice.Viewport.Bounds, Color.White);
            _spriteBatch.End();

            RenderTarget2D currentRT = null;
            var rtArray = _graphicsDevice.GetRenderTargets();
            if (rtArray != null && rtArray.Length > 0)
            {
                currentRT = rtArray[0].RenderTarget as RenderTarget2D;
            }

            // 输出必须带走相机与帧序号：同图层后续批次靠它决定"是否吃相机"（丢相机 = 按屏幕坐标画）
            return new RenderInfo(_graphicsDevice, _upstreamTexture, currentRT, _currentCamera,
                input?.ViewMatrix ?? Matrix.Identity, input?.ProjectionMatrix ?? Matrix.Identity, _currentFrameIndex);
        }

        // ============================================================
        //  活动场景树过滤（2026-09-03 跨场景遮挡泄漏修复）
        //  —— Shadow / Normal / Emissive 三个注册表都是全局静态的：被缓存场景
        //     （Pop(KeepInMemory) 后组件仍挂载、仍留在注册表）和被 Push 压在下层
        //     （SetWait 未退出）的场景的条目都不会注销。不过滤的话，这些条目的
        //     剪影/法线/自发光会被烘焙进"当前活动场景"的遮罩——表现为
        //     "进过阴影场景后再进瓦片场景，瓦片画面上叠出阴影场景墙体的影子"。
        //  —— 判定规则与 RenderManager.CollectRenderablesFromScene 的收集范围一致：
        //     只烘焙挂在当前活动场景（递归含子场景）节点树上的条目。
        // ============================================================

        /// <summary>收集当前活动场景（递归含全部子场景）的节点树根集合。</summary>
        private HashSet<StoneEngine.Nodes.Node> BuildActiveSceneRoots()
        {
            var set = new HashSet<StoneEngine.Nodes.Node>();
            var current = _game?.Scenes?.Current;
            if (current == null) return set;
            CollectSceneRoots(current, set);
            return set;
        }

        private static void CollectSceneRoots(Scene scene, HashSet<StoneEngine.Nodes.Node> set)
        {
            var root = scene.Nodes?.Root;
            if (root != null) set.Add(root);
            for (int i = 0; i < scene.SubScenes.Count; i++)
                CollectSceneRoots(scene.SubScenes[i], set);
        }

        /// <summary>
        /// 判断注册表条目是否属于当前活动场景树：
        /// Component 条目沿 MountNode 向上爬到所属节点树根后比对；
        /// 非 Component 的自定义实现（用户自管理生命周期与挂载）不过滤，保持兼容。
        /// </summary>
        private static bool IsInActiveSceneTree(object? entry, HashSet<StoneEngine.Nodes.Node> roots)
        {
            if (entry is StoneEngine.Components.Component c)
            {
                var n = c.MountNode;
                if (n == null) return false;   // 未挂载（已摘下/待销毁）→ 不参与烘焙
                while (n.Parent != null) n = n.Parent;
                return roots.Contains(n);
            }
            return true;
        }

        /// <summary>
        /// 自动烘焙屏幕空间法线 RT，返回最终要传给 shader 的 NormalMap 纹理。
        /// 优先级：用户显式 NormalMapTexture > 内部 _normalRT（Registry 遍历 + BakeNormalMap 叠加）> 默认 1×1 蓝底。
        /// 短路：既没有 NormalBakeRegistry 条目、也没有用户自定义 BakeNormalMap 回调时，
        /// 直接返回默认 1×1 蓝底（零 GPU 成本，避免 SetRenderTarget + Clear 的冗余开销）。
        /// </summary>
        private Texture2D BakeNormalRenderTarget(ICamera2D camera)
        {
            // 1) 用户显式指定 NormalMapTexture：完全交由用户负责（但仍调 BakeNormalMap 让其能增量叠加）
            if (NormalMapTexture != null)
            {
                // 将 RT 切到 NormalMapTexture（仅当它是 RenderTarget2D 时才可写；否则跳过）
                if (NormalMapTexture is RenderTarget2D rtOverride)
                {
                    var oldRts = _graphicsDevice.GetRenderTargets();
                    _graphicsDevice.SetRenderTarget(rtOverride);
                    BakeNormalMap?.Invoke(_spriteBatch, _graphicsDevice, camera);
                    _graphicsDevice.SetRenderTargets(oldRts);
                }
                DebugCurrentNormalMap = NormalMapTexture;
                return NormalMapTexture;
            }

            // 1.5) 短路：没有任何法线来源 → 直接返回默认 1×1 蓝底（零成本）。
            //      与 Shadow 的 shadowEnabled=false → defaultOcclusionMap 逻辑保持一致。
            //      条目统计同时按活动场景树过滤（缓存/下层场景的条目不算）。
            var activeRoots = BuildActiveSceneRoots();
            bool hasNormalEntries = NormalBakeRegistry.Entries.Any(e => e != null && e.Visible && IsInActiveSceneTree(e, activeRoots));
            if (!hasNormalEntries && BakeNormalMap == null)
            {
                DebugCurrentNormalMap = _defaultNormalMap;
                return _defaultNormalMap;
            }

            // 2) 自动模式：按 BackBuffer 尺寸维护内部 _normalRT
            var pp = _graphicsDevice.PresentationParameters;
            int w = pp.BackBufferWidth;
            int h = pp.BackBufferHeight;
            if (_normalRT == null || _normalRT.Width != w || _normalRT.Height != h)
            {
                _normalRT?.Dispose();
                // PreserveContents：保证在 SetRenderTarget 切走之后，Debug 缩略图仍能读取 _normalRT
                _normalRT = RenderTargetFactory.Create(_graphicsDevice, w, h,
                    SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.PreserveContents);
            }

            var saved = _graphicsDevice.GetRenderTargets();
            _graphicsDevice.SetRenderTarget(_normalRT);
            // 默认蓝底 = (0,0,1) 平面法线，shader 中按 packedNormal 距离判定，避免伪法线被误用
            _graphicsDevice.Clear(new Color((byte)128, (byte)128, (byte)255));

            // 2a) 遍历 NormalBakeRegistry：所有实现了 INormalBakeable 的 Sprite/物件
            //     注意：1) 按 Layer.Order + Order 排序（背到前），保证前景物体的法线覆盖后景；
            //           2) 没有 NormalMap 的条目也要画（用 _defaultNormalMap 平面法线覆盖），
            //              否则背景的法线会"穿透"到前景物体上造成错误光照。
            var sb = _spriteBatch;
            Matrix? viewMatrix = camera?.GetViewMatrix();
            var sortedNormalEntries = NormalBakeRegistry.Entries
                .Where(e => e != null && e.Visible && IsInActiveSceneTree(e, activeRoots))
                .OrderBy(e => e is IRenderable<IRenderer> r && r.Layer != null ? r.Layer.Order : int.MaxValue)
                .ThenBy(e => e is IRenderable<IRenderer> r ? r.Order : 0)
                .ToList();
            sb.Begin(SpriteSortMode.Immediate, BlendState.Opaque, SamplerState.LinearClamp,
                     StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveDepthStencilState, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveRasterizerState, null, transformMatrix: viewMatrix);
            foreach (var entry in sortedNormalEntries)
            {
                var normalMap = entry.NormalMap ?? _defaultNormalMap;
                var dp = entry.GetDrawParams();
                if (dp.DestRect.HasValue)
                {
                    sb.Draw(normalMap, dp.DestRect.Value, dp.SourceRect, Color.White,
                            dp.Rotation, dp.Origin, dp.Effects, dp.Depth);
                }
                else
                {
                    sb.Draw(normalMap, dp.Pos, dp.SourceRect, Color.White,
                            dp.Rotation, dp.Origin, dp.Scale, dp.Effects, dp.Depth);
                }
            }
            sb.End();

            // 2b) 用户自定义 BakeNormalMap（在 Registry 之后，可叠加覆盖）
            // 注意：用户回调自行决定 Begin/End；如果需要 viewMatrix 可从 camera 获取
            BakeNormalMap?.Invoke(sb, _graphicsDevice, camera);

            _graphicsDevice.SetRenderTargets(saved);
            DebugCurrentNormalMap = _normalRT;
            return _normalRT;
        }

        /// <summary>
        /// 自动烘焙屏幕空间自发光 RT，返回最终要传给 shader 的 EmissiveMap 纹理。
        /// 优先级：用户显式 EmissiveMapTexture > 内部 _emissiveRT（Registry 遍历 + BakeEmissiveMap 叠加）> 默认 1×1 黑底。
        /// 短路：既没有 EmissiveBakeRegistry 条目、也没有用户自定义 BakeEmissiveMap 回调时，
        /// 直接返回默认 1×1 黑底（零 GPU 成本）。
        /// </summary>
        private Texture2D BakeEmissiveRenderTarget(ICamera2D camera)
        {
            // 1) 用户显式指定 EmissiveMapTexture：完全交由用户负责（但仍调 BakeEmissiveMap 让其能增量叠加）
            if (EmissiveMapTexture != null)
            {
                if (EmissiveMapTexture is RenderTarget2D rtOverride)
                {
                    var oldRts = _graphicsDevice.GetRenderTargets();
                    _graphicsDevice.SetRenderTarget(rtOverride);
                    BakeEmissiveMap?.Invoke(_spriteBatch, _graphicsDevice, camera);
                    _graphicsDevice.SetRenderTargets(oldRts);
                }
                DebugCurrentEmissiveMap = EmissiveMapTexture;
                return EmissiveMapTexture;
            }

            // 1.5) 短路：没有任何自发光来源 → 直接返回默认 1×1 黑底（零成本）。
            //      条目统计同时按活动场景树过滤（缓存/下层场景的条目不算）。
            var activeRoots = BuildActiveSceneRoots();
            bool hasEmissiveEntries = EmissiveBakeRegistry.Entries.Any(e => e != null && e.Visible && IsInActiveSceneTree(e, activeRoots));
            if (!hasEmissiveEntries && BakeEmissiveMap == null)
            {
                DebugCurrentEmissiveMap = _defaultEmissiveMap;
                return _defaultEmissiveMap;
            }

            // 2) 自动模式：按 BackBuffer 尺寸维护内部 _emissiveRT
            var pp = _graphicsDevice.PresentationParameters;
            int w = pp.BackBufferWidth;
            int h = pp.BackBufferHeight;
            if (_emissiveRT == null || _emissiveRT.Width != w || _emissiveRT.Height != h)
            {
                _emissiveRT?.Dispose();
                _emissiveRT = RenderTargetFactory.Create(_graphicsDevice, w, h,
                    SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.PreserveContents);
            }

            var saved = _graphicsDevice.GetRenderTargets();
            _graphicsDevice.SetRenderTarget(_emissiveRT);
            // 默认黑底 = 无自发光
            _graphicsDevice.Clear(Color.Black);

            // 2a) 遍历 EmissiveBakeRegistry：所有实现了 IEmissiveBakeable 的 Sprite/物件
            //     按 Layer + Order 排序；没有 EmissiveMap 的条目用 _defaultEmissiveMap（纯黑）覆盖
            var sb = _spriteBatch;
            Matrix? viewMatrix = camera?.GetViewMatrix();
            var sortedEmissiveEntries = EmissiveBakeRegistry.Entries
                .Where(e => e != null && e.Visible && IsInActiveSceneTree(e, activeRoots))
                .OrderBy(e => e is IRenderable<IRenderer> r && r.Layer != null ? r.Layer.Order : int.MaxValue)
                .ThenBy(e => e is IRenderable<IRenderer> r ? r.Order : 0)
                .ToList();
            sb.Begin(SpriteSortMode.Immediate, BlendState.Opaque, SamplerState.LinearClamp,
                     StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveDepthStencilState, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveRasterizerState, null, transformMatrix: viewMatrix);
            foreach (var entry in sortedEmissiveEntries)
            {
                var emissiveMap = entry.EmissiveMap ?? _defaultEmissiveMap;
                var dp = entry.GetDrawParams();
                if (dp.DestRect.HasValue)
                {
                    sb.Draw(emissiveMap, dp.DestRect.Value, dp.SourceRect, Color.White,
                            dp.Rotation, dp.Origin, dp.Effects, dp.Depth);
                }
                else
                {
                    sb.Draw(emissiveMap, dp.Pos, dp.SourceRect, Color.White,
                            dp.Rotation, dp.Origin, dp.Scale, dp.Effects, dp.Depth);
                }
            }
            sb.End();

            // 2b) 用户自定义 BakeEmissiveMap（在 Registry 之后，可叠加覆盖）
            BakeEmissiveMap?.Invoke(sb, _graphicsDevice, camera);

            _graphicsDevice.SetRenderTargets(saved);
            DebugCurrentEmissiveMap = _emissiveRT;
            return _emissiveRT;
        }

        /// <summary>
        /// 自动烘焙屏幕空间遮挡遮罩 RT（动态阴影用），返回最终要传给 shader 的 OcclusionTex 纹理。
        /// 优先级：用户显式 OcclusionTexture > 内部 _occlusionRT（Registry 遍历 + BakeOccluders 叠加）> 默认 1×1 透明。
        /// 遮罩语义：A 通道 = 遮挡覆盖率（0 = 无遮挡，1 = 完全遮挡），半透明贴图天然产生带洞阴影。
        /// </summary>
        /// <param name="camera">相机（提供 viewMatrix）。</param>
        /// <param name="width">当前 pass 的 RT 宽（= 输入纹理宽，虚拟分辨率；与 pixelCoord 像素 1:1）。</param>
        /// <param name="height">当前 pass 的 RT 高。</param>
        private Texture2D BakeOcclusionRenderTarget(ICamera2D camera, int width, int height)
        {
            // 1) 用户显式指定 OcclusionTexture：完全交由用户负责（但仍调 BakeOccluders 让其能增量叠加）
            if (OcclusionTexture != null)
            {
                if (OcclusionTexture is RenderTarget2D rtOverride)
                {
                    var oldRts = _graphicsDevice.GetRenderTargets();
                    _graphicsDevice.SetRenderTarget(rtOverride);
                    // 和自动模式保持一致：回调必须在 SpriteBatch.Begin/End 之间执行，
                    // 否则 FillRectangle / FillPolygon 扩展会抛 "Begin has not yet been called"。
                    if (BakeOccluders != null)
                    {
                        Matrix? occlViewMatrix = camera?.GetViewMatrix();
                        _spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.LinearClamp,
                                           StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveDepthStencilState, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveRasterizerState, null, transformMatrix: occlViewMatrix);
                        BakeOccluders(_spriteBatch, _graphicsDevice, camera);
                        _spriteBatch.End();
                    }
                    _graphicsDevice.SetRenderTargets(oldRts);
                }
                DebugCurrentOcclusionMap = OcclusionTexture;
                return OcclusionTexture;
            }

            // 2) 自动模式：按当前 pass RT 尺寸（虚拟分辨率，与 pixelCoord 像素 1:1）维护内部 _occlusionRT
            if (_occlusionRT == null || _occlusionRT.Width != width || _occlusionRT.Height != height)
            {
                _occlusionRT?.Dispose();
                _occlusionRT = RenderTargetFactory.Create(_graphicsDevice, width, height,
                    SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.PreserveContents);
            }

            var savedOccl = _graphicsDevice.GetRenderTargets();
            _graphicsDevice.SetRenderTarget(_occlusionRT);
            // 默认全透明 = 无遮挡
            _graphicsDevice.Clear(Color.Transparent);

            // 2a) 遍历 ShadowCasterRegistry：所有实现了 IShadowCaster 的物件，剪影 = 纹理 A 通道。
            // 2b) 用户自定义 BakeOccluders（在 Registry 之后，可叠加覆盖）：
            //     适合瓦片地图实心块、任意多边形遮挡体（SpriteBatchExpansion.FillPolygon 可直接绘制）。
            //
            // —— 重要：2a + 2b 必须共用同一次 SpriteBatch.Begin/End（而不是先 Registry 画完就 sb.End()，
            // 再去 invoke BakeOccluders）。否则 BakeOccluders 里调用的 SpriteBatchExpansion.FillRectangle
            // / FillPolygon / Draw 都会抛出 "Draw was called, but Begin has not yet been called"。
            // 这里把 "registry 遍历" 和 "BakeOccluders 回调" 打包到同一个 Begin/End 作用域内：
            //   - 只要有任何一边需要画（registry 条目数 >0 或 回调 != null）就 Begin；
            //   - 画完再统一 End，保证回调里 SpriteBatch 永远处于已 Begin 状态。
            var sb = _spriteBatch;
            Matrix? viewMatrix = camera?.GetViewMatrix();
            // ★ 活动场景树过滤：缓存场景（KeepInMemory）与下层场景（SetWait）的遮挡体
            //   仍留在全局注册表里，但绝不能烘焙进当前场景的阴影遮罩（跨画面阴影叠加）。
            var activeRoots = BuildActiveSceneRoots();
            var sortedCasterEntries = ShadowCasterRegistry.Entries
                .Where(e => e != null && e.Visible && e.OccluderTexture != null && IsInActiveSceneTree(e, activeRoots))
                .OrderBy(e => e is IRenderable<IRenderer> r && r.Layer != null ? r.Layer.Order : int.MaxValue)
                .ThenBy(e => e is IRenderable<IRenderer> r ? r.Order : 0)
                .ToList();
            bool hasCasters = sortedCasterEntries.Count > 0;
            bool hasCallback = BakeOccluders != null;
            if (hasCasters || hasCallback)
            {
                sb.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.LinearClamp,
                         StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveDepthStencilState, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveRasterizerState, null, transformMatrix: viewMatrix);
                if (hasCasters)
                {
                    foreach (var entry in sortedCasterEntries)
                    {
                        var occluder = entry.OccluderTexture;
                        var dp = entry.GetDrawParams();
                        if (dp.DestRect.HasValue)
                        {
                            sb.Draw(occluder, dp.DestRect.Value, dp.SourceRect, Color.White,
                                    dp.Rotation, dp.Origin, dp.Effects, dp.Depth);
                        }
                        else
                        {
                            sb.Draw(occluder, dp.Pos, dp.SourceRect, Color.White,
                                    dp.Rotation, dp.Origin, dp.Scale, dp.Effects, dp.Depth);
                        }
                    }
                }
                if (hasCallback)
                    BakeOccluders(sb, _graphicsDevice, camera);
                sb.End();
            }

            _graphicsDevice.SetRenderTargets(savedOccl);
            DebugCurrentOcclusionMap = _occlusionRT;
            return _occlusionRT;
        }

        public bool CanRender(IRenderable<IRenderer> renderable)
        {
            return renderable.GetMatchRendererType() == GetType();
        }

        public virtual void Dispose()
        {
            // 先清理 ambient virtual light：SceneChanged 订阅 + hidden node 从当前 Scene 移除
            CleanupAmbientVirtualLight();

            _lightEffect.Dispose();
            _atlas.Dispose();
            _defaultNormalMap?.Dispose();
            _defaultEmissiveMap?.Dispose();
            _defaultOcclusionMap?.Dispose();
            NormalMapTexture?.Dispose();
            EmissiveMapTexture?.Dispose();
            OcclusionTexture?.Dispose();
            _normalRT?.Dispose();
            _emissiveRT?.Dispose();
            _occlusionRT?.Dispose();
            GC.SuppressFinalize(this);
        }

        IRenderInfo? IRenderer.Render(IRenderable<IRenderer> renderable, GameTime gameTime, IRenderInfo? input = null)
        {
            return Render((ILight2D)renderable, gameTime, input);
        }

        IRenderInfo? IRenderer.BatchRender(IEnumerable<IRenderable<IRenderer>> renderables, GameTime gameTime, IRenderInfo? input)
        {
            return BatchRender(renderables.Cast<ILight2D>(), gameTime, input);
        }
    }

    // ========================================================================
    //  AmbientVirtualLight — Light2DRenderer 内部私有虚拟光源
    // ========================================================================
    // 唯一职责：让 Light2DRenderer 能被 RenderManager 调到 BatchRender，
    //  即使场景里没有任何具体光源组件。Shader 里 ambient 是从 uniform 读的加法项，
    //  只要 BatchRender 被调到、shader dispatch 一次、ambient 就能乘进 Albedo。
    //  这个虚拟光走正路进 ECS：挂在 hidden node 上 → Scene → CollectRenderablesFromScene →
    //  Lighting bucket → RenderGroup → BatchRender。
    //
    //  关键实现点：
    //  1. lightCode = 0（BatchRender switch 映射）：shader for 循环里没有任何
    //     if (lightCode == POINT/SPOT/DIR/TEXTURE) 分支匹配 → 不产生 per-light 贡献；
    //     accumLight 起始 = ambient uniform，循环不产生额外加法 → finalRGB = albedo * ambient。
    //  2. CastsShadow = false：不占 shadow slot，不触发 occlusion bake。
    //  3. FinalColor = Color.Black（或任意非零值都不影响，因为 lightCode=0 不进贡献计算）。
    //  4. LightAttenuationType = None（无衰减，保持光强恒定）。
    // ========================================================================
    internal sealed class AmbientVirtualLight : RenderableComponent<Light2DRenderer>, ILight2D
    {
        public Color Color { get; set; } = Color.Black;

        // 最终颜色：色温 × 手动颜色 × 强度合成（但 lightCode=0 下此值不参与 shader 计算）
        public Color FinalColor => Color.Black;

        public float Illumination => 0f;          // 照度 0（不产生 per-light 贡献）
        public float Intensity   => 0f;           // 强度 0
        public float ColorTemperature => 6500f;   // 无实际意义的默认值

        public LightAttenuationType AttenuationType
        {
            get => LightAttenuationType.None;   // 不衰减（也不参与 shader 计算）
            set { /* 忽略 */ }
        }

        /// <summary>
        /// 强制禁用阴影：不让它占用 MaximumShadowLights 槽位、不让它触发
        /// BakeOcclusionRenderTarget（虚拟光没有几何形态，也不需要被遮挡）。
        /// </summary>
        public bool CastsShadow    => false;
        public float ShadowStrength => 0f;
        public float ShadowSoftness => 0f;
        public float ShadowDensity  => 1f;

        public void SetIllumination(float lux)     { /* 忽略 */ }
        public void SetColorTemperature(float kelvin) { /* 忽略 */ }

        /// <summary>
        /// 写入 shader 数组参数。
        /// BatchRender 在调用前已经统一把 LightCodes / LightPositions / LightSinCos / LightScales / LightColors /
        /// LightIntensities / LightAttenuationTypes 这些 basic params 全部写好（针对每个 lightCode 都写）；
        /// 传给 WriteToEffect 的 _lightParams 是"每灯特有"的（Directions / Gobo* / OuterAngles / InnerAngles / LightShadowParams）。
        ///
        /// AmbientVirtualLight 不需要写任何特有参数：
        ///   — Directions / Gobo* / OuterAngles / InnerAngles 全部对 shader 里的 lightCode=0 分支无匹配
        ///   — LightShadowParams 由 BatchRender 在循环末尾统一写（shadowMode=0 因为 CastsShadow=false）
        /// 所以这里直接空实现即可。
        /// </summary>
        public void WriteToEffect(EffectArrayParameterCollection parameters, int index)
        {
            // 什么都不做——由 BatchRender 的通用循环部分写 basic params，
            // 由 BatchRender 循环末尾统一写 LightShadowParams（shadowMode=0 对本 light 正确）
        }
    }
}
