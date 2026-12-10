using Microsoft.Xna.Framework;
using StoneEngine.Components;
using StoneEngine.Rendering.Sprites;
using System;

namespace StoneEngine.Animation
{
    /// <summary>
    /// 预置属性绑定工厂：为引擎常用目标生成 <see cref="ITrackBinding"/>
    /// （Transform 2D 位置/旋转/缩放，Sprite 位置/旋转/缩放/颜色）。
    /// 音频（AudioSource.Volume/Pitch）、Shader 参数（Effect.Parameters[x].SetValue）
    /// 等因所在工程不同不在此内置——用 <see cref="TrackPlayer.AddBinding{T}(Track{T}, Action{T})"/>
    /// 一行委托即可接入任意目标，保持本模块不依赖音频等子模块。
    /// </summary>
    public static class TrackBinders
    {
        // ====== Transform（2D）======

        /// <summary>绑定到 Transform 2D 位置（<see cref="Transform.SetPosition2D(Vector2)"/>）。</summary>
        /// <param name="transform">目标 Transform。</param>
        /// <param name="track">Vector2 位置轨道。</param>
        public static TrackBinding<Vector2> Position2D(Transform transform, Track<Vector2> track)
        {
            return new TrackBinding<Vector2>(track, transform.SetPosition2D);
        }

        /// <summary>绑定到 Transform 2D 旋转（弧度）。</summary>
        /// <param name="transform">目标 Transform。</param>
        /// <param name="track">float 弧度轨道。</param>
        public static TrackBinding<float> Rotation2D(Transform transform, Track<float> track)
        {
            return new TrackBinding<float>(track, transform.SetRotation2D);
        }

        /// <summary>绑定到 Transform 2D 缩放。</summary>
        /// <param name="transform">目标 Transform。</param>
        /// <param name="track">Vector2 缩放轨道。</param>
        public static TrackBinding<Vector2> Scale2D(Transform transform, Track<Vector2> track)
        {
            return new TrackBinding<Vector2>(track, transform.SetScale2D);
        }

        // ====== Sprite ======

        /// <summary>绑定到 Sprite 位置（覆盖 Sprite 自身 Position，不影响 Transform）。</summary>
        /// <param name="sprite">目标 Sprite。</param>
        /// <param name="track">Vector2 位置轨道。</param>
        public static TrackBinding<Vector2> SpritePosition(Sprite sprite, Track<Vector2> track)
        {
            return new TrackBinding<Vector2>(track, v => sprite.Position = v);
        }

        /// <summary>绑定到 Sprite 旋转（弧度）。</summary>
        /// <param name="sprite">目标 Sprite。</param>
        /// <param name="track">float 弧度轨道。</param>
        public static TrackBinding<float> SpriteRotation(Sprite sprite, Track<float> track)
        {
            return new TrackBinding<float>(track, v => sprite.Rotation = v);
        }

        /// <summary>绑定到 Sprite 缩放。</summary>
        /// <param name="sprite">目标 Sprite。</param>
        /// <param name="track">Vector2 缩放轨道。</param>
        public static TrackBinding<Vector2> SpriteScale(Sprite sprite, Track<Vector2> track)
        {
            return new TrackBinding<Vector2>(track, v => sprite.Scale = v);
        }

        /// <summary>绑定到 Sprite 颜色（tint，可做淡入淡出/闪烁/变色）。</summary>
        /// <param name="sprite">目标 Sprite。</param>
        /// <param name="track">Color 颜色轨道。</param>
        public static TrackBinding<Color> Tint(Sprite sprite, Track<Color> track)
        {
            return new TrackBinding<Color>(track, v => sprite.Color = v);
        }
    }
}
