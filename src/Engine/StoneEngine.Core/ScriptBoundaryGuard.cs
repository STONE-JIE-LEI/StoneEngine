using System;
using System.Collections.Generic;

namespace StoneEngine.Core
{
    /// <summary>
    /// <b>脚本底层边界运行期守卫</b>：观测「脚本主动回调到底层调用级入口」的行为并记录上报。
    /// <para>
    /// <b>原理</b>：脚本回调<b>必然</b>在引擎驱动栈之内执行（<c>EngineGame.Update</c> → … →
    /// <c>ScriptHost.Update</c> → <c>script.OnUpdate</c>）。因此在驱动脚本时压一个线程静态深度计数，
    /// 被保护入口只需判断「我现在是否在脚本回调栈内」——若是，则说明是<b>脚本主动回调上来</b>的，即越界。
    /// </para>
    /// <para>
    /// <b>为什么不做IL 织入（如 Harmony）</b>：织入会破坏 collectible <c>AssemblyLoadContext</c> 的可回收性
    /// ——动态方法持有旧程序集的强引用，<c>Unload()</c> 后 GC 收不掉，而「旧脚本程序集可被完整回收」
    /// 是本模块热重载的核心卖点。此外还需维护 patch 生命周期 / 失败回滚 / 多版本兼容，
    /// 且在 <c>PublishSingleFile</c> 下织入点解析失败会导致启动崩溃。
    /// </para>
    /// <para>
    /// <b>职责边界（2026-11-30 调整）</b>：编译期的代码内容检查已<b>整体移除</b>
    /// —— 脚本与普通 C# 代码等价，任何命名空间 / 成员都可编译通过。
    /// 因此本守卫是唯一还在工作的「底层调用」观测点：它<b>只记录、不阻断</b>，
    /// 用于发现脚本误用驱动入口（表现为同帧重入、渲染状态错乱等隐蔽故障）。
    /// 真正的访问限制改由 <b>C# 语言可见性</b>承担：驱动接口 <c>internal</c>（脚本程序集看不到）、
    /// 核心集合属性 <c>internal</c>（外部走 <c>StoneEngine.API</c> 的静态 API）。
    /// </para>
    /// <para>
    /// <b>为什么不直接引用 ScriptDiagnosticsCollector</b>：守卫定义在 Core（最内层），
    /// 而上报通道在 <c>StoneEngine.Script</c>。Core 不反向依赖任何模块，故此处只暴露
    /// <see cref="Violated"/> 事件与 <see cref="DrainRecent"/> 缓冲，由脚本侧注册落盘通道。
    /// </para>
    /// </summary>
    public static class ScriptBoundaryGuard
    {
        /// <summary>环形缓冲容量（超出后覆盖最旧记录）。</summary>
        public const int RecentCapacity = 256;

        [ThreadStatic]
        private static int _scriptCallDepth;

        private static readonly Queue<ScriptViolation> _recent = new Queue<ScriptViolation>();
        private static readonly object _gate = new object();

        /// <summary>
        /// 越界事件（脚本侧注册落盘通道）。<b>可能在任意线程触发</b>，订阅方须自行同步。
        /// </summary>
        public static event Action<ScriptViolation>? Violated;

        /// <summary>脚本回调进入（由 <c>ScriptHost</c> / <c>ScriptBehaviourBridge</c> 的 try 包裹）。</summary>
        public static void EnterScriptCall() => _scriptCallDepth++;

        /// <summary>脚本回调退出（必须与 <see cref="EnterScriptCall"/> 成对 finally 包裹）。</summary>
        public static void ExitScriptCall()
        {
            if (_scriptCallDepth > 0) _scriptCallDepth--;
        }

        /// <summary>当前线程是否处于脚本回调栈内。</summary>
        public static bool InScriptCall => _scriptCallDepth > 0;

        /// <summary>当前线程的脚本回调嵌套深度（供诊断用）。</summary>
        public static int CurrentDepth => _scriptCallDepth;

        /// <summary>
        /// 执行一个脚本回调（自动配对深度计数）。
        /// </summary>
        /// <typeparam name="T">返回值类型。</typeparam>
        /// <param name="body">回调体。</param>
        public static T Run<T>(Func<T> body)
        {
            EnterScriptCall();
            try { return body(); }
            finally { ExitScriptCall(); }
        }

        /// <summary>
        /// 执行一个无返回值脚本回调（自动配对深度计数）。
        /// </summary>
        /// <param name="body">回调体。</param>
        public static void Run(Action body)
        {
            EnterScriptCall();
            try { body(); }
            finally { ExitScriptCall(); }
        }

        /// <summary>
        /// 底层入口自查：若当前处于脚本回调栈内，则说明是脚本主动回调上来——记录并上报。
        /// </summary>
        /// <param name="member">被触发的成员标识（<c>Type.Member</c>）。</param>
        /// <param name="category">底层类别。</param>
        /// <param name="reason">原因说明（面向脚本作者）。</param>
        /// <returns>是否判定为越界（便于调用方选择进一步处置）。</returns>
        public static bool CheckEntry(string member, EngineBottomCategory category, string reason)
        {
            if (!InScriptCall) return false;
            Report(member, category, reason);
            return true;
        }

        /// <summary>
        /// 登记一条越界记录（<b>不在脚本栈内时为空操作</b>）。
        /// </summary>
        /// <param name="member">被触发的成员标识。</param>
        /// <param name="category">底层类别。</param>
        /// <param name="reason">原因说明。</param>
        public static void Report(string member, EngineBottomCategory category, string reason)
        {
            if (!InScriptCall) return;

            var v = new ScriptViolation
            {
                Member = member,
                Category = category,
                Reason = reason ?? string.Empty,
                Timestamp = DateTime.Now,
            };

            lock (_gate)
            {
                _recent.Enqueue(v);
                while (_recent.Count > RecentCapacity) _recent.Dequeue();
            }

            // 订阅方异常不得影响引擎主循环 —— 守卫是观测层，不是拦截层。
            try { Violated?.Invoke(v); }
            catch { /* 忽略订阅方异常 */ }
        }

        /// <summary>取走并清空最近的越界记录（供编辑器面板轮询）。</summary>
        public static ScriptViolation[] DrainRecent()
        {
            lock (_gate)
            {
                if (_recent.Count == 0) return Array.Empty<ScriptViolation>();
                var arr = _recent.ToArray();
                _recent.Clear();
                return arr;
            }
        }

        /// <summary>当前缓冲中的越界记录数（只读窥视，不清空）。</summary>
        public static int RecentCount
        {
            get { lock (_gate) { return _recent.Count; } }
        }

        /// <summary>
        /// 线程池线程复用可能残留上次的深度计数（异常逃逸 finally 时的兜底）。
        /// 宿主在关闭脚本周期时调用归零。
        /// </summary>
        public static void ResetCurrentThread() => _scriptCallDepth = 0;
    }
}