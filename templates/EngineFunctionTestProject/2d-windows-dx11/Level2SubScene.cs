using Microsoft.Xna.Framework;
using StoneEngine;
using StoneEngine.Core;
using StoneEngine.Nodes;
using StoneEngine.Rendering;
using StoneEngine.Rendering.Sprites;
using StoneEngine.Rendering.Text;

namespace GameDemo
{
    /// <summary>
    /// 关卡 2 子场景：荒漠绿洲。
    /// 沙橙背景 + 5 根仙人掌（红色方块 + 刺）+ 大号橙红标题。
    /// </summary>
    public class Level2SubScene : Scene
    {
        public Level2SubScene(EngineGame game) : base(game) { }

        protected override void InitializeCore()
        {
            Name = "关卡 2 · 荒漠绿洲";
            base.InitializeCore();

            ScreenClearColor = new Color(190, 125, 50);
            int sw = Game.Viewport.Bounds.Width;

            // —— 大号标题 ——
            var title = new Node("Title");
            AddNode(title);
            title.Transform.SetPosition2D(new Vector2(0, -180));
            var titleText = title.AddComponent<Text>();
            titleText.Layer = RenderLayer.UI;
            var titleFont = FontLoader.LoadBuiltinFont(56f);
            titleFont.FontResolutionFactor = 2f;
            titleText.Font = titleFont;
            titleText.Value = "LEVEL 2\n荒漠绿洲";
            titleText.Color = new Color(255, 100, 60);
            titleText.Effects = TextEffects.OutlineAndShadow;
            titleText.HorizontalAlignment = TextHorizontalAlignment.Center;
            titleText.VerticalAlignment = TextVerticalAlignment.Center;

            // —— 5 根仙人掌 ——
            float spacing = 150f;
            float startX = -(5 - 1) * spacing / 2f;
            for (int i = 0; i < 5; i++)
            {
                float x = startX + i * spacing;

                var body = new Node($"Cactus{i}");
                AddNode(body);
                body.Transform.SetPosition2D(new Vector2(x, 0));
                var bodySprite = Sprite.CreateSolid(40, 120, new Color(200, 60, 40));
                bodySprite.Layer = RenderLayer.Default;
                body.AddComponent(bodySprite);

                var arm = new Node($"Cactus{i}_Arm");
                AddNode(arm);
                arm.Transform.SetPosition2D(new Vector2(x + 35, -20));
                var armSprite = Sprite.CreateSolid(30, 12, new Color(220, 80, 50));
                armSprite.Layer = RenderLayer.Default;
                arm.AddComponent(armSprite);
            }

            // —— 底部信息条 ——
            var info = new Node("Info");
            AddNode(info);
            info.Transform.SetPosition2D(new Vector2(0, 200));
            var infoText = info.AddComponent<Text>();
            infoText.Layer = RenderLayer.UI;
            var infoFont = FontLoader.LoadBuiltinFont(20f);
            infoFont.FontResolutionFactor = 2f;
            infoText.Font = infoFont;
            infoText.Value = "5 根仙人掌 · 沙橙背景 · 这是关卡 2";
            infoText.Color = new Color(255, 200, 120);
            infoText.Effects = TextEffects.OutlineAndShadow;
            infoText.HorizontalAlignment = TextHorizontalAlignment.Center;
            infoText.VerticalAlignment = TextVerticalAlignment.Center;
        }
    }
}
