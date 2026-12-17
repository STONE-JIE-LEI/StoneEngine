using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using StoneEngine.Animation;   // ★ task-7：ScriptEventArgumentKind / AnimationEvent 已下沉到 StoneEngine.Core（命名空间保留）
using StoneEngine.Components;
using StoneEngine.Nodes;
using StoneEngine.Script;
using StoneEngine.Script.API;

namespace StoneEngine.SceneAssets
{
    /// <summary>
    /// 事件回调可选方法（携带 <c>[EventCallback]</c> 的 Label/Description 元数据 + 形参名 + 声明类型）。
    /// <para>
    /// <b>展示约定（本项目统一）</b>：消费侧控件常驻显示 <c>Label：Description</c>（单行、冒号分隔）；
    /// 下拉选项用 <see cref="DisplayTitle"/>（Label 优先）。
    /// </para>
    /// </summary>
    public sealed record EventMethodOption(string Name, ScriptEventArgumentKind Kind,
        string? ParameterName = null, string? SourceType = null,
        string? Label = null, string? Description = null)
    {
        /// <summary>方法名 + 参数种类（含参数种类的完整标识）。</summary>
        public string DisplayName => Kind == ScriptEventArgumentKind.None ? Name : $"{Name}({Kind})";

        /// <summary>下拉选项标题（<c>[EventCallback(Label=…)]</c> 优先，缺省用方法名）。</summary>
        public string DisplayTitle => string.IsNullOrEmpty(Label) ? Name : Label!;

        /// <summary>参数输入框标签（形参名；缺省回退参数类型名）。</summary>
        public string ParameterLabel => ParameterName ?? Kind.ToString();

        /// <summary>声明类型名（悬停提示「来源」：脚本类 / 组件类 / 功能对象）。</summary>
        public string SourceLabel => SourceType ?? "（未知来源）";

        /// <summary>
        /// <b>常驻展示文本</b>：<c>Label：Description</c>（单行；Description 为空时只给 Label；
        /// 两者都空回退方法名）。
        /// </summary>
        public string HintText => string.IsNullOrEmpty(Description)
            ? DisplayTitle
            : $"{DisplayTitle}：{Description}";
    }

    /// <summary>
    /// <b>事件回调方法检索与参数物化</b>（动画事件 / 计时器等时间点回调的反射支撑）。
    /// <para>
    /// <b>收集规则</b>：方法必须带 <c>[EventCallback]</c> 特性（显式标注——不再宽松收集类的全部 public 方法），
    /// 且为 <c>public</c> 实例方法、非静态/非特殊名/非泛型，<b>参数 0 或 1 个</b>；
    /// 参数类型白名单：<c>int / float / string / Node / AnimationEvent</c>
    /// （<b>双轨</b>：引擎侧组件方法用引擎类型 <c>Node</c>/<c>AnimationEvent</c>；
    /// 脚本方法用门面类型 <c>ScriptNode</c>/<c>ScriptAnimationEvent</c>——脚本沙箱只引用门面 + Core）。
    /// </para>
    /// <para>
    /// <b>适用对象</b>：任何支持事件回调的组件 / 功能对象——引擎组件（如 <c>Timer</c>）、
    /// <c>ScriptBehaviour</c> 派生脚本类、其它功能对象（只要程序集可引用 Core）。
    /// </para>
    /// <para>
    /// 模块说明（task-7 解耦）：<see cref="AnimationEvent"/> 与 <see cref="ScriptEventArgumentKind"/> 已移到
    /// <b>StoneEngine.Core</b>（命名空间保留 <c>StoneEngine.Animation</c>），本类不再需要编译期引用 Animation 可选模块；
    /// 动画事件派发器（AnimationEventDispatcher）迁入 Animation 模块后通过 SceneAssets 的公开反射能力解析回调。
    /// </para>
    /// </summary>
    public static class ScriptEventMethodReflection
    {
        /// <summary>
        /// 参数类型 → 事件参数种类白名单判定（非白名单返回 <see cref="ScriptEventArgumentKind.None"/>）。
        /// <para>
        /// task-7：AnimationEvent 等 payload 类型以 Core 的 <see cref="IScriptEventPayload"/> 契约为准，
        /// 本方法不再出现具体 AnimationEvent 类型名（SceneAssets 不引用 Animation 可选模块）。
        /// </para>
        /// </summary>
        public static ScriptEventArgumentKind KindOf(Type parameterType)
        {
            if (parameterType == typeof(int)) return ScriptEventArgumentKind.Int;
            if (parameterType == typeof(float)) return ScriptEventArgumentKind.Float;
            if (parameterType == typeof(string)) return ScriptEventArgumentKind.String;
            // Node：引擎真实类型。★ 2026-10-10 删除了 ScriptNode 门面轨道 ——
            //   脚本已具备全量直连能力，事件回调签名直接写 StoneEngine.Nodes.Node 即可，
            //   不再需要"脚本方法收 ScriptNode、组件方法收 Node"的双轨。
            if (parameterType == typeof(Node)) return ScriptEventArgumentKind.Node;
            // AnimationEvent 等时间点事件 payload：实现 Core 的 IScriptEventPayload 契约即识别
            // （AnimationEvent 在 Core 中实现该接口；本文件不再直接引用 Animation 程序集中的类型）。
            if (typeof(IScriptEventPayload).IsAssignableFrom(parameterType))
                return ScriptEventArgumentKind.AnimationEvent;
            return ScriptEventArgumentKind.None;
        }

        /// <summary>
        /// 合规判定：<b>必须带 <c>[EventCallback]</c></b> + <c>public</c> 实例 + 非静态/特殊名/抽象/泛型
        /// + 参数 0 或 1 个且类型在白名单内。
        /// </summary>
        public static bool IsEventMethod(MethodInfo method)
        {
            if (method.IsStatic || method.IsSpecialName || method.IsAbstract || method.ContainsGenericParameters)
                return false;

            // ★ 显式标注才收集（避免把类的全部 public 方法混入回调清单）
            if (method.GetCustomAttribute<StoneEngine.Core.EventCallbackAttribute>() == null) return false;

            // ★ 排除基类噪声（自检 4.22 暴露）：
            //   · object 的 GetType/ToString/GetHashCode（0 参，签名"合规"但无意义）；
            //   · 引擎脚本基类 Script/ScriptBehaviour 的生命周期回调（OnUpdate 等）——由引擎驱动，不是事件目标。
            //   用户脚本类自身声明的方法不受影响（声明类型 = 用户类型）。
            var declaring = method.DeclaringType;
            if (declaring == null || declaring == typeof(object)) return false;
            if (declaring == typeof(StoneEngine.Script.API.ScriptBehaviour)
                || declaring == typeof(StoneEngine.Script.API.Script))
            {
                return false;
            }

            var ps = method.GetParameters();
            if (ps.Length == 0) return true;
            if (ps.Length > 1) return false;
            return KindOf(ps[0].ParameterType) != ScriptEventArgumentKind.None;
        }

        /// <summary>枚举某类型上的全部合规事件方法（公开 Type 重载——供自检，不依赖脚本系统）。</summary>
        public static IEnumerable<MethodInfo> EnumerateEventMethods(Type type)
            => type.GetMethods(BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance | BindingFlags.FlattenHierarchy)
                   .Where(IsEventMethod);

        /// <summary>
        /// 收集全部合规事件回调方法（供面板下拉）：
        /// ① 脚本程序集中的 <c>ScriptBehaviour</c> 派生类（若脚本系统已初始化）；
        /// ② <paramref name="extraTypes"/> 传入的组件 / 功能对象类型（如 SceneComponentRegistry 注册的组件、Timer）。
        /// 去重键 = <c>(方法名, 参数种类, 声明类型)</c>——不同来源的同名方法各自保留（便于区分）。
        /// </summary>
        public static IReadOnlyList<EventMethodOption> GetEventMethods(IEnumerable<Type>? extraTypes = null)
        {
            var result = new List<EventMethodOption>();
            var seen = new HashSet<string>(StringComparer.Ordinal);

            // ① 脚本来源（脚本系统未初始化时两个集合都为空，不抛）
            //    · BehaviourTypes：ScriptBehaviour 派生类（类型目录，运行时仍需节点上已挂载的实例）
            //    · GlobalScripts：ScriptHost 已实例化的全局脚本（无需节点，实例本身就是合法回调目标）
            if (Scripts.IsInitialized)
            {
                foreach (var type in Scripts.BehaviourTypes)
                    CollectFrom(type, result, seen);
                foreach (var script in Scripts.GlobalScripts)
                {
                    if (script == null) continue;
                    CollectFrom(script.GetType(), result, seen);
                }
            }
            // ② 组件 / 功能对象
            if (extraTypes != null)
            {
                foreach (var type in extraTypes)
                {
                    if (type != null) CollectFrom(type, result, seen);
                }
            }

            return result
                .OrderBy(o => o.Name, StringComparer.Ordinal)
                .ThenBy(o => o.Kind)
                .ThenBy(o => o.SourceType, StringComparer.Ordinal)
                .ToList();
        }

        private static void CollectFrom(Type type, List<EventMethodOption> result, HashSet<string> seen)
        {
            foreach (var m in EnumerateEventMethods(type))
            {
                var ps = m.GetParameters();
                var kind = ps.Length == 0 ? ScriptEventArgumentKind.None : KindOf(ps[0].ParameterType);
                string source = m.DeclaringType?.Name ?? type.Name;
                if (seen.Add($"{m.Name}|{kind}|{source}"))
                {
                    // 携带 [EventCallback] 的 Label/Description（消费侧控件常驻展示 + 下拉 tooltip 用）
                    var attr = m.GetCustomAttribute<StoneEngine.Core.EventCallbackAttribute>();
                    result.Add(new EventMethodOption(m.Name, kind,
                        ps.Length == 1 ? ps[0].Name : null, source,
                        attr?.Label, attr?.Description));
                }
            }
        }

        /// <summary>
        /// 方法名是否存在于已知来源（面板标红校验；<b>全局范围</b>，非节点级）。
        /// 传入 <paramref name="extraTypes"/> 可覆盖组件 / 功能对象来源。
        /// </summary>
        public static bool NameExists(string name, IEnumerable<Type>? extraTypes = null)
            => !string.IsNullOrEmpty(name) && GetEventMethods(extraTypes).Any(o => o.Name == name);

        /// <summary>
        /// 在节点上查找匹配的事件回调方法（返回的 <paramref name="instance"/> 可能是<b>组件实例</b>
        /// 或<b>脚本实例</b>）。顺序：① 节点上的组件实例（<c>Timer</c> 等引擎侧 <c>[EventCallback]</c> 方法）；
        /// ② 节点上的脚本实例（<b>每次经 <see cref="Scripts.TryGetBehaviour"/> 重新解析</b>——热重载安全）。
        /// 匹配规则：名相同 + 参数种类兼容（第一个命中）。
        /// </summary>
        public static bool TryFindMethod(Node? node, string name, ScriptEventArgumentKind kind,
            out MethodInfo? method, out object? instance, out string? error)
        {
            method = null;
            instance = null;
            error = null;
            if (node == null) { error = "节点不存在（动画未挂载）"; return false; }
            if (string.IsNullOrEmpty(name)) { error = "事件未指定方法名"; return false; }

            // ① 组件实例（引擎侧 [EventCallback]，如 Timer.Restart）
            foreach (var comp in node.Components.GetAll<IComponent>())
            {
                if (comp == null) continue;
                if (TryMatch(comp.GetType(), name, kind, out method))
                {
                    instance = comp;
                    return true;
                }
            }

            // ② 脚本实例（门面侧 [EventCallback]，脚本类；热重载会重建实例——每次重新解析）
            foreach (var comp in node.Components.GetAll<ScriptComponent>())
            {
                string scriptTypeName = comp.ScriptTypeFullName;
                if (string.IsNullOrEmpty(scriptTypeName)) continue;
                if (!Scripts.TryGetBehaviour(scriptTypeName, node, out var beh) || beh == null) continue;
                if (TryMatch(beh.GetType(), name, kind, out method))
                {
                    instance = beh;
                    return true;
                }
            }

            error = $"节点上未找到匹配的回调方法「{name}（{kind}）」（组件/脚本未挂载或方法签名不符）";
            return false;
        }

        /// <summary>
        /// 在<b>任意已有实例</b>上查找匹配的事件回调方法（组件 / 行为脚本 / 全局脚本通用）。
        /// <para>与 <see cref="TryFindMethod"/> 的差别：后者按"节点 → 组件/ScripComponent"解析实例，
        /// 这里供 GUI 事件桥对"全局脚本实例"直接派发。</para>
        /// </summary>
        public static bool TryFindMethodOnInstance(object? instance, string name,
            ScriptEventArgumentKind kind, out MethodInfo? method)
        {
            method = null;
            if (instance == null || string.IsNullOrEmpty(name)) return false;
            return TryMatch(instance.GetType(), name, kind, out method);
        }

        private static bool TryMatch(Type type, string name, ScriptEventArgumentKind kind, out MethodInfo? method)
        {
            method = null;
            foreach (var m in EnumerateEventMethods(type))
            {
                if (!string.Equals(m.Name, name, StringComparison.Ordinal)) continue;
                var mKind = m.GetParameters().Length == 0
                    ? ScriptEventArgumentKind.None
                    : KindOf(m.GetParameters()[0].ParameterType);
                if (mKind != kind) continue;
                method = m;
                return true;
            }
            return false;
        }

        /// <summary>
        /// <b>参数物化（纯函数，可自检）</b>：按方法形参与事件参数种类构建实参数组。
        /// Int/Float/String 取事件值；Node 注入 <paramref name="nodeArg"/>；
        /// AnimationEvent 类 payload 直接注入 <paramref name="evt"/>（经 Core 的 <see cref="IScriptEventPayload"/> 泛型约束，
        /// 本方法不依赖具体 AnimationEvent 编译期类型）。
        /// </summary>
        public static bool BuildArguments<TEvent>(MethodInfo method, in TEvent evt, object? nodeArg,
            out object?[]? args, out string? error)
            where TEvent : struct, IScriptEventPayload
        {
            args = null;
            error = null;
            if (method == null) { error = "方法为空"; return false; }

            var ps = method.GetParameters();
            if (ps.Length == 0)
            {
                args = Array.Empty<object?>();
                return true;
            }
            if (ps.Length > 1)
            {
                error = $"方法「{method.Name}」参数超过 1 个（事件方法仅支持 0/1 参）";
                return false;
            }

            var need = KindOf(ps[0].ParameterType);
            if (need != evt.ArgumentKind)
            {
                error = $"方法「{method.Name}」参数类型（{need}）与事件参数（{evt.ArgumentKind}）不匹配";
                return false;
            }

            // 双轨注入：按形参的**具体类型**给对象（引擎组件方法用 Node/AnimationEvent；
            // 脚本方法用门面 ScriptNode/ScriptAnimationEvent）
            var paramType = ps[0].ParameterType;
            args = new object?[1];
            switch (evt.ArgumentKind)
            {
                case ScriptEventArgumentKind.Int:
                    args[0] = evt.Argument is int i ? i : 0;
                    break;
                case ScriptEventArgumentKind.Float:
                    args[0] = evt.Argument is float f ? f : 0f;
                    break;
                case ScriptEventArgumentKind.String:
                    args[0] = evt.Argument as string ?? string.Empty;
                    break;
                case ScriptEventArgumentKind.Node:
                    args[0] = nodeArg as Node;
                    if (args[0] == null)
                    {
                        error = "Node 参数需注入引擎 Node（应传挂载节点 / 脚本实例的 Node）";
                        args = null;
                        return false;
                    }
                    break;
                case ScriptEventArgumentKind.AnimationEvent:
                    // ★ 门面轨道已删（ScriptAnimationEvent）：直接注入引擎 AnimationEvent 本体。
                    //   漏这一支会让所有 [EventCallback](AnimationEvent) 方法在运行期报"未知事件参数种类"
                    //   ——白名单认它、注入器不认，属于只会在调用那一刻才炸的静默缺口。
                    args[0] = evt;
                    break;
                default:
                    error = $"未知事件参数种类：{evt.ArgumentKind}";
                    args = null;
                    return false;
            }
            return true;
        }

        // =====================================================================
        // 计时器 Tick 回调通道（[TimerEventCallback]）
        // =====================================================================
        // ★ 与动画事件通道并列、互不污染：
        //   · 动画清单只收 [EventCallback]（0/1 参），计时器只收 [TimerEventCallback]（固定 2 参）；
        //   · 签名规则单一来源 = Components 的 TimerEventCallbackReflection（与 TickEventArgs 同源），
        //     编辑器校验 / 运行期派发 / ConsoleVerify 断言三处共用，杜绝"面板能选、运行期找不到"。
        // =====================================================================

        /// <summary>
        /// 收集全部 <c>[TimerEventCallback]</c> 合规方法（供 Timer 检查器下拉）：
        /// ① 脚本程序集中的 <c>ScriptBehaviour</c> 派生类（若脚本系统已初始化）；
        /// ② <paramref name="extraTypes"/> 传入的组件类型（如组件注册表里的类型）。
        /// 去重键 = <c>(方法名, 声明类型)</c>。
        /// </summary>
        public static IReadOnlyList<EventMethodOption> GetTimerCallbackMethods(IEnumerable<Type>? extraTypes = null)
        {
            var result = new List<EventMethodOption>();
            var seen = new HashSet<string>(StringComparer.Ordinal);

            if (Scripts.IsInitialized)
            {
                foreach (var type in Scripts.BehaviourTypes)
                    CollectTimerFrom(type, result, seen);
            }
            if (extraTypes != null)
            {
                foreach (var type in extraTypes)
                {
                    if (type != null) CollectTimerFrom(type, result, seen);
                }
            }

            return result
                .OrderBy(o => o.Name, StringComparer.Ordinal)
                .ThenBy(o => o.SourceType, StringComparer.Ordinal)
                .ToList();
        }

        private static void CollectTimerFrom(Type type, List<EventMethodOption> result, HashSet<string> seen)
        {
            foreach (var m in StoneEngine.Components.TimerEventCallbackReflection.EnumerateTimerCallbackMethods(type))
            {
                string source = m.DeclaringType?.Name ?? type.Name;
                if (!seen.Add($"{m.Name}|{source}")) continue;
                var attr = m.GetCustomAttribute<StoneEngine.Components.TimerEventCallbackAttribute>();
                result.Add(new EventMethodOption(m.Name, ScriptEventArgumentKind.TimerTick,
                    null, source, attr?.Label, attr?.Description));
            }
        }

        /// <summary>方法名是否存在于计时器回调清单（面板标红校验；全局范围，非节点级）。</summary>
        public static bool TimerCallbackNameExists(string name, IEnumerable<Type>? extraTypes = null)
            => !string.IsNullOrEmpty(name) && GetTimerCallbackMethods(extraTypes).Any(o => o.Name == name);

        /// <summary>
        /// 在节点上查找计时器回调方法（先组件后脚本，与动画事件同序）。
        /// <b>每次触发重新解析脚本实例</b>（热重载安全，禁缓存）。
        /// ★ 组件列表先 <c>ToList()</c> 快照：回调方法内部可能 <c>AddComponent</c>
        /// （惰性 <c>GetAll&lt;T&gt;()</c> 期间改集合会抛「Collection was modified」）。
        /// </summary>
        public static bool TryFindTimerCallbackMethod(Node? node, string name,
            out MethodInfo? method, out object? instance, out string? error)
        {
            method = null;
            instance = null;
            error = null;
            if (node == null) { error = "计时器未挂载节点"; return false; }
            if (string.IsNullOrEmpty(name)) { error = "未指定 Tick 回调方法名"; return false; }

            // ① 组件实例（引擎侧 [TimerEventCallback]）
            foreach (var comp in node.Components.GetAll<IComponent>().ToList())
            {
                if (comp == null) continue;
                if (TryMatchTimer(comp.GetType(), name, out method))
                {
                    instance = comp;
                    return true;
                }
            }

            // ② 脚本实例（每次经 Scripts.TryGetBehaviour 重新解析）
            foreach (var comp in node.Components.GetAll<ScriptComponent>().ToList())
            {
                string scriptTypeName = comp.ScriptTypeFullName;
                if (string.IsNullOrEmpty(scriptTypeName)) continue;
                if (!Scripts.TryGetBehaviour(scriptTypeName, node, out var beh) || beh == null) continue;
                if (TryMatchTimer(beh.GetType(), name, out method))
                {
                    instance = beh;
                    return true;
                }
            }

            error = $"节点上未找到计时器回调方法「{name}」（组件/脚本未挂载或签名不符："
                    + StoneEngine.Components.TimerEventCallbackReflection.SignatureText + "）";
            return false;
        }

        private static bool TryMatchTimer(Type type, string name, out MethodInfo? method)
        {
            method = null;
            foreach (var m in StoneEngine.Components.TimerEventCallbackReflection.EnumerateTimerCallbackMethods(type))
            {
                if (string.Equals(m.Name, name, StringComparison.Ordinal))
                {
                    method = m;
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// <b>参数物化</b>：<c>(sender, e)</c> —— sender = 触发事件的计时器实例，e = 本次 Tick 事件参数。
        /// 规则委托给 <see cref="StoneEngine.Components.TimerEventCallbackReflection"/>（同源）。
        /// </summary>
        public static bool BuildTimerArguments(MethodInfo method, object? sender,
            StoneEngine.Components.TickEventArgs e, out object?[]? args, out string? error)
            => StoneEngine.Components.TimerEventCallbackReflection.BuildArguments(method, sender, e, out args, out error);
    }
}
