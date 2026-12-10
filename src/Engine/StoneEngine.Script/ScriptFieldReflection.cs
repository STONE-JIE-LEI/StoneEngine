using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using StoneEngine.Core;

namespace StoneEngine.Script
{
    /// <summary>
    /// 脚本字段反射助手：枚举 <see cref="ScriptBehaviour"/> 类型上带 <see cref="ScriptFieldAttribute"/>
    /// 且类型受支持的 public 字段，供检查器绘制与场景字段回填（Inspector / SceneScriptBinder 共用）。
    /// 受支持类型白名单复用 <see cref="ScenePropertyReflection.IsSupportedScenePropertyType"/>。
    /// </summary>
    public static class ScriptFieldReflection
    {
        /// <summary>字段类型是否可被检查器编辑 + 场景序列化。</summary>
        public static bool IsSupportedFieldType(Type fieldType)
            => ScenePropertyReflection.IsSupportedScenePropertyType(fieldType);

        /// <summary>枚举类型上全部「受支持的 [ScriptField] 标注」public 字段，按名称排序（含继承链）。</summary>
        public static IReadOnlyList<FieldInfo> GetFields(Type type)
        {
            if (type == null) return Array.Empty<FieldInfo>();
            return type.GetFields(BindingFlags.Public | BindingFlags.Instance | BindingFlags.FlattenHierarchy)
                .Where(f => f.GetCustomAttribute<ScriptFieldAttribute>() != null
                         && IsSupportedFieldType(f.FieldType))
                .OrderBy(f => f.Name, StringComparer.Ordinal)
                .ToList();
        }

        /// <summary>读取字段值（异常返回 null）。</summary>
        public static object? GetValue(object instance, FieldInfo field)
        {
            try { return field.GetValue(instance); }
            catch { return null; }
        }

        /// <summary>写入字段值；返回是否成功。</summary>
        public static bool SetValue(object instance, FieldInfo field, object? value)
        {
            try { field.SetValue(instance, value); return true; }
            catch { return false; }
        }
    }
}