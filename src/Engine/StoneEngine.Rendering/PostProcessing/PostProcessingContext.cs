using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Nodes;

namespace StoneEngine.Rendering.PostProcessing
{
    /// <summary>
    /// 后处理上下文：渲染器在调用每个效果时传入的"当次执行环境"。
    /// 效果只能通过它访问引擎资源，从而与渲染器实现解耦（效果不需要持有 SpriteBatch / GraphicsDevice）。
    /// </summary>
    public sealed class PostProcessingContext
    {
        /// <summary>引擎实例：效果通过 <c>Game.LoadEffectFromFile(...)</c> 加载自己的着色器。</summary>
        public EngineGame Game { get; }

        /// <summary>图形设备：用于创建中间渲染目标。</summary>
        public GraphicsDevice GraphicsDevice { get; }

        /// <summary>共享 SpriteBatch：全屏 Pass 的绘制载体（顶点着色器由它提供）。</summary>
        public SpriteBatch SpriteBatch { get; }

        /// <summary>本帧时间（供需要动画/时间参数的效果使用）。</summary>
        public GameTime GameTime { get; }

        /// <summary>
        /// 输入纹理：整条后处理链的第一个效果是"已打光场景 RT"，
        /// 其后每个效果的 Source 都是上一个效果的 Destination。
        /// </summary>
        public Texture2D Source { get; }

        /// <summary>输出目标：效果必须把结果写到这里（必非空）。</summary>
        public RenderTarget2D Destination { get; }

        /// <summary>输出目标宽度（像素）。</summary>
        public int Width => Destination.Width;

        /// <summary>输出目标高度（像素）。</summary>
        public int Height => Destination.Height;

        /// <summary>输出目标的整块矩形（全屏 Pass 的目的矩形）。</summary>
        public Rectangle Bounds => new Rectangle(0, 0, Destination.Width, Destination.Height);

        internal PostProcessingContext(
            EngineGame game,
            GraphicsDevice graphicsDevice,
            SpriteBatch spriteBatch,
            GameTime gameTime,
            Texture2D source,
            RenderTarget2D destination)
        {
            Game = game;
            GraphicsDevice = graphicsDevice;
            SpriteBatch = spriteBatch;
            GameTime = gameTime;
            Source = source;
            Destination = destination;
        }
    }
}
