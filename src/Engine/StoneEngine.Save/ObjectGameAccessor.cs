using StoneEngine.Core;
using System;

namespace StoneEngine.Save
{
    /// <summary>
    /// 宿主访问抽象：把存档系统与具体 <c>EngineGame</c> 解耦，便于测试与非 MonoGame 宿主复用。
    /// </summary>
    public sealed class ObjectGameAccessor
    {
        private readonly Func<Scene?> _getActiveScene;
        private readonly Func<object?> _getGraphicsDevice;

        /// <summary>构造访问器。</summary>
        /// <param name="getActiveScene">获取当前活动场景。</param>
        /// <param name="getGraphicsDevice">获取图形设备（缩略图用；可为 null）。</param>
        public ObjectGameAccessor(Func<Scene?> getActiveScene, Func<object?>? getGraphicsDevice = null)
        {
            _getActiveScene = getActiveScene;
            _getGraphicsDevice = getGraphicsDevice ?? (() => null);
        }

        /// <summary>获取当前活动场景。</summary>
        public Scene? GetActiveScene() => _getActiveScene();

        /// <summary>获取图形设备（object，实际为 GraphicsDevice；可能为 null）。</summary>
        public object? GetGraphicsDevice() => _getGraphicsDevice();
    }
}
