using Microsoft.Xna.Framework;
using StoneEngine.Nodes;
using System;

namespace StoneEngine.Animation
{
    /// <summary>轨道系统节点扩展：获取/创建播放器与快捷绑定。</summary>
    public static class TrackExtensions
    {
        /// <summary>获取或创建节点上的唯一 <see cref="TrackPlayer"/>（沿用 TweenComponent 的 GetOrAdd 惯例）。</summary>
        /// <param name="node">目标节点。</param>
        public static TrackPlayer GetOrAddTrackPlayer(this Node node)
        {
            if (node == null) throw new ArgumentNullException(nameof(node));
            var player = node.GetComponent<TrackPlayer>();
            if (player == null) player = node.AddComponent<TrackPlayer>();
            return player;
        }

        /// <summary>快捷：把 Vector2 轨道绑定到节点 Transform 的 2D 位置。</summary>
        /// <param name="player">播放器。</param>
        /// <param name="track">位置轨道。</param>
        /// <returns>创建的绑定。</returns>
        public static TrackBinding<Vector2> BindPosition2D(this TrackPlayer player, Track<Vector2> track)
        {
            var binding = TrackBinders.Position2D(player.MountNode!.Transform, track);
            player.AddBinding(binding);
            return binding;
        }

        /// <summary>快捷：把 float 轨道绑定到节点 Transform 的 2D 旋转（弧度）。</summary>
        /// <param name="player">播放器。</param>
        /// <param name="track">旋转轨道。</param>
        /// <returns>创建的绑定。</returns>
        public static TrackBinding<float> BindRotation2D(this TrackPlayer player, Track<float> track)
        {
            var binding = TrackBinders.Rotation2D(player.MountNode!.Transform, track);
            player.AddBinding(binding);
            return binding;
        }

        /// <summary>快捷：把 Vector2 轨道绑定到节点 Transform 的 2D 缩放。</summary>
        /// <param name="player">播放器。</param>
        /// <param name="track">缩放轨道。</param>
        /// <returns>创建的绑定。</returns>
        public static TrackBinding<Vector2> BindScale2D(this TrackPlayer player, Track<Vector2> track)
        {
            var binding = TrackBinders.Scale2D(player.MountNode!.Transform, track);
            player.AddBinding(binding);
            return binding;
        }
    }
}
