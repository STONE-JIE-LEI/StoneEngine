using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using StoneEngine.Animation;
using StoneEngine.Core;

namespace StoneEngine.SceneAssets
{
    /// <summary>
    /// <b>动画事件派发器</b>：订阅 <see cref="AnimationPlayer.EventTriggered"/>，
    /// 把「播放到时间点」的事件解析为「节点上脚本方法的反射调用」（Unity 式 AnimationEvent 运行时）。
    /// <para>
    /// ★ task-7 模块解耦：本文件从 <c>StoneEngine.SceneAssets</c> 迁入 <c>StoneEngine.Animation</c>
    /// （保留原 namespace）；仍通过 <see cref="ScriptEventMethodReflection"/> 做脚本/组件回调解析，
    /// 因此 Animation 项目引用 SceneAssets（方向为「可选模块 → 基础设施」，不再成环）。
    /// </para>
    /// <para>
    /// 关键约束：① <b>幂等订阅</b>（场景重建会重复 Attach，先 <c>-=</c> 再 <c>+=</c>）；
    /// ② 实例<b>每次触发时重新解析</b>（脚本热重载会重建实例，禁缓存）；
    /// ③ 未命中/失败告警<b>按方法名去重仅首次</b>（Loop 每轮重复触发，避免刷屏）。
    /// </para>
    /// </summary>
    public sealed class AnimationEventDispatcher
    {
        private static readonly ConditionalWeakTable<Animator, AnimationEventDispatcher> Table = new();

        private readonly Animator _animator;
        private readonly HashSet<string> _warned = new(StringComparer.Ordinal);

        private AnimationEventDispatcher(Animator animator) => _animator = animator;

        /// <summary>为 Animator 绑定派发（幂等：重复调用不会叠加订阅）。</summary>
        public static void Attach(Animator animator)
        {
            if (animator == null) return;
            var dispatcher = Table.GetValue(animator, a => new AnimationEventDispatcher(a));
            animator.Player.EventTriggered -= dispatcher.OnEventTriggered;
            animator.Player.EventTriggered += dispatcher.OnEventTriggered;
        }

        /// <summary>解除绑定。</summary>
        public static void Detach(Animator animator)
        {
            if (animator == null) return;
            if (Table.TryGetValue(animator, out var dispatcher))
                animator.Player.EventTriggered -= dispatcher.OnEventTriggered;
        }

        private void OnEventTriggered(object? sender, AnimationEventTriggeredEventArgs e)
        {
            var evt = e.Event;
            var node = _animator.MountNode;

            if (!ScriptEventMethodReflection.TryFindMethod(node, evt.Name, evt.ArgumentKind,
                    out var method, out var instance, out var findError))
            {
                if (_warned.Add(evt.Name))
                    DebugLog.Warn($"[动画事件] {findError}（后续同类静默）");
                return;
            }

            // 注入源：脚本实例与组件实例都传引擎真实 Node（★ 2026-10-10 已删除 ScriptNode 门面轨道）。
            // ★ ScriptBehaviour.BoundNode 恒等于其挂载节点，而 TryFindMethod 只在 _animator.MountNode 上查找，
            //   因此直接传 MountNode 即可，无需在此引用 Script.API（避免 Animation 编译期依赖 Script）。
            object? nodeArg = _animator.MountNode;
            if (!ScriptEventMethodReflection.BuildArguments(method!, in evt, nodeArg, out var args, out var argError))
            {
                if (_warned.Add($"{evt.Name}|args"))
                    DebugLog.Warn($"[动画事件] {argError}");
                return;
            }

            try
            {
                method!.Invoke(instance, args);
            }
            catch (Exception ex)
            {
                var inner = ex.InnerException ?? ex;
                if (_warned.Add($"{evt.Name}|invoke"))
                    DebugLog.Error($"[动画事件] 调用「{evt.Name}」失败（{inner.GetType().Name}: {inner.Message}）");
            }
        }
    }

    /// <summary>
    /// <b>自检探针类型</b>（<b>仅用于 SelfCheck 4.22</b>，不参与任何运行时逻辑）：
    /// 覆盖合规签名（0 参 / int / float / string / Node / ScriptAnimationEvent）
    /// 与不合规签名（static / 2 参 / 不支持类型 / 泛型）。
    /// </summary>
    public sealed class AnimEventReflectionProbe
    {
        // ---- 合规（带 [EventCallback] + 签名合规，应被收集）----
        [StoneEngine.Core.EventCallback]
        public void ProbeNoArg() { }
        [StoneEngine.Core.EventCallback]
        public void ProbeInt(int v) { }
        [StoneEngine.Core.EventCallback]
        public void ProbeFloat(float v) { }
        [StoneEngine.Core.EventCallback]
        public void ProbeString(string s) { }
        [StoneEngine.Core.EventCallback]
        public void ProbeNode(StoneEngine.Nodes.Node node) { }
        [StoneEngine.Core.EventCallback]
        public void ProbeEngineNode(StoneEngine.Nodes.Node node) { }
        [StoneEngine.Core.EventCallback]
        public void ProbeEngineEvent(StoneEngine.Animation.AnimationEvent e) { }

        // ---- 不合规（应被过滤）----
        /// <summary>无 [EventCallback] 标注 ⇒ <b>不收集</b>（显式标注是新规则的核心）。</summary>
        public void NoAttrNoArg() { }
        [StoneEngine.Core.EventCallback]
        public static void ProbeStatic() { }
        [StoneEngine.Core.EventCallback]
        public void ProbeTwoArgs(int a, int b) { }
        [StoneEngine.Core.EventCallback]
        public void ProbeBadType(object o) { }
        [StoneEngine.Core.EventCallback]
        public void ProbeGeneric<T>(T v) { }

        /// <summary>属性访问器（IsSpecialName，应被过滤）。</summary>
        public int ProbeProperty { get; set; }
    }
}
