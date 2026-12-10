using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StoneEngine;
using StoneEngine.Core;
using StoneEngine.Nodes;
using StoneEngine.Rendering;
using StoneEngine.Rendering.Lighting;
using StoneEngine.Rendering.Lighting.Shadows;
using StoneEngine.Rendering.Sprites;
using StoneEngine.Rendering.Text;
using System;

namespace GameDemo
{
    /// <summary>
    /// 2D 动态阴影演示场景（方案 A：屏幕空间遮挡遮罩 + 像素着色器步进采样）：
    /// <list type="bullet">
    /// <item><b>鼠标点光</b>：暖光跟随鼠标移动，穿过柱子/墙体投下带半影的软阴影；</item>
    /// <item><b>扫描聚光</b>：右上角周期性左右扫描的聚光灯，长锥形投影；</item>
    /// <item><b>多台平行光手电筒探照灯</b>：5 盏不同色相的探照灯，按"独立抖动"或"对齐机场模式"
    ///      两种轨迹扫描 L 型墙/圆柱阵列/方块堆/三角形屋顶，用于验证多光源软阴影叠加、
    ///      投影方向各异、以及 MaximumShadowLights=16 下的自动降级阈值；</item>
    /// <item><b>平行光</b>：斜向"月光"，所有影子彼此平行（D 键开关对比）；</item>
    /// <item><b>多光独立</b>：任一光源的阴影只衰减它自己的贡献，其他光源仍能照亮阴影区；</item>
    /// <item><b>自定义多边形遮挡体</b>：通过 <see cref="Light2DRenderer.BakeOccluders"/> 回调绘制三角形屋顶
    ///      （不依赖 IShadowCaster，适合瓦片地图实心块、任意形状）。</item>
    /// </list>
    /// 热键：<b>D</b>＝开关平行月光；<b>F6</b>＝循环阴影质量（Soft→Hard→Disabled）；<b>F7</b>＝开关鼠标灯阴影投射（对比效果）；
    /// <b>F8</b>＝打印诊断；<b>F9</b>＝切换探照灯扫描模式（独立抖动 ↔ 对齐机场）；<b>F10</b>＝开关整组探照灯；
    /// <b>Q/E</b>＝相机缩小/放大（验证阴影在相机变换下不错位）；<b>Esc</b>＝返回上层场景。
    /// </summary>
    public class ShadowDemoScene : Scene
    {
        // —— 场景内常驻内容：各光源节点 & 渲染器引用 ——
        private Node _mouseLightNode;
        private PointLight _mouseLight;
        private Node _spotLightNode;
        private SpotLight _spotLight;
        private Node _dirLightNode;
        private StoneEngine.Rendering.Lighting.DirectionalLight _dirLight;
        private Light2DRenderer _lightRenderer;

        // —— 多探照灯组：5 台独立 SpotLight（不同颜色/扫描轨迹） ——
        //    选择 SpotLight 而非 DirectionalLight：真实"手电筒/探照灯"是锥形光束 +
        //    从固定光源点出发的径向阴影；DirectionalLight 只适合无远近感的"太阳光/月光"。
        private Searchlight[] _searchlights;
        private enum ScanMode { IndependentJitter, AirportAligned }
        private ScanMode _scanMode = ScanMode.IndependentJitter;
        private bool _searchlightsEnabled = true;

        /// <summary>单台探照灯运行时参数。</summary>
        private sealed class Searchlight
        {
            public Node Node;
            public SpotLight Light;
            public int Index;                // 序号（诊断用）
            public Color Tint;               // 原始色相（机场模式切换到白，IndependentJitter 显示彩色）
            public float BaseAngle;          // 静止指向（中心视角）
            public float SweepAmp;           // 左右摆动半角（弧度）
            public float SweepFreq;          // 扫动频率 = 2πf
            public float Phase;              // 初相位
            public float JitterAmt;          // 抖动幅度（0~1，用于 IndependentJitter 模式叠加高频噪声）
        }

        // —— 场景内常驻 HUD：右下角帮助面板 ——
        private Node _helpNode;
        private Text _helpText;
        private readonly string _helpContent =
            "【动态阴影演示】\n" +
            "-------------------------------\n" +
            "鼠标移动  →  暖光点光跟随\n" +
            "D         →  开关平行月光\n" +
            "F6        →  阴影质量循环\n" +
            "               Soft→Hard→Disabled\n" +
            "F7        →  点光阴影投射开关\n" +
            "F9        →  扫描模式切换\n" +
            "               抖动/机场对齐\n" +
            "F10       →  多探照灯组开关\n" +
            "Q / E     →  相机缩小 / 放大\n" +
            "F8        →  诊断信息(控制台)\n" +
            "Esc       →  返回主场景";

        // —— 自定义多边形遮挡体（BakeOccluders 回调里绘制）：三角形屋顶，3 顶点（世界坐标）——
        private Vector2[] _triangleRoof;

        // —— 原始光照环境（场景退出时恢复，避免影响主场景）——
        private bool _prevAmbientEnabled;
        private Color _prevAmbientColor;
        private ShadowQuality _prevShadowQuality;
        private int _prevDirectionalShadowDistance;

        private KeyboardState _prevKb;

        public ShadowDemoScene(EngineGame game) : base(game)
        {
            Name = "动态阴影演示";
            // ★ 声明"进入本场景后期望的鼠标状态"——Scene 基类自动快照+应用+还原。
            //   这里显式声明 Visible=true：主场景可能被 TileMapDemoScene Pop 还原后是 true，
            //   但如果将来上层或其他子场景隐藏了鼠标进入此处，基类会自动帮我们显示回来。
            DesiredMouseVisible = true;
            DesiredMouseCursor  = MouseCursor.Arrow;
        }

        protected override void InitializeCore()
        {
            base.InitializeCore();
            // ★ 全局光照配置移到 OnEntered → ApplyEntryConfig：场景被 Pop(KeepInMemory)
            //   缓存后再次 Push 不会重跑 Initialize，配置若只放这里，第二次进入
            //   就会出现「环境光/阴影档位没重开 → 画面叠加错乱」。
            //   （IsMouseVisible / MouseCursor 已由 DesiredMouseVisible 属性统一处理，不再在此手动设置。）

            int sw = Game.Viewport.Bounds.Width;
            int sh = Game.Viewport.Bounds.Height;

            // ============================================================
            //  [2] 地面（大暗色矩形，接收光照，不投影；与视口尺寸一致铺满虚拟分辨率）
            // ============================================================
            var floorNode = new Node("Floor");
            AddNode(floorNode);
            var floor = Sprite.CreateSolid(sw, sh, new Color(70, 74, 84));
            floor.Layer = RenderLayer.Background;
            floor.Order = -1000;    // 最底层
            floorNode.AddComponent(floor);

            // ============================================================
            //  [3] 方案 A：基于 IShadowCaster 的 Sprite 遮挡体
            //      Sprite.CastsShadow = true  → 自动注册到 ShadowCasterRegistry
            //      → 自动烘焙到 OcclusionRT → A 通道即遮挡覆盖率
            // ============================================================

            // 3.1 中央 L 型墙（两个矩形相交）
            var wallH = Sprite.CreateSolid(360, 26, new Color(150, 156, 170));
            wallH.CastsShadow = true;
            var wallHNode = new Node("WallH");
            wallHNode.Transform.SetPosition2D(new Vector2(-60f, -40f));
            wallHNode.AddComponent(wallH);
            AddNode(wallHNode);

            var wallV = Sprite.CreateSolid(26, 240, new Color(150, 156, 170));
            wallV.CastsShadow = true;
            var wallVNode = new Node("WallV");
            // 与横墙左端相接成 L 形（横墙中心 -60,-40；尺寸 360×26 → 左边缘 X=-240；
            // 竖墙尺寸 26×240 → 竖墙中心 X=-240+13 = -227；竖墙高 240，中心位于横墙下沿再往下：
            // 横墙下沿 Y = -40 + 13 = -27；竖墙顶部贴此边 → 中心 Y = -27 + 120 = 93）
            wallVNode.Transform.SetPosition2D(new Vector2(-227f, 93f));
            wallVNode.AddComponent(wallV);
            AddNode(wallVNode);

            // 3.2 圆柱阵列（圆形遮挡体，验证弧形半影 & 软阴影抖动质量）
            float colStartX = -sw * 0.32f, colY = sh * 0.22f;
            for (int i = 0; i < 4; i++)
            {
                var pillar = Sprite.CreateCircle(26f, new Color(168, 140, 110));
                pillar.CastsShadow = true;
                var pillarNode = new Node($"Pillar{i}");
                pillarNode.Transform.SetPosition2D(new Vector2(colStartX + i * 90f, colY + (i % 2) * 46f));
                pillarNode.AddComponent(pillar);
                AddNode(pillarNode);
            }

            // 3.3 右侧方块堆（两种尺寸，让阴影长度对比明显）
            var boxBig = Sprite.CreateSquare(110, new Color(130, 138, 158));
            boxBig.CastsShadow = true;
            var boxBigNode = new Node("BoxBig");
            boxBigNode.Transform.SetPosition2D(new Vector2(sw * 0.3f, sh * 0.1f));
            boxBigNode.AddComponent(boxBig);
            AddNode(boxBigNode);

            var boxSmall = Sprite.CreateSquare(58, new Color(150, 158, 178));
            boxSmall.CastsShadow = true;
            var boxSmallNode = new Node("BoxSmall");
            boxSmallNode.Transform.SetPosition2D(new Vector2(sw * 0.3f + 96f, sh * 0.1f + 64f));
            boxSmallNode.AddComponent(boxSmall);
            AddNode(boxSmallNode);

            // ============================================================
            //  [4] 方案 B：自定义多边形遮挡体（BakeOccluders 回调绘制）
            //     在 L 型墙顶部放一个三角形"屋顶"，演示如何用
            //     SpriteBatchExpansion.FillPolygon 直接把任意多边形
            //     塞进 OcclusionRT 遮罩（不依赖 IShadowCaster）。
            // ============================================================
            // 三角形底边贴在横墙顶沿上方，像座屋顶：
            //   横墙中心 (-60,-40)，尺寸 360×26 → 顶部 Y = -40 - 13 = -53
            //   三角形底宽 = 420（略微超出横墙两侧），高 = 90
            _triangleRoof = new[]
            {
                new Vector2(-60f - 210f, -53f),                  // 左下
                new Vector2(-60f + 210f, -53f),                  // 右下
                new Vector2(-60f,        -53f - 90f),            // 上顶
            };
            // 同时在世界里也画一个可见的三角形屋顶 Sprite，让"遮挡形状 = 可见形状"对齐
            var roofSpriteNode = new Node("RoofSprite");
            AddNode(roofSpriteNode);
            roofSpriteNode.Transform.SetPosition2D(new Vector2(-60f, -53f - 45f)); // 三角形几何中心 ~= 中心
            // 用一张纯色矩形近似屋顶的可见部分（颜色比墙体略深）；遮挡形状则由下方 BakeOccluders
            // 的 FillPolygon 精确按三角形绘制，用来验证"遮挡形状不等于 Sprite 矩形 AABB"的能力。
            var roofBand = Sprite.CreateSolid(420, 16, new Color(118, 88, 72));
            roofBand.CastsShadow = false; // 故意关闭 Sprite.CastsShadow，验证真正的遮挡来自 BakeOccluders 三角形
            roofSpriteNode.AddComponent(roofBand);

            // ============================================================
            //  [5] 三盏光源（每种阴影步进模式都有一盏出场）
            //       · 点光(径向步进)  · 聚光(径向+锥形衰减)  · 平行光(平行步进)
            // ============================================================

            // 5.1 鼠标跟随点光（暖色，软阴影主角）
            _mouseLightNode = new Node("MouseLight");
            AddNode(_mouseLightNode);
            _mouseLight = _mouseLightNode.AddComponent<PointLight>();
            _mouseLight.Scale              = new Vector2(380f, 380f);   // 光半径
            _mouseLight.Color              = new Color(255, 214, 160);
            _mouseLight.AttenuationType    = LightAttenuationType.SmoothStep;
            _mouseLight.SetIllumination(900f);
            _mouseLight.SetColorTemperature(2700f);                      // 暖白
            _mouseLight.CastsShadow        = true;
            _mouseLight.ShadowStrength     = 1.0f;
            _mouseLight.ShadowSoftness     = 0.22f;                      // 明显半影

            // 5.2 扫描聚光灯（右上角左右扫描，长锥投影）
            _spotLightNode = new Node("SpotLight");
            _spotLightNode.Transform.SetPosition2D(new Vector2(sw * 0.34f, -sh * 0.3f));
            AddNode(_spotLightNode);
            _spotLight = _spotLightNode.AddComponent<SpotLight>();
            _spotLight.Scale               = new Vector2(900f, 200f);    // 外半径 / 内半径
            _spotLight.InnerAngle          = MathHelper.Pi / 180f * 10f;
            _spotLight.OuterAngle          = MathHelper.Pi / 180f * 30f;
            _spotLight.Color               = new Color(180, 210, 255);
            _spotLight.SetIllumination(700f);
            _spotLight.SetColorTemperature(8000f);                       // 冷白探照灯
            _spotLight.CastsShadow        = true;
            _spotLight.ShadowStrength     = 1.0f;
            _spotLight.ShadowSoftness     = 0.12f;

            // 5.2b 多台平行光手电筒探照灯（5 台，不同色相 / 不同位置 / 不同扫描相位）
            //       目的：让多光源各自从不同方向投下阴影叠加在同一组遮挡体上，
            //       视觉上可以清楚看到"每台探照灯独立产生自己的阴影 → 像素最终颜色 = 多光贡献相加"。
            BuildSearchlights(sw, sh);

            // 5.3 平行"月光"（斜向，默认开；D 键开关对比影子平行效果）
            _dirLightNode = new Node("DirLight");
            AddNode(_dirLightNode);
            _dirLight = _dirLightNode.AddComponent<StoneEngine.Rendering.Lighting.DirectionalLight>();
            _dirLight.Direction            = Vector2.Normalize(new Vector2(-0.35f, 1f)); // 从右上斜向左下
            _dirLight.Color                = new Color(150, 170, 230);
            _dirLight.SetIllumination(260f);
            _dirLight.SetColorTemperature(9000f);
            _dirLight.CastsShadow          = true;
            _dirLight.ShadowStrength       = 0.85f;                       // 略透，叠影不死黑
            _dirLight.ShadowSoftness       = 0.3f;

            // ============================================================
            //  [6] 场景内 HUD（右下角帮助文字，不随相机移动）
            // ============================================================
            BuildHelpHud(sw, sh);

            _prevKb = Keyboard.GetState();
            Console.WriteLine("[ShadowDemoScene] 动态阴影演示就绪。鼠标=移动点光，D=平行光开关，F6=质量循环(Soft)，F7=点光阴影开关，F9=扫描模式，F10=多探照灯开关，Q/E=缩放，F8=诊断，Esc=返回。");
        }

        // ============================================================
        //  多探照灯组：5 台手电筒扫描（5 × SpotLight + CastsShadow=true）
        //  - 位置：沿场景四边均匀布置，朝向场景中心
        //  - 颜色：5 种不同色相（HSL 均等分布），机场模式则统一冷白
        //  - 锥形尺寸：Outer≈32°、Inner≈10°，半径约 900px 让光束覆盖全场景
        //  - 扫描相位：每台有不同初始相位 & 扫动频率，避免 5 台一起"整齐划一地扫"
        // ============================================================
        private void BuildSearchlights(int sw, int sh)
        {
            // 5 组 (位置, 基础朝向):
            //  ① 左上，指向右下
            //  ② 顶部中，指向下方（略偏右）
            //  ③ 右上，指向左下
            //  ④ 左下，指向右上
            //  ⑤ 右下，指向左上
            var poses = new (Vector2 pos, Vector2 aimTarget)[]
            {
                (new Vector2(-sw*0.46f, -sh*0.42f), new Vector2( sw*0.18f,  sh*0.22f)),
                (new Vector2( sw*0.02f, -sh*0.46f), new Vector2( sw*0.04f,  sh*0.30f)),
                (new Vector2( sw*0.46f, -sh*0.42f), new Vector2(-sw*0.20f,  sh*0.22f)),
                (new Vector2(-sw*0.46f,  sh*0.42f), new Vector2( sw*0.22f, -sh*0.18f)),
                (new Vector2( sw*0.46f,  sh*0.42f), new Vector2(-sw*0.22f, -sh*0.18f)),
            };
            // 5 种色相（RGB 原色 + 二次色，方便区分每台探照灯的亮锥/阴影）
            var tints = new Color[]
            {
                new Color(255,  92,  92), // 红
                new Color(255, 200,  80), // 黄
                new Color(120, 255, 140), // 绿
                new Color(100, 200, 255), // 青蓝
                new Color(220, 150, 255), // 紫
            };
            // 每台略有不同的物理参数，使扫动节奏参差——多灯叠加形成更真实的"搜查/探照"观感
            var amps = new float[] { 0.62f, 0.46f, 0.70f, 0.58f, 0.52f };     // 扫动半角
            var freqs = new float[] { 1.10f, 0.75f, 0.92f, 1.25f, 0.62f };    // 频率 Hz
            var phases = new float[] { 0.0f, 0.9f, 1.7f, 2.4f, 3.1f };        // 初相位(0..2π)
            var jit = new float[] { 0.25f, 0.05f, 0.35f, 0.20f, 0.12f };      // 抖动幅度(IndependentJitter 下额外叠加)

            _searchlights = new Searchlight[poses.Length];
            for (int i = 0; i < poses.Length; i++)
            {
                var (pos, aim) = poses[i];
                var node = new Node($"Searchlight_{i + 1}");
                node.Transform.SetPosition2D(pos);
                AddNode(node);

                var light = node.AddComponent<SpotLight>();
                // 光锥 32°/10°：足够窄，能清楚看到影子形状；外半径 900、内半径 180
                // 使光强从光源到远端有平滑但可感知的衰减
                light.Scale           = new Vector2(900f, 180f);
                light.InnerAngle      = MathHelper.ToRadians(10f);
                light.OuterAngle      = MathHelper.ToRadians(32f);
                light.Color           = tints[i];
                // 多灯叠加时单独 1 盏不能过曝——750 已经够亮，5 盏叠加 + 点光 900 + 聚光 700
                // 再 + 环境光，刚好让亮区有层次感、阴影仍然看得见
                light.SetIllumination(750f);
                light.AttenuationType = LightAttenuationType.SmoothStep;
                light.CastsShadow     = true;
                light.ShadowStrength  = 0.95f;
                light.ShadowSoftness  = 0.20f;

                // 静止朝向：瞄准点 - 光源位置 → 用 atan2 求角度
                float baseAngle = MathF.Atan2(aim.Y - pos.Y, aim.X - pos.X);
                light.Rotation  = baseAngle;

                _searchlights[i] = new Searchlight
                {
                    Node = node,
                    Light = light,
                    Index = i + 1,
                    Tint = tints[i],
                    BaseAngle = baseAngle,
                    SweepAmp = amps[i],
                    SweepFreq = freqs[i],
                    Phase = phases[i],
                    JitterAmt = jit[i],
                };
            }
        }

        /// <summary>每帧驱动多探照灯组的旋转。</summary>
        private void UpdateSearchlights(float tSec)
        {
            if (_searchlights == null) return;
            bool aligned = _scanMode == ScanMode.AirportAligned;
            // 机场模式：所有灯使用同一频率 t，扫动速度一致但相位差固定；
            // 颜色统一成略冷的白，像真实探照灯
            float airportShared = 0.95f;
            float ampAligned = 0.60f;

            for (int i = 0; i < _searchlights.Length; i++)
            {
                var sl = _searchlights[i];
                if (sl?.Light == null) continue;
                // Enabled 开关：由 F10 控制
                bool shouldEnable = _searchlightsEnabled;
                if (sl.Light.Enabled != shouldEnable)
                {
                    sl.Light.Enabled      = shouldEnable;
                    sl.Light.CastsShadow  = shouldEnable;  // 关掉时也不占 MaximumShadowLights 槽位
                }
                if (!shouldEnable) continue;

                float sweep;
                if (aligned)
                {
                    // 整齐划一的"机场/港口"扫动：相位依次差 2π/5、幅度与频率统一
                    float p = sl.Phase + 2f * MathF.PI * i / MathF.Max(1f, _searchlights.Length);
                    sweep = MathF.Sin(tSec * airportShared * MathF.Tau * 0.5f + p) * ampAligned;
                    // 机场模式：统一冷白（保留一丢丢原始色相，方便肉眼仍能分辨编号）
                    Color mix = Color.Lerp(sl.Tint, new Color(230, 240, 255), 0.82f);
                    sl.Light.Color = mix;
                }
                else
                {
                    // 独立抖动：每台自己的频率/幅度 + 额外叠加高频噪声（sin(f*3)）模拟手持搜查手电
                    float p = sl.Phase;
                    float main = MathF.Sin(tSec * sl.SweepFreq * MathF.Tau * 0.5f + p) * sl.SweepAmp;
                    float jit  = MathF.Sin(tSec * sl.SweepFreq * 4.3f + p * 1.7f) * (sl.SweepAmp * sl.JitterAmt);
                    sweep = main + jit;
                    sl.Light.Color = sl.Tint;
                }
                sl.Light.Rotation = sl.BaseAngle + sweep;
            }
        }

        /// <summary>构建右下角帮助 HUD。</summary>
        private void BuildHelpHud(int sw, int sh)
        {
            _helpNode = new Node("ShadowHelp");
            AddNode(_helpNode);
            // 原点在屏幕中心；右下角面板中心 ≈ (sw/2 - paddingX, sh/2 - paddingY)
            const float panelW = 340f, panelH = 310f;  // 从 260 加高 50 以放下 F9/F10 两行
            _helpNode.Transform.SetPosition2D(new Vector2(sw * 0.5f - panelW * 0.5f - 16f,
                                                           sh * 0.5f - panelH * 0.5f - 16f));
            // 半透明背景底
            var bg = Sprite.CreateSolid((int)panelW, (int)panelH, new Color(0, 0, 0, 180));
            bg.Layer  = RenderLayer.UI;
            bg.Order  = 800;
            bg.Anchor = PivotPreset.Center;
            _helpNode.AddComponent(bg);
            // 边框
            var border = Sprite.CreateSolid((int)panelW - 8, (int)panelH - 8, new Color(255, 255, 255, 0));
            border.Layer = RenderLayer.UI;
            border.Order = 801;
            // 文本
            var font = FontLoader.LoadBuiltinFont(18f);
            font.FontResolutionFactor = 2f;
            _helpText = _helpNode.AddComponent<Text>();
            _helpText.Layer      = RenderLayer.UI;
            _helpText.Order      = 810;
            _helpText.Font       = font;
            _helpText.Value      = _helpContent;
            _helpText.Color      = Color.White;
            _helpText.HorizontalAlignment = TextHorizontalAlignment.Left;
            _helpText.VerticalAlignment   = TextVerticalAlignment.Top;
            _helpText.Scale      = new Vector2(1f, 1f);
            // 左上浮出文字区域：文本中心偏移到锚点左上
            _helpText.Position   = new Vector2(-panelW * 0.5f + 14f, -panelH * 0.5f + 14f);
            _helpText.Effects    = new TextEffects { ShadowEnabled = true, ShadowOffset = new Vector2(2f, 2f) };
        }

        protected override void Update(GameTime gameTime)
        {
            base.Update(gameTime);

            // —— 鼠标点光跟随（窗口鼠标像素 → 世界坐标）
            //    注意：ScreenToWorld 统一后的语义即"窗口像素 → 世界"（先按 SetPresentTransform
            //    的信箱缩放/偏移把窗口像素还原到设计空间，再经相机逆矩阵转世界）。
            var cam = Game.Scenes.ActiveCamera;
            if (cam != null && _mouseLightNode != null)
            {
                var ms = Mouse.GetState();
                Vector2 mouseWorld = cam.ScreenToWorld(new Vector2(ms.X, ms.Y));
                _mouseLightNode.Transform.SetPosition2D(mouseWorld);
            }

            // —— 聚光灯左右扫描（朝向 = 世界旋转角）——
            if (_spotLight != null)
            {
                float sweep     = MathF.Sin((float)gameTime.TotalGameTime.TotalSeconds * 0.5f) * 0.45f;
                float baseAngle = MathF.PI * 1.25f; // 指向左下
                _spotLight.Rotation = baseAngle + sweep;
            }

            // —— 多探照灯组扫描动画（两种模式 + 开关）——
            UpdateSearchlights((float)gameTime.TotalGameTime.TotalSeconds);

            HandleDebugInput();
        }

        /// <summary>诊断热键：D / F6 / F7 / F8 / F9 / F10 / Q / E / Esc（边沿触发）。</summary>
        private void HandleDebugInput()
        {
            var kb = Keyboard.GetState();
            bool dPressed  = kb.IsKeyDown(Keys.D)  && _prevKb.IsKeyUp(Keys.D);
            bool f6Pressed = kb.IsKeyDown(Keys.F6) && _prevKb.IsKeyUp(Keys.F6);
            bool f7Pressed = kb.IsKeyDown(Keys.F7) && _prevKb.IsKeyUp(Keys.F7);
            bool f8Pressed = kb.IsKeyDown(Keys.F8) && _prevKb.IsKeyUp(Keys.F8);
            bool f9Pressed = kb.IsKeyDown(Keys.F9) && _prevKb.IsKeyUp(Keys.F9);
            bool f10Pressed = kb.IsKeyDown(Keys.F10) && _prevKb.IsKeyUp(Keys.F10);
            bool qDown     = kb.IsKeyDown(Keys.Q);
            bool eDown     = kb.IsKeyDown(Keys.E);
            bool escPressed = kb.IsKeyDown(Keys.Escape) && _prevKb.IsKeyUp(Keys.Escape);

            if (dPressed && _dirLight != null)
            {
                // 平行光整体开关：让用户一眼看到"没开平行光时场景完全没有月亮型阴影"
                _dirLight.Enabled        = !_dirLight.Enabled;
                _dirLight.CastsShadow    = _dirLight.Enabled;
                Console.WriteLine($"[ShadowDemoScene] 平行月光：{(_dirLight.Enabled ? "开" : "关")}");
            }

            if (f6Pressed && _lightRenderer != null)
            {
                _lightRenderer.ShadowQuality = _lightRenderer.ShadowQuality switch
                {
                    ShadowQuality.Soft     => ShadowQuality.Hard,
                    ShadowQuality.Hard     => ShadowQuality.Disabled,
                    _                      => ShadowQuality.Soft
                };
                Console.WriteLine($"[ShadowDemoScene] 阴影质量档位切换为：{_lightRenderer.ShadowQuality}");
            }

            if (f7Pressed && _mouseLight != null)
            {
                _mouseLight.CastsShadow = !_mouseLight.CastsShadow;
                Console.WriteLine($"[ShadowDemoScene] 点光是否投射阴影：{(_mouseLight.CastsShadow ? "是" : "否")}（对比 F7 开/关观察遮挡体前后）");
            }

            if (f9Pressed)
            {
                _scanMode = _scanMode == ScanMode.IndependentJitter ? ScanMode.AirportAligned : ScanMode.IndependentJitter;
                Console.WriteLine($"[ShadowDemoScene] 探照灯扫描模式切换为：{(_scanMode == ScanMode.AirportAligned ? "机场对齐(冷白/同步扫动)" : "独立抖动(彩色/各自节奏)")}");
            }

            if (f10Pressed)
            {
                _searchlightsEnabled = !_searchlightsEnabled;
                // 下帧 UpdateSearchlights 会同步 sl.Light.Enabled / CastsShadow
                Console.WriteLine($"[ShadowDemoScene] 多探照灯组：{(_searchlightsEnabled ? $"开(占用5个 MaximumShadowLights={Light2DRenderer.MaximumShadowLights} 阴影槽位)" : "关(释放5个阴影槽位)")}");
            }

            if (f8Pressed) PrintDiagnostics();

            // 相机缩放（Q=zoom out 缩小视野、E=zoom in 放大视野；验证阴影在 zoom 下仍与像素对齐）
            var cam2 = Game.Scenes.ActiveCamera;
            if (cam2 != null)
            {
                if (qDown) cam2.Zoom -= 0.01f;
                if (eDown) cam2.Zoom += 0.01f;
            }

            if (escPressed)
            {
                // Pop 回到下层（主场景）。UnloadContent/Exit 会在下面的重写里恢复光照环境 + 清理注册表。
                Game.Scenes.Pop();
                Console.WriteLine($"[ShadowDemoScene] Pop 返回上层。当前顶层场景：{Game.Scenes.Current?.Name ?? "(空)"}");
            }

            _prevKb = kb;
        }

        // ============================================================
        //  方案 B：BakeOccluders 自定义遮挡体
        //  —— 在所有 IShadowCaster 画完之后继续叠加到 OcclusionRT
        //  —— 遮罩语义：清屏为透明，A 通道 = 遮挡覆盖率（FillPolygon 白色 + AlphaBlend → A=1）
        //  —— 相机 viewMatrix 必须自行从 camera.GetViewMatrix() 传入 Begin，
        //     这样 _triangleRoof（世界坐标顶点）才能正确变换到屏幕空间遮罩。
        // ============================================================
        private void BakeCustomOccluders(SpriteBatch sb, GraphicsDevice gd, ICamera2D camera)
        {
            if (_triangleRoof == null || _triangleRoof.Length < 3) return;

            Matrix? view = camera?.GetViewMatrix();
            // FillPolygon 内部使用 BasicEffect + 无纹理三角形绘制，它本身不依赖
            // SpriteBatch.Begin 的 transformMatrix。为了保证与 ShadowCasterRegistry
            // 中其他 Sprite 遮挡体在相同世界→屏幕变换下对齐，这里手动把顶点
            // 用 view 矩阵变换再传入（FillPolygon 顶点按"屏幕/世界坐标"直接填入
            // VertexPositionColor，与 SpriteBatch 的变换是彼此独立的）。
            Vector2[] screen = new Vector2[_triangleRoof.Length];
            if (view.HasValue && camera != null)
            {
                Matrix m = view.Value;
                for (int i = 0; i < _triangleRoof.Length; i++)
                    screen[i] = Vector2.Transform(_triangleRoof[i], m);
            }
            else
            {
                for (int i = 0; i < _triangleRoof.Length; i++) screen[i] = _triangleRoof[i];
            }

            // 遮挡体颜色：Alpha 通道即覆盖率，所以用不透明白即可（= 完全遮挡）。
            // FillPolygon 内部 DrawTriangle 写入 Color，而 OcclusionRT 的语义是
            // "A 通道 = 遮挡覆盖率"；BasicEffect VertexColor 模式下 Color 会逐通道
            // 原样写入 RT，Color.White 的 A=255 → 覆盖率 1.0，正好是完全遮挡。
            sb.FillPolygon(screen, Color.White);
        }

        // ============================================================
        //  场景进入生命周期（首次进入 + KeepInMemory 后重 Push/Pop 恢复都触发）：
        //  —— 与 Exit/OnExited 完全对称的新基类生命周期，解决"Initialize 不重跑导致配置过期"。
        // ============================================================
        protected override void OnEntered(object sender, SceneEnterEventArgs e)
        {
            base.OnEntered(sender, e);
            ApplyEntryConfig();
        }

        /// <summary>每次进入：全新保存全局光照状态 → 切换为"夜色演示配置"（幂等）。
        /// 注意：Game.IsMouseVisible / MouseCursor 已由基类 DesiredMouseVisible / DesiredMouseCursor
        /// 统一管理（快照 → 应用 → 还原），此处不再手动设置。</summary>
        private void ApplyEntryConfig()
        {
            _lightRenderer = (Game.RenderManager as RenderManager)?.GetRenderer<Light2DRenderer>();
            if (_lightRenderer == null) return;

            // 保存（每次激活都存"当时"的值，重新进入后退出才能还原到正确状态）
            _prevAmbientEnabled = _lightRenderer.AmbientLightEnabled;
            _prevAmbientColor   = _lightRenderer.AmbientLightColor;
            _prevShadowQuality  = _lightRenderer.ShadowQuality;
            _prevDirectionalShadowDistance = _lightRenderer.DirectionalShadowDistance;

            // 切换为夜色演示配置
            _lightRenderer.AmbientLightEnabled = true;
            _lightRenderer.AmbientLightColor   = new Color(18, 20, 28);  // 很暗的夜色，突出阴影对比
            _lightRenderer.ShadowQuality       = ShadowQuality.Soft;
            _lightRenderer.DirectionalShadowDistance = 640;

            // 幂等挂接自定义遮挡体回调（先 -= 再 +=，重复激活不会叠加多份委托）
            _lightRenderer.BakeOccluders -= BakeCustomOccluders;
            _lightRenderer.BakeOccluders += BakeCustomOccluders;
        }

        // ============================================================
        //  退出路径：恢复 Light2DRenderer 全局参数 + 断开回调
        //  —— SceneManager.Pop 会对 Stack 顶场景调用 Exit(KeepInMemory)；
        //     我们无论 UnloadPolicy 如何都要还原光照状态（否则主场景会继承
        //     演示场景的暗环境光 / BakeOccluders 回调 / Soft 档位）。
        // ============================================================
        public override void Exit(UnloadPolicy policy)
        {
            RestoreLightingState();
            base.Exit(policy);
        }

        // 兜底：Scene.Dispose() → base.Exit() 不会触发我们上面重写的 Exit(policy)（因为 base.Exit()
        // 调用的是默认重载 Exit() → Exit(UnloadContent)），所以我们在这里再挂一次 Scene.Exited
        // 事件，确保无论通过哪条路径退出，光照状态都会被恢复。
        // （由于 RestoreLightingState 会在 _lightRenderer==null 时直接返回，因此重复执行是安全的。）
        protected override void OnExited(object sender, SceneUnloadEventArgs e)
        {
            RestoreLightingState();
            base.OnExited(sender, e);
        }

        private void RestoreLightingState()
        {
            if (_lightRenderer == null) return;

            // 只摘自己挂的 BakeCustomOccluders（多播 -=，未挂时无副作用）。
            // 不做「快照完整回填」——那会把其它系统（如 TileMapRenderer）挂上的
            // 瓦片遮挡回调一并抹掉，导致"进过本场景再进瓦片场景 → 瓦片阴影全部失效"。
            _lightRenderer.BakeOccluders -= BakeCustomOccluders;

            _lightRenderer.AmbientLightEnabled       = _prevAmbientEnabled;
            _lightRenderer.AmbientLightColor         = _prevAmbientColor;
            _lightRenderer.ShadowQuality             = _prevShadowQuality;
            _lightRenderer.DirectionalShadowDistance = _prevDirectionalShadowDistance;
            // 不置空 _lightRenderer：重新进入（OnEntered）时 ApplyEntryConfig 还要用它做新保存。
        }

        /// <summary>F8 诊断：阴影档位/步数、遮挡体注册数、各光源阴影状态。</summary>
        private void PrintDiagnostics()
        {
            int steps = 0;
            if (_lightRenderer != null)
            {
                steps = _lightRenderer.ShadowQuality switch
                {
                    ShadowQuality.Soft => Light2DRenderer.SoftShadowSteps,
                    ShadowQuality.Hard => Light2DRenderer.HardShadowSteps,
                    _ => 0
                };
            }
            // 估算当前申请 CastsShadow=true 的灯数（用于提醒 MaximumShadowLights=16 上限）
            int shadowLightCount = 0;
            if (_mouseLight?.CastsShadow == true) shadowLightCount++;
            if (_spotLight?.CastsShadow == true)  shadowLightCount++;
            if (_dirLight?.CastsShadow  == true)  shadowLightCount++;
            if (_searchlights != null)
                foreach (var sl in _searchlights)
                    if (sl?.Light?.CastsShadow == true) shadowLightCount++;

            Console.WriteLine("[ShadowDemoScene] ── 阴影诊断 ──");
            float stepPx = 0f;
            if (_lightRenderer != null)
            {
                stepPx = _lightRenderer.ShadowQuality switch
                {
                    ShadowQuality.Soft => Light2DRenderer.SoftShadowStepPixels,
                    ShadowQuality.Hard => Light2DRenderer.HardShadowStepPixels,
                    _ => 0f
                };
            }
            Console.WriteLine($"  ShadowQuality = {_lightRenderer?.ShadowQuality}  (采样间距 = {stepPx:F1}px / 最大步数 = {steps})");
            Console.WriteLine($"  DirectionalShadowDistance = {_lightRenderer?.DirectionalShadowDistance} px");
            Console.WriteLine($"  MaximumLights={Light2DRenderer.MaximumLights}, MaximumShadowLights={Light2DRenderer.MaximumShadowLights}, 当前 CastsShadow=true 灯数={shadowLightCount}");
            Console.WriteLine($"  ShadowCasterRegistry 条目数  = {ShadowCasterRegistry.Entries.Count()}  (IShadowCaster 注册的 Sprite 遮挡体)");
            Console.WriteLine($"  BakeOccluders 自定义回调挂接 = {(_lightRenderer?.BakeOccluders != null ? "是(含三角形屋顶)" : "否")}");
            Console.WriteLine($"  NormalBakeRegistry 条目数    = {NormalBakeRegistry.Entries.Count()}");
            Console.WriteLine($"  EmissiveBakeRegistry 条目数  = {EmissiveBakeRegistry.Entries.Count()}");
            if (_mouseLight != null)
                Console.WriteLine($"  ·点光(鼠标):  Position=({_mouseLightNode?.Transform.GetWorldPosition2D().X:F0},{_mouseLightNode?.Transform.GetWorldPosition2D().Y:F0})  CastsShadow={_mouseLight.CastsShadow}  Strength={_mouseLight.ShadowStrength:F2}  Softness={_mouseLight.ShadowSoftness:F2}");
            if (_spotLight != null)
                Console.WriteLine($"  ·聚光(扫描):  CastsShadow={_spotLight.CastsShadow}  Inner={MathF.Round(_spotLight.InnerAngle * 180f / MathF.PI)}°  Outer={MathF.Round(_spotLight.OuterAngle * 180f / MathF.PI)}°");
            if (_dirLight != null)
                Console.WriteLine($"  ·平行月光:    Enabled={_dirLight.Enabled}  CastsShadow={_dirLight.CastsShadow}  Strength={_dirLight.ShadowStrength:F2}  Dir=({_dirLight.Direction.X:F2},{_dirLight.Direction.Y:F2})");
            Console.WriteLine($"  ·探照灯组:    Enabled={_searchlightsEnabled}  Mode={_scanMode}  Count={_searchlights?.Length ?? 0}");
            if (_searchlights != null)
                for (int i = 0; i < _searchlights.Length; i++)
                {
                    var sl = _searchlights[i];
                    if (sl == null) continue;
                    var pos = sl.Node?.Transform.GetWorldPosition2D() ?? Vector2.Zero;
                    Console.WriteLine($"     S#{sl.Index} pos=({pos.X:F0},{pos.Y:F0}) CastsShadow={sl.Light?.CastsShadow} Angle=({MathF.Round(sl.BaseAngle*180f/MathF.PI)}°±{MathF.Round(sl.SweepAmp*180f/MathF.PI)}°) SweepFreq={sl.SweepFreq:F2}Hz Color=[{sl.Light?.Color.R},{sl.Light?.Color.G},{sl.Light?.Color.B}]");
                }
        }
    }
}
