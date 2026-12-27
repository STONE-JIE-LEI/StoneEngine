using System;
using System.Collections.Generic;
using StoneEngine.Core;
using StoneEngine.SceneAssets;

namespace StoneEngine.Editor.UI.PropertyEditors
{
    /// <summary>
    /// 场景容器/嵌套树的子 Binding：读值按路径从当前顶层属性快照取；写入时克隆顶层属性、
    /// 改路径、再经根 Binding 一次 SetProperty 提交。叶子与子容器共用同一份路径与深度实现，
    /// Drawer 只看到普通 IPropertyBinding / ISequencePropertyBinding / INestedPropertyBinding。
    /// </summary>
    public sealed class SceneChildBinding : PropertyBindingBase, ISequencePropertyBinding, INestedPropertyBinding
    {
        private readonly ScenePropertyBinding _root;
        private readonly IReadOnlyList<ScenePathPart> _path;
        private readonly Type _declaredType;
        private readonly int _depth;
        private readonly PropertyFieldDescriptor _descriptor;

        internal SceneChildBinding(
            ScenePropertyBinding root,
            IReadOnlyList<ScenePathPart> path,
            Type declaredType,
            int depth,
            string key,
            string label,
            ScenePropertyInfo? metadata,
            Type? hostComponentType)
        {
            _root = root ?? throw new ArgumentNullException(nameof(root));
            _path = path ?? throw new ArgumentNullException(nameof(path));
            _declaredType = declaredType ?? throw new ArgumentNullException(nameof(declaredType));
            _depth = depth;
            _descriptor = BuildDescriptor(root, metadata, declaredType, key, label, hostComponentType);
        }

        public override PropertyFieldDescriptor Descriptor => _descriptor;
        public override FieldCommitPolicy CommitPolicy => FieldCommitPolicy.ExecuteImmediate;
        public override string StateTargetKey => _root.StateTargetKey;
        public int Depth => _depth;
        public bool IsNull => GetValue() == null;

        private static PropertyFieldDescriptor BuildDescriptor(
            ScenePropertyBinding root,
            ScenePropertyInfo? metadata,
            Type declaredType,
            string key,
            string label,
            Type? hostComponentType)
        {
            Type t = Nullable.GetUnderlyingType(declaredType) ?? declaredType;
            ScenePropertyAssetType assetType = metadata?.AssetType ?? ScenePropertyAssetType.None;
            (PropertyFieldKind kind, string? customKey) = ScenePropertyBinding.ClassifyType(t, assetType);

            double min = double.MinValue, max = double.MaxValue;
            if (metadata != null)
            {
                min = metadata.Min;
                max = metadata.Max;
            }
            else if (t == typeof(float) || t == typeof(int))
            {
                // 旧 EditValueInPlace 无范围：DragFloat/DragInt 传 0,0 = 不夹取。
                min = 0;
                max = 0;
            }

            string? callbackKind = assetType == ScenePropertyAssetType.EventCallback
                || assetType == ScenePropertyAssetType.TimerCallback
                || assetType == ScenePropertyAssetType.Script
                ? assetType.ToString()
                : null;

            return new PropertyFieldDescriptor
            {
                Key = key,
                Label = label,
                ValueType = t,
                Kind = kind,
                NullableUnderlyingType = Nullable.GetUnderlyingType(declaredType),
                Min = min,
                Max = max,
                Step = metadata?.Step ?? 0,
                MaxLength = t == typeof(string) ? 256 : 512,
                Hint = null,
                HoverTip = metadata == null
                    ? null
                    : ScenePropertyLabel.Tooltip(metadata.Label, metadata.HoverTip),
                Category = metadata?.Category,
                Order = metadata?.Order ?? 0,
                IsReadOnly = metadata != null && !metadata.CanWriteEffective,
                IsEnabled = true,
                IsNullable = false,
                AssetType = assetType,
                AssetKindFilter = null,
                CallbackCandidateKind = callbackKind,
                HostComponentTypeKey = root.Descriptor.HostComponentTypeKey,
                HostComponentType = hostComponentType,
                Choices = null,
                EnumType = t.IsEnum ? t : null,
                CustomDrawerKey = customKey,
            };
        }

        public override object? GetValue()
        {
            object? value = SceneCompositeOps.GetAtPath(_root, _path);
            if (value == null && _descriptor.ValueType == typeof(string)) return string.Empty;
            return value;
        }

        public override object? SnapshotValue(object? value)
        {
            if (value == null) return null;
            try
            {
                System.Text.Json.JsonElement? json = SceneAssetSerializer.ValueToJson(value, _declaredType);
                if (json.HasValue) return SceneAssetSerializer.ValueToClr(json, _declaredType);
            }
            catch { /* 回退基类 */ }
            return base.SnapshotValue(value);
        }

        public override void ApplyPreview(object? value)
        {
            // 子字段目前固定 ExecuteImmediate；若未来切 PreviewThenPush，需要为整棵容器补基准，不能只用子值。
            SceneCompositeOps.TrySetAtPath(_root, _path, value, silent: true);
        }

        public override void ExecuteCommitted(object? before, object? after, string label)
                => SceneCompositeOps.TrySetAtPath(_root, _path, after, silent: false);

        public override void PushAppliedCommit(object? before, object? after, string label)
        {
            // 容器子字段始终 ExecuteImmediate（整属性一条命令由 SetProperty 产生），不在此补栈。
        }

        public override void NotifyDirty() { }

        // ---- 作为容器时的递归 API ----

        public int Count => SceneCompositeOps.Count(_root, _path);

        public IReadOnlyList<IPropertyBinding> GetElementBindings()
            => SceneCompositeOps.BuildElements(_root, _path, _declaredType, _depth, _descriptor.Key, _descriptor.Label);

        public bool AddElement() => SceneCompositeOps.AddElement(_root, _path, _declaredType);

        public bool RemoveElement(int index) => SceneCompositeOps.RemoveElement(_root, _path, _declaredType, index);

        public string? GetElementActionLabel(int index) => null;

        public void RunElementAction(int index) { }

        public bool CreateInstance() => SceneCompositeOps.CreateInstance(_root, _path, _declaredType);

        public IReadOnlyList<IPropertyBinding> GetMemberBindings()
            => SceneCompositeOps.BuildMembers(_root, _path, _declaredType, _depth, _descriptor.Key, _descriptor.Label);
    }
}
