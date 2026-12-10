using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StoneEngine;
using StoneEngine.Nodes;
using StoneEngine.Rendering;
using StoneEngine.Rendering.Text;

namespace GameDemo
{
    /// <summary>
    /// 主场景（根场景，由 SceneManager.Push 作为顶层场景进入）：
    /// ==========================================================
    ///  【常驻内容（切关时不变）】
    ///    · UINode  （UIDesktop + 完整 StoneEngine.GUI 控件：TabControl/主题切换/滚动面板等）
    ///    · HUD 文本（左上显示当前关卡名 / 切关按键提示 / 子场景状态）
    ///  【动态内容（切关时通过 SubScene 替换）】
    ///    · 各关卡 Level1SubScene / Level2SubScene / Level3SubScene
    ///      （玩家 / 地板 / 假人 / 脚本方块，每关配色/假人数不同）
    /// ==========================================================
    /// 交互：
    ///   F4 → 上一关（循环）
    ///   F5 → 下一关（循环）
    ///   F6 → Scenes.Push 叠加 PostProcessingDemoScene（后处理：Color Grading / Bloom 演示）
    ///   F7 → Scenes.Push 叠加 StateMachineDemoScene（动画状态机：Idle/Run/Jump 淡入淡出演示）
    ///   F9 → Scenes.Push 叠加 TriggerDemoScene（触发器/传送门演示）
    ///   F10 → Scenes.Push 叠加 TileMapDemoScene（瓦片地图模块演示）
    ///   F11 → Scenes.Push 叠加 ShadowDemoScene（2D 动态阴影 + 遮挡体演示）
    ///   F2  → Scenes.Push 叠加 SaveLoadDemoScene（存档系统往返验证）
    ///   F1  → Scenes.Push 叠加 CompositeControlDemoScene（组合控件 + NumericUpDown 数值微调输入框）
    ///   O  → 显示/隐藏 TestPanel（UINode 内部实现）
    ///   ESC → 调用 Scene.Freeze() 打开暂停菜单（递归冻结到子场景）
    /// </summary>
    public class MainScene : Scene
    {
        // ---------- 关卡注册表（按顺序循环切换） ----------
        private readonly Func<EngineGame, Scene>[] _levelFactories;
        private int _levelIndex = 0;

        // ---------- 常驻 HUD ----------
        private Node _hudNode;
        private Text _hudText;

        // ---------- 缓存实例（只 new 一次，重复 Push 复用同一实例） ----------
        private TileMapDemoScene _tileMapDemoScene;
        private TriggerDemoScene _triggerDemoScene;
        private ShadowDemoScene _shadowDemoScene;
        private PostProcessingDemoScene _postFXDemoScene;
        private StateMachineDemoScene _stateMachineDemoScene;
        private GUITemplateDemoScene _guiTemplateDemoScene;
        private TilemapChunkStressTestScene _stressTestScene;
        private SaveLoadDemoScene _saveLoadDemoScene;
        private CompositeControlDemoScene _compositeDemoScene;

        // ---------- 按键去重（按下触发一次而非每帧） ----------
        private bool _f4WasDown;
        private bool _f5WasDown;
        private bool _f10WasDown;
        private bool _f9WasDown;
        private bool _f11WasDown;
        private bool _f6WasDown;
        private bool _f7WasDown;
        private bool _f2WasDown;
        private bool _f3WasDown;
        private bool _f12WasDown;
        private bool _f1WasDown;

        public MainScene(EngineGame game) : base(game)
        {
            Name = "主场景（GUI 常驻）";
            // 关卡工厂：延迟实例化，确保每次 SwitchSubScene 都是新实例。
            _levelFactories =
            [
                g => new Level1SubScene(g),
                g => new Level2SubScene(g),
                g => new Level3SubScene(g),
            ];
        }

        protected override void InitializeCore()
        {
            base.InitializeCore();

            Game.IsMouseVisible = true;
            ScreenClearColor = Color.Black;

            int sw = Game.Viewport.Bounds.Width;
            int sh = Game.Viewport.Bounds.Height;

            // ============================================================
            //  [1] 常驻 GUI：UINode（内部挂 UIDesktop 桌面 + UINodeController 控件集）
            //      这棵 GUI 节点在切关时永远不会被销毁，控件状态保持不变。
            // ============================================================
            var ui = new UINode("MainGUI");
            AddNode(ui);

            // ============================================================
            //  [2] 常驻 HUD：左上角显示关卡名 + 按键提示（简单 Text 组件，非 Desktop GUI）
            // ============================================================
            _hudNode = new Node("HudOverlay");
            AddNode(_hudNode);
            // 锚到左上角（屏幕中心为 (0,0)，偏移量为 -sw/2 + margin, -sh/2 + margin）
            _hudNode.Transform.SetPosition2D(new Vector2(-sw * 0.5f + 24f, -sh * 0.5f + 24f));

            var font = FontLoader.LoadBuiltinFont(22f);
            font.FontResolutionFactor = 2f;
            _hudText = _hudNode.AddComponent<Text>();
            _hudText.Layer = RenderLayer.UI;         // 放在 UI 层，不随相机移动
            _hudText.Order = 1000;                   // 在 UIDesktop(Order=0) 之上，保证不被遮挡
            _hudText.Font = font;
            _hudText.Value = "加载中…";
            _hudText.Color = Color.White;
            _hudText.HorizontalAlignment = TextHorizontalAlignment.Left;
            _hudText.VerticalAlignment = TextVerticalAlignment.Top;
            _hudText.Scale = new Vector2(1f, 1f);
            // 使用内置的 TextEffects.OutlineAndShadow 获得阴影+描边的可读性提升
            _hudText.Effects = StoneEngine.Rendering.Text.TextEffects.OutlineAndShadow;

            // ============================================================
            //  [3] 默认加载第一关：作为当前子场景
            // ============================================================
            SwitchToLevel(0);

            // ============================================================
            //  [4] 订阅子场景变更事件（刷新 HUD 关卡信息用）
            // ============================================================
            SubSceneAdded   += (s, e) => RefreshHud();
            SubSceneRemoved += (s, e) => RefreshHud();

            RefreshHud();
            Console.WriteLine($"游戏虚拟分辨率：{Game.VirtualResolution}");
        }

        /// <summary>按索引切换关卡（索引越界自动取模循环）。</summary>
        private void SwitchToLevel(int index)
        {
            if (_levelFactories.Length == 0) return;
            _levelIndex = ((index % _levelFactories.Length) + _levelFactories.Length) % _levelFactories.Length;

            var newLevel = _levelFactories[_levelIndex].Invoke(Game);
            // 调用 Scene.SwitchSubScene：内部先 Exit + Destroy 当前 Active 子场景，
            // 再 AddSubScene(newLevel) → 自动初始化/加载内容 → 同步父场景状态 → 重置鼠标光标为 Arrow。
            SwitchSubScene(newLevel, UnloadPolicy.DestroyImmediately);
        }

        protected override void Update(GameTime gameTime)
        {
            base.Update(gameTime);
            HandleLevelSwitchInput();
        }

        /// <summary>F1 组合控件+数值输入框 / F4 上一关 / F5 下一关 / F6 后处理 / F9 触发器 / F10 瓦片地图 / F11 动态阴影；去重触发（一次按下仅触发一次）。</summary>
        private void HandleLevelSwitchInput()
        {
            var kb = Keyboard.GetState();
            bool f2 = kb.IsKeyDown(Keys.F2);
            bool f3 = kb.IsKeyDown(Keys.F3);
            bool f4 = kb.IsKeyDown(Keys.F4);
            bool f5 = kb.IsKeyDown(Keys.F5);
            bool f6 = kb.IsKeyDown(Keys.F6);
            bool f7 = kb.IsKeyDown(Keys.F7);
            bool f9 = kb.IsKeyDown(Keys.F9);
            bool f10 = kb.IsKeyDown(Keys.F10);
            bool f11 = kb.IsKeyDown(Keys.F11);
            bool f12 = kb.IsKeyDown(Keys.F12);
            bool f1 = kb.IsKeyDown(Keys.F1);
            if (f4 && !_f4WasDown) SwitchToLevel(_levelIndex - 1);
            if (f5 && !_f5WasDown) SwitchToLevel(_levelIndex + 1);
            if (f6 && !_f6WasDown)
            {
                // 后处理（Color Grading / Bloom）演示场景：F6 叠加 Push，ESC 返回。
                _postFXDemoScene ??= new PostProcessingDemoScene(Game);
                Game.Scenes.Push(_postFXDemoScene);
            }
            if (f7 && !_f7WasDown)
            {
                // 动画状态机演示场景：F7 叠加 Push，ESC 返回。
                _stateMachineDemoScene ??= new StateMachineDemoScene(Game);
                Game.Scenes.Push(_stateMachineDemoScene);
            }
            if (f10 && !_f10WasDown)
            {
                // 懒初始化：首次按 F10 才 new，之后复用同一实例。
                // SceneManager.SwitchTo 内部会检查 initialized 标志，已初始化的场景不会重复调用 Initialize。
                _tileMapDemoScene ??= new TileMapDemoScene(Game);
                Game.Scenes.Push(_tileMapDemoScene);
            }
            if (f9 && !_f9WasDown)
            {
                // 触发器（传送门）演示场景：F9 叠加 Push，ESC 返回。
                _triggerDemoScene ??= new TriggerDemoScene(Game);
                Game.Scenes.Push(_triggerDemoScene);
            }
            if (f2 && !_f2WasDown)
            {
                // 存档往返验证场景：F2 叠加 Push，ESC 返回。
                // 场景内：[F8] 存档 / [F10] 打乱 Transform / [F9] 读档并自动比对 / [F11] 拆除骨架。
                _saveLoadDemoScene ??= new SaveLoadDemoScene(Game);
                Game.Scenes.Push(_saveLoadDemoScene);
            }
            if (f11 && !_f11WasDown)
            {
                // 2D 动态阴影演示场景：F11 叠加 Push，ESC 返回。
                _shadowDemoScene ??= new ShadowDemoScene(Game);
                Game.Scenes.Push(_shadowDemoScene);
            }
            if (f3 && !_f3WasDown)
            {
                // 分块流式压力测试场景：F3 叠加 Push，ESC 返回。
                _stressTestScene ??= new TilemapChunkStressTestScene(Game);
                Game.Scenes.Push(_stressTestScene);
            }
            if (f12 && !_f12WasDown)
            {
                // GUI 控件模板图库：F12 叠加 Push，ESC 返回。[T]/[G]/[O] 验证三层主题热切换。
                _guiTemplateDemoScene ??= new GUITemplateDemoScene(Game);
                Game.Scenes.Push(_guiTemplateDemoScene);
            }
            if (f1 && !_f1WasDown)
            {
                // 组合控件演示：F1 叠加 Push，ESC 返回。NumericUpDown 数值微调输入框（可编辑+步进+数值过滤）+ CompositeControl 复用 + 自检。
                _compositeDemoScene ??= new CompositeControlDemoScene(Game);
                Game.Scenes.Push(_compositeDemoScene);
            }

            _f4WasDown = f4;
            _f5WasDown = f5;
            _f10WasDown = f10;
            _f9WasDown = f9;
            _f11WasDown = f11;
            _f6WasDown = f6;
            _f7WasDown = f7;
            _f2WasDown = f2;
            _f3WasDown = f3;
            _f12WasDown = f12;
            _f1WasDown = f1;
        }

        /// <summary>重绘 HUD 文字。</summary>
        private void RefreshHud()
        {
            if (_hudText == null) return;
            var sub = ActiveSubScene;
            string levelName = sub == null ? "(无子场景)" : sub.Name;
            int displayNum = _levelIndex + 1;

            _hudText.Value =
                $"【SubScene 架构示例】\n" +
                $"当前关卡：{displayNum}/{_levelFactories.Length}  {levelName}\n" +
                $"------------------------------------------------\n" +
                $"[F4] 上一关   [F5] 下一关   [F6] 后处理演示(Bloom/调色)   [F9] 触发器演示\n" +
                $"[F7] 状态机演示   [F10] 瓦片地图演示   [F11] 动态阴影演示   [F2] 存档往返验证\n" +
                $"[F3] 分块流式压力测试（8060 万瓦片）   [F12] GUI 控件模板（主题热切换 T/G/O）\n" +
                $"[O] 测试面板   [ESC] 冻结/暂停（递归冻结到子场景）\n" +
                $"子场景数量：{SubScenes.Count}  根场景：{Name}";
        }
    }
}

