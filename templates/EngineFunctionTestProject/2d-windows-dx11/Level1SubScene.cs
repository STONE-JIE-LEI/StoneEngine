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
    /// 关卡 1 子场景：森林入口。
    /// 深绿背景 + 3 棵树（绿色方块 + 棕色树干）+ 大号绿色标题。
    /// </summary>
    public class Level1SubScene : Scene
    {
        public Level1SubScene(EngineGame game) : base(game) { }

        protected override void InitializeCore()
        {
            Name = "关卡 1 · 森林入口";
            base.InitializeCore();

            ScreenClearColor = new Color(25, 60, 40);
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
            titleText.Value = "LEVEL 1\n森林入口";
            titleText.Color = new Color(120, 230, 130);
            titleText.Effects = TextEffects.OutlineAndShadow;
            titleText.HorizontalAlignment = TextHorizontalAlignment.Center;
            titleText.VerticalAlignment = TextVerticalAlignment.Center;

            // —— 3 棵树 ——
            float spacing = 220f;
            float startX = -(3 - 1) * spacing / 2f;
            for (int i = 0; i < 3; i++)
            {
                float x = startX + i * spacing;

                var crown = new Node($"Tree{i}_Crown");
                AddNode(crown);
                crown.Transform.SetPosition2D(new Vector2(x, 0));
                var crownSprite = Sprite.CreateSolid(90, 110, new Color(35, 135, 55));
                crownSprite.Layer = RenderLayer.Default;
                crown.AddComponent(crownSprite);

                var trunk = new Node($"Tree{i}_Trunk");
                AddNode(trunk);
                trunk.Transform.SetPosition2D(new Vector2(x, 80));
                var trunkSprite = Sprite.CreateSolid(24, 50, new Color(110, 75, 40));
                trunkSprite.Layer = RenderLayer.Default;
                trunk.AddComponent(trunkSprite);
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
            infoText.Value = "3 棵树 · 深绿背景 · 这是关卡 1";
            infoText.Color = new Color(180, 255, 190);
            infoText.Effects = TextEffects.OutlineAndShadow;
            infoText.HorizontalAlignment = TextHorizontalAlignment.Center;
            infoText.VerticalAlignment = TextVerticalAlignment.Center;
        }
    }
}
