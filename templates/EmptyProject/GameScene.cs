using Microsoft.Xna.Framework;
using StoneEngine;
using StoneEngine.Animation;
using StoneEngine.Nodes;
using StoneEngine.Rendering;
using StoneEngine.Rendering.Sprites;
using StoneEngine.Rendering.Text;

namespace EmptyProject;

/// <summary>
/// 游戏主场景：包含程序化背景、测试文字。
/// 后续在此基础上扩展玩家移动、敌人生成、UI 等功能。
/// </summary>
public sealed class GameScene : Scene
{
    public GameScene(EngineGame game) : base(game)
    {
        
    }

    protected override void InitializeCore()
    {
        base.InitializeCore();

        Game.IsMouseVisible = true;
        // 清屏色归场景所有（Scene.ScreenClearColor）；不设则继承上层场景，最终回退黑色。
        ScreenClearColor = Color.Black;

        int sw = Game.Viewport.Bounds.Width;
        int sh = Game.Viewport.Bounds.Height;

        // 1. 程序化棋盘背景
        var bgNode = new Node("Background");
        this.AddNode(bgNode);
        bgNode.Transform.SetPosition2D(Vector2.Zero);
        var bg = Sprite.CreateCheckerboard(
            sw * 2, sh * 2, tileSize: 64,
            lightColor: new Color(110, 115, 135),
            darkColor: new Color(95, 100, 120));
        bg.Layer = RenderLayer.Background;
        bgNode.AddComponent(bg);

        // 3. 测试文字
        var font = FontLoader.LoadBuiltinFont(24f);
        font.FontResolutionFactor = 3f;
        var textNode = new Node("TestText");
        this.AddNode(textNode);
        var text = textNode.AddComponent<Text>();
        text.Layer = RenderLayer.Foreground;
        text.Font = font;
        text.Value = "EmptyProject";
        text.Color = Color.White;
        text.HorizontalAlignment = TextHorizontalAlignment.Center;
        text.VerticalAlignment = TextVerticalAlignment.Center;
        text.Scale = new Vector2(1.5f, 1.5f);

        // 4. Tween 动画演示
        textNode.TweenScale2D(new Vector2(1.8f, 1.8f), 0.8f, EaseType.SineInOut, loop: TweenLoopMode.Yoyo);
    }
}
