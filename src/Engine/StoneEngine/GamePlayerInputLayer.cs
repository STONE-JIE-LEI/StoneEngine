using StoneEngine.Core;

namespace StoneEngine
{
    /// <summary>
    /// 游戏玩家输入层（Name = "GamePlayer"，Priority 300，最低优先级，最后处理）。
    ///
    /// 游戏逻辑应通过此层的过滤版查询方法获取输入：
    /// - <see cref="GetKeyDown(Keys)"/> / <see cref="GetKey(Keys)"/> — 键盘（被 UI 消费则返回 false）
    /// - <see cref="GetMouseButtonDown(MouseButton)"/> — 鼠标按钮（被 UI 消费则返回 false）
    /// - <see cref="GetAxis(string)"/> — 动作轴（被 UI 消费或键盘全消费则返回 0）
    ///
    /// ProcessInput 默认空实现：游戏玩家层不主动消费输入，
    /// 它是输入链的最后一站，通过过滤版查询方法被动获取未消费的输入。
    /// </summary>
    public class GamePlayerInputLayer : InputLayer
    {
        public GamePlayerInputLayer() : base("GamePlayer", 300) { }

        protected override void OnProcessInput(in InputSnapshot snapshot, IConsumedInput consumed)
        {
            // 游戏玩家层不主动消费输入。它是输入链的最后一站。
            // 游戏逻辑在场景组件的 Update 中通过 GetKeyDown/GetAxis 等方法查询过滤后的输入，
            // 或直接订阅本层的 MouseDown / KeyDown 等事件。
        }
    }
}
