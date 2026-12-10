using System;
using System.Collections.Generic;
using System.Linq;

namespace StoneEngine.Events
{
    /// <summary>
    /// 全局事件总线：实现类型安全的消息发布/订阅（弱耦合通信）。
    /// <list type="bullet">
    /// <item><see cref="Subscribe{T}"/>：按事件类型订阅，返回 <see cref="IDisposable"/> 退订令牌；</item>
    /// <item><see cref="Fire{T}"/>：按事件类型广播给所有订阅者（线程安全、快照遍历）；</item>
    /// <item>非泛型 <see cref="Subscribe(Type, Action{Type})"/> / <see cref="Fire(Type)"/> 供反射/动态场景使用。</item>
    /// </list>
    /// 事件类型需实现 <see cref="IEvent"/> 标记接口。
    /// </summary>
    public static class EventBus
    {
        private static readonly Dictionary<Type, List<Delegate>> _subscriptions = new Dictionary<Type, List<Delegate>>();
        
        /// <summary>订阅指定类型的事件。</summary>
        /// <typeparam name="T">事件类型（<see cref="IEvent"/>）。</typeparam>
        /// <param name="handler">事件处理器。</param>
        /// <returns>退订令牌（Dispose 即退订）。</returns>
        public static IDisposable Subscribe<T>(Action<T> handler) where T : IEvent
        {
            if (handler == null)
            {
                throw new ArgumentNullException(nameof(handler));
            }

            var eventType = typeof(T);
            lock (_subscriptions)
            {
                if (!_subscriptions.ContainsKey(eventType))
                {
                    _subscriptions[eventType] = new List<Delegate>();
                }

                _subscriptions[eventType].Add(handler);
            }

            // 返回一个取消订阅的 token
            return new SubscriptionToken(() => Unsubscribe(eventType, handler));
        }

        /// <summary>按运行时事件类型订阅（处理器携带事件类型参数）。</summary>
        /// <param name="eventType">事件类型。</param>
        /// <param name="handler">事件处理器。</param>
        /// <returns>退订令牌。</returns>
        public static IDisposable Subscribe(Type eventType, Action<Type> handler)
        {
            if (handler == null)
            {
                throw new ArgumentNullException(nameof(handler));
            }

            lock (_subscriptions)
            {
                if (!_subscriptions.ContainsKey(eventType))
                {
                    _subscriptions[eventType] = new List<Delegate>();
                }

                _subscriptions[eventType].Add(handler);
            }

            // 返回一个取消订阅的 token
            return new SubscriptionToken(() => Unsubscribe(eventType, handler));
        }

        /// <summary>退订指定事件类型下的处理器。</summary>
        /// <typeparam name="T">事件类型。</typeparam>
        /// <param name="handler">要移除的处理器。</param>
        public static void Unsubscribe<T>(Delegate handler) where T : IEvent
        {
            lock (_subscriptions)
            {
                var eventType = typeof(T);
                if (_subscriptions.TryGetValue(eventType, out var list))
                {
                    list.Remove(handler);
                    if (list.Count == 0)
                    {
                        _subscriptions.Remove(eventType);
                    }
                }
            }
        }

        /// <summary>按运行时事件类型退订处理器。</summary>
        /// <param name="eventType">事件类型。</param>
        /// <param name="handler">要移除的处理器。</param>
        public static void Unsubscribe(Type eventType, Delegate handler)
        {
            lock (_subscriptions)
            {
                if (_subscriptions.TryGetValue(eventType, out var list))
                {
                    list.Remove(handler);
                    if (list.Count == 0)
                    {
                        _subscriptions.Remove(eventType);
                    }
                }
            }
        }

        /// <summary>发布事件：同步调用该类型全部订阅者（快照遍历，线程安全）。</summary>
        /// <typeparam name="T">事件类型。</typeparam>
        /// <param name="e">事件实例。</param>
        public static void Fire<T>(T e) where T : IEvent
        {
            if (e == null)
            {
                throw new ArgumentNullException(nameof(e));
            }

            var type = typeof(T);
            List<Delegate> handlers;
            lock (_subscriptions)
            {
                if (!_subscriptions.TryGetValue(type, out handlers))
                {
                    return;
                }
                // 制作快照，防止遍历时修改集合
                handlers = handlers.ToList();
            }

            foreach (var handler in handlers)
            {
                (handler as Action<T>)?.Invoke(e);
            }
        }

        /// <summary>按运行时事件类型发布（处理器携带事件类型参数）。</summary>
        /// <param name="e">事件类型实例。</param>
        public static void Fire(Type e)
        {
            if (e == null)
            {
                throw new ArgumentNullException(nameof(e));
            }

            var type = e;
            List<Delegate> handlers;
            lock (_subscriptions)
            {
                if (!_subscriptions.TryGetValue(type, out handlers))
                {
                    return;
                }
                // 制作快照，防止遍历时修改集合
                handlers = handlers.ToList();
            }

            foreach (var handler in handlers)
            {
                (handler as Action<Type>)?.Invoke(e);
            }
        }

        /// <summary>退订令牌：Dispose 时执行一次退订。</summary>
        private class SubscriptionToken : IDisposable
        {
            private readonly Action _unsubscribeAction;

            private bool _disposed;

            public SubscriptionToken(Action unsubscribeAction)
            {
                _unsubscribeAction = unsubscribeAction;
            }

            public void Dispose()
            {
                if (!_disposed)
                {
                    _unsubscribeAction?.Invoke();
                    _disposed = true;
                }
            }
        }
    }
}
