using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.Json;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Nodes;
using StoneEngine.SceneAssets;
using StoneEngine.Script;
using StoneEngine.Script.API;
using ScriptBase = StoneEngine.Script.API.Script;

namespace StoneEngine.GUI
{
    /// <summary>源成员读写描述（统一封装脚本字段、组件属性与代码对象的属性/字段）。</summary>
    public sealed class TwoWayMemberAccessor
    {
        public string Name { get; }
        public Type MemberType { get; }
        public bool CanRead { get; }
        public bool CanWrite { get; }
        public Func<object, object?> Getter { get; }
        public Action<object, object?> Setter { get; }

        public TwoWayMemberAccessor(string name, Type memberType, bool canRead, bool canWrite,
            Func<object, object?> getter, Action<object, object?> setter)
        {
            Name = name;
            MemberType = memberType;
            CanRead = canRead;
            CanWrite = canWrite;
            Getter = getter;
            Setter = setter;
        }
    }

    /// <summary>
    /// 双向数据源绑定的「源」侧门面：命名 C# 对象注册表、成员目录、按路径现查活实例的读取与写回。
    /// <para>独立模块，不依赖旧 <c>GuiBindingSources</c>；不跨调用缓存脚本实例或 FieldInfo（热重载安全）。</para>
    /// </summary>
    public static class TwoWayDataSources
    {
        private static readonly Dictionary<string, object> NamedObjects = new(StringComparer.Ordinal);
        private static readonly object Gate = new();

        /// <summary>测试/宿主可覆写「是否处于场景编辑态」判据；默认按挂载场景是否为 EditorScene 判断。</summary>
        public static Func<Node?, bool>? IsDesignTimeOverride { get; set; }

        /// <summary>可选宿主覆写：自定义全局脚本实例来源（默认读 Scripts.GlobalScripts）。</summary>
        public static Func<IReadOnlyList<ScriptBase>>? GlobalScriptsProvider { get; set; }

        /// <summary>可选宿主覆写：自定义「节点 + 脚本类型全名」活实例查找（默认 Scripts.TryGetBehaviour）。</summary>
        public static Func<string, Node, ScriptBehaviour?>? BehaviourResolver { get; set; }

        /// <summary>可选宿主覆写：自定义行为脚本类型目录（默认 Scripts.BehaviourTypes）。</summary>
        public static Func<IReadOnlyList<Type>>? BehaviourTypesProvider { get; set; }

        // ------------------------------------------------------------------
        // 命名代码对象源注册（供游戏代码 / ViewModel 绑定）
        // ------------------------------------------------------------------
        /// <summary>注册一个命名代码对象源（重名覆盖；传入对象须非 null）。</summary>
        public static void Register(string name, object instance)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("数据源名称不能为空", nameof(name));
            if (instance == null) throw new ArgumentNullException(nameof(instance));
            lock (Gate) NamedObjects[name.Trim()] = instance;
        }

        /// <summary>注销命名数据源（不存在返回 false）。</summary>
        public static bool Unregister(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return false;
            lock (Gate) return NamedObjects.Remove(name.Trim());
        }

        /// <summary>查询命名数据源实例（不克隆引用，返回当前注册对象）。</summary>
        public static bool TryGetRegistered(string? name, out object? instance)
        {
            instance = null;
            if (string.IsNullOrWhiteSpace(name)) return false;
            lock (Gate) return NamedObjects.TryGetValue(name!.Trim(), out instance);
        }

        /// <summary>当前已注册的命名数据源名称（排序快照）。</summary>
        public static IReadOnlyList<string> RegisteredNames
        {
            get
            {
                lock (Gate)
                {
                    var list = new List<string>(NamedObjects.Keys);
                    list.Sort(StringComparer.Ordinal);
                    return list;
                }
            }
        }

        /// <summary>枚举代码对象类型上的公共实例属性与公共实例字段（供源选择器与运行时解析共用同一目录）。</summary>
        public static IReadOnlyList<TwoWayMemberAccessor> GetObjectMembers(Type? type)
        {
            var list = new List<TwoWayMemberAccessor>();
            if (type == null) return list;
            foreach (PropertyInfo p in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!p.CanRead || p.GetIndexParameters().Length != 0) continue;
                PropertyInfo captured = p;
                list.Add(new TwoWayMemberAccessor(captured.Name, captured.PropertyType, true, captured.CanWrite,
                    o => captured.GetValue(o),
                    (o, v) =>
                    {
                        if (!captured.CanWrite) throw new InvalidOperationException($"属性只读：{captured.Name}");
                        captured.SetValue(o, v);
                    }));
            }
            foreach (FieldInfo f in type.GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                if (f.IsStatic || f.IsLiteral) continue;
                FieldInfo captured = f;
                list.Add(new TwoWayMemberAccessor(captured.Name, captured.FieldType, true, !captured.IsInitOnly,
                    o => captured.GetValue(o),
                    (o, v) =>
                    {
                        if (captured.IsInitOnly) throw new InvalidOperationException($"字段只读：{captured.Name}");
                        captured.SetValue(o, v);
                    }));
            }
            list.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
            return list;
        }

        /// <summary>枚举脚本类型的 public [ScriptField] 字段目录（全局脚本与节点脚本通用）。</summary>
        public static IReadOnlyList<TwoWayMemberAccessor> GetScriptFieldMembers(Type? scriptType)
        {
            var list = new List<TwoWayMemberAccessor>();
            if (scriptType == null) return list;
            foreach (FieldInfo f in ScriptFieldReflection.GetFields(scriptType))
            {
                FieldInfo captured = f;
                list.Add(new TwoWayMemberAccessor(captured.Name, captured.FieldType, true,
                    !captured.IsInitOnly && !captured.IsLiteral,
                    o => captured.GetValue(o),
                    (o, v) => captured.SetValue(o, v)));
            }
            return list;
        }

        /// <summary>枚举组件类型的可读 [SceneProperty] 属性目录（与运行时解析同口径）。</summary>
        public static IReadOnlyList<TwoWayMemberAccessor> GetComponentPropertyMembers(Type? componentType)
        {
            var list = new List<TwoWayMemberAccessor>();
            if (componentType == null) return list;
            foreach (ScenePropertyInfo info in ScenePropertyReflection.GetProperties(componentType))
            {
                if (!info.CanReadEffective) continue;
                ScenePropertyInfo captured = info;
                Type valueType = captured.CustomSetter?.GetParameters() is { Length: > 0 } ps
                    ? ps[0].ParameterType
                    : captured.Property?.PropertyType ?? typeof(object);
                list.Add(new TwoWayMemberAccessor(captured.Name, valueType, true, captured.CanWriteEffective,
                    o => ScenePropertyReflection.GetValue(o, captured),
                    (o, v) =>
                    {
                        if (!ScenePropertyReflection.SetValue(o, captured, v))
                            throw new InvalidOperationException($"属性写入失败：{captured.Name}");
                    }));
            }
            return list;
        }

        // ------------------------------------------------------------------
        // 读取与写回（每次调用现查实例，不跨帧缓存）
        // ------------------------------------------------------------------
        public static bool IsDesignTime(Node? owner)
        {
            if (IsDesignTimeOverride != null) return IsDesignTimeOverride(owner);
            Scene? scene = owner?.OwnerScene;
            return scene != null && scene.GetType().FullName == "StoneEngine.Editor.Scenes.EditorScene";
        }

        /// <summary>
        /// 读取源当前值与末级成员类型。
        /// 约定：返回 true 且 value == null（error == null）= 「暂无值，静默跳过」；返回 false = 真实失败（error 非空）。
        /// </summary>
        public static bool TryRead(Node? owner, TwoWayDataBinding binding, out object? value,
            out Type? memberType, out bool isLiveInstance, out string? error)
        {
            value = null;
            memberType = null;
            isLiveInstance = false;
            error = null;
            try
            {
                switch (binding.SourceKind)
                {
                    case TwoWaySourceKind.GlobalScriptField:
                    {
                        object? inst = FindGlobalScript(binding.SourceKey);
                        if (inst == null)
                        {
                            error = $"全局脚本实例未加载：{binding.SourceKey}";
                            return false;
                        }
                        return ReadFromInstance(inst, binding.Member, true, out value, out memberType, out error);
                    }
                    case TwoWaySourceKind.NodeScriptField:
                    {
                        if (!TryFindNode(owner, binding.NodePath, out Node? node, out error) || node == null) return false;
                        ScriptBehaviour? live = BehaviourResolver != null
                            ? BehaviourResolver(binding.SourceKey, node)
                            : Scripts.TryGetBehaviour(binding.SourceKey, node, out ScriptBehaviour? found)
                                ? found : null;
                        if (live != null)
                        {
                            isLiveInstance = true;
                            return ReadFromInstance(live, binding.Member, true, out value, out memberType, out error);
                        }

                        // 编辑态无活实例：按当前编译类型校验字段，回退读场景配置值（ScriptFieldValues）。
                        Type? scriptType = FindBehaviourType(binding.SourceKey);
                        if (scriptType == null)
                        {
                            error = null; // 脚本可能仍在编译，按暂无值静默跳过
                            return true;
                        }
                        IReadOnlyList<TwoWayMemberAccessor> fields = GetScriptFieldMembers(scriptType);
                        TwoWayMemberAccessor? rootField = FindRootMember(fields, FirstSegment(binding.Member));
                        if (rootField == null)
                        {
                            error = $"脚本字段不存在、非 public 或未标注 [ScriptField]：{binding.SourceKey}.{FirstSegment(binding.Member)}";
                            return false;
                        }
                        memberType = rootField.MemberType;
                        ScriptComponent? sc = FindScriptComponent(node, binding.SourceKey);
                        if (sc != null && !binding.Member.Contains('.') && sc.ScriptFieldValues != null
                            && sc.ScriptFieldValues.TryGetValue(rootField.Name, out JsonElement? json)
                            && json.HasValue && json.Value.ValueKind != JsonValueKind.Null)
                        {
                            value = SceneAssetSerializer.ValueToClr(json.Value, memberType);
                        }
                        return true;
                    }
                    case TwoWaySourceKind.ComponentProperty:
                    {
                        if (!TryFindNode(owner, binding.NodePath, out Node? node, out error) || node == null) return false;
                        if (!TryFindComponent(node, binding.SourceKey, out IComponent? comp) || comp == null)
                        {
                            error = $"组件不存在：{binding.SourceKey}";
                            return false;
                        }
                        return ReadFromInstance(comp, binding.Member, false, out value, out memberType, out error,
                            componentMode: true);
                    }
                    case TwoWaySourceKind.NamedObject:
                    {
                        if (!TryGetRegistered(binding.SourceKey, out object? obj) || obj == null)
                        {
                            error = $"命名数据源未注册：{binding.SourceKey}";
                            return false;
                        }
                        isLiveInstance = true;
                        return ReadFromInstance(obj, binding.Member, false, out value, out memberType, out error,
                            objectMode: true);
                    }
                    default:
                        error = $"未知的源类别：{binding.SourceKind}";
                        return false;
                }
            }
            catch (Exception ex)
            {
                value = null;
                error = $"读取源异常：{ex.GetType().Name}: {ex.Message}";
                return false;
            }
        }

        /// <summary>
        /// 把控件值写回源成员。
        /// 写保护：场景相关的源（组件属性、节点脚本字段）在编辑态（EditorScene）默认禁止回写，防污染场景设计文档；
        /// 全局脚本字段与命名代码对象源不写场景文档，允许回写。
        /// </summary>
        public static bool TryWrite(Node? owner, TwoWayDataBinding binding, object? controlValue, out string? error)
        {
            error = null;
            try
            {
                if (binding.SourceKind is TwoWaySourceKind.ComponentProperty or TwoWaySourceKind.NodeScriptField
                    && IsDesignTime(owner))
                {
                    error = "场景编辑态不回写组件/脚本源（进入运行态后双向生效）";
                    return false;
                }

                switch (binding.SourceKind)
                {
                    case TwoWaySourceKind.GlobalScriptField:
                    {
                        object? inst = FindGlobalScript(binding.SourceKey);
                        if (inst == null) { error = $"全局脚本实例未加载：{binding.SourceKey}"; return false; }
                        return WriteToInstance(inst, binding.Member, controlValue, binding,
                            rootMode: RootMode.ScriptField, out error);
                    }
                    case TwoWaySourceKind.NodeScriptField:
                    {
                        if (!TryFindNode(owner, binding.NodePath, out Node? node, out error) || node == null) return false;
                        ScriptBehaviour? live = BehaviourResolver != null
                            ? BehaviourResolver(binding.SourceKey, node)
                            : Scripts.TryGetBehaviour(binding.SourceKey, node, out ScriptBehaviour? foundW)
                                ? foundW : null;
                        if (live == null)
                        {
                            error = $"节点脚本实例未运行，无法回写：{binding.SourceKey}";
                            return false;
                        }
                        return WriteToInstance(live, binding.Member, controlValue, binding,
                            rootMode: RootMode.ScriptField, out error);
                    }
                    case TwoWaySourceKind.ComponentProperty:
                    {
                        if (!TryFindNode(owner, binding.NodePath, out Node? node, out error) || node == null) return false;
                        if (!TryFindComponent(node, binding.SourceKey, out IComponent? comp) || comp == null)
                        {
                            error = $"组件不存在：{binding.SourceKey}";
                            return false;
                        }
                        return WriteToInstance(comp!, binding.Member, controlValue, binding,
                            rootMode: RootMode.ComponentProp, out error);
                    }
                    case TwoWaySourceKind.NamedObject:
                    {
                        if (!TryGetRegistered(binding.SourceKey, out object? obj) || obj == null)
                        {
                            error = $"命名数据源未注册：{binding.SourceKey}";
                            return false;
                        }
                        return WriteToInstance(obj, binding.Member, controlValue, binding,
                            rootMode: RootMode.ObjectPropOrField, out error);
                    }
                    default:
                        error = $"未知的源类别：{binding.SourceKind}";
                        return false;
                }
            }
            catch (Exception ex)
            {
                error = $"写回源异常：{ex.GetType().Name}: {ex.Message}";
                return false;
            }
        }

        // ------------------------------------------------------------------
        // 内部：成员链解析与 struct 装箱递归写回
        // ------------------------------------------------------------------
        private enum RootMode { ScriptField, ComponentProp, ObjectPropOrField }

        private static bool ReadFromInstance(object instance, string memberPath, bool scriptFieldRoot,
            out object? value, out Type? memberType, out string? error,
            bool componentMode = false, bool objectMode = false)
        {
            value = null;
            memberType = null;
            error = null;
            RootMode mode = componentMode ? RootMode.ComponentProp
                : objectMode ? RootMode.ObjectPropOrField
                : scriptFieldRoot ? RootMode.ScriptField : RootMode.ScriptField;

            List<TwoWayMemberAccessor>? chain = BuildChain(instance.GetType(), memberPath, mode, out error);
            if (chain == null) return false;
            TwoWayMemberAccessor leaf = chain[chain.Count - 1];
            memberType = leaf.MemberType;
            if (!leaf.CanRead)
            {
                error = $"成员不可读：{memberPath}";
                return false;
            }
            object? current = instance;
            foreach (TwoWayMemberAccessor accessor in chain)
            {
                if (current == null)
                {
                    value = null;
                    return true; // 中间引用为 null：按暂无值跳过
                }
                current = accessor.Getter(current);
            }
            value = current;
            return true;
        }

        private static bool WriteToInstance(object instance, string memberPath, object? controlValue,
            TwoWayDataBinding binding, RootMode rootMode, out string? error)
        {
            error = null;
            List<TwoWayMemberAccessor>? chain = BuildChain(instance.GetType(), memberPath, rootMode, out error);
            if (chain == null) return false;
            TwoWayMemberAccessor leaf = chain[chain.Count - 1];
            if (!leaf.CanWrite)
            {
                error = $"源成员只读，无法回写：{memberPath}";
                return false;
            }
            if (!TwoWayValueConverter.TryConvertToSource(controlValue, leaf.MemberType, binding,
                    out object? converted, out error))
            {
                return false;
            }
            if (!SetChainRecursive(instance, chain, 0, converted, out error)) return false;
            return true;
        }

        private static bool SetChainRecursive(object current, List<TwoWayMemberAccessor> chain, int index,
            object? newValue, out string? error)
        {
            error = null;
            TwoWayMemberAccessor accessor = chain[index];
            if (index == chain.Count - 1)
            {
                if (!accessor.CanWrite)
                {
                    error = $"成员只读：{accessor.Name}";
                    return false;
                }
                accessor.Setter(current, newValue);
                return true;
            }

            object? child = accessor.Getter(current);
            if (child == null)
            {
                error = $"成员路径中间引用为空：{accessor.Name}（无法沿路径写回）";
                return false;
            }
            if (!SetChainRecursive(child, chain, index + 1, newValue, out error)) return false;

            // 关键：子成员是 struct（如 Vector2/Point）时，递归改的是装箱副本，必须写回父级成员。
            if (child.GetType().IsValueType)
            {
                if (!accessor.CanWrite)
                {
                    error = $"中间结构体成员只读，无法写回子字段：{accessor.Name}";
                    return false;
                }
                accessor.Setter(current, child);
            }
            return true;
        }

        private static List<TwoWayMemberAccessor>? BuildChain(Type rootType, string memberPath, RootMode mode,
            out string? error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(memberPath))
            {
                error = "成员路径为空";
                return null;
            }
            string[] segments = memberPath.Split('.', StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length == 0)
            {
                error = "成员路径为空";
                return null;
            }

            IReadOnlyList<TwoWayMemberAccessor> roots = mode switch
            {
                RootMode.ScriptField => GetScriptFieldMembers(rootType),
                RootMode.ComponentProp => GetComponentPropertyMembers(rootType),
                _ => GetObjectMembers(rootType),
            };
            TwoWayMemberAccessor? root = FindRootMember(roots, segments[0]);
            if (root == null)
            {
                error = mode == RootMode.ScriptField
                    ? $"脚本字段不存在、非 public 或未标注 [ScriptField]：{segments[0]}"
                    : $"成员不存在或不可读：{rootType.Name}.{segments[0]}";
                return null;
            }

            var chain = new List<TwoWayMemberAccessor> { root };
            Type currentType = root.MemberType;
            for (int i = 1; i < segments.Length; i++)
            {
                IReadOnlyList<TwoWayMemberAccessor> props = GetObjectMembers(currentType);
                var found = FindRootMember(props, segments[i]);
                if (found == null)
                {
                    error = $"子成员不存在：{currentType.Name}.{segments[i]}";
                    return null;
                }
                chain.Add(found);
                currentType = found.MemberType;
            }
            return chain;
        }

        private static TwoWayMemberAccessor? FindRootMember(IReadOnlyList<TwoWayMemberAccessor> members,
            string name)
        {
            foreach (TwoWayMemberAccessor m in members)
                if (string.Equals(m.Name, name, StringComparison.Ordinal)) return m;
            foreach (TwoWayMemberAccessor m in members)
                if (string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase)) return m;
            return null;
        }

        private static string FirstSegment(string memberPath)
        {
            int dot = (memberPath ?? string.Empty).IndexOf('.');
            return dot < 0 ? (memberPath ?? string.Empty) : memberPath.Substring(0, dot);
        }

        private static object? FindGlobalScript(string typeFullName)
        {
            IReadOnlyList<ScriptBase> globals = GlobalScriptsProvider?.Invoke() ?? Scripts.GlobalScripts;
            for (int i = 0; i < globals.Count; i++)
            {
                object? g = globals[i];
                if (g != null && string.Equals(g.GetType().FullName, typeFullName, StringComparison.Ordinal))
                    return g;
            }
            return null;
        }

        private static Type? FindBehaviourType(string typeFullName)
        {
            IReadOnlyList<Type> types = BehaviourTypesProvider?.Invoke() ?? Scripts.BehaviourTypes;
            for (int i = 0; i < types.Count; i++)
                if (string.Equals(types[i]?.FullName, typeFullName, StringComparison.Ordinal)) return types[i];
            return null;
        }

        private static ScriptComponent? FindScriptComponent(Node node, string scriptTypeFullName)
        {
            ComponentCollection all = node.Components;
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i] is ScriptComponent sc
                    && string.Equals(sc.ScriptTypeFullName, scriptTypeFullName, StringComparison.Ordinal))
                    return sc;
            }
            return null;
        }

        private static bool TryFindNode(Node? owner, string? pathText, out Node? node, out string? error)
        {
            node = null;
            error = null;
            if (!TwoWayNodePath.TryParse(pathText, out TwoWayNodePath? parsed, out error) || parsed == null)
                return false;
            if (owner == null)
            {
                // 绝对路径也无法脱离场景上下文解析（与旧语义一致）；纯命名源不调用本函数。
                error = "没有场景上下文（挂载节点为空），无法定位节点";
                return false;
            }
            Node current = owner;
            if (parsed.Absolute)
            {
                while (current.Parent != null) current = current.Parent;
            }
            foreach (string seg in parsed.Segments)
            {
                Node? next = FindChild(current, seg);
                if (next == null)
                {
                    error = $"节点不存在：{seg}";
                    return false;
                }
                current = next;
            }
            node = current;
            return true;
        }

        private static Node? FindChild(Node parent, string name)
        {
            NodeCollection children = parent.Children;
            for (int i = 0; i < children.Count; i++)
                if (string.Equals(children[i].Name, name, StringComparison.Ordinal)) return children[i];
            return null;
        }

        private static bool TryFindComponent(Node node, string key, out IComponent? component)
        {
            component = null;
            IComponent? shortMatch = null;
            int shortCount = 0;
            ComponentCollection all = node.Components;
            for (int i = 0; i < all.Count; i++)
            {
                IComponent candidate = all[i];
                Type type = candidate.GetType();
                if (string.Equals(type.FullName, key, StringComparison.Ordinal))
                {
                    component = candidate;
                    return true;
                }
                if (string.Equals(type.Name, key, StringComparison.OrdinalIgnoreCase))
                {
                    shortMatch = candidate;
                    shortCount++;
                }
            }
            if (shortCount == 1) { component = shortMatch; return true; }
            return false;
        }
    }
}
