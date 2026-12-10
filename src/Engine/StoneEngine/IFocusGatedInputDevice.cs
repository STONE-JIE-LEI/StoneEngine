using Microsoft.Xna.Framework;

namespace StoneEngine
{
    /// <summary>
    /// <b>焦点门控输入设备</b>：需要「窗口失焦 / 被上层窗口遮挡时清空按键类量」的设备的可选接口。
    /// <para>
    /// 采用<b>接口隔离</b>而非修改 <c>Core.IInputDevice</c> 契约——避免波及无关设备实现
    /// （如 <c>GamePadDevice</c>：手柄输入与窗口焦点无关）；设备仍保留原
    /// <c>Update(GameTime)</c> 重载（语义 = 放行），旧调用点行为不变。
    /// </para>
    /// </summary>
    internal interface IFocusGatedInputDevice
    {
        /// <summary>带焦点状态的采样：<paramref name="inputFocused"/> 为 false 时按键类量置零。</summary>
        void Update(GameTime gameTime, bool inputFocused);
    }
}
