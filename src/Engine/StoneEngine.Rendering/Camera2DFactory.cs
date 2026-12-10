using StoneEngine.Core;

namespace StoneEngine.Rendering
{
    /// <summary>
    /// 相机工厂实现：创建 <see cref="Camera2D"/> 实例。
    /// 由引擎通过 <see cref="ICameraFactory"/> 解析，为场景生成主相机。
    /// </summary>
    public class Camera2DFactory : ICameraFactory
    {
        /// <summary>创建一个 <see cref="Camera2D"/>。</summary>
        /// <returns>新相机。</returns>
        public object CreateCamera() => new Camera2D();
    }
}
