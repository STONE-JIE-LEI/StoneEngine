using Microsoft.Xna.Framework.Input;
using StoneEngine.Core;

namespace StoneEngine
{
    /// <summary>
    /// 调试控制台输入层（Priority 100，最高优先级）。
    /// 默认空实现：不消费任何输入。用户可继承此类并重写 OnProcessInput
    /// 来实现调试控制台的输入消费逻辑（如按 ~ 键打开控制台后消费所有键盘输入）。
    /// </summary>
    public class DebugConsoleInputLayer : InputLayer
    {
        public DebugConsoleInputLayer() : base("DebugConsole", 100) { }

        protected override void OnProcessInput(in InputSnapshot snapshot, IConsumedInput consumed)
        {
            // 默认空实现：调试控制台未激活时不消费任何输入。
            // 用户可继承并重写：
            //   if (IsConsoleOpen)
            //   {
            //       consumed.ConsumeAllKeyboard();
            //       consumed.Consume("Horizontal");
            //       consumed.Consume("Vertical");
            //   }
        }
    }
}
