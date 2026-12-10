using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using StoneEngine;
using StoneEngine.Core;
using StoneEngine.Nodes;
using StoneEngine.Particles;
using StoneEngine.Rendering;
using System;
using System.Collections.Generic;

namespace GameDemo
{
    /// <summary>
    /// 粒子系统模块演示场景（对齐「模块测试场景含 1~2 个诊断热键」约定）：
    /// <list type="bullet">
    /// <item><b>火焰</b>：持续圆锥上喷（加色）；</item>
    /// <item><b>爆炸 / 火花</b>：Space 触发全向爆发（加色，Burst）；</item>
    /// <item><b>烟雾</b>：环形持续，预乘 Alpha 正常混合；</item>
    /// <item><b>拖尾</b>：随节点圆周移动留下光尾（验证跟随世界位置）；</item>
    /// <item><b>光标拖尾</b>：粒子跟随鼠标移动（通过相机 <c>ScreenToWorld</c> 转换——统一后语义即
    /// "窗口像素 → 世界"，先抵消信箱缩放再映射世界）；</item>
    /// <item><b>雨 / 雪</b>：顶部持续下落的氛围粒子（预乘 Alpha）；</item>
    /// <item><b>枪口闪光 / 彩带</b>：在光标处左键触发的爆发特效。</item>
    /// </list>
    /// 热键：<b>Space</b>＝爆炸/火花；<b>左键</b>＝光标处枪口闪光 + 彩带；<b>F8</b>＝打印存活粒子数；<b>Esc</b>＝返回上层场景。
    /// 从 TestScene 按 <b>F9</b> 通过 Scenes.Push 叠加进入本场景。
    ///
    /// <para>注意：主相机初始原点在屏幕中心，故世界坐标 (0,0) 在屏幕正中心。
    /// 因此所有「跟随屏幕」的粒子（光标拖尾、枪口闪光、彩带）都必须用
    /// <c>Game.Scenes.ActiveCamera.ScreenToWorld(鼠标像素)</c> 转成世界坐标，而不能直接用屏幕像素。
    /// （ScreenToWorld 统一后的语义：先按虚拟分辨率适配的信箱缩放 / 偏移把窗口像素还原到设计空间，
    /// 再做相机矩阵求逆，窗口尺寸≠虚拟分辨率时拾取依然准确。）</para>
    /// </summary>
    public class ParticleDemoScene : Scene
    {
        private readonly Random _rng = new Random(7);

        private ParticleSystem _boom;
        private ParticleSystem _spark;
        private Node _trailNode;
        private ParticleSystem _cursorTrail;
        private ParticleSystem _muzzle;
        private ParticleSystem _confetti;

        private KeyboardState _prevKb;
        private bool _wasLeftDown;
        private readonly List<ParticleSystem> _all = new();

        // —— 炫彩光标拖尾：状态字段 ——
        /// <summary>上一帧光标世界位置（用于计算移动方向，把粒子喷在光标"走过的路径后方"）。</summary>
        private Vector2 _prevCursorWorld;
        /// <summary>当前色相循环进度（0..1，循环覆盖 HSL 色相 0°..360°）。</summary>
        private float _hueCycle;
        /// <summary>首帧不比较：否则 _prevCursorWorld 默认为 (0,0)，光标在屏幕中心会被识别为"移动了一大段"，爆发多余粒子。</summary>
        private bool _hasPrevCursor;

        public ParticleDemoScene(EngineGame game) : base(game)
        {
            Name = "粒子演示场景";
        }

        protected override void InitializeCore()
        {
            base.InitializeCore();
            Game.IsMouseVisible = true;
            int sw = Game.Viewport.Bounds.Width;
            int sh = Game.Viewport.Bounds.Height;

            // —— 火焰（持续上喷，加色）——
            var fireNode = new Node("FireNode");
            AddNode(fireNode);
            fireNode.Transform.SetPosition2D(new Vector2(sw * 0.28f, sh * 0.78f));
            var fire = fireNode.AddComponent<ParticleSystem>()
                .AddEmitter(ParticlePresets.CreateFire());
            _all.Add(fire);

            // —— 爆炸（全向，Burst 触发）——
            var boomNode = new Node("BoomNode");
            AddNode(boomNode);
            boomNode.Transform.SetPosition2D(new Vector2(sw * 0.5f, sh * 0.5f));
            _boom = boomNode.AddComponent<ParticleSystem>()
                .AddEmitter(ParticlePresets.CreateExplosion());
            _all.Add(_boom);

            // —— 火花（定向高速，Burst 触发，连带爆炸）——
            var sparkNode = new Node("SparkNode");
            AddNode(sparkNode);
            sparkNode.Transform.SetPosition2D(new Vector2(sw * 0.5f, sh * 0.5f));
            _spark = sparkNode.AddComponent<ParticleSystem>()
                .AddEmitter(ParticlePresets.CreateSpark());
            _all.Add(_spark);

            // —— 烟雾（环形持续，预乘 Alpha）——
            var smokeNode = new Node("SmokeNode");
            AddNode(smokeNode);
            smokeNode.Transform.SetPosition2D(new Vector2(sw * 0.72f, sh * 0.78f));
            var smoke = smokeNode.AddComponent<ParticleSystem>()
                .AddEmitter(ParticlePresets.CreateSmoke());
            _all.Add(smoke);

            // —— 拖尾（点状持续，随节点圆周移动）——
            _trailNode = new Node("TrailNode");
            AddNode(_trailNode);
            _trailNode.Transform.SetPosition2D(new Vector2(sw * 0.5f, sh * 0.3f));
            var trail = _trailNode.AddComponent<ParticleSystem>()
                .AddEmitter(ParticlePresets.CreateTrail(new Color(80, 220, 255)));
            _all.Add(trail);

            // —— 光标拖尾（炫彩，仅留在光标尾部）（跟随鼠标，世界坐标用 ScreenToWorld 转换）——
            var cursorNode = new Node("CursorTrailNode");
            AddNode(cursorNode);
            _cursorTrail = cursorNode.AddComponent<ParticleSystem>()
                .AddEmitter(ParticlePresets.CreateRainbowCursorTrail());
            _all.Add(_cursorTrail);

            // —— 雨（顶部整宽持续下落）——
            var rainEmitter = ParticlePresets.CreateRain();
            rainEmitter.Offset = new Vector2(sw, 4f); // 矩形半宽 = 屏幕宽
            var rainNode = new Node("RainNode");
            AddNode(rainNode);
            var rainSystem = rainNode.AddComponent<ParticleSystem>().AddEmitter(rainEmitter);
            rainSystem.Position = new Vector2(0f, -sh * 0.5f); // 顶部中心（世界原点在屏幕中心）
            _all.Add(rainSystem);

            // —— 雪（顶部整宽持续飘落）——
            var snowEmitter = ParticlePresets.CreateSnow();
            snowEmitter.Shape = EmissionShape.Rect;
            snowEmitter.Offset = new Vector2(sw, 12f);
            var snowNode = new Node("SnowNode");
            AddNode(snowNode);
            var snowSystem = snowNode.AddComponent<ParticleSystem>().AddEmitter(snowEmitter);
            snowSystem.Position = new Vector2(0f, -sh * 0.5f);
            _all.Add(snowSystem);

            // —— 枪口闪光 + 彩带（左键在光标处爆发）——
            var muzzleNode = new Node("MuzzleNode");
            AddNode(muzzleNode);
            _muzzle = muzzleNode.AddComponent<ParticleSystem>()
                .AddEmitter(ParticlePresets.CreateMuzzleFlash());
            _all.Add(_muzzle);

            var confettiNode = new Node("ConfettiNode");
            AddNode(confettiNode);
            _confetti = confettiNode.AddComponent<ParticleSystem>()
                .AddEmitter(ParticlePresets.CreateConfetti());
            _all.Add(_confetti);

            _prevKb = Keyboard.GetState();
            Console.WriteLine("[ParticleDemoScene] 粒子演示已就绪。Space=爆炸/火花，左键=枪口闪光+彩带，F8=诊断，Esc=返回。");
        }

        protected override void Update(GameTime gameTime)
        {
            // ===== 关键：先设置炫彩拖尾的颜色/方向/速率，再 base.Update（发射粒子） =====
            // ParticleSystem.Update 在 base.Update → Scene.Update → Nodes.Update 递归里执行，
            // 如果先发射再改颜色，粒子永远"慢一帧"，首帧还会显预设的白色（看起来一直白）。
            UpdateCursorEffects(gameTime);

            base.Update(gameTime);

            // 拖尾节点绕中心圆周运动，验证粒子随节点世界位置跟随
            if (_trailNode != null)
            {
                int sw = Game.Viewport.Bounds.Width;
                int sh = Game.Viewport.Bounds.Height;
                float angle = ((float)gameTime.TotalGameTime.TotalSeconds) * 1.6f;
                float r = Math.Min(sw, sh) * 0.18f;
                _trailNode.Transform.SetPosition2D(new Vector2(
                    sw * 0.5f + MathF.Cos(angle) * r,
                    sh * 0.3f + MathF.Sin(angle) * r));
            }

            var kb = Keyboard.GetState();
            bool spacePressed = kb.IsKeyDown(Keys.Space) && _prevKb.IsKeyUp(Keys.Space);
            bool f8Pressed = kb.IsKeyDown(Keys.F8) && _prevKb.IsKeyUp(Keys.F8);
            bool escPressed = kb.IsKeyDown(Keys.Escape) && _prevKb.IsKeyUp(Keys.Escape);

            if (spacePressed)
            {
                // 在随机点触发一次爆炸 + 火花爆发
                int sw = Game.Viewport.Bounds.Width;
                int sh = Game.Viewport.Bounds.Height;
                var pt = new Vector2(sw * (0.15f + 0.7f * (float)_rng.NextDouble()),
                                     sh * (0.15f + 0.7f * (float)_rng.NextDouble()));
                _boom.Position = pt;
                _boom.Burst();
                _spark.Position = pt;
                _spark.Burst();
            }

            if (f8Pressed)
            {
                PrintDiagnostics();
            }

            if (escPressed)
            {
                Game.Scenes.Pop(); // 返回 TestScene
                Console.WriteLine($"当前场景{Game.Scenes.Current}");
            }

            _prevKb = kb;
        }

        /// <summary>光标相关：拖尾跟随鼠标（炫彩，仅留尾部）；左键按下在光标世界坐标处触发枪口闪光 + 彩带。</summary>
        private void UpdateCursorEffects(GameTime gameTime)
        {
            var cam = Game.Scenes.ActiveCamera;
            if (cam == null) return;

            var ms = Mouse.GetState();
            // ScreenToWorld 统一后的语义即"窗口像素 → 世界"（先按信箱缩放/偏移还原为设计空间
            // 再求相机逆矩阵），避免虚拟分辨率≠窗口尺寸或出现信箱黑边时，粒子与鼠标产生固定偏移。
            Vector2 mouseWorld = cam.ScreenToWorld(new Vector2(ms.X, ms.Y));

            // ========== 炫彩光标拖尾 ==========
            if (_cursorTrail != null && _cursorTrail.EmitterCount > 0)
            {
                var emitter = _cursorTrail.GetEmitterAt(0)!;

                // 首帧：仅缓存光标位置，不发射——否则 _prevCursorWorld=(0,0) 会被误认为"移动了巨大距离"，
                // 在屏幕中心瞬间爆发一堆粒子，且颜色未正确设置。
                if (!_hasPrevCursor)
                {
                    _prevCursorWorld = mouseWorld;
                    _hasPrevCursor = true;
                    _cursorTrail.Position = mouseWorld;
                    emitter.EmissionRate = 0f;
                    goto SkipTrail;
                }

                // 1) 位移/方向判断：当前帧 - 上帧 = 光标移动方向；反向则是"走过的路径后方"
                Vector2 delta = mouseWorld - _prevCursorWorld;
                float moveLen = delta.Length();
                const float MIN_MOVE = 0.8f;   // 最小像素阈值：亚像素抖动不发射
                const float MAX_EMIT = 420f;   // 最大发射率（快速移动时拖尾密度最大）
                const float MIN_EMIT = 120f;   // 最小发射率（只要动就有拖尾）
                // 色相循环速度：每秒推进 1.8 圈（色相一圈 0→1 = 0°→360°，红橙黄绿青蓝紫循环）
                _hueCycle = (_hueCycle + (float)gameTime.ElapsedGameTime.TotalSeconds * 1.8f) % 1f;

                if (moveLen >= MIN_MOVE)
                {
                    Vector2 dir = delta / moveLen;
                    // 粒子反向喷出：向"光标走过的路径后方"吐出 → 粒子贴在光标尾巴后
                    emitter.Direction = -dir;
                    // 移动越快 → 发射密度越高（让拖尾连续而不是稀稀拉拉的点）
                    float speedFactor = MathHelper.Clamp(moveLen / 6f, 0f, 1f);
                    emitter.EmissionRate = MathHelper.Lerp(MIN_EMIT, MAX_EMIT, speedFactor);

                    // 2) 炫彩色：沿色相环循环取两个相邻色，粒子 start→end 同色系渐变淡出
                    float hue0 = _hueCycle;
                    float hue1 = (_hueCycle + 0.12f) % 1f;
                    Color c0 = HslToRgb(hue0, 1f, 0.55f);
                    Color c1 = HslToRgb(hue1, 1f, 0.62f);
                    emitter.StartColorMin = c0;
                    emitter.StartColorMax = c1;
                    // EndColor = 同色完全透明（强制 byte 消除重载二义性）
                    emitter.EndColorMin = new Color((byte)c0.R, (byte)c0.G, (byte)c0.B, (byte)0);
                    emitter.EndColorMax = new Color((byte)c1.R, (byte)c1.G, (byte)c1.B, (byte)0);
                }
                else
                {
                    // 静止：不发射任何粒子——保证"只跟在光标尾部，而不是围绕光标散布"
                    emitter.EmissionRate = 0f;
                }

                // 3) 让发射点跟在光标后方一丁点儿：
                //    粒子出生点不在光标正下方，而在"路径稍后"位置——确保视觉上粒子只从尾巴冒出来
                if (moveLen >= MIN_MOVE)
                {
                    Vector2 back = (delta / moveLen) * -2f;
                    _cursorTrail.Position = mouseWorld + back;
                }
                else
                {
                    _cursorTrail.Position = mouseWorld; // 静止时贴齐光标即可（不发射）
                }

                _prevCursorWorld = mouseWorld;
            }

        SkipTrail:
            bool leftDown = ms.LeftButton == ButtonState.Pressed;
            if (leftDown && !_wasLeftDown)
            {
                if (_muzzle != null) { _muzzle.Position = mouseWorld; _muzzle.Burst(); }
                if (_confetti != null) { _confetti.Position = mouseWorld; _confetti.Burst(); }
            }
            _wasLeftDown = leftDown;
        }

        /// <summary>HSL→RGB。h/s/l 均为 0..1，返回不透明颜色（A=255）。</summary>
        private static Color HslToRgb(float h, float s, float l)
        {
            h = (h % 1f + 1f) % 1f;
            float c = (1f - MathF.Abs(2f * l - 1f)) * s;
            float hp = h * 6f;
            float x = c * (1f - MathF.Abs(hp % 2f - 1f));
            float r1, g1, b1;
            if (hp < 1f)       { r1 = c; g1 = x; b1 = 0f; }
            else if (hp < 2f)  { r1 = x; g1 = c; b1 = 0f; }
            else if (hp < 3f)  { r1 = 0f; g1 = c; b1 = x; }
            else if (hp < 4f)  { r1 = 0f; g1 = x; b1 = c; }
            else if (hp < 5f)  { r1 = x; g1 = 0f; b1 = c; }
            else               { r1 = c; g1 = 0f; b1 = x; }
            float m = l - c * 0.5f;
            int r = (int)MathF.Round(MathF.Max(0f, MathF.Min(1f, r1 + m)) * 255f);
            int g = (int)MathF.Round(MathF.Max(0f, MathF.Min(1f, g1 + m)) * 255f);
            int b = (int)MathF.Round(MathF.Max(0f, MathF.Min(1f, b1 + m)) * 255f);
            return new Color(r, g, b, 255);
        }

        /// <summary>诊断热键 F8：打印各粒子系统存活粒子数与总合。</summary>
        private void PrintDiagnostics()
        {
            int total = 0;
            Console.WriteLine("[ParticleDemoScene] 粒子诊断：");
            foreach (var s in _all)
            {
                Console.WriteLine($"  {s.MountNode?.Name ?? "?"}: Active={s.ActiveCount}");
                total += s.ActiveCount;
            }
            Console.WriteLine($"  总存活粒子: {total}");
        }
    }
}