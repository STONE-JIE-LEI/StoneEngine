using System;
using System.Linq;
using StoneEngine.Animation;
using StoneEngine.Components;
using StoneEngine;
using StoneEngine.Core;
using StoneEngine.Nodes;

namespace StoneEngine.Script.API
{
    /// <summary>
    /// 节点绑定脚本基类。派生此类并通过 <c>Scripts.AttachBehaviour(typeFullName, node)</c>
    /// 或节点上的 <c>ScriptComponent</c>（<c>ScriptTypeFullName</c>）挂到节点上：
    /// 脚本生命周期跟随节点（节点销毁时脚本随之销毁），回调由宿主侧行为桥驱动。
    /// <para>
    /// <b>★ 2026-10-10：歧义包装层已移除。</b><see cref="BoundNode"/> / <see cref="BoundTransform"/> 现在
    /// <b>直接返回引擎真实类型</b>，不再经过 <c>ScriptNode</c>/<c>ScriptTransform</c> 二次包装。
    /// <para>
    /// <b>★ 2026-12-03：属性名统一加 <c>Bound</c> 前缀</b>（<c>BoundNode</c> / <c>BoundTransform</c>）。
    /// 不这么做的代价是<b>属性名与类型名同名</b>：<c>Node</c> 属性一旦存在，脚本里写
    /// <c>Node.AddComponent&lt;T&gt;()</c> 这类类型静态调用就会被解析成实例属性（CS0176/CS1061）；
    /// <c>Scene</c> / <c>Game</c> 同理。用法：<c>BoundNode.Transform.X</c> / <c>GameHost.Services</c> / <c>CurrentScene.Nodes</c>。
    /// </para>
    /// </para>
    /// <para>
    /// <b>为什么删包装层</b>：脚本已具备全量直连能力，包装类只剩三个害处 ——
    /// ① 语义歧义（<c>ScriptNode</c> 与 <c>Node</c> 到底哪个是真的）；
    /// ② <b>引用比较必然失败</b>（包装类每次取回都是新实例，<c>a == b</c> 恒为 false）；
    /// ③ 每次取回都 new 一个对象，热路径上是纯浪费。
    /// </para>
    /// </summary>
    public abstract class ScriptBehaviour : Script
    {
        /// <summary>行为桥（内部；宿主侧组件）。</summary>
        internal ScriptBehaviourBridge? Bridge { get; set; }

        // GameHost / CurrentScene 已下沉到 Script 基类：全局脚本与行为脚本共享同一份实例上下文快照。
        // ★ 不要在这里重复声明同名属性，否则会隐藏基类成员（CS0108）并造成两套语义。
        //   静态全局对象请用 ScriptGlobals.CurrentGame / ScriptGlobals.ActiveScene。

        // ===== 绑定节点（引擎真实类型）=====

        /// <summary>
        /// 当前绑定的<b>引擎节点</b>（未挂载时为 null）。
        /// <para>用法：<c>BoundNode.AddComponent&lt;MyComponent&gt;()</c> / <c>BoundNode.Parent</c> / <c>BoundNode.Children</c>。
        /// 节点销毁时本脚本随之销毁。</para>
        /// <para>★ 命名刻意避开 <c>Node</c>：属性名与类型名相同时，<c>Node.AddComponent</c> 这类"类型静态调用"
        /// 会被解析成实例属性访问而编译失败。</para>
        /// </summary>
        public Node? BoundNode => _context?.Node;

        /// <summary>当前绑定节点的 Transform（未挂载时为 null）。命名避开 <c>Transform</c> 同理。</summary>
        public StoneEngine.Components.Transform? BoundTransform => BoundNode?.Transform;

        /// <summary>把自己从节点上移除（移除后脚本实例被销毁）。</summary>
        public void Detach()
        {
            if (Bridge == null || Bridge.MountNode == null) return;
            var node = Bridge.MountNode;
            node.RemoveComponent(Bridge);
            ((StoneEngine.Core.IEngineDisposable)Bridge).Dispose();
        }

        /// <summary>
        /// 取本节点上第一个指定类型的<b>行为脚本</b>（用于脚本间通信）。
        /// <para>用法：<c>var hud = GetBehaviour&lt;HudController&gt;();</c></para>
        /// </summary>
        /// <typeparam name="T">脚本类型（派生自 <see cref="ScriptBehaviour"/>）。</typeparam>
        public T? GetBehaviour<T>() where T : ScriptBehaviour
        {
            if (BoundNode == null) return null;
            foreach (var comp in BoundNode.Components)
            {
                if (comp is ScriptBehaviourBridge bridge && bridge.Current is T typed) return typed;
            }
            return null;
        }

        /// <summary>
        /// 在本节点上挂一个行为脚本。
        /// <para>用法：<c>AddBehaviour&lt;WeaponController&gt;();</c></para>
        /// </summary>
        /// <typeparam name="T">脚本类型。</typeparam>
        /// <returns>新挂载的脚本实例；失败返回 null。</returns>
        public T? AddBehaviour<T>() where T : ScriptBehaviour, new()
        {
            var host = ScriptHost.Ambient;
            if (host == null || BoundNode == null) return null;
            var instance = new T();
            var bridge = host.CreateBridge(typeof(T), instance);
            BoundNode.Components.Add(bridge);
            return instance;
        }

        /// <summary>移除本节点上指定类型的行为脚本。</summary>
        /// <typeparam name="T">脚本类型。</typeparam>
        /// <returns>移除成功返回 true。</returns>
        public bool RemoveBehaviour<T>() where T : ScriptBehaviour
        {
            if (BoundNode == null) return false;
            foreach (var comp in System.Linq.Enumerable.ToList(BoundNode.Components))
            {
                if (comp is ScriptBehaviourBridge bridge && bridge.Current is T)
                {
                    BoundNode.RemoveComponent(bridge);
                    ((StoneEngine.Core.IEngineDisposable)bridge).Dispose();
                    return true;
                }
            }
            return false;
        }

        // ===== 真实引擎类型便捷访问（组件 / 路径 / 状态机）=====
        // ★ 命名与 Bound* 前缀一致：不用 Node/Transform（属性名与类型名同名会让类型静态调用被解析成实例访问）。

        /// <summary>取本节点上的组件（真实引擎类型；未挂载或未找到返回 null）。</summary>
        /// <typeparam name="T">组件类型。</typeparam>
        public T? Get<T>() where T : class, IComponent => BoundNode?.GetComponent<T>();

        /// <summary>本节点是否挂有该组件。</summary>
        /// <typeparam name="T">组件类型。</typeparam>
        public bool Has<T>() where T : class, IComponent => Get<T>() is T;

        /// <summary>给本节点添加组件（未挂载返回 null）。</summary>
        /// <typeparam name="T">组件类型（需 public 无参构造）。</typeparam>
        /// <returns>新组件实例；失败返回 null。</returns>
        public T? Add<T>() where T : class, IComponent, new() => BoundNode?.AddComponent<T>();

        /// <summary>按相对路径查找后代节点（<c>/</c> 分隔；未挂载返回 null）。</summary>
        /// <param name="path">相对本节点的路径，如 <c>Weapon/Blade</c>。</param>
        public Node? Find(string path) => BoundNode?.FindChild(path);

        /// <summary>本节点的动画状态机组件（未挂载或未挂该组件返回 null）。</summary>
        public AnimationStateMachineComponent? StateMachine
            => BoundNode?.GetComponent<AnimationStateMachineComponent>();

        // ===== 生命周期与调度 =====

        /// <summary>
        /// 在<b>下一帧</b>调用一次 <paramref name="action"/>（引擎侧排队，不受脚本销毁影响）。
        /// <para>用途：销毁前把收尾工作推迟到本帧逻辑跑完，避免遍历中途改结构。</para>
        /// </summary>
        /// <param name="action">要执行的回调。</param>
        public void Defer(Action action)
        {
            if (action == null) return;
            var host = ScriptHost.Ambient;
            if (host == null) return;
            host.Defer(action);
        }

        /// <summary>
        /// 延迟 <paramref name="seconds"/> 秒后在主线程调用一次 <paramref name="action"/>。
        /// <para>与 <see cref="Defer"/> 同一条引擎侧调度链；脚本销毁不会取消已排队的回调（与 Defer 语义一致）。</para>
        /// </summary>
        public void After(float seconds, Action action)
        {
            if (action == null) return;
            var host = ScriptHost.Ambient;
            if (host == null) return;
            host.After(seconds, action);
        }

        // ===== 事件注册与注销 =====

        /// <summary>
        /// 订阅本脚本周期内的脚本事件（<see cref="IEvent"/>）。
        /// <para><b>热重载安全</b>：退订句柄随周期弃置，旧委托不会残留（旧程序集可被GC 回收）。</para>
        /// </summary>
        /// <typeparam name="T">事件类型。</typeparam>
        /// <param name="handler">处理器。</param>
        /// <returns>退订句柄（<see cref="IDisposable.Dispose"/> 即退订）。</returns>
        public IDisposable Subscribe<T>(Action<T> handler) where T : IEvent
        {
            var dispatcher = ScriptHost.Ambient?.CurrentCycle.Events
                ?? throw new InvalidOperationException("脚本宿主未就绪，无法订阅事件。");
            // 携带 owner（脚本实例）：节点销毁时由行为桥整批退订，避免委托跨会话残留。
            return dispatcher.Subscribe(handler, this);
        }

        /// <summary>发布脚本事件（同周期内广播）。</summary>
        /// <typeparam name="T">事件类型。</typeparam>
        /// <param name="e">事件实例。</param>
        public void Fire<T>(T e) where T : IEvent
        {
            ScriptHost.Ambient?.CurrentCycle.Events.Fire(e);
        }

        /// <summary>
        /// 退订（等价于 <c>Subscribe</c> 返回句柄的 <see cref="IDisposable.Dispose"/>，
        /// 但读起来语义更直白）。
        /// </summary>
        /// <param name="subscription"><c>Subscribe</c> 返回的句柄。</param>
        public static void Unsubscribe(IDisposable? subscription) => subscription?.Dispose();
    }
}