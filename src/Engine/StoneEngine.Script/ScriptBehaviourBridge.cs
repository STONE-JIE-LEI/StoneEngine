using System;
using System.Collections.Generic;
using System.Reflection;
using Microsoft.Xna.Framework;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Script.API;

namespace StoneEngine.Script
{
    /// <summary>
    /// 行为脚本桥（内部）：宿主侧真实组件，把 <see cref="ScriptBehaviour"/> 实例接入引擎组件生命周期。
    /// 作为 <see cref="UpdateableComponent"/> 挂在目标节点上，由节点树驱动 Update / FixedUpdate，
    /// 桥把每帧回调转发给脚本实例。热重载时桥保活（节点不重建），仅替换脚本实例。
    /// </summary>
    internal sealed class ScriptBehaviourBridge : UpdateableComponent, StoneEngine.Core.IUniversalComponent
    {
        private ScriptHost? _host;
        private IDictionary<string, object?>? _carryState;

        /// <summary>当前脚本实例（热重载时置 null 并重建）。</summary>
        public ScriptBehaviour? Current { get; private set; }

        /// <summary>脚本类型全名（重建时的查找键）。</summary>
        public string? ScriptTypeFullName { get; private set; }

        /// <summary>配置桥（挂载前调用）。</summary>
        public void Configure(ScriptHost host, string scriptTypeFullName, ScriptBehaviour instance)
        {
            _host = host;
            ScriptTypeFullName = scriptTypeFullName;
            Current = instance;
            instance.Bridge = this;
        }

        /// <summary>挂载完成后的初始化：创建节点包装与脚本上下文，触发 OnCreate / OnAfterReload。</summary>
        protected override void InitializeCore()
        {
            base.InitializeCore();
            if (_host == null || Current == null || MountNode == null) return;
            WireUp();
        }

        /// <summary>每帧转发到脚本 OnUpdate。</summary>
        protected override void UpdateCore(GameTime gameTime)
        {
            // 前置自检（对齐工程规范：All IUpdateable components must include precondition checks ——
            // Enabled、依赖关系、初始化状态、以及【场景冻结状态】）。
            // 节点挂载的行为脚本【必须】受所在场景 IsFreeze 约束（全局脚本由 ScriptHost 驱动，不受影响）。
            if (MountNode?.OwnerScene?.IsFreeze == true)
            {
                return;
            }
            if (Current == null || !Current.Enabled) return;
            var instance = Current;
            var typeName = instance.GetType().Name;
            try
            {
                // ★ 压脚本回调深度：脚本在此回调内主动调用底层成员会被 ScriptBoundaryGuard 检出
                ScriptBoundaryGuard.EnterScriptCall();
                try
                {
                    instance.OnUpdate((float)gameTime.ElapsedGameTime.TotalSeconds);
                }
                finally
                {
                    ScriptBoundaryGuard.ExitScriptCall();
                }
            }
            catch (Exception ex)
            {
                ScriptDiagnosticsCollector.Error(typeName, ex);
            }
        }

        /// <summary>固定步长转发到脚本 OnFixedUpdate。</summary>
        protected override void FixedUpdateCore(GameTime gameTime)
        {
            // 前置自检：场景冻结时跳过 OnFixedUpdate 转发（与 Update 保持一致）
            if (MountNode?.OwnerScene?.IsFreeze == true)
            {
                return;
            }
            if (Current == null || !Current.Enabled) return;
            var instance = Current;
            var typeName = instance.GetType().Name;
            try
            {
                // ★ 同上：压深度（与 Update 必须成对，漏一个则该钩子的越界检测失效）
                ScriptBoundaryGuard.EnterScriptCall();
                try
                {
                    instance.OnFixedUpdate((float)gameTime.ElapsedGameTime.TotalSeconds);
                }
                finally
                {
                    ScriptBoundaryGuard.ExitScriptCall();
                }
            }
            catch (Exception ex)
            {
                ScriptDiagnosticsCollector.Error(typeName, ex);
            }
        }

        /// <summary>
        /// 重载前准备：收集状态并销毁旧实例（桥保留，等待重建）。
        /// </summary>
        public void PrepareReload()
        {
            if (Current == null) return;
            try
            {
                _carryState = Current.OnBeforeReload();
            }
            catch (Exception ex)
            {
                ScriptDiagnosticsCollector.Error(Current.GetType().Name, ex);
            }
            try
            {
                Current.OnDestroy();
            }
            catch (Exception ex)
            {
                ScriptDiagnosticsCollector.Error(Current.GetType().Name, ex);
            }
            Current = null;
        }

        /// <summary>
        /// 重载后重建脚本实例（类型仍存在则恢复，被删除则桥空转）。
        /// </summary>
        /// <param name="assembly">新脚本程序集。</param>
        /// <param name="cycle">新周期共享能力。</param>
        /// <param name="host">脚本宿主。</param>
        /// <param name="carry">按类型名归档的重载状态。</param>
        public void RecreateAfterReload(
            Assembly assembly, ScriptCycle cycle, ScriptHost host,
            Dictionary<string, Queue<IDictionary<string, object?>>> carry)
        {
            _host = host;
            if (string.IsNullOrEmpty(ScriptTypeFullName))
            {
                Current = null;
                return;
            }
            var type = assembly.GetType(ScriptTypeFullName, throwOnError: false);
            if (type == null || !typeof(ScriptBehaviour).IsAssignableFrom(type))
            {
                Current = null; // 脚本类被删除 → 桥空转
                return;
            }
            try
            {
                Current = (ScriptBehaviour)Activator.CreateInstance(type)!;
                Current.Bridge = this;
                var fallback = _carryState;
                _carryState = null;
                var state = carry != null && fallback == null
                    ? ScriptHost.TakeState(carry, ScriptTypeFullName)
                    : fallback;
                WireUp(state, cycle);
            }
            catch (Exception ex)
            {
                Current = null;
                ScriptDiagnosticsCollector.Error($"重建行为脚本 {ScriptTypeFullName} 失败", ex);
            }
        }

        /// <summary>桥被销毁（节点销毁）时：注销登记并销毁脚本实例。</summary>
        protected override void Disposing(bool isDisposing)
        {
            if (isDisposing)
            {
                _host?.UnregisterBridge(this);
                try
                {
                    Current?.OnDestroy();
                }
                catch (Exception ex)
                {
                    ScriptDiagnosticsCollector.Error(Current?.GetType().Name ?? "ScriptBehaviour", ex);
                }
                // ★ 节点销毁时把该脚本注册的脚本事件一并摘掉：
                //   ScriptCycle 只在热重载时弃置，不退订会让委托跨会话残留，
                //   下一次 Fire 就打到已销毁的脚本实例上（幽灵回调）。
                _host?.CurrentCycle.Events.RemoveByOwner(Current);
                Current = null;
            }
            base.Disposing(isDisposing);
        }

        // ===== 内部 =====

        private void WireUp(IDictionary<string, object?>? state = null, ScriptCycle? cycle = null)
        {
            if (_host == null || Current == null || MountNode == null) return;
            // ★ 2026-10-10：直接注入引擎真实 Node（不再经 ScriptNode 包装）
            var ctx = _host.MakeContext(MountNode, cycle);
            Current.Activate(ctx, state);
        }
    }
}