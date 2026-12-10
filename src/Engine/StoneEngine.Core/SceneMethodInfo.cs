using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace StoneEngine.Core
{
    /// <summary>
    /// <b>场景方法特性</b>（对标 <see cref="ScenePropertyAttribute"/>）：声明组件内<b>可被编辑器检查器直接调用</b>
    /// 的方法。检查器在组件属性区之后创建独立可折叠「方法」面板，以按钮列表列举；按下按钮方法执行一次。
    /// <para>
    /// <b>范围限制</b>：只支持 <c>public</c> 实例<b>无参</b>方法——带参方法 / 任何带参数的重载<b>一律不收集</b>
    /// （参数语义复杂且用户难以精准控制；更复杂的需求放脚本层由脚本调用）。
    /// </para>
    /// <para>用法：<c>[SceneMethod(Label = "暂停", Order = 20, Description = "暂停后保留进度")]</c></para>
    /// </summary>
    [AttributeUsage(AttributeTargets.Method, Inherited = true, AllowMultiple = false)]
    public sealed class SceneMethodAttribute : Attribute
    {
        /// <summary>检查器显示名（默认取方法名）。</summary>
        public string? Label { get; set; }

        /// <summary>按钮悬停说明（可选）。</summary>
        public string? Description { get; set; }

        /// <summary>面板内排序（升序；同序按方法名 Ordinal）。</summary>
        public int Order { get; set; }
    }

    /// <summary>一个已声明的场景方法（反射 + 元数据快照，供检查器按钮列表消费）。</summary>
    public sealed record SceneMethodInfo(
        string Name,
        MethodInfo Method,
        string? Label,
        string? Description,
        int Order)
    {
        /// <summary>检查器按钮文本。</summary>
        public string DisplayLabel => Label ?? Name;

        public override string ToString() => $"{DisplayLabel} ({Name})";
    }

    /// <summary>
    /// 场景方法的反射收集与调用（<b>检查器与自检共用</b>）。
    /// 收集规则：<c>[SceneMethod]</c> + public + 实例 + 无参 + 非泛型 + 非特殊名（属性访问器）；
    /// <b>带参方法与重载一律跳过</b>（范围限制，见 <see cref="SceneMethodAttribute"/>）。
    /// </summary>
    public static class SceneMethodReflection
    {
        /// <summary>收集指定类型上声明的全部场景方法（按 Order → Name 排序；无则返回空列表）。</summary>
        public static IReadOnlyList<SceneMethodInfo> GetMethods(Type type)
        {
            var result = new List<SceneMethodInfo>();
            if (type == null) return result;

            foreach (var m in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.FlattenHierarchy))
            {
                if (m.IsStatic || m.IsSpecialName || m.ContainsGenericParameters) continue;
                var attr = m.GetCustomAttribute<SceneMethodAttribute>();
                if (attr == null) continue;
                if (m.GetParameters().Length != 0) continue;   // ★ 仅无参（带参/重载不支持 —— 静默跳过）
                result.Add(new SceneMethodInfo(m.Name, m, attr.Label, attr.Description, attr.Order));
            }

            return result
                .OrderBy(x => x.Order)
                .ThenBy(x => x.Name, StringComparer.Ordinal)
                .ToList();
        }

        /// <summary>
        /// 反射调用（统一入口）：<b>异常吞成 error 字符串</b>，绝不向外抛
        /// （检查器按钮点击发生在 ImGui 帧内，冒泡会崩编辑器）。
        /// </summary>
        public static bool TryInvoke(SceneMethodInfo info, object? instance, out string? error)
        {
            error = null;
            if (info == null) { error = "方法信息为空"; return false; }
            if (instance == null) { error = "目标组件实例为空（场景未装载？）"; return false; }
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
    }
}
