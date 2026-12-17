using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using StoneEngine;
using StoneEngine.Components;
using StoneEngine.Core;
// ★ 显式别名：项目开了 ImplicitUsings（含 System.Threading），裸写 Timer 会与
//   System.Threading.Timer 撞名（CS0104）。本文件的 Timer 一律指引擎计时器组件。
using Timer = StoneEngine.Components.Timer;

namespace StoneEngine.SceneAssets
{
    /// <summary>
    /// <b>计时器事件派发器</b>：订阅 <see cref="Timer.Tick"/>，把「到达 Interval」解析为
    /// 节点上带 <c>[TimerEventCallback]</c> 且签名为 <c>void(object? sender, TickEventArgs e)</c>
    /// 的方法调用（sender = 触发事件的计时器实例）。
    /// <para>
    /// 与 <c>AnimationEventDispatcher</c>（task-7 已迁入 Animation 模块）同构，三条约束一致：
    /// ① <b>幂等订阅</b>（场景重建会重复 Attach，先 <c>-=</c> 再 <c>+=</c>）；
    /// ② 实例<b>每次触发时重新解析</b>（脚本热重载会重建实例，禁缓存）；
    /// ③ 未命中/失败告警<b>按方法名去重仅首次</b>（高频计时器避免刷屏）。
    /// </para>
    /// <para>
    /// <b>为什么派发器在 SceneAssets 而不是 Timer 里</b>：解析要碰脚本系统（<c>Scripts</c>），
    /// 而 Components 程序集不引用 Script；Timer 只持有「方法名」这份数据（<see cref="Timer.TickCallback"/>），
    /// 反射与脚本全留在本层 —— 依赖方向不反转，且派发对 Timer 是纯粹的外部观察者。
    /// </para>
    /// </summary>
    public sealed class TimerEventDispatcher
    {
        private static readonly ConditionalWeakTable<Timer, TimerEventDispatcher> Table = new();

        private readonly Timer _timer;
        private readonly HashSet<string> _warned = new(StringComparer.Ordinal);

        private TimerEventDispatcher(Timer timer) => _timer = timer;

        /// <summary>为计时器绑定派发（幂等：重复调用不会叠加订阅）。</summary>
        public static void Attach(Timer timer)
        {
            if (timer == null) return;
            var dispatcher = Table.GetValue(timer, t => new TimerEventDispatcher(t));
            timer.Tick -= dispatcher.OnTick;
            timer.Tick += dispatcher.OnTick;
        }

        /// <summary>解除绑定。</summary>
        public static void Detach(Timer timer)
        {
            if (timer == null) return;
            if (Table.TryGetValue(timer, out var dispatcher))
                timer.Tick -= dispatcher.OnTick;
        }

        private void OnTick(object? sender, TickEventArgs e)
        {
            string? name = _timer.TickCallback;
            // 未配置 = 不派发（opt-in：旧场景零行为变化）
            if (string.IsNullOrEmpty(name)) return;

            if (!ScriptEventMethodReflection.TryFindTimerCallbackMethod(_timer.MountNode, name!,
                    out var method, out var instance, out var findError))
            {
                if (_warned.Add(name!))
                    DebugLog.Warn($"[计时器事件] {findError}（后续同类静默）");
                return;
            }

            if (!ScriptEventMethodReflection.BuildTimerArguments(method!, sender, e, out var args, out var argError))
            {
                if (_warned.Add($"{name}|args"))
                    DebugLog.Warn($"[计时器事件] {argError}");
                return;
            }

            try
            {
                method!.Invoke(instance, args);
            }
            catch (Exception ex)
            {
                var inner = ex.InnerException ?? ex;
                if (_warned.Add($"{name}|invoke"))
                    DebugLog.Error($"[计时器事件] 调用「{name}」失败（{inner.GetType().Name}: {inner.Message}）");
            }
        }
    }

    /// <summary>
    /// <b>场景级计时器事件绑定</b>：遍历场景节点树，为所有 <see cref="Timer"/> 挂上派发器
    /// （与 <c>SceneAnimationBinder</c>（task-7 已迁入 Animation 模块）并列；装配完成后调用）。
    /// <para>
    /// ★ <b>无条件 Attach</b>（不看 TickCallback 是否为空）：绑定发生在装配期，而
    /// <c>TickCallback</c> 可能在运行期由脚本/逻辑改写；判空放在派发器内部（每帧一次 string 判空，
    /// 开销可忽略），这样"装配后才配置回调"也照样生效。
    /// </para>
    /// </summary>
    public static class SceneTimerBinder
    {
        /// <summary>
        /// 绑定场景中全部计时器。宽容执行：单节点失败不中断装配。
        /// </summary>
        public static void Bind(Scene scene, List<string>? warnings = null)
        {
            if (scene == null) return;
            try
            {
                // ★ 快照：回调方法内可能 AddComponent（惰性枚举期间改集合会抛）
                foreach (var node in Scene.EnumerateAllNodesRecursive(scene).ToList())
                {
                    foreach (var timer in node.Components.GetAll<Timer>().ToList())
                        TimerEventDispatcher.Attach(timer);
                }
            }
            catch (Exception ex)
            {
                warnings?.Add($"[SceneAssets] 计时器事件绑定失败（{ex.GetType().Name}: {ex.Message}）");
            }
        }
    }
}
