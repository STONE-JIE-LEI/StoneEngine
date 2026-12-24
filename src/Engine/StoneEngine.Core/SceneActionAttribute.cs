using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace StoneEngine.Core
{
    /// <summary>
    /// <b>编辑功能入口的两种形态</b>（<see cref="SceneActionAttribute.Kind"/>）。
    /// </summary>
    public enum SceneActionKind
    {
        /// <summary>按下即反射执行一次（语义等价于 <c>[SceneMethod]</c>）。</summary>
        Invoke = 0,

        /// <summary>
        /// 按下由<b>编辑器</b>打开一个对话框（方法体<b>不执行</b>，仅作身份标识）。
        /// 参数由对话框收集、结果由对话框写回，引擎侧不感知 UI。
        /// </summary>
        OpenDialog = 1,
    }

    /// <summary>
    /// <b>组件行为 / 编辑功能入口</b>：把"组件上可做的一件事"声明成元数据，
    /// 由编辑器按依赖条件决定入口的显示，并在点击时分派（立即执行 / 打开对话框）。
    /// <para>
    /// 与 <see cref="SceneMethodAttribute"/> <b>并存</b>而非替代：<c>[SceneMethod]</c> 是"执行一个无参方法"，
    /// 本特性是"编辑期功能入口"——多了<b>依赖校验</b>与<b>对话框形态</b>。
    /// </para>
    /// <para>
    /// ★ 定义在 Core（最内层程序集，引擎侧与脚本侧都能引用，同 <c>EventCallbackAttribute</c> 的约定）；
    /// 因此 <see cref="RequiresAnyOf"/> 只能用<b>类型全名字符串</b>（Core 不能引用 Rendering / Physics 等模块）。
    /// 组件类型键由 <c>SceneComponentRegistry.DefaultKey</c> 生成（= <c>type.FullName</c>），可直接比对。
    /// </para>
    /// </summary>
    [AttributeUsage(AttributeTargets.Method, Inherited = true, AllowMultiple = false)]
    public sealed class SceneActionAttribute : Attribute
    {
        /// <summary>检查器按钮显示名（默认取方法名）。</summary>
        public string? Label { get; set; }

        /// <summary>按钮悬停说明。</summary>
        public string? Description { get; set; }

        /// <summary>面板内排序（升序；同序按方法名 Ordinal，步进 10 留插入空间）。</summary>
        public int Order { get; set; }

        /// <summary>分派形态（默认 <see cref="SceneActionKind.Invoke"/>）。</summary>
        public SceneActionKind Kind { get; set; } = SceneActionKind.Invoke;

        /// <summary>
        /// 依赖：节点上存在其中<b>任一</b>类型才允许显示入口（OR 语义）。
        /// 元素为 <c>type.FullName</c>；空 / null ⇒ 无依赖（恒显示）。
        /// </summary>
        public string[]? RequiresAnyOf { get; set; }

        /// <summary>依赖不满足时在组件属性区顶部显示的一行灰字（未声明依赖时忽略）。</summary>
        public string? RequirementHint { get; set; }

        /// <summary>依赖不满足时的一键补齐按钮文案（未声明依赖时忽略）。</summary>
        public string? RequirementFixLabel { get; set; }

        /// <summary>
        /// 一键补齐要添加的组件类型全名；null ⇒ 取 <see cref="RequiresAnyOf"/> 里第一个未满足者。
        /// </summary>
        public string? RequirementFixTypeName { get; set; }

        /// <summary>
        /// 可选能力：依赖不满足时**直接隐藏**该入口，不显示“缺少依赖”提示/一键补齐（组件本身不依赖这些类型）。
        /// 例：RigidBody2D 的「生成碰撞体」只在节点有 Sprite/Text 时出现，没有也不影响刚体使用。
        /// </summary>
        public bool Optional { get; set; }
    }

    /// <summary>
    /// <see cref="SceneActionAttribute"/> 的元数据快照（发现结果的不可变视图）。
    /// </summary>
    /// <param name="Name">方法名。</param>
    /// <param name="Method">方法反射信息。</param>
    /// <param name="Label">按钮显示名（可空）。</param>
    /// <param name="Description">按钮悬停说明（可空）。</param>
    /// <param name="Order">排序键。</param>
    /// <param name="Kind">分派形态。</param>
    /// <param name="RequiresAnyOf">依赖类型全名集合（OR 语义；空数组 = 无依赖）。</param>
    /// <param name="RequirementHint">依赖不满足时的灰字说明（可空）。</param>
    /// <param name="RequirementFixLabel">一键补齐按钮文案（可空）。</param>
    /// <param name="RequirementFixTypeName">一键补齐的类型全名（可空 ⇒ 取首个未满足者）。</param>
    public sealed record SceneActionInfo(
        string Name,
        MethodInfo Method,
        string? Label,
        string? Description,
        int Order,
        SceneActionKind Kind,
        string[] RequiresAnyOf,
        string? RequirementHint,
        string? RequirementFixLabel,
        string? RequirementFixTypeName,
        bool Optional = false)
    {
        /// <summary>按钮显示名（Label 优先，回落方法名）。</summary>
        public string DisplayLabel => Label ?? Name;

        /// <summary>稳定标识（面板 ID / handler 查表用，<b>不用 DisplayLabel</b>——它可能重复或被改）。</summary>
        public string ActionId => Name;
    }

    /// <summary>
    /// 依赖判定结果（纯函数产物）。
    /// </summary>
    /// <param name="Satisfied">依赖是否满足（满足时才显示入口）。</param>
    /// <param name="Hint">依赖不满足时的说明（满足时为空串）。</param>
    /// <param name="MissingTypeName">可用于一键补齐的类型全名（可空）。</param>
    /// <param name="FixLabel">一键补齐按钮文案（可空 ⇒ 不显示按钮）。</param>
    public readonly record struct SceneActionDependencyResult(
        bool Satisfied,
        string Hint,
        string? MissingTypeName,
        string? FixLabel)
    {
        /// <summary>是否需要提供"一键补齐"入口。</summary>
        public bool CanFix => !Satisfied && !string.IsNullOrEmpty(MissingTypeName)
                              && !string.IsNullOrEmpty(FixLabel);
    }

    /// <summary>
    /// <b>编辑功能的发现、排序、依赖判定与调用</b>（全部可无窗口验证的纯逻辑）。
    /// <para>发现规则与 <c>SceneMethodReflection</c> 严格一致：public + 实例 + <b>无参</b> + 非泛型 + 非特殊名。</para>
    /// </summary>
    public static class SceneActionReflection
    {
        /// <summary>
        /// 收集某个组件类型上声明的全部编辑功能。
        /// </summary>
        /// <param name="type">组件类型（null ⇒ 空表）。</param>
        public static IReadOnlyList<SceneActionInfo> GetActions(Type? type)
        {
            var result = new List<SceneActionInfo>();
            if (type == null) return result;

            foreach (var m in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.FlattenHierarchy))
            {
                if (m.IsStatic || m.IsSpecialName || m.ContainsGenericParameters) continue;
                var attr = m.GetCustomAttribute<SceneActionAttribute>();
                if (attr == null) continue;
                if (m.GetParameters().Length != 0) continue;   // 带参方法不支持（与 SceneMethod 同约定）

                result.Add(new SceneActionInfo(
                    m.Name,
                    m,
                    attr.Label,
                    attr.Description,
                    attr.Order,
                    attr.Kind,
                    attr.RequiresAnyOf ?? Array.Empty<string>(),
                    attr.RequirementHint,
                    attr.RequirementFixLabel,
                    attr.RequirementFixTypeName,
                    attr.Optional));
            }
            return result.OrderBy(x => x.Order)
                         .ThenBy(x => x.Name, StringComparer.Ordinal)
                         .ToList();
        }

        /// <summary>
        /// 反射调用（<b>吞异常</b>：ImGui 帧内冒泡会崩编辑器）。
        /// <c>Kind = <see cref="SceneActionKind.OpenDialog"/></c> 的功能<b>不应</b>走这里——
        /// 它由编辑器分派到对话框处理器；误调用时会得到一条明确的错误字符串。
        /// </summary>
        /// <param name="info">功能元数据（null ⇒ 失败）。</param>
        /// <param name="instance">目标组件实例（null ⇒ 失败）。</param>
        /// <param name="error">失败原因（成功时为 null）。</param>
        public static bool TryInvoke(SceneActionInfo? info, object? instance, out string? error)
        {
            error = null;
            if (info == null) { error = "功能信息为空"; return false; }
            if (instance == null) { error = "目标组件实例为空（场景未装载？）"; return false; }
            if (info.Kind == SceneActionKind.OpenDialog)
            {
                error = $"「{info.DisplayLabel}」是对话框型编辑功能，应由编辑器分派，不直接反射调用";
                return false;
            }
            try
            {
                info.Method.Invoke(instance, null);
                return true;
            }
            catch (Exception ex)
            {
                error = ex.InnerException is { } inner
                    ? $"「{info.DisplayLabel}」执行失败：{inner.GetType().Name}: {inner.Message}"
                    : $"「{info.DisplayLabel}」调用失败：{ex.GetType().Name}: {ex.Message}";
                return false;
            }
        }

        /// <summary>
        /// <b>依赖判定（纯函数）</b>：节点上存在 <see cref="SceneActionInfo.RequiresAnyOf"/> 中任一类型即满足。
        /// </summary>
        /// <param name="info">功能元数据（null ⇒ 视为不满足）。</param>
        /// <param name="hasComponent">按类型全名判断节点上是否存在该组件。</param>
        public static SceneActionDependencyResult EvaluateDependencies(
            SceneActionInfo? info, Func<string, bool> hasComponent)
        {
            if (info == null)
                return new SceneActionDependencyResult(false, "功能信息为空", null, null);
            if (info.RequiresAnyOf.Length == 0 || hasComponent == null)
                return new SceneActionDependencyResult(true, string.Empty, null, null);

            for (int i = 0; i < info.RequiresAnyOf.Length; i++)
            {
                string name = info.RequiresAnyOf[i];
                if (string.IsNullOrEmpty(name)) continue;
                if (hasComponent(name)) return new SceneActionDependencyResult(true, string.Empty, null, null);
            }

            // 可选能力：仅用于控制入口显隐（不提示缺失、不自动补组件）。
            if (info.Optional)
                return new SceneActionDependencyResult(false, string.Empty, null, null);

            // 全部缺失：给出说明 + 可补齐的目标类型（显式指定优先，否则取第一个非空候选）
            string? fixType = info.RequirementFixTypeName;
            if (string.IsNullOrEmpty(fixType))
            {
                foreach (var name in info.RequiresAnyOf)
                {
                    if (!string.IsNullOrEmpty(name)) { fixType = name; break; }
                }
            }
            string hint = string.IsNullOrEmpty(info.RequirementHint)
                ? "缺少执行该功能所需的组件"
                : info.RequirementHint!;
            return new SceneActionDependencyResult(false, hint, fixType, info.RequirementFixLabel);
        }
    }
}
