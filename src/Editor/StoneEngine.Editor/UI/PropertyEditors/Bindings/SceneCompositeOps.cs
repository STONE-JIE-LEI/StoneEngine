using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using StoneEngine.Core;

namespace StoneEngine.Editor.UI.PropertyEditors
{
    /// <summary>容器路径一步：序列下标（Index &gt;= 0）或嵌套成员（Member != null）。</summary>
    internal readonly record struct ScenePathPart(int Index, ScenePropertyInfo? Member)
    {
        public static ScenePathPart ForIndex(int index) => new(index, null);
        public static ScenePathPart ForMember(ScenePropertyInfo member) => new(-1, member);
    }

    /// <summary>
    /// 容器/嵌套的纯数据操作：从顶层属性值克隆整份快照、按路径读写/增删，再由根 Binding 一次
    /// SetProperty 落盘。每次改动仍是一条顶层属性撤销命令（与原 DrawContainerProperty 相同粒度）。
    /// 不在宿主对象上就地改值，避免协调器 beforeFrame 被同步污染。
    /// </summary>
    internal static class SceneCompositeOps
    {
        public const string ParticleEmitterElementAction = "编辑";
        private const string ParticleEmitterTypeName = "StoneEngine.Particles.ParticleEmitterData";

        public static object? GetAtPath(ScenePropertyBinding root, IReadOnlyList<ScenePathPart> path)
            => GetAtPathFromValue(root.ReadRootValue(), path);

        public static object? GetAtPathFromValue(object? current, IReadOnlyList<ScenePathPart> path)
        {
            for (int i = 0; i < path.Count; i++)
            {
                if (current == null) return null;
                ScenePathPart part = path[i];
                if (part.Member != null)
                {
                    current = ScenePropertyReflection.GetValue(current, part.Member);
                }
                else if (part.Index >= 0)
                {
                    if (current is not IList list || part.Index >= list.Count) return null;
                    current = list[part.Index];
                }
                else
                {
                    return null;
                }
            }
            return current;
        }

        public static IReadOnlyList<object?> ReadItems(object? value)
        {
            var items = new List<object?>();
            if (value is IEnumerable enumerable && value is not string)
            {
                foreach (object? item in enumerable) items.Add(item);
            }
            return items;
        }

        public static int Count(ScenePropertyBinding root, IReadOnlyList<ScenePathPart> path)
            => ReadItems(GetAtPath(root, path)).Count;

        public static Type GetElementType(Type declaredType)
        {
            Type core = Nullable.GetUnderlyingType(declaredType) ?? declaredType;
            if (core.IsArray) return core.GetElementType()!;
            if (core.IsGenericType) return core.GetGenericArguments()[0];
            return typeof(object);
        }

        public static IReadOnlyList<IPropertyBinding> BuildElements(
            ScenePropertyBinding root,
            IReadOnlyList<ScenePathPart> path,
            Type declaredType,
            int depth,
            string key,
            string label)
        {
            object? current = GetAtPath(root, path);
            IReadOnlyList<object?> items = ReadItems(current);
            Type elementType = GetElementType(declaredType);
            var result = new List<IPropertyBinding>(items.Count);
            for (int i = 0; i < items.Count; i++)
            {
                var childPath = new ScenePathPart[path.Count + 1];
                for (int j = 0; j < path.Count; j++) childPath[j] = path[j];
                childPath[^1] = ScenePathPart.ForIndex(i);
                result.Add(new SceneChildBinding(
                    root,
                    childPath,
                    elementType,
                    depth + 1,
                    $"{key}[{i}]",
                    $"{label}[{i}]",
                    metadata: null,
                    root.HostComponentType));
            }
            return result;
        }

        public static IReadOnlyList<IPropertyBinding> BuildMembers(
            ScenePropertyBinding root,
            IReadOnlyList<ScenePathPart> path,
            Type declaredType,
            int depth,
            string key,
            string label)
        {
            object? current = GetAtPath(root, path);
            if (current == null) return Array.Empty<IPropertyBinding>();
            Type core = Nullable.GetUnderlyingType(declaredType) ?? declaredType;
            var result = new List<IPropertyBinding>();
            foreach (ScenePropertyInfo member in ScenePropertyReflection.GetProperties(core))
            {
                var childPath = new ScenePathPart[path.Count + 1];
                for (int j = 0; j < path.Count; j++) childPath[j] = path[j];
                childPath[^1] = ScenePathPart.ForMember(member);
                result.Add(new SceneChildBinding(
                    root,
                    childPath,
                    member.PropertyType,
                    depth + 1,
                    $"{key}.{member.Name}",
                    ScenePropertyLabel.Clean(member.Label),
                    metadata: member,
                    root.HostComponentType));
            }
            return result;
        }

        public static bool AddElement(
            ScenePropertyBinding root,
            IReadOnlyList<ScenePathPart> path,
            Type declaredType)
        {
            object? rootValue = root.ReadRootValue();
            if (rootValue == null) return false;
            object? clone = root.SnapshotRootValue(rootValue);
            if (clone == null) return false;

            Type elementType = GetElementType(declaredType);
            var items = new List<object?>(ReadItems(GetAtPathFromValue(clone, path)));
            items.Add(DefaultFor(elementType));
            object newContainer = BuildSequenceValue(declaredType, items);

            bool ok;
            if (path.Count == 0)
            {
                clone = newContainer;
                ok = true;
            }
            else
            {
                ok = TrySetInClone(clone, path, newContainer);
            }
            if (!ok) return false;
            root.WriteRootValue(clone, silent: false);
            return true;
        }

        public static bool RemoveElement(
            ScenePropertyBinding root,
            IReadOnlyList<ScenePathPart> path,
            Type declaredType,
            int index)
        {
            object? rootValue = root.ReadRootValue();
            if (rootValue == null) return false;
            object? clone = root.SnapshotRootValue(rootValue);
            if (clone == null) return false;

            var items = new List<object?>(ReadItems(GetAtPathFromValue(clone, path)));
            if (index < 0 || index >= items.Count) return false;
            items.RemoveAt(index);
            object newContainer = BuildSequenceValue(declaredType, items);

            bool ok;
            if (path.Count == 0)
            {
                clone = newContainer;
                ok = true;
            }
            else
            {
                ok = TrySetInClone(clone, path, newContainer);
            }
            if (!ok) return false;
            root.WriteRootValue(clone, silent: false);
            return true;
        }

        public static bool CreateInstance(
            ScenePropertyBinding root,
            IReadOnlyList<ScenePathPart> path,
            Type declaredType)
        {
            Type core = Nullable.GetUnderlyingType(declaredType) ?? declaredType;
            object? instance;
            try { instance = Activator.CreateInstance(core); }
            catch { return false; }
            if (instance == null) return false;
            return TrySetAtPath(root, path, instance, silent: false);
        }

        public static bool TrySetAtPath(
            ScenePropertyBinding root,
            IReadOnlyList<ScenePathPart> path,
            object? value,
            bool silent)
        {
            if (path.Count == 0)
            {
                root.WriteRootValue(value, silent);
                return true;
            }

            object? rootValue = root.ReadRootValue();
            if (rootValue == null) return false;
            object? clone = root.SnapshotRootValue(rootValue);
            if (clone == null) return false;
            if (!TrySetInClone(clone, path, value)) return false;
            root.WriteRootValue(clone, silent);
            return true;
        }

        /// <summary>
        /// 在已克隆的根值内按路径写入；只改克隆树，不触碰宿主/mock 实体。
        /// 递归回溯时把值类型中间层（struct/嵌套 struct/List&lt;struct&gt; 元素）写回父容器，
        /// 否则 Text.RenderConfiguration 这类“结构体套结构体成员”的修改会丢在装箱副本里。
        /// </summary>
        private static bool TrySetInClone(object cloneRoot, IReadOnlyList<ScenePathPart> path, object? value)
            => TrySetInCloneAt(cloneRoot, path, 0, value);

        private static bool TrySetInCloneAt(object? current, IReadOnlyList<ScenePathPart> path, int depth, object? value)
        {
            if (current == null || depth >= path.Count) return false;
            ScenePathPart part = path[depth];
            bool last = depth == path.Count - 1;

            if (part.Member != null)
            {
                if (last) return ScenePropertyReflection.SetValue(current, part.Member, value);
                object? child = ScenePropertyReflection.GetValue(current, part.Member);
                if (!TrySetInCloneAt(child, path, depth + 1, value)) return false;
                // 值类型成员是装箱副本：改完必须写回当前对象，否则上层看不到这次修改。
                if (child != null && child.GetType().IsValueType)
                    return ScenePropertyReflection.SetValue(current, part.Member, child);
                return true;
            }

            if (part.Index >= 0)
            {
                if (current is not IList list || part.Index < 0 || part.Index >= list.Count) return false;
                if (last)
                {
                    list[part.Index] = value;
                    return true;
                }
                object? child = list[part.Index];
                if (!TrySetInCloneAt(child, path, depth + 1, value)) return false;
                if (child != null && child.GetType().IsValueType)
                    list[part.Index] = child;
                return true;
            }
            return false;
        }

        public static object? DefaultFor(Type t)
        {
            try { return Activator.CreateInstance(t); }
            catch { return null; }
        }

        /// <summary>按声明类型重建 List&lt;T&gt;/T[]，避免提交值与属性声明类型不一致。</summary>
        public static object BuildSequenceValue(Type declaredType, IReadOnlyList<object?> items)
        {
            Type core = Nullable.GetUnderlyingType(declaredType) ?? declaredType;
            Type elementType = GetElementType(declaredType);
            if (core.IsArray)
            {
                Array array = Array.CreateInstance(elementType, items.Count);
                for (int i = 0; i < items.Count; i++) array.SetValue(items[i], i);
                return array;
            }
            Type listType = typeof(List<>).MakeGenericType(elementType);
            var list = (IList)Activator.CreateInstance(listType)!;
            foreach (object? item in items) list.Add(item);
            return list;
        }

        public static string? ElementActionLabel(ScenePropertyBinding root, IReadOnlyList<ScenePathPart> path, Type declaredType)
        {
            // 旧 Inspector 只在顶层序列的 ParticleEmitterData 元素旁显示「编辑」快捷入口。
            if (path.Count != 0) return null;
            Type elementType = GetElementType(declaredType);
            return elementType.FullName == ParticleEmitterTypeName ? ParticleEmitterElementAction : null;
        }
    }
}
