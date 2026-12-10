using System;
using System.Collections.Generic;
using System.Linq;

namespace StoneEngine.Core
{
    /// <summary>
    /// 通用组件标记：不受节点 <see cref="OnlyAcceptComponentAttribute"/> 白名单限制，
    /// 可挂载到任意节点（如 Transform、ScriptComponent）。
    /// </summary>
    public interface IUniversalComponent
    {
    }

    /// <summary>
    /// 节点只接受指定类型组件的白名单约束。
    /// <para>
    /// 功能节点（如 GUIDesktop）用它阻止用户/脚本随意挂载无关组件；
    /// <c>Transform</c> 是所有节点的基本组件，始终允许，不需要写进白名单。
    /// </para>
    /// <para>
    /// 约束同时用于：编辑器「添加组件」候选过滤、<c>EditorApp.AddComponent</c> 门禁、
    /// 运行时 <c>ComponentCollection</c> 插入校验。
    /// </para>
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = true)]
    public sealed class OnlyAcceptComponentAttribute : Attribute
    {
        /// <summary>允许挂载的组件类型（子类也视为允许）。</summary>
        public IReadOnlyList<Type> Types { get; }

        /// <summary>声明节点只接受这些组件类型。</summary>
        public OnlyAcceptComponentAttribute(params Type[] types)
        {
            Types = (types ?? Array.Empty<Type>()).Where(t => t != null).ToArray();
        }

        /// <summary>指定组件类型是否在允许列表内（Transform/ScriptComponent 等通用组件恒允许）。</summary>
        public bool Allows(Type componentType)
            => componentType != null
               && (typeof(IUniversalComponent).IsAssignableFrom(componentType)
                   || Types.Any(t => t.IsAssignableFrom(componentType)));
    }
}
