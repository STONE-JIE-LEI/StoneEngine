using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StoneEngine;
using StoneEngine.Nodes;
using StoneEngine.Physics;
using StoneEngine.Rendering;
using StoneEngine.Rendering.Sprites;
using StoneEngine.Rendering.Text;
using StoneEngine.Triggers;
using AetherBodyType = nkast.Aether.Physics2D.Dynamics.BodyType;

namespace GameDemo
{
    /// <summary>
    /// 触发器（Trigger）系统演示场景：演示「方式 1：触发器 + 刚体 vs 普通碰撞体」。
    ///
    /// 典型用例——「玩家走进传送门触发事件」：
    ///   · 传送门节点挂 <see cref="Trigger"/> + <see cref="RigidBody2D"/>（静态刚体，碰撞体 120×120），
    ///     勾选 <see cref="Trigger.DetectColliders"/>；
    ///   · 玩家节点挂 <see cref="RigidBody2D"/>（运动学刚体，碰撞体 40×40）+ <see cref="TriggerTarget"/>，
    ///     <b>不挂 Trigger</b> ⇒ 属于「普通碰撞体」目标；
    ///   · <see cref="TriggerSystem"/>（已在 Demo.OnInitialize 注册到 Components）在固定步用双方
    ///     RigidBody 碰撞体做相交判定，产生 Enter / Stay / Exit 事件；场景订阅后输出到 HUD 与控制台。
    ///
    /// 操作：WASD 或方向键移动玩家方块；碰撞体进入传送门碰撞体即触发 Enter/Exit。
    /// </summary>
    public sealed class TriggerDemoScene : Scene
    {
        private Node _player = null!;
        private Node _portal = null!;
        private Node _hudNode = null!;
        private Text _hudText = null!;
        private Trigger _portalTrigger = null!;

        private float _playerSpeed = 320f; // 像素/秒

        public TriggerDemoScene(EngineGame game) : base(game)
        {
            Name = "触发器演示（传送门）";
        }

        protected override void InitializeCore()
        {
            base.InitializeCore();
            Game.IsMouseVisible = true;
            ScreenClearColor = new Color(20, 24, 38);

            int sw = Game.Viewport.Bounds.Width;
            int sh = Game.Viewport.Bounds.Height;

            // ---------- 传送门：触发器 + 静态刚体（方式 1 的检测方）----------
            _portal = new Node("Portal");
            AddNode(_portal);
            _portal.Transform.SetPosition2D(Vector2.Zero); // 屏幕中心
            var portalSprite = Sprite.CreateSolid(160, 160, new Color(80, 200, 220, 160));
            portalSprite.Layer = RenderLayer.Default;
            _portal.AddComponent(portalSprite);
            // 碰撞体取可视方块的 120x120 核心区，与触发器判定形状一致
            _portal.AddComponent(new RigidBody2D
            {
                BodyType = AetherBodyType.Static,
                ColliderShape = ColliderShapeType.Box,
                BoxSize = new Vector2(120f, 120f),
                Offset = Vector2.Zero,
            });
            _portalTrigger = new Trigger(new RectangleTriggerShape(Vector2.Zero, 120f, 120f))
            {
                Layer = TriggerLayer.Zone,                 // 触发器自身语义层（传送门）
                TargetMask = TriggerLayer.Player,          // 只接受 Player 层目标（玩家）
                DetectColliders = true,                    // 方式 1：检测普通碰撞体
            };
            _portal.AddComponent(_portalTrigger);
            var portalLabel = _portal.AddComponent<Text>();
            portalLabel.Value = "传送门";
            portalLabel.Font = FontLoader.LoadBuiltinFont(20f);
            portalLabel.Color = Color.White;
            portalLabel.HorizontalAlignment = TextHorizontalAlignment.Center;
            portalLabel.VerticalAlignment = TextVerticalAlignment.Center;

            // ---------- 玩家：普通碰撞体（刚体 + TriggerTarget，不挂 Trigger）----------
            _player = new Node("Player");
            AddNode(_player);
            _player.Transform.SetPosition2D(new Vector2(-sw * 0.35f, 0f));
            var playerSprite = Sprite.CreateSolid(40, 40, new Color(240, 120, 90));
            playerSprite.Layer = RenderLayer.Default;
            _player.AddComponent(playerSprite);
            _player.AddComponent(new RigidBody2D
            {
                BodyType = AetherBodyType.Kinematic,             // 位置由脚本/Transform 驱动
                ColliderShape = ColliderShapeType.Box,
                BoxSize = new Vector2(40f, 40f),
                Offset = Vector2.Zero,
            });
            _player.AddComponent(new TriggerTarget { Layer = TriggerLayer.Player });
            var playerLabel = _player.AddComponent<Text>();
            playerLabel.Value = "P";
            playerLabel.Font = FontLoader.LoadBuiltinFont(22f);
            playerLabel.Color = Color.White;
            playerLabel.HorizontalAlignment = TextHorizontalAlignment.Center;
            playerLabel.VerticalAlignment = TextVerticalAlignment.Center;

            // ---------- HUD：显示触发状态 ----------
            _hudNode = new Node("TriggerHud");
            AddNode(_hudNode);
            _hudNode.Transform.SetPosition2D(new Vector2(-sw * 0.5f + 24f, -sh * 0.5f + 24f));
            _hudText = _hudNode.AddComponent<Text>();
            _hudText.Layer = RenderLayer.UI;
            _hudText.Order = 1000;
            _hudText.Font = FontLoader.LoadBuiltinFont(22f);
            _hudText.Color = Color.White;
            _hudText.HorizontalAlignment = TextHorizontalAlignment.Left;
            _hudText.VerticalAlignment = TextVerticalAlignment.Top;
            _hudText.Effects = TextEffects.OutlineAndShadow;
            RefreshHud(false);

            // ---------- 订阅触发器事件（C# 侧，游戏逻辑）----------
            _portalTrigger.OnEnter += OnPortalEnter;
            _portalTrigger.OnExit += OnPortalExit;
        }

        private void OnPortalEnter(TriggerEventArgs e)
        {
            Console.WriteLine($"[触发器] 玩家 '{e.Other?.Name}' 进入传送门！相位={e.Phase} 接触点={e.ContactPoint}");
            RefreshHud(true);
        }

        private void OnPortalExit(TriggerEventArgs e)
        {
            Console.WriteLine($"[触发器] 玩家 '{e.Other?.Name}' 离开传送门。相位={e.Phase}");
            RefreshHud(false);
        }

        private void RefreshHud(bool inside)
        {
            if (_hudText == null) return;
            _hudText.Value =
                $"【触发器演示 · 方式1：触发器+刚体 vs 普通碰撞体】\n" +
                $"传送门状态：{(inside ? "★ 玩家已进入区域 ★" : "（区域外）")}\n" +
                $"------------------------------------------------\n" +
                $"[WASD / 方向键] 移动玩家方块\n" +
                $"[ESC] 返回（冻结父场景并打开暂停菜单）";
        }

        protected override void Update(GameTime gameTime)
        {
            base.Update(gameTime);

            // 玩家自由移动（Kinematic 刚体：Transform 是位置真相源，物理只做同步）
            var kb = Keyboard.GetState();
            Vector2 move = Vector2.Zero;
            if (kb.IsKeyDown(Keys.A) || kb.IsKeyDown(Keys.Left)) move.X -= 1f;
            if (kb.IsKeyDown(Keys.D) || kb.IsKeyDown(Keys.Right)) move.X += 1f;
            if (kb.IsKeyDown(Keys.W) || kb.IsKeyDown(Keys.Up)) move.Y -= 1f;
            if (kb.IsKeyDown(Keys.S) || kb.IsKeyDown(Keys.Down)) move.Y += 1f;
            if (move != Vector2.Zero)
            {
                move.Normalize();
                float dt = (float)gameTime.ElapsedGameTime.TotalSeconds;
                _player.Transform.AddPosition2D(move * _playerSpeed * dt);
            }
        }
    }
}
