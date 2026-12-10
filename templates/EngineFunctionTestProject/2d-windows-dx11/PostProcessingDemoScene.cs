using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using StoneEngine;
using StoneEngine.Nodes;
using StoneEngine.Rendering;
using StoneEngine.Rendering.Lighting;
using StoneEngine.Rendering.PostProcessing;
using StoneEngine.Rendering.Sprites;
using StoneEngine.Rendering.Text;
using System;

namespace GameDemo
{
    /// <summary>
    /// 后处理（PostProcessing）演示场景：可视化调校 <b>Color Grading</b>（曝光/对比/饱和/色调/暗角）
    /// 与 <b>Bloom</b>（亮度阈值提取 + 可分离高斯泛光）。
    ///
    /// 画面是一张"测试卡"，专门放大两类效果的可观察性：
    /// <list type="bullet">
    /// <item><b>亮度梯度</b>：10 级灰阶方块（0.25→1.0），直观显示 Bloom.Threshold——
    ///       只有亮度超过阈值的方块才会溢出泛光（默认 0.7 → 最亮 4 块发光）。</item>
    /// <item><b>颜色样本</b>：红/绿/蓝/青/品红/黄 6 色。Bloom 基于<b>亮度(luma)</b>而非色相，
    ///       所以黄色(0.90)、青色(0.75)会泛光，而看起来同样"鲜艳"的红/蓝/品红不会。</item>
    /// <item><b>彩虹条</b>：24 段色相扫描，用于观察饱和度（调到 0 → 整条变灰）。</item>
    /// <item><b>灰阶梯</b>：16 级黑白台阶，用于观察对比度（围绕 0.5 中点）与曝光（整体乘子）。</item>
    /// <item><b>纯白光球 + 3 颗环绕光点</b>：强泛光源，配合暗角可看清 Bloom 的扩散与拖尾。</item>
    /// </list>
    ///
    /// 注意：左下 HUD 位于 <c>RenderLayer.UI</c>（order 300），在 PostProcessing 层（250）之后绘制，
    /// 因此<b>完全不受后处理影响</b>——这本身就是"UI 不被泛光/调色污染"的验证。
    ///
    /// 内置效果通过 <see cref="PostProcessingEffectCollection"/> 的静态快捷属性访问
    /// （<c>PostProcessingEffectCollection.Bloom</c> / <c>.ColorGrading</c>），参数改动实时生效。
    ///
    /// 热键：
    /// <b>B</b>＝Bloom 开关；<b>C</b>＝Color Grading 开关；<b>Q</b>＝质量档(Low/Med/High)；
    /// <b>1/2</b>＝阈值∓；<b>3/4</b>＝强度∓；<b>5/6</b>＝半径∓；
    /// <b>7/8</b>＝曝光∓；<b>9/0</b>＝对比度∓；<b>-/=</b>＝饱和度∓；<b>[/]</b>＝暗角∓；
    /// <b>T</b>＝色调循环；<b>P</b>＝调色预设循环；<b>R</b>＝重置；
    /// <b>F8</b>＝诊断；<b>Esc</b>＝返回主场景。
    /// <para>从 MainScene 按 <b>F6</b> 通过 Scenes.Push 叠加进入本场景。</para>
    /// </summary>
    public sealed class PostProcessingDemoScene : Scene
    {
        // ---------- 全局引用（内置效果 = 集合上的静态单例）----------
        private BloomEffect? _bloom;
        private ColorGradingEffect? _grade;
        private Light2DRenderer? _lightRenderer;

        // ---------- 进入前快照（退出时还原，避免污染全局状态）----------
        private bool _prevBloomEnabled;
        private PostProcessingQuality _prevBloomQuality;
        private float _prevBloomThreshold, _prevBloomIntensity, _prevBloomRadius;
        private bool _prevGradeEnabled;
        private float _prevExposure, _prevContrast, _prevSaturation, _prevVignette;
        private Color _prevTintColor;
        private bool _prevAmbientEnabled;
        private Color _prevAmbientColor;

        // ---------- HUD ----------
        private Text? _hudText;

        // ---------- 输入边沿检测 ----------
        private KeyboardState _prevKb;

        // ---------- 动画 ----------
        private readonly Node?[] _orbiters = new Node?[3];
        private readonly float[] _orbiterSpeeds = { 0.8f, -1.15f, 1.45f };
        private readonly float[] _orbiterRadii = { 210f, 260f, 170f };
        private double _time;
        private const float SunX = 745f, SunY = -330f, SunRadius = 78f;

        // ---------- 预设 ----------
        private int _tintIndex = 0;
        private int _presetIndex = 0;

        private static readonly Color[] TintPresets =
        {
            Color.White,                    // 中性
            new Color(255, 226, 190),       // 暖
            new Color(198, 220, 255),       // 冷
            new Color(206, 255, 210),       // 绿调
            new Color(255, 232, 196),       // 复古棕
        };
        private static readonly string[] TintNames = { "中性", "暖", "冷", "绿", "复古棕" };

        private static readonly string[] PresetNames = { "默认/中性", "电影感", "赛博朋克", "恐怖", "复古" };

        public PostProcessingDemoScene(EngineGame game) : base(game)
        {
            Name = "后处理演示（Color Grading / Bloom）";
            // 鼠标状态由基类统一「进入快照 → 应用 → 退出还原」。
            DesiredMouseVisible = true;
            DesiredMouseCursor = MouseCursor.Arrow;
        }

        protected override void InitializeCore()
        {
            base.InitializeCore();

            int vw = Game.VirtualResolution.Width;
            int vh = Game.VirtualResolution.Height;

            // ---------- 背景：深色（暗角与泛光在暗底上最明显）----------
            var bg = Sprite.CreateSolid(vw, vh, new Color(13, 15, 24));
            bg.Layer = RenderLayer.Background;
            bg.Anchor = PivotPreset.Center;
            var bgNode = new Node("Backdrop");
            AddNode(bgNode);
            bgNode.AddComponent(bg);

            BuildBrightnessRamp();
            BuildColorSamples();
            BuildRainbowStrip();
            BuildGrayWedge();
            BuildSun();
            BuildLabels();
            BuildHud(vw, vh);
            
            _prevKb = Keyboard.GetState();
            Console.WriteLine("[PostProcessingDemoScene] 就绪。1/2 阈值 3/4 强度 7/8 曝光 9/0 对比 -/= 饱和 [/] 暗角，B/C 开关，P 预设，R 重置，Esc 返回。");
        }

        // =====================================================================
        //  测试卡构建
        // =====================================================================

        /// <summary>亮度梯度：10 级灰阶方块，直观体现 Bloom.Threshold（超过阈值的才泛光）。</summary>
        private void BuildBrightnessRamp()
        {
            for (int i = 0; i < 10; i++)
            {
                float v = 0.25f + i * (0.75f / 9f);
                int c = (int)(v * 255f);
                AddBox(-562.5f + i * 125f, -330f, 110, 110, new Color(c, c, c));
            }
        }

        /// <summary>
        /// 颜色样本：红/绿/蓝/青/品红/黄。Bloom 基于 luma(0.299R+0.587G+0.114B) 而非色相，
        /// 因此黄(≈0.90)/青(≈0.75)会溢出，而同样鲜艳的红(≈0.41)/蓝(≈0.44)/品红(≈0.44)不会。
        /// </summary>
        private void BuildColorSamples()
        {
            Color[] cols =
            {
                new Color(255, 40, 40),     // 红   luma≈0.41
                new Color(40, 255, 40),     // 绿   luma≈0.65
                new Color(40, 120, 255),    // 蓝   luma≈0.44
                new Color(40, 255, 255),    // 青   luma≈0.75 → 泛光
                new Color(255, 60, 255),    // 品红 luma≈0.44
                new Color(255, 255, 40),    // 黄   luma≈0.90 → 泛光
            };
            for (int i = 0; i < cols.Length; i++)
                AddDisc(-500f + i * 200f, -140f, 46f, cols[i]);
        }

        /// <summary>彩虹条：24 段色相扫描，用于观察饱和度（调 0 → 整条变灰）。</summary>
        private void BuildRainbowStrip()
        {
            for (int i = 0; i < 24; i++)
            {
                Color c = HsvToColor(i / 24f, 0.85f, 1.0f);
                AddBox(-805f + i * 70f, 90f, 68, 130, c);
            }
        }

        /// <summary>灰阶梯：16 级黑白台阶，用于观察对比度（围绕 0.5 中点）与曝光（整体乘子）。</summary>
        private void BuildGrayWedge()
        {
            for (int i = 0; i < 16; i++)
            {
                int v = (int)(i / 15f * 255f);
                AddBox(-750f + i * 100f, 300f, 98, 130, new Color(v, v, v));
            }
        }

        /// <summary>纯白光球（强泛光源）+ 3 颗环绕光点（验证泛光跟随运动）。</summary>
        private void BuildSun()
        {
            AddDisc(SunX, SunY, SunRadius, Color.White);

            Color[] orbCols = { Color.White, new Color(255, 240, 210), new Color(210, 250, 255) };
            for (int i = 0; i < 3; i++)
            {
                var n = new Node($"Orbiter{i}");
                AddNode(n);
                var s = Sprite.CreateCircle(22f, orbCols[i]);
                s.Layer = RenderLayer.Default;
                s.Anchor = PivotPreset.Center;
                n.AddComponent(s);
                _orbiters[i] = n;
            }
        }

        private void BuildLabels()
        {
            float fs = 24f;
            var c = new Color(190, 200, 215);
            AddLabel(0f, -425f, "亮度梯度 0.25→1.0：只有亮度 > Bloom.Threshold 的方块才泛光（1/2 调阈值）", fs, c);
            AddLabel(0f, -240f, "颜色样本：Bloom 按亮度(luma)判定 → 黄/青泛光，红/蓝/品红不泛光", fs, c);
            AddLabel(0f, -5f, "彩虹条：把饱和度调到 0 → 整条变灰（-/= 调饱和）", fs, c);
            AddLabel(0f, 205f, "灰阶梯：对比度围绕 0.5 中点拉伸（9/0），曝光是整体乘子（7/8）", fs, c);
            AddLabel(SunX, -425f, "纯白强光源", fs, c);
        }

        // =====================================================================
        //  小工具：方块 / 圆盘 / 文字
        // =====================================================================

        private void AddBox(float x, float y, int w, int h, Color color)
        {
            var n = new Node("Box");
            n.Transform.SetPosition2D(new Vector2(x, y));
            AddNode(n);
            var s = Sprite.CreateSolid(w, h, color);
            s.Layer = RenderLayer.Default;
            s.Anchor = PivotPreset.Center;
            n.AddComponent(s);
        }

        private void AddDisc(float x, float y, float radius, Color color)
        {
            var n = new Node("Disc");
            n.Transform.SetPosition2D(new Vector2(x, y));
            AddNode(n);
            var s = Sprite.CreateCircle(radius, color);
            s.Layer = RenderLayer.Default;
            s.Anchor = PivotPreset.Center;
            n.AddComponent(s);
        }

        private void AddLabel(float x, float y, string text, float size, Color color)
        {
            var n = new Node("Label");
            n.Transform.SetPosition2D(new Vector2(x, y));
            AddNode(n);
            var font = FontLoader.LoadBuiltinFont(size, 2f);
            var t = n.AddComponent<Text>();
            t.Layer = RenderLayer.Foreground;    // 世界内文字：参与后处理，本身也是调色效果的观察对象
            t.Font = font;
            t.Value = text;
            t.Color = color;
            t.HorizontalAlignment = TextHorizontalAlignment.Center;
            t.VerticalAlignment = TextVerticalAlignment.Center;
        }

        // =====================================================================
        //  HUD（UI 层：不受后处理影响）
        // =====================================================================
        private void BuildHud(int vw, int vh)
        {
            var node = new Node("PostProcessingHud");
            AddNode(node);
            node.Transform.SetPosition2D(new Vector2(-vw * 0.5f + 26f, -vh * 0.5f + 26f));

            // FontLoader 非进程级缓存：LoadBuiltinFont 每调用一次都会解包内置 TTF，
            // 因此这里只建一份并复用（fontResolutionFactor=2 → 高分屏下字形更锐利）。
            var hudFont = FontLoader.LoadBuiltinFont(21f, 2f);

            _hudText = node.AddComponent<Text>();
            _hudText.Layer = RenderLayer.UI;     // ★ UI 在 PostProcessing(250) 之后绘制 → 不受泛光/调色影响
            _hudText.Order = 1000;
            _hudText.Font = hudFont;
            _hudText.Color = new Color(232, 238, 248);
            _hudText.HorizontalAlignment = TextHorizontalAlignment.Left;
            _hudText.VerticalAlignment = TextVerticalAlignment.Top;
            _hudText.Effects = TextEffects.OutlineAndShadow;
            RefreshHud();
        }

        private void RefreshHud()
        {
            if (_hudText == null) return;
            var bloom = _bloom;
            var grade = _grade;
            string vals = bloom == null || grade == null ? "(后处理内置效果不可用)"
                : $"Bloom    {(bloom.Enabled ? "开" : "关")}                   [B]\n" +
                  $"  质量档 {bloom.Quality}                [Q]\n" +
                  $"  阈值   {bloom.Threshold:F2}                [1/2]\n" +
                  $"  强度   {bloom.Intensity:F2}                [3/4]\n" +
                  $"  半径   {bloom.Radius:F2}                [5/6]\n" +
                  $"──────────────────────────────\n" +
                  $"调色     {(grade.Enabled ? "开" : "关")}（预设：{PresetNames[_presetIndex]}）  [C/P]\n" +
                  $"  曝光   {grade.Exposure:F2}                [7/8]\n" +
                  $"  对比   {grade.Contrast:F2}                [9/0]\n" +
                  $"  饱和   {grade.Saturation:F2}                [-/=]\n" +
                  $"  色调   {TintNames[_tintIndex]}                  [T]\n" +
                  $"  暗角   {grade.Vignette:F2}                [[]/]]\n";

            _hudText.Value =
                "【后处理演示 · Color Grading / Bloom】\n" +
                vals +
                "──────────────────────────────\n" +
                "[R] 重置全部   [F8] 诊断   [Esc] 返回\n" +
                "★ 本 HUD 属 UI 层 → 不受后处理影响（可与画面变化对比）";
        }

        // =====================================================================
        //  进入 / 退出：保存并还原全局后处理状态
        // =====================================================================
        protected override void OnEntered(object sender, SceneEnterEventArgs e)
        {
            base.OnEntered(sender, e);
            ApplyEntryConfig();
            
        }

        private void ApplyEntryConfig()
        {
            // 环境光设为中性白：让光照 pass 成为"透传"，保证测试卡颜色 = 真实颜色，
            // 否则环境色会先染一遍画面，干扰对调色效果的判断。
            _lightRenderer = (Game.RenderManager as RenderManager)?.GetRenderer<Light2DRenderer>();
            if (_lightRenderer != null)
            {
                _prevAmbientEnabled = _lightRenderer.AmbientLightEnabled;
                _prevAmbientColor = _lightRenderer.AmbientLightColor;
                _lightRenderer.AmbientLightEnabled = true;
                _lightRenderer.AmbientLightColor = Color.White;
            }

            // 内置效果 = 集合上的静态快捷属性（全局单例），参数改动实时生效
            _bloom = PostProcessingEffectCollection.Bloom;
            _grade = PostProcessingEffectCollection.ColorGrading;

            // 快照
            _prevBloomEnabled = _bloom.Enabled;
            _prevBloomQuality = _bloom.Quality;
            _prevBloomThreshold = _bloom.Threshold;
            _prevBloomIntensity = _bloom.Intensity;
            _prevBloomRadius = _bloom.Radius;
            _prevGradeEnabled = _grade.Enabled;
            _prevExposure = _grade.Exposure;
            _prevContrast = _grade.Contrast;
            _prevSaturation = _grade.Saturation;
            _prevVignette = _grade.Vignette;
            _prevTintColor = _grade.TintColor;

            // 展示用默认值：泛光明显、暗角轻微、其余中性
            _bloom.Enabled = true;
            _bloom.Quality = PostProcessingQuality.High;   // 3 级 mip → 最宽最柔的泛光，便于观察
            _bloom.Threshold = 0.7f;
            _bloom.Intensity = 0.8f;
            _bloom.Radius = 1.0f;
            _grade.Enabled = true;
            _grade.Exposure = 1.0f;
            _grade.Contrast = 1.0f;
            _grade.Saturation = 1.0f;
            _grade.TintColor = Color.White;
            _grade.Vignette = 0.25f;
            _tintIndex = 0;
            _presetIndex = 0;

            RefreshHud();
        }

        public override void Exit(UnloadPolicy policy)
        {
            RestorePostProcessingState();
            base.Exit(policy);
        }

        protected override void OnExited(object sender, SceneUnloadEventArgs e)
        {
            RestorePostProcessingState();
            base.OnExited(sender, e);
        }

        /// <summary>只还原本场景改过的字段；幂等，Exit/OnExited 双通道重复执行安全。</summary>
        private void RestorePostProcessingState()
        {
            if (_lightRenderer != null)
            {
                _lightRenderer.AmbientLightEnabled = _prevAmbientEnabled;
                _lightRenderer.AmbientLightColor = _prevAmbientColor;
            }
            if (_bloom != null)
            {
                _bloom.Enabled = _prevBloomEnabled;
                _bloom.Quality = _prevBloomQuality;
                _bloom.Threshold = _prevBloomThreshold;
                _bloom.Intensity = _prevBloomIntensity;
                _bloom.Radius = _prevBloomRadius;
            }
            if (_grade != null)
            {
                _grade.Enabled = _prevGradeEnabled;
                _grade.Exposure = _prevExposure;
                _grade.Contrast = _prevContrast;
                _grade.Saturation = _prevSaturation;
                _grade.Vignette = _prevVignette;
                _grade.TintColor = _prevTintColor;
            }
        }

        // =====================================================================
        //  Update：动画 + 热键
        // =====================================================================
        protected override void Update(GameTime gameTime)
        {
            base.Update(gameTime);
            float dt = gameTime.GetDeltaTime();
            _time += dt;

            // 环绕光点：验证泛光跟随运动且无闪烁
            for (int i = 0; i < _orbiters.Length; i++)
            {
                var n = _orbiters[i];
                if (n == null) continue;
                float a = (float)_time * _orbiterSpeeds[i];
                n.Transform.SetPosition2D(new Vector2(
                    SunX + MathF.Cos(a) * _orbiterRadii[i],
                    SunY + MathF.Sin(a) * _orbiterRadii[i]));
            }

            var kb = Keyboard.GetState();
            HandleInput(kb);
            _prevKb = kb;
        }

        private void HandleInput(KeyboardState kb)
        {
            if (_bloom == null || _grade == null)
            {
                if (Pressed(kb, Keys.Escape)) Game.Scenes.Pop();
                return;
            }

            // —— 返回 ——
            if (Pressed(kb, Keys.Escape)) { Game.Scenes.Pop(); return; }

            // changed 标记：HUD 只在参数真正变动时重建（避免每帧格式化字符串产生 GC）
            bool changed = false;

            // —— 开关 / 质量档 ——
            if (Pressed(kb, Keys.B)) { _bloom.Enabled = !_bloom.Enabled; changed = true; }
            if (Pressed(kb, Keys.C)) { _grade.Enabled = !_grade.Enabled; changed = true; }
            if (Pressed(kb, Keys.Q))
            {
                _bloom.Quality = _bloom.Quality switch
                {
                    PostProcessingQuality.Low => PostProcessingQuality.Medium,
                    PostProcessingQuality.Medium => PostProcessingQuality.High,
                    _ => PostProcessingQuality.Low,
                };
                changed = true;
            }

            // —— Bloom 参数 ——
            if (Pressed(kb, Keys.D1)) { _bloom.Threshold = Clamp(_bloom.Threshold - 0.05f, 0f, 1f); changed = true; }
            if (Pressed(kb, Keys.D2)) { _bloom.Threshold = Clamp(_bloom.Threshold + 0.05f, 0f, 1f); changed = true; }
            if (Pressed(kb, Keys.D3)) { _bloom.Intensity = Clamp(_bloom.Intensity - 0.1f, 0f, 3f); changed = true; }
            if (Pressed(kb, Keys.D4)) { _bloom.Intensity = Clamp(_bloom.Intensity + 0.1f, 0f, 3f); changed = true; }
            if (Pressed(kb, Keys.D5)) { _bloom.Radius = Clamp(_bloom.Radius - 0.25f, 0.25f, 4f); changed = true; }
            if (Pressed(kb, Keys.D6)) { _bloom.Radius = Clamp(_bloom.Radius + 0.25f, 0.25f, 4f); changed = true; }

            // —— Color Grading 参数 ——
            if (Pressed(kb, Keys.D7)) { _grade.Exposure = Clamp(_grade.Exposure - 0.05f, 0f, 3f); changed = true; }
            if (Pressed(kb, Keys.D8)) { _grade.Exposure = Clamp(_grade.Exposure + 0.05f, 0f, 3f); changed = true; }
            if (Pressed(kb, Keys.D9)) { _grade.Contrast = Clamp(_grade.Contrast - 0.05f, 0f, 3f); changed = true; }
            if (Pressed(kb, Keys.D0)) { _grade.Contrast = Clamp(_grade.Contrast + 0.05f, 0f, 3f); changed = true; }
            if (Pressed(kb, Keys.OemMinus)) { _grade.Saturation = Clamp(_grade.Saturation - 0.05f, 0f, 3f); changed = true; }
            if (Pressed(kb, Keys.OemPlus)) { _grade.Saturation = Clamp(_grade.Saturation + 0.05f, 0f, 3f); changed = true; }
            if (Pressed(kb, Keys.OemOpenBrackets)) { _grade.Vignette = Clamp(_grade.Vignette - 0.05f, 0f, 1f); changed = true; }
            if (Pressed(kb, Keys.OemCloseBrackets)) { _grade.Vignette = Clamp(_grade.Vignette + 0.05f, 0f, 1f); changed = true; }

            // —— 色调 / 预设 / 重置 / 诊断 ——
            if (Pressed(kb, Keys.T))
            {
                _tintIndex = (_tintIndex + 1) % TintPresets.Length;
                _grade.TintColor = TintPresets[_tintIndex];
                changed = true;
            }
            if (Pressed(kb, Keys.P)) { ApplyPreset((_presetIndex + 1) % PresetNames.Length); changed = true; }
            if (Pressed(kb, Keys.R)) { ApplyPreset(0); changed = true; }
            if (Pressed(kb, Keys.F8)) PrintDiagnostics();

            if (changed) RefreshHud();
        }

        private bool Pressed(KeyboardState kb, Keys key) => kb.IsKeyDown(key) && _prevKb.IsKeyUp(key);

        /// <summary>整组调色预设（一键感受 Color Grading 的氛围差异）。</summary>
        /// <param name="index">预设索引。</param>
        private void ApplyPreset(int index)
        {
            if (_grade == null) return;
            _presetIndex = index;
            switch (index)
            {
                case 0: // 默认/中性
                    _grade.Exposure = 1.00f; _grade.Contrast = 1.00f; _grade.Saturation = 1.00f;
                    _grade.Vignette = 0.25f; _tintIndex = 0;
                    break;
                case 1: // 电影感：压曝、提对比、略降饱和、重暗角、偏冷
                    _grade.Exposure = 0.95f; _grade.Contrast = 1.18f; _grade.Saturation = 0.85f;
                    _grade.Vignette = 0.45f; _tintIndex = 2;
                    break;
                case 2: // 赛博朋克：提曝、强对比、高饱和、品红色调
                    _grade.Exposure = 1.05f; _grade.Contrast = 1.25f; _grade.Saturation = 1.35f;
                    _grade.Vignette = 0.30f; _tintIndex = 1;
                    break;
                case 3: // 恐怖：暗、高对比、低饱和、重暗角、偏绿冷
                    _grade.Exposure = 0.82f; _grade.Contrast = 1.32f; _grade.Saturation = 0.55f;
                    _grade.Vignette = 0.68f; _tintIndex = 3;
                    break;
                case 4: // 复古：低饱和、柔和对比、复古棕
                    _grade.Exposure = 1.00f; _grade.Contrast = 1.06f; _grade.Saturation = 0.55f;
                    _grade.Vignette = 0.35f; _tintIndex = 4;
                    break;
            }
            _grade.TintColor = TintPresets[_tintIndex];
        }

        private void PrintDiagnostics()
        {
            Console.WriteLine("[PostProcessingDemoScene] ── 后处理诊断 ──");
            if (_bloom == null || _grade == null)
            {
                Console.WriteLine("  后处理内置效果不可用");
                return;
            }
            Console.WriteLine($"  Bloom（{(int)_bloom.Quality} 级 mip / {(int)_bloom.Quality} 次模糊迭代）");
            Console.WriteLine($"    Enabled={_bloom.Enabled}  Threshold={_bloom.Threshold:F2}  Intensity={_bloom.Intensity:F2}  Radius={_bloom.Radius:F2}");
            Console.WriteLine("  ColorGrading");
            Console.WriteLine($"    Enabled={_grade.Enabled}  Exposure={_grade.Exposure:F2}  Contrast={_grade.Contrast:F2}  Saturation={_grade.Saturation:F2}  Vignette={_grade.Vignette:F2}  Tint={TintNames[_tintIndex]}");
            Console.WriteLine($"  预设={PresetNames[_presetIndex]}   环境光={(_lightRenderer?.AmbientLightEnabled == true ? "开(中性白)" : "关")}  {_lightRenderer?.AmbientLightColor}");
        }

        // ---------- 工具 ----------
        private static float Clamp(float v, float lo, float hi) => v < lo ? lo : (v > hi ? hi : v);

        /// <summary>HSV → Color（h/s/v ∈ [0,1]），用于生成彩虹条。</summary>
        private static Color HsvToColor(float h, float s, float v)
        {
            float hv = h * 6f;
            int hi = ((int)hv) % 6;
            float f = hv - (int)hv;
            float p = v * (1f - s);
            float q = v * (1f - f * s);
            float t = v * (1f - (1f - f) * s);
            float r, g, b;
            switch (hi)
            {
                case 0: r = v; g = t; b = p; break;
                case 1: r = q; g = v; b = p; break;
                case 2: r = p; g = v; b = t; break;
                case 3: r = p; g = q; b = v; break;
                case 4: r = t; g = p; b = v; break;
                default: r = v; g = p; b = q; break;
            }
            return new Color((int)(r * 255f), (int)(g * 255f), (int)(b * 255f));
        }
    }
}
