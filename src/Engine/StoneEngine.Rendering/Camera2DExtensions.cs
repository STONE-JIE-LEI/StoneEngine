using Microsoft.Xna.Framework;
using StoneEngine.Core;

namespace StoneEngine.Rendering
{
    /// <summary>
    /// 相机相关的输入便捷扩展：消除"手写屏幕→世界坐标转换"的样板与错配风险。
    /// <para>
    /// 典型痛点（见 <c>MouseMovementControl</c>）：
    /// <c>_camera.ScreenToWorld(inputLayer.MousePosition.ToVector2())</c> 每次都要手写，
    /// 且一旦忘记 <c>ToVector2()</c> 或误用 <c>WorldToScreen</c> 便静默错位。
    /// 本扩展把它收敛为一行：<c>camera.GetMouseWorldPosition(inputLayer)</c>。
    /// </para>
    /// </summary>
    public static class Camera2DExtensions
    {
        /// <summary>
        /// 将输入层当前的屏幕鼠标坐标转换为该相机视角下的世界坐标。
        /// </summary>
        /// <param name="camera">目标相机（可为 null，返回 Zero）。</param>
        /// <param name="layer">输入层（提供当前屏幕鼠标位置；可为 null，返回 Zero）。</param>
        /// <returns>世界坐标；任一参数为 null 时返回 <see cref="Vector2.Zero"/>。</returns>
        public static Vector2 GetMouseWorldPosition(this Camera2D? camera, InputLayer? layer)
        {
            if (camera == null || layer == null) return Vector2.Zero;
            return camera.ScreenToWorld(layer.MousePosition.ToVector2());
        }
    }
}
