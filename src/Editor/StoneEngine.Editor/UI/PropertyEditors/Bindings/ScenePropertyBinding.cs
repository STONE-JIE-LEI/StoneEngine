using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StoneEngine.Core;
using StoneEngine.Editor.Commands;
using StoneEngine.Rendering;
using StoneEngine.SceneAssets;
using XnaColor = Microsoft.Xna.Framework.Color;
using XnaRectangle = Microsoft.Xna.Framework.Rectangle;
using XnaVector2 = Microsoft.Xna.Framework.Vector2;
using XnaVector3 = Microsoft.Xna.Framework.Vector3;
using XnaVector4 = Microsoft.Xna.Framework.Vector4;

namespace StoneEngine.Editor.UI.PropertyEditors
{
    /// <summary>
    /// 场景 [SceneProperty] 的存储适配：读写一律回 EditorApp.GetProperty / SetProperty /
    /// ApplyPropertySilent，绝不直接写文档 JSON 或 PropertyInfo.SetValue，确保模板覆盖、
    /// live Setter、SyncProperties、播放态保护与实况同步全部保留。
    /// </summary>
    public sealed class ScenePropertyBinding : PropertyBindingBase, ITemplateRevertibleBinding,
        ISequencePropertyBinding, INestedPropertyBinding
    {
        /// <summary>
        /// Opt-in（默认关闭）：开启后场景连续字段改走 PreviewThenPush，一次完整拖拽/输入手势只补一条
        /// ChangePropertyCommand；离散字段仍是一次变化一条命令。由 EditorApp 的
        /// --coalesce-property-edits 启动选项写入；容器子字段保持 ExecuteImmediate。
        /// </summary>
        public static bool EnableGestureCoalescing { get; set; }

        private readonly EditorApp _app;
        private readonly SceneNodeData _node;
        private readonly SceneComponentData _comp;
        private readonly ScenePropertyInfo _info;
        private readonly bool _locked;
        private readonly PropertyFieldDescriptor _descriptor;
        private readonly Type? _hostComponentType;

        public ScenePropertyBinding(
            EditorApp app,
            SceneNodeData node,
            SceneComponentData comp,
            ScenePropertyInfo info,
            bool locked = false,
            FieldCommitPolicy commitPolicy = FieldCommitPolicy.ExecuteImmediate)
        {
            _app = app ?? throw new ArgumentNullException(nameof(app));
            _node = node ?? throw new ArgumentNullException(nameof(node));
            _comp = comp ?? throw new ArgumentNullException(nameof(comp));
            _info = info ?? throw new ArgumentNullException(nameof(info));
            _locked = locked;
            CommitPolicy = commitPolicy == FieldCommitPolicy.ExecuteImmediate && EnableGestureCoalescing
                ? FieldCommitPolicy.PreviewThenPush
                : commitPolicy;
            _hostComponentType = app.ResolvePropertyHostType(node.Guid, comp.Type);
            _descriptor = BuildDescriptor(app, node, comp, info, locked);
        }

        public override PropertyFieldDescriptor Descriptor => _descriptor;
        public override FieldCommitPolicy CommitPolicy { get; set; }
        public override string StateTargetKey => $"{_node.Guid:N}/{_comp.Type}";
        internal Type? HostComponentType => _hostComponentType;

        public bool IsOverridden => _app.IsTemplateOverride(_node, _comp.Type, _info.Name);
        public string? OverrideTooltip => "把该属性还原为模板里的值（会移除这条覆盖，可撤销）";

        public void RevertOverride() => _app.RevertTemplateOverride(_node, _comp.Type, _info.Name);

        /// <summary>
        /// 全部受 [SceneProperty] 支持的场景值均可直通共享字段；不支持的类型由 ReadOnlyFallbackDrawer
        /// 给原提示。保留此方法供面板/测试判断是否需要旧分支（现在恒为 true）。
        /// </summary>
        public static bool CanBind(ScenePropertyInfo info, bool locked)
        {
            return info != null;
        }

        /// <summary>Inspector 行的视觉参数（逐项保持旧 DrawProperty 的 flags/格式/步进/宽度）。</summary>
        public static PropertyFieldOptions BuildOptions(ScenePropertyInfo info, string componentTypeKey, bool locked)
        {
            Type t = Nullable.GetUnderlyingType(info.PropertyType) ?? info.PropertyType;
            var options = new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.InspectorStacked,
                NumericMode = t == typeof(double) ? NumericFieldMode.Input : NumericFieldMode.Drag,
                // Inspector 的向量/尺寸/矩形默认紧凑并排（X[ ] Y[ ] Z[ ] / X[ ] Y[ ] W[ ] H[ ]）；
                // 需要旧纵向布局的专用面板仍可显式指定 StackedComponents。
                VectorLayout = VectorRowLayout.InlineComponents,
                ColorLayout = ColorRowLayout.DirectColorEdit,
                ColorFlags = 0,
                InputTextFlags = 0,
                ShowBoolYesNoSuffix = false,
                ShowClearButton = true,
                ShowRevertOverrideButton = true,
                AllowEmptyAsset = info.AssetType != ScenePropertyAssetType.TileMap,
                FallbackStep = t == typeof(float) ? 0.1 : (t == typeof(double) ? 0.01 : null),
                FormatOverride = t == typeof(float) ? "%.3f" : (t == typeof(double) ? "%.6f" : null),
                MaxLengthOverride = t == typeof(long) ? 24 : (t == typeof(string) ? 512 : 0),
                VectorStepOverride = (t == typeof(XnaVector2) || t == typeof(XnaVector3)
                    || t == typeof(XnaVector4) || t == typeof(Size2F)) ? 0.01 : null,
                VectorFormatOverride = (t == typeof(XnaVector2) || t == typeof(XnaVector3)
                    || t == typeof(XnaVector4)) ? "%.2f" : null,
                FullWidthVectorComponents = true,
                HexFormatHint = "RGBA",
            };

            // Transform 的 2D Z 锁：显示为 0/1 且禁用；不改模型值。
            if (t == typeof(XnaVector3)
                && string.Equals(componentTypeKey, "StoneEngine.Components.Transform", StringComparison.Ordinal)
                && (info.Name == "Position" || info.Name == "Scale"))
            {
                options = options with
                {
                    LockedVectorComponents = new Dictionary<int, float>
                    {
                        [2] = info.Name == "Scale" ? 1f : 0f,
                    },
                };
            }
            return options;
        }

        private static PropertyFieldDescriptor BuildDescriptor(
            EditorApp app,
            SceneNodeData node,
            SceneComponentData comp,
            ScenePropertyInfo info,
            bool locked)
        {
            Type t = Nullable.GetUnderlyingType(info.PropertyType) ?? info.PropertyType;
            Type? nullable = Nullable.GetUnderlyingType(info.PropertyType);
            double min = info.Min, max = info.Max;
            if (t == typeof(float) || t == typeof(int))
                ResolveNumericRange(app, node.Guid, info, out min, out max);

            bool readOnly = !info.CanWriteEffective || locked;
            // 共享资产识别：未显式标 AssetType 的可写字符串也能识别成资产下拉（目录反查/强命名后缀）。
            ScenePropertyAssetType effectiveAssetType = info.AssetType;
            if (effectiveAssetType == ScenePropertyAssetType.None && t == typeof(string))
            {
                object? currentStored = app.GetProperty(node.Guid, comp.Type, info.Name);
                effectiveAssetType = AssetReferenceInference.Infer(
                    app.Catalog, app.ResolvePropertyHostType(node.Guid, comp.Type), info,
                    currentStored as string);
            }
            (PropertyFieldKind kind, string? customKey) = ClassifyType(t, effectiveAssetType);
            bool isNullable = nullable != null;
            bool isEnabled = EvaluateEnabledWhen(app, node, comp, info.EnabledWhen);
            string cleanLabel = ScenePropertyLabel.Clean(info.Label);

            return new PropertyFieldDescriptor
            {
                Key = info.Name,
                Label = locked ? cleanLabel + "  锁定" : cleanLabel,
                ValueType = t,
                Kind = kind,
                NullableUnderlyingType = nullable,
                Min = min,
                Max = max,
                Step = info.Step,
                MaxLength = t == typeof(long) ? 24 : 512,
                // Inspector 旧实现不使用 Hint 占位；保持 null，避免产生额外可见差异。
                Hint = null,
                HoverTip = ScenePropertyLabel.Tooltip(info.Label, info.HoverTip),
                Category = info.Category,
                Order = info.Order,
                IsReadOnly = readOnly,
                IsEnabled = isEnabled,
                IsNullable = isNullable,
                AssetType = effectiveAssetType,
                AssetKindFilter = null,
                CallbackCandidateKind = info.AssetType == ScenePropertyAssetType.EventCallback
                    || info.AssetType == ScenePropertyAssetType.TimerCallback
                    || info.AssetType == ScenePropertyAssetType.Script
                    ? info.AssetType.ToString()
                    : null,
                HostComponentTypeKey = comp.Type,
                HostComponentType = app.ResolvePropertyHostType(node.Guid, comp.Type),
                Choices = null,
                EnumType = t.IsEnum ? t : null,
                CustomDrawerKey = customKey,
            };
        }

        internal static (PropertyFieldKind Kind, string? CustomKey) ClassifyType(Type t, ScenePropertyAssetType assetType)
        {
            if (t == typeof(bool)) return (PropertyFieldKind.Bool, null);
            if (t == typeof(int)) return (PropertyFieldKind.Int, null);
            if (t == typeof(long)) return (PropertyFieldKind.Long, null);
            if (t == typeof(float)) return (PropertyFieldKind.Float, null);
            if (t == typeof(double)) return (PropertyFieldKind.Double, null);
            if (t == typeof(string))
                return assetType == ScenePropertyAssetType.None
                    ? (PropertyFieldKind.String, null)
                    : (PropertyFieldKind.Asset, null);
            if (t.IsEnum)
                return ScenePropertyFlags.IsFlagsEnum(t)
                    ? (PropertyFieldKind.Flags, null)
                    : (PropertyFieldKind.Enum, null);
            if (t == typeof(XnaColor)) return (PropertyFieldKind.Color, null);
            if (t == typeof(XnaVector2)) return (PropertyFieldKind.Vector2, null);
            if (t == typeof(XnaVector3)) return (PropertyFieldKind.Vector3, null);
            if (t == typeof(XnaVector4)) return (PropertyFieldKind.Vector4, null);
            if (t == typeof(Size2)) return (PropertyFieldKind.Size2, null);
            if (t == typeof(Size2F)) return (PropertyFieldKind.Size2F, null);
            if (t == typeof(XnaRectangle)) return (PropertyFieldKind.Rectangle, null);
            if (t.FullName == "StoneEngine.Rendering.RenderLayer")
                return (PropertyFieldKind.Custom, "custom.renderlayer");
            if (t == typeof(Quaternion))
                return (PropertyFieldKind.Custom, "custom.quaternion");

            if (ScenePropertyReflection.ClassifyPropertyType(t, out Type? elementType, out _))
            {
                bool isSequence = elementType != null || t.IsArray
                    || (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(List<>));
                if (isSequence) return (PropertyFieldKind.Sequence, null);
                if (!ScenePropertyReflection.IsScalarLike(t)) return (PropertyFieldKind.Nested, null);
            }
            // 未支持/只读未知类型：Host 的只读分支按文本展示，或 fallback Drawer 给原提示。
            return (PropertyFieldKind.ReadOnlyText, null);
        }

        public override object? GetValue()
        {
            object? value = _app.GetProperty(_node.Guid, _comp.Type, _info.Name);
            // 与 Inspector 旧调用点一致：null 字符串按空串进入控件，避免 InputText 空引用。
            if (value == null && _descriptor.ValueType == typeof(string)) return string.Empty;
            return value;
        }

        /// <summary>按声明属性类型做 JSON 往返深拷贝；绝不在撤销命令里保存 List/class 原引用。</summary>
        public override object? SnapshotValue(object? value)
        {
            if (value == null) return null;
            try
            {
                System.Text.Json.JsonElement? json = SceneAssetSerializer.ValueToJson(value, _info.PropertyType);
                if (json.HasValue)
                    return SceneAssetSerializer.ValueToClr(json, _info.PropertyType);
            }
            catch
            {
                // 回退基类策略（运行时类型往返）。
            }
            return base.SnapshotValue(value);
        }

        public override void ApplyPreview(object? value)
            => _app.ApplyPropertySilent(_node.Guid, _comp.Type, _info.Name, value);

        public override void ExecuteCommitted(object? before, object? after, string label)
            => _app.SetProperty(_node.Guid, _comp.Type, _info.Name, after);

        public override void PushAppliedCommit(object? before, object? after, string label)
        {
            if (_app.IsPlaying) return;
            // 预览已生效：只补栈，不重放 Do；撤销/重做经 ApplyPropertySilent 走完整副作用链。
            _app.Commands.Push(new ChangePropertyCommand(
                $"{_comp.Type}.{_info.Name}",
                SnapshotValue(before),
                SnapshotValue(after),
                v => _app.ApplyPropertySilent(_node.Guid, _comp.Type, _info.Name, v)));
        }

        public override void NotifyDirty() { }

        // ==================== 容器/嵌套：根 Binding 实现同一组递归 API ====================

        public int Depth => 0;
        public bool IsNull => ReadRootValue() == null;
        public int Count => SceneCompositeOps.Count(this, Array.Empty<ScenePathPart>());

        public IReadOnlyList<IPropertyBinding> GetElementBindings()
            => SceneCompositeOps.BuildElements(this, Array.Empty<ScenePathPart>(), _info.PropertyType, 0,
                _descriptor.Key, _descriptor.Label);

        public bool AddElement()
            => SceneCompositeOps.AddElement(this, Array.Empty<ScenePathPart>(), _info.PropertyType);

        public bool RemoveElement(int index)
            => SceneCompositeOps.RemoveElement(this, Array.Empty<ScenePathPart>(), _info.PropertyType, index);

        public string? GetElementActionLabel(int index)
            => SceneCompositeOps.ElementActionLabel(this, Array.Empty<ScenePathPart>(), _info.PropertyType);

        public void RunElementAction(int index)
        {
            if (GetElementActionLabel(index) != null)
                _app.RequestParticleEditor(_node.Guid, index);
        }

        public bool CreateInstance()
            => SceneCompositeOps.CreateInstance(this, Array.Empty<ScenePathPart>(), _info.PropertyType);

        public IReadOnlyList<IPropertyBinding> GetMemberBindings()
            => SceneCompositeOps.BuildMembers(this, Array.Empty<ScenePathPart>(), _info.PropertyType, 0,
                _descriptor.Key, _descriptor.Label);

        internal object? ReadRootValue() => _app.GetProperty(_node.Guid, _comp.Type, _info.Name);

        internal object? SnapshotRootValue(object? value)
        {
            if (value == null) return null;
            try
            {
                System.Text.Json.JsonElement? json = SceneAssetSerializer.ValueToJson(value, _info.PropertyType);
                if (json.HasValue) return SceneAssetSerializer.ValueToClr(json, _info.PropertyType);
            }
            catch { /* 回退基类 */ }
            return base.SnapshotValue(value);
        }

        internal void WriteRootValue(object? value, bool silent)
        {
            if (silent) _app.ApplyPropertySilent(_node.Guid, _comp.Type, _info.Name, value);
            else _app.SetProperty(_node.Guid, _comp.Type, _info.Name, value);
        }

        /// <summary>与 InspectorPanel.EvaluateEnabledWhen 原实现逐行等价，供 Binding/旧分支共用。</summary>
        public static bool EvaluateEnabledWhen(EditorApp app, SceneNodeData node, SceneComponentData comp, string? expr)
        {
            if (string.IsNullOrWhiteSpace(expr)) return true;
            int idx = expr.IndexOf("==", StringComparison.Ordinal);
            bool negate = false;
            if (idx < 0)
            {
                idx = expr.IndexOf("!=", StringComparison.Ordinal);
                negate = true;
            }
            if (idx < 0) return true;
            string propName = expr[..idx].Trim();
            string valueStr = expr[(idx + 2)..].Trim().Trim('\'', '"');
            if (propName.Length == 0 || valueStr.Length == 0) return true;

            object? cur = app.GetProperty(node.Guid, comp.Type, propName);
            Type? hostType = app.Registry.Resolve(comp.Type);
            ScenePropertyInfo? info = hostType == null
                ? null
                : ScenePropertyReflection.GetProperties(hostType).FirstOrDefault(p => p.Name == propName);
            Type? declaredType = info?.PropertyType;
            System.Reflection.PropertyInfo? rawProp = null;
            if (declaredType == null && hostType != null)
            {
                rawProp = hostType.GetProperty(propName,
                    System.Reflection.BindingFlags.Public
                    | System.Reflection.BindingFlags.NonPublic
                    | System.Reflection.BindingFlags.Instance);
                declaredType = rawProp?.PropertyType;
            }

            if (string.Equals(valueStr, "null", StringComparison.OrdinalIgnoreCase))
            {
                if (cur == null && rawProp != null && rawProp.CanRead)
                {
                    object? liveHost = app.FindLivePropertyHost(node.Guid, comp.Type);
                    if (liveHost != null)
                    {
                        try { cur = rawProp.GetValue(liveHost); } catch { /* 保底按 null 处理 */ }
                    }
                }
                bool isNull = cur == null;
                return negate ? !isNull : isNull;
            }

            return ScenePropertyEnabledWhen.Compare(cur, declaredType, negate, valueStr);
        }

        /// <summary>优先实况宿主的动态范围，再回退 [SceneProperty(Min/Max)]。</summary>
        public static void ResolveNumericRange(EditorApp app, Guid nodeGuid, ScenePropertyInfo info, out double min, out double max)
        {
            min = info.Min;
            max = info.Max;
            if (app.FindLiveNode(nodeGuid) is IScenePropertyRangeProvider provider
                && provider.TryGetNumericRange(info.Name, out double dynamicMin, out double dynamicMax))
            {
                min = dynamicMin;
                max = dynamicMax;
            }
        }
    }
}
