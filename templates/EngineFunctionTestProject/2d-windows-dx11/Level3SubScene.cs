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
    /// 关卡 3 子场景：午夜雪原。
    /// 深蓝背景 + 6 朵雪花（白色十字形方块）+ 大号白色标题。
    /// </summary>
    public class Level3SubScene : Scene
    {
        public Level3SubScene(EngineGame game) : base(game) { }

        protected override void InitializeCore()
        {
            Name = "关卡 3 · 午夜雪原";
            base.InitializeCore();

            ScreenClearColor = new Color(35, 55, 110);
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
            titleText.Value = "LEVEL 3\n午夜雪原";
            titleText.Color = new Color(220, 240, 255);
            titleText.Effects = TextEffects.OutlineAndShadow;
            titleText.HorizontalAlignment = TextHorizontalAlignment.Center;
            titleText.VerticalAlignment = TextVerticalAlignment.Center;

            // —— 6 朵雪花（十字形：横条 + 竖条）——
            float spacing = 130f;
            float startX = -(6 - 1) * spacing / 2f;
            for (int i = 0; i < 6; i++)
            {
                float x = startX + i * spacing;

                var h = new Node($"Snow{i}_H");
                AddNode(h);
                h.Transform.SetPosition2D(new Vector2(x, 0));
                var hSprite = Sprite.CreateSolid(40, 8, new Color(230, 245, 255));
                hSprite.Layer = RenderLayer.Default;
                h.AddComponent(hSprite);

                var v = new Node($"Snow{i}_V");
                AddNode(v);
                v.Transform.SetPosition2D(new Vector2(x, 0));
                var vSprite = Sprite.CreateSolid(8, 40, new Color(230, 245, 255));
                vSprite.Layer = RenderLayer.Default;
                v.AddComponent(vSprite);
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
            infoText.Value = "6 朵雪花 · 深蓝背景 · 这是关卡 3";
            infoText.Color = new Color(200, 220, 255);
            infoText.Effects = TextEffects.OutlineAndShadow;
            infoText.HorizontalAlignment = TextHorizontalAlignment.Center;
            infoText.VerticalAlignment = TextVerticalAlignment.Center;
        }
    }
}
