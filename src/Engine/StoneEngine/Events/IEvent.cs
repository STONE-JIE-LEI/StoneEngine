using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace StoneEngine.Events
{
    /// <summary>
    /// 事件总线消息契约（标记接口）。事件类型实现本接口后即可通过
    /// <see cref="EventBus.Subscribe{T}"/> 订阅、<see cref="EventBus.Fire{T}"/> 发布，
    /// 实现模块间/场景间的解耦通信。
    /// </summary>
    public interface IEvent
    {

    }
}
