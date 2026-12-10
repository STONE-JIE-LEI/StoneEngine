using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StoneEngine;
using StoneEngine.Animation;
using StoneEngine.Core;
using StoneEngine.Nodes;
using StoneEngine.Rendering;
using StoneEngine.Rendering.Sprites;
using StoneEngine.Rendering.Text;
using System;

namespace GameDemo
{
    /// <summary>
    /// 动画状态机模块演示场景：
    /// <list type="bullet">
    /// <item>程序化生成一张 12 帧彩色图集（Idle 蓝 / Run 绿 / Jump 橙 各 4 帧），
    /// 注册 Idle / Run / Jump 三个剪辑到 Animator；</item>
    /// <item>挂 <see cref="AnimationStateMachineComponent"/> 驱动状态机——
    /// Idle ↔ Run 由 <c>Speed</c> 浮点参数决定（0.25s 淡入淡出），
    /// Jump 为 Trigger 全局过渡（任意状态可进，Once 播完经 ExitTime 回到 Idle）；</item>
    /// <item>Run 状态带状态级速率（1.6 倍速播放剪辑），演示 <see cref="AnimationState.Speed"/>。</item>
    /// </list>
    /// 热键：<b>A/D 或 ←/→</b>＝移动（切 Run）；<b>Space</b>＝跳（切 Jump，一次性触发器）；
    /// <b>F8</b>＝诊断输出；<b>Esc</b>＝返回上层场景。
    /// 从 MainScene 按 <b>F7</b> 通过 Scenes.Push 叠加进入本场景。
    /// </summary>
    public class StateMachineDemoScene : Scene
    {
        private const int FrameSize = 48;
        private const int FrameCount = 12;   // Idle 4 + Run 4 + Jump 4

        private Node _actorNode;
        private Animator _animator;
        private AnimationStateMachineComponent _fsm;
        private Text _hudText;

        private float _direction;            // 当前移动方向（-1/0/+1），由按键决定
        private float _posX;
        private KeyboardState _prevKb;

        public StateMachineDemoScene(EngineGame game) : base(game)
        {
            Name = "动画状态机演示场景";
        }

        protected override void InitializeCore()
        {
            base.InitializeCore();
            Game.IsMouseVisible = true;
            int sw = Game.Viewport.Bounds.Width;
            int sh = Game.Viewport.Bounds.Height;
            _posX = sw * 0.5f;

            // —— 程序化图集：12 帧横向排列，三种色系（蓝=Idle，绿=Run，橙=Jump），亮度逐帧渐变 ——
            var atlas = CreateAtlas(Game.GraphicsDevice);

            // —— 演示主体节点：Sprite + Animator + 状态机组件 ——
            _actorNode = new Node("Actor");
            AddNode(_actorNode);
            _actorNode.Transform.SetPosition2D(new Vector2(_posX, sh * 0.5f));

            var sprite = _actorNode.AddComponent<Sprite>();
            sprite.SetTexture(atlas);
            sprite.SourceRectangle = new Rectangle(0, 0, FrameSize, FrameSize);

            _animator = _actorNode.AddComponent<Animator>();
            _animator.AddClip(AnimationClip.CreateFromAtlasGrid("Idle", atlas, FrameSize, FrameSize,
                4, 0.18f, AnimationLoopMode.Loop, offsetX: FrameSize * 0));
            _animator.AddClip(AnimationClip.CreateFromAtlasGrid("Run", atlas, FrameSize, FrameSize,
                4, 0.08f, AnimationLoopMode.Loop, offsetX: FrameSize * 4));
            _animator.AddClip(AnimationClip.CreateFromAtlasGrid("Jump", atlas, FrameSize, FrameSize,
                4, 0.12f, AnimationLoopMode.Once, offsetX: FrameSize * 8));

            _fsm = _actorNode.AddComponent<AnimationStateMachineComponent>();
            _fsm.Machine = BuildStateMachine();

            // —— HUD ——
            var hudNode = new Node("FsmHud");
            AddNode(hudNode);
            hudNode.Transform.SetPosition2D(new Vector2(-sw * 0.5f + 24f, -sh * 0.5f + 24f));
            var font = FontLoader.LoadBuiltinFont(20f);
            font.FontResolutionFactor = 2f;
            _hudText = hudNode.AddComponent<Text>();
            _hudText.Layer = RenderLayer.UI;
            _hudText.Order = 1000;
            _hudText.Font = font;
            _hudText.Color = Color.White;
            _hudText.HorizontalAlignment = TextHorizontalAlignment.Left;
            _hudText.VerticalAlignment = TextVerticalAlignment.Top;
            _hudText.Effects = TextEffects.OutlineAndShadow;

            Console.WriteLine("[StateMachineDemoScene] 状态机演示就绪。A/D=移动(Idle↔Run, 0.25s 淡入淡出)，Space=跳(Trigger→Once→ExitTime 回 Idle)，F8=诊断，Esc=返回。");
        }

        /// <summary>构建状态机资产：Idle/Run/Jump 三状态 + Speed/Jump 两参数。</summary>
        private AnimationStateMachine BuildStateMachine()
        {
            var machine = new AnimationStateMachine { Name = "Locomotion", DefaultState = "Idle" };

            machine.AddParameter(new AnimationParameter("Speed", AnimationParameterType.Float));
            machine.AddParameter(new AnimationParameter("Jump", AnimationParameterType.Trigger));

            machine.AddState(new AnimationState("Idle", "Idle", 1f));
            machine.AddState(new AnimationState("Run", "Run", 1.6f));   // 状态级速率：跑步加速播放同一剪辑
            machine.AddState(new AnimationState("Jump", "Jump", 1f));

            // Idle ↔ Run：由浮点参数驱动，0.25s 淡入淡出
            machine.AddTransition(new AnimationTransition("Idle", "Run", 0.25f)
            {
                Conditions = { new AnimationCondition("Speed", AnimationConditionMode.Greater, 0.1f) },
            });
            machine.AddTransition(new AnimationTransition("Run", "Idle", 0.25f)
            {
                Conditions = { new AnimationCondition("Speed", AnimationConditionMode.Less, 0.1f) },
            });

            // 任意状态 → Jump：一次性触发器，0.1s 快速淡入
            machine.AddTransition(new AnimationTransition("Idle", "Jump", 0.1f)
            {
                FromAnyState = true,
                Conditions = { new AnimationCondition("Jump", AnimationConditionMode.If) },
            });

            // ★「条件满足 AND 触发器触发」的写法（触发器门控）：把触发器和守卫条件放进同一个过渡，
            //   `Logic` 默认 All（全部满足）⇒ 两者都成立才切。例：只有跑起来（Speed > 0.5）时按跳才起跳：
            // machine.AddTransition(new AnimationTransition("Run", "Jump", 0.1f)
            // {
            //     Conditions =
            //     {
            //         new AnimationCondition("Speed", AnimationConditionMode.Greater, 0.5f),   // 守卫
            //         new AnimationCondition("Jump", AnimationConditionMode.If),               // 触发器（事件）
            //     },
            // });
            // ⚠ 判定顺序 = 过渡在列表里的顺序（首个命中即生效）：这条要写在上面那条 FromAnyState 之前，
            //   否则"任意状态 → Jump"会先命中。
            // ★ 触发器**只在过渡真正命中时**才被消费：守卫不满足（比如没跑起来就按跳）不会把输入吃掉，
            //   等守卫满足时仍会生效（等价输入缓冲）；与条件书写顺序无关。

            // Jump → Idle：**动画事件条件**——"前置动画（= Jump 状态剪辑）结束后"自动接回 Idle，0.2s 淡出。
            // ★ 与下面被注释的旧写法对比：旧写法靠 HasExitTime + ExitTime=1 每帧轮询归一化进度
            //   （只对 Once/ClampForever 有效，且"循环一轮"根本表达不出来）；事件条件由引擎在剪辑
            //   播完时置位，条件命中即消费，循环动画也能用 ClipLooped。两种写法都合法，这里演示事件式。
            machine.AddTransition(new AnimationTransition("Jump", "Idle", 0.2f)
            {
                Conditions =
                {
                    AnimationCondition.ForEvent(AnimationEventScope.SourceState,
                        AnimationBuiltinEvent.ClipFinished),
                },
            });
            // 旧写法（等效，保留作对照）：
            // machine.AddTransition(new AnimationTransition("Jump", "Idle", 0.2f)
            // {
            //     HasExitTime = true,
            //     ExitTime = 1f,
            // });

            // Run → Jump 的对照示例：想让"跑步跑满一轮再起跳"可以直接订阅循环事件
            // （前置动画 = Run 的剪辑每完成一轮就置位一次）：
            // machine.AddTransition(new AnimationTransition("Run", "Jump", 0.1f)
            // {
            //     Conditions =
            //     {
            //         AnimationCondition.ForEvent(AnimationEventScope.SourceState,
            //             AnimationBuiltinEvent.ClipLooped),
            //         new AnimationCondition("Jump", AnimationConditionMode.If),
            //     },
            // });

            return machine;
        }

        protected override void Update(GameTime gameTime)
        {
            base.Update(gameTime);
            if (_fsm == null || _actorNode == null) return;

            var kb = Keyboard.GetState();
            float dt = (float)gameTime.ElapsedGameTime.TotalSeconds;

            // —— 输入 → 参数黑板 ——
            bool left = kb.IsKeyDown(Keys.A) || kb.IsKeyDown(Keys.Left);
            bool right = kb.IsKeyDown(Keys.D) || kb.IsKeyDown(Keys.Right);
            _direction = (left ? -1f : 0f) + (right ? 1f : 0f);
            _fsm.SetFloat("Speed", _direction != 0f ? 1f : 0f);

            bool spacePressed = kb.IsKeyDown(Keys.Space) && !_prevKb.IsKeyDown(Keys.Space);
            if (spacePressed) _fsm.SetTrigger("Jump");

            // —— 节点水平移动（Jump 期间也允许惯性滑动）——
            _posX += _direction * 240f * dt;
            int sw = Game.Viewport.Bounds.Width;
            if (_posX > sw + FrameSize) _posX = -FrameSize;
            else if (_posX < -FrameSize) _posX = sw + FrameSize;
            _actorNode.Transform.SetPosition2D(new Vector2(_posX, _actorNode.Transform.GetWorldPosition2D().Y));

            // —— HUD 刷新 ——
            if (_hudText != null)
            {
                string target = _fsm.IsTransitioning ? $" → {_fsm.Instance.TransitionToName} ({_fsm.TransitionWeight:P0})" : "";
                _hudText.Value =
                    $"【动画状态机演示】\n" +
                    $"当前状态：{_fsm.CurrentStateName}{target}\n" +
                    $"Animator 淡入淡出：{(_animator.IsFading ? $"进行中 权重 {_animator.FadeWeight:P0}" : "无")}\n" +
                    $"Speed 参数：{_fsm.Blackboard.GetFloat("Speed"):F1}\n" +
                    $"--------------------------------------------\n" +
                    $"[A/D 或 ←/→] 移动   [Space] 跳(Trigger)\n" +
                    $"[F8] 诊断   [Esc] 返回";
            }

            bool f8 = kb.IsKeyDown(Keys.F8) && !_prevKb.IsKeyDown(Keys.F8);
            if (f8) PrintDiagnostics();

            bool esc = kb.IsKeyDown(Keys.Escape);
            if (esc)
            {
                Game.Scenes.Pop();
                Console.WriteLine($"当前场景：{Game.Scenes.Current}");
            }

            _prevKb = kb;
        }

        /// <summary>程序化生成 12 帧彩色图集（3 组色系 × 4 帧亮度渐变）。</summary>
        private static Texture2D CreateAtlas(GraphicsDevice gd)
        {
            var atlas = new Texture2D(gd, FrameSize * FrameCount, FrameSize);
            var data = new Color[FrameSize * FrameCount * FrameSize];
            for (int f = 0; f < FrameCount; f++)
            {
                (byte r, byte g, byte b) baseColor = (f / 4) switch
                {
                    0 => (70, 130, 230),   // Idle 蓝
                    1 => (80, 210, 110),   // Run 绿
                    _ => (240, 150, 60),   // Jump 橙
                };
                int slot = f % 4;         // 每组内 4 帧亮度渐变，产生可观察的帧变化
                float lum = 0.55f + slot * 0.15f;
                Color c = new Color(
                    (byte)Math.Clamp(baseColor.r * lum, 0, 255),
                    (byte)Math.Clamp(baseColor.g * lum, 0, 255),
                    (byte)Math.Clamp(baseColor.b * lum, 0, 255));

                for (int y = 0; y < FrameSize; y++)
                {
                    for (int x = 0; x < FrameSize; x++)
                    {
                        // 简单边框 + 内部圆形，便于观察旋转/帧切换
                        bool border = x < 3 || y < 3 || x >= FrameSize - 3 || y >= FrameSize - 3;
                        float dx = x - FrameSize * 0.5f;
                        float dy = y - FrameSize * 0.5f;
                        bool circle = dx * dx + dy * dy <= FrameSize * FrameSize * 0.09f;
                        data[y * FrameSize * FrameCount + f * FrameSize + x] = border || circle ? c : Color.Transparent;
                    }
                }
            }
            atlas.SetData(data);
            atlas.Name = "StateMachineDemo.Atlas";
            return atlas;
        }

        private void PrintDiagnostics()
        {
            Console.WriteLine("[StateMachineDemoScene] ── 状态机诊断 ──");
            Console.WriteLine($"  状态：{_fsm.CurrentStateName ?? "(无)"}  过渡：{(_fsm.IsTransitioning ? $"{_fsm.Instance.TransitionToName} 权重 {_fsm.TransitionWeight:F2}" : "无")}");
            Console.WriteLine($"  Animator：剪辑 {_animator.CurrentClipName ?? "(无)"}  播放 {_animator.IsPlaying}  淡入淡出 {_animator.IsFading}");
            Console.WriteLine($"  剪辑库：{string.Join(", ", _animator.Clips.Keys)}");
        }
    }
}
