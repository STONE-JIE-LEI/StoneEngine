using System;
using System.Collections.Generic;
using System.Linq;
using StoneEngine.Script;

namespace StoneEngine.Script.API
{
    /// <summary>
    /// 脚本事件基接口（镜像）。脚本自定义事件类型实现此接口即可经
    /// <see cref="ScriptEventDispatcher"/> 订阅 / 发布。
    /// </summary>
    public interface IEvent
    {
    }

    /// <summary>
    /// 脚本事件分发器。**周期内实例化**：每个脚本周期（一次编译加载）一个实例，
    /// 热重载时整体弃置——旧周期脚本注册的委托随之全部释放，不残留对旧程序集的引用，
    /// 从而保证旧 AssemblyLoadContext 可被 GC 完整卸载。
    /// 脚本不得使用引擎静态 EventBus 订阅（会造成卸载泄漏）。
    /// <para>
    /// ★ 订阅可携带 <b>owner</b>（脚本实例）。脚本节点销毁时由行为桥调用
    /// <see cref="RemoveByOwner"/> 摘掉该实例的全部委托：
    /// 周期只在热重载时弃置，节点销毁不退订会让委托跨会话残留，
    /// 下一次 <see cref="Fire{T}"/> 就打到已销毁的脚本上（幽灵回调）。
    /// </para>
    /// </summary>
    public sealed class ScriptEventDispatcher
    {
        private readonly Dictionary<Type, List<(Delegate Handler, object? Owner)>> _subscriptions =
            new Dictionary<Type, List<(Delegate Handler, object? Owner)>>();

        /// <summary>订阅事件。</summary>
        /// <typeparam name="T">事件类型（实现 <see cref="IEvent"/>）。</typeparam>
        /// <param name="handler">处理器。</param>
        /// <param name="owner">委托归属者（脚本实例）；提供后可在销毁时经 <see cref="RemoveByOwner"/> 整批退订。</param>
        /// <returns>退订句柄（Dispose 即退订）。</returns>
        public IDisposable Subscribe<T>(Action<T> handler, object? owner = null) where T : IEvent
        {
            if (handler == null) throw new ArgumentNullException(nameof(handler));
            var type = typeof(T);
            if (!_subscriptions.TryGetValue(type, out var list))
            {
                list = new List<(Delegate Handler, object? Owner)>();
                _subscriptions[type] = list;
            }
            list.Add((handler, owner));
            return new Unsubscriber(this, type, handler);
        }

        /// <summary>
        /// 摘掉某个 owner 注册的全部订阅，返回移除数量。
        /// <para>节点销毁 / 会话结束时由宿主调用，避免委托跨会话残留。</para>
        /// </summary>
        public int RemoveByOwner(object? owner)
        {
            if (owner == null) return 0;
            int removed = 0;
            foreach (Type type in _subscriptions.Keys.ToList())
            {
                List<(Delegate Handler, object? Owner)> list = _subscriptions[type];
                removed += list.RemoveAll(entry => ReferenceEquals(entry.Owner, owner));
                if (list.Count == 0) _subscriptions.Remove(type);
            }
            return removed;
        }

        /// <summary>发布事件（同步回调所有订阅者；单个订阅者异常不影响其它订阅者）。</summary>
        /// <typeparam name="T">事件类型。</typeparam>
        /// <param name="e">事件实例。</param>
        public void Fire<T>(T e) where T : IEvent
        {
            if (!_subscriptions.TryGetValue(typeof(T), out var list)) return;
            var snapshot = list.ToArray(); // 快照：允许订阅者回调中退订 / 订阅
            foreach (var entry in snapshot)
            {
                try
                {
                    ((Action<T>)entry.Handler)(e);
                }
                catch (Exception ex)
                {
                    ScriptDiagnosticsCollector.Error($"事件回调 {typeof(T).Name} 异常", ex);
                }
            }
        }

        /// <summary>当前订阅总数（诊断 / 会话边界自检用）。</summary>
        public int SubscriptionCount => _subscriptions.Values.Sum(list => list.Count);

        /// <summary>整体弃置所有订阅（热重载时由宿主调用）。</summary>
        public void DisposeAll() => _subscriptions.Clear();

        private void Unsubscribe(Type type, Delegate handler)
        {
            if (_subscriptions.TryGetValue(type, out var list))
            {
                list.RemoveAll(entry => ReferenceEquals(entry.Handler, handler));
                if (list.Count == 0) _subscriptions.Remove(type);
            }
        }

        private sealed class Unsubscriber : IDisposable
        {
            private readonly ScriptEventDispatcher _owner;
            private readonly Type _type;
            private readonly Delegate _handler;
            private bool _disposed;

            public Unsubscriber(ScriptEventDispatcher owner, Type type, Delegate handler)
            {
                _owner = owner;
                _type = type;
                _handler = handler;
            }

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                _owner.Unsubscribe(_type, _handler);
            }
        }
    }
}
