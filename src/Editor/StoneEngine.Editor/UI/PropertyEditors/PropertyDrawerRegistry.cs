using System;
using System.Collections.Generic;
using StoneEngine.Core;

namespace StoneEngine.Editor.UI.PropertyEditors
{
    /// <summary>
    /// 实例持有的 Drawer 注册表（不使用全局静态可变字典）。分发优先级：
    /// CustomDrawerKey → 精确 ValueType → Kind 内建映射 → ReadOnlyFallbackDrawer。
    /// </summary>
    public sealed class PropertyDrawerRegistry
    {
        private readonly Dictionary<string, IPropertyFieldDrawer> _byKey = new(StringComparer.Ordinal);
        private readonly Dictionary<Type, IPropertyFieldDrawer> _byType = new();
        private readonly HashSet<string> _warnedMissingKeys = new(StringComparer.Ordinal);
        private ReadOnlyFallbackDrawer _fallback = new();

        public PropertyDrawerRegistry()
        {
            ResetToBuiltIns();
        }

        public IPropertyFieldDrawer Fallback => _fallback;

        /// <summary>建一个带全部内建组件的独立注册表（面板各自持有也可以共享）。</summary>
        public static PropertyDrawerRegistry CreateDefault() => new();

        /// <summary>清空自定义注册并恢复内建集；测试/热重载后可调用。</summary>
        public void ResetToBuiltIns()
        {
            _byKey.Clear();
            _byType.Clear();
            _warnedMissingKeys.Clear();
            _fallback = new ReadOnlyFallbackDrawer();

            Register(new BoolField());
            Register(new NumericField("builtin.int"));
            Register(new NumericField("builtin.long"));
            Register(new NumericField("builtin.float"));
            Register(new NumericField("builtin.double"));
            Register(new TextField("builtin.text"));
            Register(new TextField("builtin.multiline"));
            Register(new EnumField());
            Register(new FlagsEnumField());
            Register(new ChoiceField());
            Register(new AssetReferenceField());
            Register(new VectorField("builtin.vector2"));
            Register(new VectorField("builtin.vector3"));
            Register(new VectorField("builtin.vector4"));
            Register(new VectorField("builtin.size2"));
            Register(new VectorField("builtin.size2f"));
            Register(new VectorField("builtin.rectangle"));
            Register(new ColorField());
            Register(new SequenceField());
            Register(new NestedObjectField());
            Register(new RenderLayerField());
            Register(new QuaternionField());
        }

        public void Register(IPropertyFieldDrawer drawer)
        {
            if (drawer == null) throw new ArgumentNullException(nameof(drawer));
            if (string.IsNullOrWhiteSpace(drawer.Key)) throw new ArgumentException("drawer.Key required", nameof(drawer));
            _byKey[drawer.Key] = drawer;
        }

        /// <summary>按精确 CLR 类型注册专用 Drawer（优先于 Kind 映射，次于 CustomDrawerKey）。</summary>
        public void RegisterForType(Type valueType, IPropertyFieldDrawer drawer)
        {
            if (valueType == null) throw new ArgumentNullException(nameof(valueType));
            if (drawer == null) throw new ArgumentNullException(nameof(drawer));
            _byType[valueType] = drawer;
            // 类型专用 Drawer 也进入 Key 表，便于 CustomDrawerKey 显式指定同一实例。
            if (!string.IsNullOrWhiteSpace(drawer.Key)) _byKey[drawer.Key] = drawer;
        }

        public bool Unregister(string key)
        {
            if (string.IsNullOrWhiteSpace(key)) return false;
            bool removed = _byKey.Remove(key);
            List<Type>? types = null;
            foreach (KeyValuePair<Type, IPropertyFieldDrawer> pair in _byType)
                if (string.Equals(pair.Value.Key, key, StringComparison.Ordinal))
                    (types ??= new List<Type>()).Add(pair.Key);
            if (types != null)
                foreach (Type t in types) _byType.Remove(t);
            _warnedMissingKeys.Remove(key);
            return removed || types != null;
        }

        /// <summary>内建 Kind → Drawer Key 的单一来源（供审计/测试与 Host 排障）。</summary>
        public static string? BuiltInKeyFor(PropertyFieldKind kind) => kind switch
        {
            PropertyFieldKind.Bool => "builtin.bool",
            PropertyFieldKind.Int => "builtin.int",
            PropertyFieldKind.Long => "builtin.long",
            PropertyFieldKind.Float => "builtin.float",
            PropertyFieldKind.Double => "builtin.double",
            PropertyFieldKind.String => "builtin.text",
            PropertyFieldKind.MultilineText => "builtin.multiline",
            PropertyFieldKind.Enum => "builtin.enum",
            PropertyFieldKind.Flags => "builtin.flags",
            PropertyFieldKind.Choice => "builtin.choice",
            PropertyFieldKind.Asset => "builtin.asset",
            PropertyFieldKind.Color => "builtin.color",
            PropertyFieldKind.Vector2 => "builtin.vector2",
            PropertyFieldKind.Vector3 => "builtin.vector3",
            PropertyFieldKind.Vector4 => "builtin.vector4",
            PropertyFieldKind.Size2 => "builtin.size2",
            PropertyFieldKind.Size2F => "builtin.size2f",
            PropertyFieldKind.Rectangle => "builtin.rectangle",
            PropertyFieldKind.Sequence => "builtin.sequence",
            PropertyFieldKind.Nested => "builtin.nested",
            PropertyFieldKind.ReadOnlyText => "builtin.fallback",
            _ => null,
        };

        /// <summary>按优先级解析；永不返回 null（最终为 ReadOnlyFallbackDrawer）。</summary>
        public IPropertyFieldDrawer Resolve(PropertyFieldDescriptor descriptor)
        {
            if (descriptor == null) throw new ArgumentNullException(nameof(descriptor));

            if (!string.IsNullOrWhiteSpace(descriptor.CustomDrawerKey))
            {
                if (_byKey.TryGetValue(descriptor.CustomDrawerKey!, out IPropertyFieldDrawer? custom)
                    && custom.CanDraw(descriptor))
                    return custom;
                if (_warnedMissingKeys.Add(descriptor.CustomDrawerKey!))
                    DebugLog.Warn($"[PropertyEditors] 未注册的 CustomDrawerKey「{descriptor.CustomDrawerKey}」，字段「{descriptor.Key}」回退后续分发");
            }

            if (_byType.TryGetValue(descriptor.ValueType, out IPropertyFieldDrawer? typed)
                && typed.CanDraw(descriptor))
                return typed;

            string? builtInKey = BuiltInKeyFor(descriptor.Kind);
            if (builtInKey != null && _byKey.TryGetValue(builtInKey, out IPropertyFieldDrawer? builtIn)
                && builtIn.CanDraw(descriptor))
                return builtIn;

            return _fallback;
        }

        /// <summary>测试/诊断：解析所得的 Drawer Key。</summary>
        public string ResolveKey(PropertyFieldDescriptor descriptor) => Resolve(descriptor).Key;
    }
}
