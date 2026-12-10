using Microsoft.Xna.Framework.Input;

namespace StoneEngine
{
    /// <summary>
    /// <b>输入状态「中立化」</b>：窗口失焦 / 被上层窗口遮挡时，把设备状态中的<b>按键类量清零</b>
    /// （鼠标按钮 / 滚轮 / 键盘按键），<b>鼠标位置保留</b>。
    /// <para>
    /// 用途：WindowsDX 的 <c>Mouse.GetState()</c> 基于 <c>GetCursorPos</c> / 全局按键状态查询，
    /// 不区分窗口归属 ⇒ 上层窗口上的点击会被游戏接收（输入穿透）。设备层在采样后应用中立化，
    /// 即可在不改变采样链路的前提下消除穿透，并避免"按住键切窗口"造成的粘键。
    /// </para>
    /// <para>纯函数（便于自检 4.30）；位置保留使 <c>Delta</c> 在两帧均为零、UI 悬停不跳变。</para>
    /// </summary>
    public static class InputNeutralizer
    {
        /// <summary>鼠标中立化：5 个按钮全部 Released、滚轮归零；<b>X/Y 保留</b>。</summary>
        public static MouseState Neutralize(MouseState state) => new MouseState(
            state.X,
            state.Y,
            0,
            ButtonState.Released,
            ButtonState.Released,
            ButtonState.Released,
            ButtonState.Released,
            ButtonState.Released);

        /// <summary>键盘中立化：全部按键视为抬起（<see cref="KeyboardState"/> 默认构造即全 Up）。</summary>
        public static KeyboardState Neutralize(KeyboardState state) => new KeyboardState();
    }
}
