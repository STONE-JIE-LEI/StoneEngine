using Microsoft.Xna.Framework;

namespace StoneEngine
{
    /// <summary>
    /// <see cref="GameTime"/> 的便捷扩展：以秒为单位的帧间隔与累计时间。
    /// </summary>
    public static class GameTimeExpansion
    {
        /// <summary>本帧间隔（秒）= <see cref="GameTime.ElapsedGameTime"/> 的秒数。</summary>
        /// <param name="gameTime">游戏时间。</param>
        /// <returns>帧间隔（秒）。</returns>
        public static float GetDeltaTime(this GameTime gameTime)
        {
            return (float)gameTime.ElapsedGameTime.TotalSeconds;
        }

        /// <summary>累计运行时间（秒）= <see cref="GameTime.TotalGameTime"/> 的秒数。</summary>
        /// <param name="gameTime">游戏时间。</param>
        /// <returns>累计秒数。</returns>
        public static float GetTotalTime(this GameTime gameTime)
        {
            return (float)gameTime.TotalGameTime.TotalSeconds;
        }
    }
}
