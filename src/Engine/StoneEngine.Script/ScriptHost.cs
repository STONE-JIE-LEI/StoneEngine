using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;
using StoneEngine.Core;
using StoneEngine.Script.API;
using ScriptType = StoneEngine.Script.API.Script;

namespace StoneEngine.Script
{
    /// <summary>
    /// 脚本周期（内部）：一次编译加载后周期内共享的门面能力。
    /// 热重载时整体弃置并重建，杜绝脚本委托残留导致旧程序集无法卸载。
    /// </summary>
    internal sealed class ScriptCycle
    {
        /// <summary>周期内事件分发器。</summary>
        public ScriptEventDispatcher Events = new ScriptEventDispatcher();

        /// <summary>日志门面。</summary>
        public ScriptLog Log = new ScriptLog();
    }

    /// <summary>
    /// 脚本宿主（内部）：驱动全局脚本每帧回调、执行热重载两阶段流程、管理脚本程序集生命周期。
    /// 由 <see cref="ScriptManager"/> 持有。所有脚本回调均在主线程执行。
    /// </summary>
    internal sealed class ScriptHost
    {
        private readonly ScriptManager _manager;
        private readonly List<ScriptType> _globals = new List<ScriptType>();
        private readonly List<ScriptBehaviourBridge> _bridges = new List<ScriptBehaviourBridge>();
        private ScriptCycle _cycle = new ScriptCycle();
        private ScriptAssemblyLoadContext? _alc;
        private Assembly? _assembly;
        private int _cycleNumber;
        private bool _enabled = true;

        /// <summary>当前周期共享能力。</summary>
        public ScriptCycle CurrentCycle => _cycle;

        /// <summary>当前已加载的脚本程序集（未加载为 null）。</summary>
        public Assembly? Assembly => _assembly;

        /// <summary>
        /// 当前由 <c>ScriptHost</c> 实例化并驱动的<b>全局脚本实例</b>（派生自 <c>Script</c> 且非 ScriptBehaviour）。
        /// <para>只读快照，供 GUI 事件桥 / 编辑器下拉解析"不需要挂载节点的合法回调实例"。
        /// ★ 返回副本：热重载会 <c>Clear()</c> 原列表，直接暴露引用会让遍历方抛集合已修改异常。</para>
        /// </summary>
        public IReadOnlyList<API.Script> Globals => _globals.ToArray();

        /// <summary>环境宿主（脚本侧创建节点包装 / 挂载行为时经此访问；由 ScriptManager 设置）。</summary>
        internal static ScriptHost? Ambient { get; set; }

        /// <summary>当前是否已加载脚本程序集。</summary>
        public bool HasAssembly => _assembly != null;

        /// <summary>构造脚本宿主。</summary>
        /// <param name="manager">所属脚本管理器。</param>
        public ScriptHost(ScriptManager manager) => _manager = manager;

        // ===== 每帧驱动（主线程）=====

        /// <summary>驱动全局脚本的 OnUpdate。</summary>
        public void Update(GameTime gameTime)
        {
            if (!_enabled) return;
            float dt = (float)gameTime.ElapsedGameTime.TotalSeconds;
            for (int i = 0; i < _globals.Count; i++)
            {
                var script = _globals[i];
                if (!script.Enabled) continue;
                try
                {
                    // ★ 压脚本回调深度：与 ScriptBehaviourBridge.UpdateCore 成对，两条驱动路径都须覆盖
                    ScriptBoundaryGuard.EnterScriptCall();
                    try
                    {
                        script.OnUpdate(dt);
                    }
                    finally
                    {
                        ScriptBoundaryGuard.ExitScriptCall();
                    }
                }
                catch (Exception ex)
                {
                    ScriptDiagnosticsCollector.Error(script.GetType().Name, ex);
                }
            }

            // ★ 延迟队列在**全部脚本回调之后**执行：脚本在 Update 里 Defer 的收尾工作
            //   （如"销毁前把状态刷回存档"）不会与本帧逻辑遍历打架。
            DrainDeferred();
            TickDelayed(dt);
        }

        /// <summary>排队一个"本帧末执行"的回调（见 <c>ScriptBehaviour.Defer</c>）。</summary>
        /// <param name="action">回调。</param>
        public void Defer(Action action)
        {
            if (action == null) return;
            lock (_deferredGate) { _deferred.Add(action); }
        }

        private readonly List<Action> _deferred = new List<Action>();
        private readonly object _deferredGate = new object();

        /// <summary>执行并清空延迟队列（主线程；单条异常不阻断其余）。</summary>
        private void DrainDeferred()
        {
            List<Action>? pending;
            lock (_deferredGate)
            {
                if (_deferred.Count == 0) return;
                pending = new List<Action>(_deferred);
                _deferred.Clear();
            }
            foreach (var action in pending)
            {
                try
                {
                    ScriptBoundaryGuard.EnterScriptCall();
                    try { action(); }
                    finally { ScriptBoundaryGuard.ExitScriptCall(); }
                }
                catch (Exception ex)
                {
                    ScriptDiagnosticsCollector.Error("[Defer]", ex);
                }
            }
        }

        /// <summary>排队一个 <paramref name="seconds"/> 秒后执行的回调（<c>ScriptBehaviour.After</c>）。</summary>
        public void After(float seconds, Action action)
        {
            if (action == null) return;
            if (seconds <= 0f) { Defer(action); return; }
            lock (_delayedGate) { _delayed.Add((seconds, action)); }
        }

        private readonly List<(float Remaining, Action Action)> _delayed = new();
        private readonly object _delayedGate = new object();

        /// <summary>
        /// 清空"延迟执行"队列（<c>After</c>）。<b>运行会话结束时必须调用</b>：
        /// 会话里排的长延迟回调会捕获即将销毁的场景/节点，留着会在下一轮播放
        /// 或回到编辑模式后执行（幽灵行为，且访问已 Dispose 的节点直接抛异常）。
        /// <para>只清延迟队列，不清"本帧末"队列：后者在同一帧的 <c>DrainDeferred</c> 已消费完。</para>
        /// </summary>
        public void ClearDelayedCallbacks()
        {
            lock (_delayedGate) { _delayed.Clear(); }
        }

        /// <summary>当前待执行的延迟回调数量（诊断 / 会话结束自检用）。</summary>
        public int PendingDelayedCount
        {
            get { lock (_delayedGate) { return _delayed.Count; } }
        }

        /// <summary>推进延时队列并执行到期回调（主线程；单条异常不阻断其余）。</summary>
        private void TickDelayed(float dt)
        {
            List<Action>? due = null;
            lock (_delayedGate)
            {
                if (_delayed.Count == 0) return;
                for (int i = _delayed.Count - 1; i >= 0; i--)
                {
                    var item = _delayed[i];
                    float remaining = item.Remaining - dt;
                    if (remaining <= 0f)
                    {
                        (due ??= new List<Action>()).Add(item.Action);
                        _delayed.RemoveAt(i);
                    }
                    else
                    {
                        _delayed[i] = (remaining, item.Action);
                    }
                }
            }
            if (due == null) return;
            foreach (var action in due)
            {
                try
                {
                    ScriptBoundaryGuard.EnterScriptCall();
                    try { action(); }
                    finally { ScriptBoundaryGuard.ExitScriptCall(); }
                }
                catch (Exception ex)
                {
                    ScriptDiagnosticsCollector.Error("[After]", ex);
                }
            }
        }

        /// <summary>驱动全局脚本的 OnFixedUpdate（固定步长）。</summary>
        public void FixedUpdate(float dt)
        {
            if (!_enabled) return;
            for (int i = 0; i < _globals.Count; i++)
            {
                var script = _globals[i];
                if (!script.Enabled) continue;
                try
                {
                    ScriptBoundaryGuard.EnterScriptCall();
                    try
                    {
                        script.OnFixedUpdate(dt);
                    }
                    finally
                    {
                        ScriptBoundaryGuard.ExitScriptCall();
                    }
                }
                catch (Exception ex)
                {
                    ScriptDiagnosticsCollector.Error(script.GetType().Name, ex);
                }
            }
        }

        /// <summary>场景切换时通知所有脚本（全局 + 行为桥）。</summary>
        public void NotifySceneChanged()
        {
            for (int i = 0; i < _globals.Count; i++)
            {
                var script = _globals[i];
                // 全局脚本无节点：激活期快照要在场景切换时刷新，否则 CurrentScene 仍指向旧场景/空场景。
                if (script._context != null) script._context.Scene = _manager.Engine.Scenes?.Current;
                try
                {
                    ScriptBoundaryGuard.EnterScriptCall();
                    try { script.OnSceneActivated(); }
                    finally { ScriptBoundaryGuard.ExitScriptCall(); }
                }
                catch (Exception ex) { ScriptDiagnosticsCollector.Error(script.GetType().Name, ex); }
            }
            foreach (var bridge in _bridges)
            {
                if (bridge.Current == null) continue;
                try
                {
                    ScriptBoundaryGuard.EnterScriptCall();
                    try { bridge.Current.OnSceneActivated(); }
                    finally { ScriptBoundaryGuard.ExitScriptCall(); }
                }
                catch (Exception ex) { ScriptDiagnosticsCollector.Error(bridge.Current.GetType().Name, ex); }
            }
        }

        // ===== 重载应用（主线程）=====

        /// <summary>
        /// 应用一次成功编译：收集旧状态 → 销毁旧实例 → 后台卸载旧 ALC → 加载新周期并重建脚本。
        /// </summary>
        /// <param name="compilation">编译结果（必须 Success）。</param>
        public ScriptReloadResult ApplyReload(ScriptCompilation compilation)
        {
            var sw = Stopwatch.StartNew();
            _cycleNumber++;

            // 旧周期的延时回调可能捕获旧程序集对象；热重载时丢弃，避免旧 ALC 无法回收。
            lock (_delayedGate) { _delayed.Clear(); }

            // ── 1. 收集旧状态（按脚本类型名归档，热重载后回填）──
            var carry = new Dictionary<string, Queue<IDictionary<string, object?>>>(StringComparer.Ordinal);
            foreach (var script in _globals)
            {
                var key = script.GetType().FullName ?? script.GetType().Name;
                IDictionary<string, object?>? state = null;
                try { state = script.OnBeforeReload(); }
                catch (Exception ex) { ScriptDiagnosticsCollector.Error(script.GetType().Name, ex); }
                if (state != null) AddState(carry, key, state);
            }
            foreach (var bridge in _bridges)
            {
                if (bridge.Current == null || bridge.ScriptTypeFullName == null) continue;
                IDictionary<string, object?>? state = null;
                try { state = bridge.Current.OnBeforeReload(); }
                catch (Exception ex) { ScriptDiagnosticsCollector.Error(bridge.Current.GetType().Name, ex); }
                if (state != null) AddState(carry, bridge.ScriptTypeFullName, state);
            }

            // ── 2. 销毁旧实例 ──
            foreach (var script in _globals)
            {
                try { script.OnDestroy(); } catch (Exception ex) { ScriptDiagnosticsCollector.Error(script.GetType().Name, ex); }
            }
            _globals.Clear();
            foreach (var bridge in _bridges) bridge.PrepareReload();
            _cycle.Events.DisposeAll();
            _cycle = new ScriptCycle();

            // ── 3. 后台卸载旧 ALC（延迟 + 强制 GC，不卡主线程）──
            var oldAlc = _alc;
            _alc = null;
            _assembly = null;
            if (oldAlc != null)
            {
                Task.Run(() =>
                {
                    Thread.Sleep(200); // 给宿主侧引用释放留出时间
                    try { oldAlc.Unload(); }
                    catch (Exception ex) { ScriptDiagnosticsCollector.Warn($"旧脚本上下文卸载异常：{ex.Message}"); }
                    // 一次阻塞回收 + 终结器等待（ALC 卸载所需）；随后一次非阻塞回收兜底。
                    // 旧实现连续 3 次 GC.Collect(2, Forced, blocking:true) 会在热重载瞬间造成多次 STW 尖峰。
                    GC.Collect(2, GCCollectionMode.Forced, blocking: true);
                    GC.WaitForPendingFinalizers();
                    GC.Collect(2, GCCollectionMode.Optimized, blocking: false);
                    ScriptDiagnosticsCollector.Info(
                        $"旧脚本上下文 '{oldAlc.ContextName}' 已回收。");
                });
            }

            // ── 4. 空编译：目录无脚本，返回成功的空结果 ──
            if (compilation.IsEmpty)
            {
                ScriptEnvironment.BindCycle(_cycle);
                return new ScriptReloadResult
                {
                    Success = true,
                    ScriptCount = 0,
                    BehaviourTypeCount = 0,
                    ElapsedMs = sw.Elapsed.TotalMilliseconds
                };
            }

            // ── 5. 加载新周期 ──
            try
            {
                _alc = new ScriptAssemblyLoadContext($"StoneEngineScripts#{_cycleNumber}");
                _assembly = _alc.LoadScriptAssembly(compilation.PeBytes!, compilation.PdbBytes);
            }
            catch (Exception ex)
            {
                ScriptDiagnosticsCollector.Error($"脚本程序集加载失败：{ex.Message}");
                return new ScriptReloadResult
                {
                    Success = false,
                    Errors = new[]
                    {
                        new ScriptCompileError { ErrorCode = "SE9002", Message = $"脚本程序集加载失败：{ex.Message}", IsSandboxViolation = true }
                    },
                    ElapsedMs = sw.Elapsed.TotalMilliseconds
                };
            }

            ScriptEnvironment.BindCycle(_cycle);

            int scriptCount = 0;
            int behaviourCount = 0;
            var types = _assembly.GetTypes();
            foreach (var type in types)
            {
                if (!type.IsClass || type.IsAbstract) continue;
                if (!typeof(ScriptType).IsAssignableFrom(type)) continue;
                if (typeof(ScriptBehaviour).IsAssignableFrom(type))
                {
                    behaviourCount++;
                    continue;
                }
                if (InstantiateGlobal(type, carry)) scriptCount++;
            }

            // 诊断：类型发现结果（脚本程序集 / 类型总数 / 脚本基类所在程序集，便于排查 0 脚本问题）
            ScriptDiagnosticsCollector.Info(
                $"脚本程序集 '{_assembly.GetName().Name}'：{types.Length} 个类型，" +
                $"发现 {scriptCount} 个全局脚本 / {behaviourCount} 个行为类型；" +
                $"Script 基类所在程序集：{typeof(ScriptType).Assembly.GetName().Name}。" +
                (scriptCount + behaviourCount == 0
                    ? "（若脚本未生效，请确认输出目录 Scripts/*.cs 存在且脚本类为 public 并派生自 Script/ScriptBehaviour）"
                    : ""));

            // 行为桥重建（类型仍存在则恢复，被删除则空转）
            foreach (var bridge in _bridges)
            {
                bridge.RecreateAfterReload(_assembly, _cycle, this, carry);
            }

            foreach (var script in _globals)
            {
                try { script.OnSceneActivated(); }
                catch (Exception ex) { ScriptDiagnosticsCollector.Error(script.GetType().Name, ex); }
            }

            sw.Stop();
            return new ScriptReloadResult
            {
                Success = true,
                ScriptCount = scriptCount,
                BehaviourTypeCount = behaviourCount,
                ElapsedMs = sw.Elapsed.TotalMilliseconds
            };
        }

        // ===== 脚本实例创建 =====

        /// <summary>创建脚本上下文（周期共享能力 + 可选的节点包装）。</summary>
        public ScriptContext MakeContext(StoneEngine.Nodes.Node? node, ScriptCycle? cycle = null)
        {
            cycle ??= _cycle;
            return new ScriptContext
            {
                Game = _manager.Engine,
                GameHost = _manager.Engine,
                Host = this,
                Node = node,
                // 2026-12-23 修复：全局脚本（node==null）此前 Scene 恒为 null ⇒ 其 CurrentScene 永远为空，
                // [EventCallback] 里访问 `CurrentScene.TimeScale` 直接 NullReferenceException（GUI 报 TargetInvocationException）。
                // 全局脚本的上下文场景 = 当前活跃场景快照；场景切换时 NotifySceneChanged 会刷新。
                Scene = node != null ? node.OwnerScene : _manager.Engine.Scenes?.Current,
                Cycle = cycle
            };
        }

        /// <summary>创建行为桥并登记（随后由调用方挂到节点 Components）。</summary>
        public ScriptBehaviourBridge CreateBridge(Type scriptType, ScriptBehaviour instance)
        {
            var bridge = new ScriptBehaviourBridge();
            bridge.Configure(this, scriptType.FullName ?? scriptType.Name, instance);
            _bridges.Add(bridge);
            return bridge;
        }

        /// <summary>按类型全名把行为脚本挂到节点（引擎侧 / 游戏侧入口）。</summary>
        /// <param name="scriptTypeFullName">脚本类型全名（当前已加载脚本程序集中的类型）。</param>
        /// <param name="node">目标节点。</param>
        /// <returns>挂载成功返回 true。</returns>
        public bool AttachBehaviour(string scriptTypeFullName, StoneEngine.Nodes.Node node)
        {
            if (_assembly == null || string.IsNullOrEmpty(scriptTypeFullName)) return false;
            var type = _assembly.GetType(scriptTypeFullName, throwOnError: false);
            if (type == null || !typeof(ScriptBehaviour).IsAssignableFrom(type)) return false;
            try
            {
                var instance = (ScriptBehaviour)Activator.CreateInstance(type)!;
                var bridge = CreateBridge(type, instance);
                node.Components.Add(bridge);
                return true;
            }
            catch (Exception ex)
            {
                ScriptDiagnosticsCollector.Error($"挂载行为脚本 {scriptTypeFullName} 失败", ex);
                return false;
            }
        }

        /// <summary>注销行为桥（桥被销毁时调用）。</summary>
        public void UnregisterBridge(ScriptBehaviourBridge bridge) => _bridges.Remove(bridge);

        /// <summary>按「节点 + 脚本类型全名」查找已挂载的行为脚本实例（未挂载返回 null）。</summary>
        public API.ScriptBehaviour? FindBehaviour(StoneEngine.Nodes.Node node, string scriptTypeFullName)
        {
            foreach (var b in _bridges)
            {
                if (b.MountNode == node && b.ScriptTypeFullName == scriptTypeFullName)
                    return b.Current;
            }
            return null;
        }

        /// <summary>启用 / 禁用脚本执行。</summary>
        /// <summary>脚本是否启用（关闭后 Update/FixedUpdate 不再驱动脚本）。</summary>
        public bool IsEnabled => _enabled;

        public void SetEnabled(bool enabled) => _enabled = enabled;

        /// <summary>关闭宿主：销毁全部脚本并卸载当前程序集。</summary>
        public void Shutdown()
        {
            foreach (var script in _globals)
            {
                try { script.OnDestroy(); } catch (Exception ex) { ScriptDiagnosticsCollector.Error(script.GetType().Name, ex); }
            }
            _globals.Clear();
            foreach (var bridge in _bridges) bridge.PrepareReload();
            _bridges.Clear();
            _cycle.Events.DisposeAll();
            ScriptEnvironment.ClearCycle();
            try { _alc?.Unload(); } catch { /* 进程退出，忽略 */ }
            _alc = null;
            _assembly = null;
        }

        // ===== 内部辅助 =====

        private bool InstantiateGlobal(Type type, Dictionary<string, Queue<IDictionary<string, object?>>> carry)
        {
            try
            {
                var instance = (ScriptType)Activator.CreateInstance(type)!;
                instance.Name = type.Name;
                var state = TakeState(carry, type.FullName ?? type.Name);
                instance.Activate(MakeContext(null), state);
                _globals.Add(instance);
                return true;
            }
            catch (Exception ex)
            {
                ScriptDiagnosticsCollector.Error($"实例化全局脚本 {type.Name} 失败", ex);
                return false;
            }
        }

        private static void AddState(
            Dictionary<string, Queue<IDictionary<string, object?>>> carry,
            string key, IDictionary<string, object?> state)
        {
            if (!carry.TryGetValue(key, out var queue))
            {
                queue = new Queue<IDictionary<string, object?>>();
                carry[key] = queue;
            }
            queue.Enqueue(state);
        }

        internal static IDictionary<string, object?>? TakeState(
            Dictionary<string, Queue<IDictionary<string, object?>>> carry, string key)
        {
            return carry.TryGetValue(key, out var queue) && queue.Count > 0 ? queue.Dequeue() : null;
        }
    }
}
