using Microsoft.Xna.Framework;
using StoneEngine.Components;
using StoneEngine.Core;
using System;

namespace StoneEngine.Audio
{
    /// <summary>
    /// 音频监听器组件。挂载到相机或主角节点上，每帧将世界坐标和朝向推送到 AudioSystem。
    /// 使用 [UniqueComponent] 标记，同一 Node 仅可挂载一个。
    /// 无监听器组件时 AudioSystem 使用默认位置 (0,0)，全局音效不受 3D 影响。
    /// </summary>
    [UniqueComponent]
    public class AudioListener : Component, IUpdatableSettings, IUpdatableDriver
    {
        private int _updateOrder;

        /// <summary>
        /// 是否跟随 Node 的 Transform 世界坐标。默认 true。
        /// 设为 false 则使用手动设置的 Position。
        /// </summary>
        [SceneProperty(Category = "Audio", Label = "跟随节点变换")]
        public bool FollowNodeTransform { get; set; } = true;

        /// <summary>
        /// 手动监听位置（FollowNodeTransform = false 时使用）。
        /// </summary>
        [SceneProperty(Category = "Transform", Label = "手动监听位置")]
        public Vector2 Position { get; set; }

        /// <summary>
        /// 监听器朝向（2D 下即相机朝向）。默认 (1, 0) 朝右。
        /// </summary>
        [SceneProperty(Category = "Transform", Label = "监听器朝向")]
        public Vector2 Forward { get; set; } = Vector2.UnitX;

        // === IUpdatableSettings, IUpdatableDriver ===

        /// <summary>更新顺序（数值越小越先执行），变更触发 <see cref="UpdateOrderChanged"/>。</summary>
        public int UpdateOrder
        {
            get => _updateOrder;
            set
            {
                if (_updateOrder == value) return;
                _updateOrder = value;
                UpdateOrderChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        /// <summary>更新顺序变化时触发。</summary>
        public event EventHandler<EventArgs> UpdateOrderChanged;

        // === 生命周期 ===

        /// <summary>每帧把监听器世界位置与朝向推送到 <see cref="Audio.System"/>（用于 3D 音效定位）。</summary>
        /// <param name="gameTime">当前帧游戏时间。</param>
        void IUpdatableDriver.Update(GameTime gameTime)
        {
            if (!Enabled) return;

            var system = Audio.System;
            if (system == null) return;

            float x, y;
            if (FollowNodeTransform)
            {
                var transform = MountNode?.Transform;
                if (transform != null)
                {
                    var pos = transform.WorldPosition;
                    x = pos.X;
                    y = pos.Y;
                }
                else
                {
                    return;
                }
            }
            else
            {
                x = Position.X;
                y = Position.Y;
            }

            system.SetListener(x, y, Forward.X, Forward.Y);
        }
    }
}
