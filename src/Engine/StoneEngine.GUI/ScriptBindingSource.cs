using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.Json;
using StoneEngine.Components;
using StoneEngine.Nodes;
using StoneEngine.SceneAssets;
using StoneEngine.Script;
using StoneEngine.Script.API;
using ScriptBase = StoneEngine.Script.API.Script;

namespace StoneEngine.GUI
{
    /// <summary>
    /// 脚本字段绑定源解析器：读取全局脚本（<see cref="StoneEngine.Script.API.Script"/>）或节点脚本（<see cref="ScriptBehaviour"/>）
    /// 实例上的 <c>public [ScriptField]</c> 字段。
    /// <para>
    /// ★ 热重载安全：**不跨帧缓存脚本实例或 FieldInfo**。实例赋值不会发通知，沿用
    /// <see cref="GuiBindings"/> 每帧轮询 + 字符串去抖；每次解析都按当前实例类型现查字段，
    /// 热重载替换实例/程序集后自动读到新实例。
    /// </para>
    /// <para>
    /// ★ 节点脚本编辑态语义：编辑场景（EditorScene）只建 <see cref="ScriptComponent"/> 配置、不实例化
    /// <see cref="ScriptBehaviour"/>。找不到活实例时回退读取 <see cref="ScriptComponent.ScriptFieldValues"/>
    /// 中的场景配置值；若配置里也没覆盖该字段（或脚本仍在编译），返回 <c>true</c> 且 <c>value = null</c>
    /// 表示「暂无值」—— 调用方静默跳过写入、不刷警告日志，Play/运行时一旦实例就绪立即读到实时字段值。
    /// </para>
    /// </summary>
    public sealed class ScriptBindingSource : IGuiBindingSourceProvider
    {
        /// <summary>进程级单例（无状态）。</summary>
        public static readonly ScriptBindingSource Instance = new();

        private readonly Func<IReadOnlyList<ScriptBase>>? _globalScripts;
        private readonly Func<string, Node, ScriptBehaviour?>? _findBehaviour;
        private readonly Func<IReadOnlyList<Type>>? _behaviourTypes;

        /// <summary>生产构造：直接查询 <see cref="Scripts"/> 门面。</summary>
        public ScriptBindingSource() : this(null, null, null) { }

        internal ScriptBindingSource(
            Func<IReadOnlyList<ScriptBase>>? globalScripts,
            Func<string, Node, ScriptBehaviour?>? findBehaviour,
            Func<IReadOnlyList<Type>>? behaviourTypes)
        {
            _globalScripts = globalScripts;
            _findBehaviour = findBehaviour;
            _behaviourTypes = behaviourTypes;
        }

        /// <inheritdoc/>
        public bool TryResolve(Node? owner, GuiBindingPath path, out object? value, out string? error)
        {
            value = null;
            error = null;
            try
            {
                return path.Kind switch
                {
                    GuiBindingSourceKind.GlobalScriptField => ResolveGlobal(path, out value, out error),
                    GuiBindingSourceKind.NodeScriptField => ResolveNode(owner, path, out value, out error),
                    _ => Fail("非脚本字段路径", out error),
                };
            }
            catch (Exception ex)
            {
                value = null;
                error = $"脚本字段读取异常：{ex.GetType().Name}: {ex.Message}";
                return false;
            }
        }

        private bool ResolveGlobal(GuiBindingPath path, out object? value, out string? error)
        {
            value = null;
            error = null;
            if (string.IsNullOrWhiteSpace(path.ScriptTypeFullName))
            {
                error = "全局脚本类型名为空";
                return false;
            }
            IReadOnlyList<ScriptBase> globals = _globalScripts?.Invoke() ?? Scripts.GlobalScripts;
            for (int i = 0; i < globals.Count; i++)
            {
                ScriptBase? script = globals[i];
                if (script == null || !string.Equals(script.GetType().FullName, path.ScriptTypeFullName,
                        StringComparison.Ordinal)) continue;
                return ReadInstanceField(script, path.PropertyName, out value, out error);
            }
            error = $"全局脚本实例未加载：{path.ScriptTypeFullName}";
            return false;
        }

        private bool ResolveNode(Node? owner, GuiBindingPath path, out object? value, out string? error)
        {
            value = null;
            error = null;
            if (owner == null)
            {
                error = "没有挂载节点（无场景上下文）";
                return false;
            }

            Node? node = path.Absolute ? SceneComponentBindingSource.TopRoot(owner) : owner;
            if (node == null)
            {
                error = "找不到场景根节点";
                return false;
            }
            foreach (string segment in path.Nodes)
            {
                node = SceneComponentBindingSource.FindChild(node, segment);
                if (node == null)
                {
                    error = $"节点不存在：{segment}";
                    return false;
                }
            }

            ScriptComponent? config = FindScriptComponent(node, path.ScriptTypeFullName, out bool hasAnyScriptComponent);
            if (config == null)
            {
                error = hasAnyScriptComponent
                    ? $"节点未挂载指定脚本：{path.ScriptTypeFullName}"
                    : $"节点上没有 ScriptComponent：{node.Name}";
                return false;
            }

            ScriptBehaviour? live = _findBehaviour != null
                ? _findBehaviour(path.ScriptTypeFullName!, node)
                : Scripts.TryGetBehaviour(path.ScriptTypeFullName!, node, out ScriptBehaviour? found)
                    ? found
                    : null;
            if (live != null)
                return ReadInstanceField(live, path.PropertyName, out value, out error);

            // 编辑态（节点脚本未实例化）：先校验字段元数据（若程序集已加载），再回退场景配置值。
            Type? scriptType = FindBehaviourType(path.ScriptTypeFullName!);
            FieldInfo? field = scriptType != null ? FindScriptField(scriptType, path.PropertyName) : null;
            if (scriptType != null && field == null)
            {
                error = $"脚本字段不存在、非 public 或未标注 [ScriptField]：{path.ScriptTypeFullName}.{path.PropertyName}";
                return false;
            }

            if (field != null && config.ScriptFieldValues != null
                && config.ScriptFieldValues.TryGetValue(field.Name, out JsonElement? json)
                && json.HasValue && json.Value.ValueKind != JsonValueKind.Null)
            {
                try
                {
                    value = SceneAssetSerializer.ValueToClr(json.Value, field.FieldType);
                    return true;
                }
                catch (Exception ex)
                {
                    error = $"脚本字段场景配置值解析失败（{field.Name}）：{ex.Message}";
                    return false;
                }
            }

            // 暂无值（未配置覆盖值，或脚本程序集尚未编译完成）：不算错误，静默跳过写入。
            value = null;
            error = null;
            return true;
        }

        private IReadOnlyList<Type> BehaviourTypes => _behaviourTypes?.Invoke() ?? Scripts.BehaviourTypes;

        private Type? FindBehaviourType(string scriptTypeFullName)
        {
            IReadOnlyList<Type> types = BehaviourTypes;
            for (int i = 0; i < types.Count; i++)
            {
                if (string.Equals(types[i]?.FullName, scriptTypeFullName, StringComparison.Ordinal))
                    return types[i];
            }
            return null;
        }

        private static ScriptComponent? FindScriptComponent(Node node, string scriptTypeFullName,
            out bool hasAnyScriptComponent)
        {
            hasAnyScriptComponent = false;
            ScriptComponent? match = null;
            ComponentCollection all = node.Components;
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i] is not ScriptComponent sc) continue;
                hasAnyScriptComponent = true;
                if (match == null && string.Equals(sc.ScriptTypeFullName, scriptTypeFullName,
                        StringComparison.Ordinal))
                    match = sc;
            }
            return match;
        }

        private static bool ReadInstanceField(object instance, string fieldName, out object? value,
            out string? error)
        {
            value = null;
            error = null;
            FieldInfo? field = FindScriptField(instance.GetType(), fieldName);
            if (field == null)
            {
                error = $"脚本字段不存在、非 public 或未标注 [ScriptField]：{instance.GetType().Name}.{fieldName}";
                return false;
            }
            try
            {
                value = field.GetValue(instance);
                return true;
            }
            catch (Exception ex)
            {
                error = $"脚本字段读取失败（{fieldName}）：{ex.Message}";
                return false;
            }
        }

        /// <summary>查受支持的 public 实例 [ScriptField] 字段（口径与 <see cref="ScriptFieldReflection.GetFields"/> 一致）。</summary>
        private static FieldInfo? FindScriptField(Type type, string fieldName)
        {
            if (type == null || string.IsNullOrEmpty(fieldName)) return null;
            FieldInfo? field = type.GetField(fieldName,
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.FlattenHierarchy);
            if (field == null || field.IsStatic) return null;
            if (field.GetCustomAttribute<ScriptFieldAttribute>() != null
                && ScriptFieldReflection.IsSupportedFieldType(field.FieldType)) return field;

            // 手写的路径允许字段名忽略大小写兜底一次（编辑器生成的是精确大小写）。
            foreach (FieldInfo candidate in ScriptFieldReflection.GetFields(type))
            {
                if (string.Equals(candidate.Name, fieldName, StringComparison.OrdinalIgnoreCase))
                    return candidate;
            }
            return null;
        }

        private static bool Fail(string reason, out string? error)
        {
            error = reason;
            return false;
        }
    }
}
