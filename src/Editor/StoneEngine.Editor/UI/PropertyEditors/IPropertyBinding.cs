using System;
using System.Collections.Generic;
using System.Text.Json;
using Microsoft.Xna.Framework;
using StoneEngine.Core;
using StoneEngine.SceneAssets;
using XnaColor = Microsoft.Xna.Framework.Color;
using XnaRectangle = Microsoft.Xna.Framework.Rectangle;
using XnaVector2 = Microsoft.Xna.Framework.Vector2;
using XnaVector3 = Microsoft.Xna.Framework.Vector3;
using XnaVector4 = Microsoft.Xna.Framework.Vector4;

namespace StoneEngine.Editor.UI.PropertyEditors
{
    /// <summary>
    /// 存储适配层契约：把某一字段的读/预览/提交/撤销接到现有模型与会话。
    /// 纯控件只产出值与阶段；Coordinator 调这里，Binding 才能碰 EditorApp/CommandStack。
    /// </summary>
    public interface IPropertyBinding
    {
        PropertyFieldDescriptor Descriptor { get; }

        /// <summary>提交策略由绑定决定；默认保持场景现状（每次变化立即提交）。</summary>
        FieldCommitPolicy CommitPolicy => FieldCommitPolicy.ExecuteImmediate;

        /// <summary>稳定目标键（如 "nodeGuid/ComponentType"），用于草稿分桶，禁止用下标/GetHashCode。</summary>
        string StateTargetKey => string.Empty;

        object? GetValue();

        /// <summary>深拷贝，隔离撤销快照与后续就地修改（不能直接存 List/class 引用）。</summary>
        object? SnapshotValue(object? value);

        bool ValuesEqual(object? a, object? b);

        /// <summary>实时生效/写草稿，不新增撤销记录。</summary>
        void ApplyPreview(object? value);

        /// <summary>立即执行并入撤销（或目标原行为）。</summary>
        void ExecuteCommitted(object? before, object? after, string label);

        /// <summary>预览已生效，把 (before, after) 补进撤销栈（不重放 Do）。</summary>
        void PushAppliedCommit(object? before, object? after, string label);

        /// <summary>DraftOnly 的刷新/标脏通知。</summary>
        void NotifyDirty();

        /// <summary>外部 Undo/文档重载导致模型版本变化时递增；Host 据此丢弃旧文本草稿。</summary>
        long GetRevision() => 0;
    }

    /// <summary>模板实例属性的「[覆盖] / 还原」能力；由 Host 的行外壳检查。</summary>
    public interface ITemplateRevertibleBinding
    {
        bool IsOverridden { get; }
        string? OverrideTooltip { get; }
        void RevertOverride();
    }

    /// <summary>多属性原子提交（九宫格四边、换纹理联动边距等）；保持原调用点语义。</summary>
    public interface IAtomicMultiFieldBinding
    {
        void ExecuteBatch(IReadOnlyList<(string FieldKey, object? OldValue, object? NewValue)> changes, string label);
    }

    /// <summary>宿主已有手势括号（CanvasEditSession.BeginGesture/EndGesture）；优先于 Coordinator 自建命令。</summary>
    public interface IGestureBracketBinding
    {
        void BeginGesture();
        void EndGesture(bool commit);
    }

    /// <summary>
    /// 序列容器的结构化绑定：Drawer 只负责渲染行/增删按钮；元素子 Binding 与整属性提交由适配层生成。
    /// <see cref="Depth"/> 为容器在递归树中的深度（顶层 0），用于执行 MaxContainerDepth 上限。
    /// </summary>
    public interface ISequencePropertyBinding : IPropertyBinding
    {
        int Depth { get; }
        int Count { get; }
        IReadOnlyList<IPropertyBinding> GetElementBindings();
        bool AddElement();
        bool RemoveElement(int index);
        string? GetElementActionLabel(int index);
        void RunElementAction(int index);
    }

    /// <summary>嵌套对象的成员列表绑定；null 时可创建实例；成员仍由 Host 递归绘制。</summary>
    public interface INestedPropertyBinding : IPropertyBinding
    {
        int Depth { get; }
        bool IsNull { get; }
        bool CreateInstance();
        IReadOnlyList<IPropertyBinding> GetMemberBindings();
    }

    /// <summary>
    /// 默认快照/比较：可变对象用 SceneAssetSerializer JSON 往返隔离引用；不可变标量直接返回。
    /// 场景属性 Binding 应覆盖 SnapshotValue 使用声明的属性类型往返，避免运行时类型丢失。
    /// </summary>
    public abstract class PropertyBindingBase : IPropertyBinding
    {
        public abstract PropertyFieldDescriptor Descriptor { get; }
        public virtual FieldCommitPolicy CommitPolicy { get; set; } = FieldCommitPolicy.ExecuteImmediate;
        public virtual string StateTargetKey => string.Empty;

        public abstract object? GetValue();
        public virtual object? ApplyPreviewResult(object? value) => value;

        public virtual object? SnapshotValue(object? value)
        {
            if (value == null) return null;
            // 不可变值/字符串直接返回；XNA 结构体是值类型，可直接复制。
            Type runtime = value.GetType();
            if (runtime.IsValueType || value is string) return value;
            try
            {
                JsonElement? json = SceneAssetSerializer.ValueToJson(value, runtime);
                if (json.HasValue)
                {
                    object? clone = SceneAssetSerializer.ValueToClr(json, runtime);
                    if (clone != null) return clone;
                }
            }
            catch
            {
                // 回退到 System.Text.Json 的运行时类型往返。
                try
                {
                    string raw = JsonSerializer.Serialize(value, runtime);
                    return JsonSerializer.Deserialize(raw, runtime);
                }
                catch
                {
                    // 最后的防线：返回原引用；Binding 应对快照敏感类型覆盖此方法。
                }
            }
            return value;
        }

        public virtual bool ValuesEqual(object? a, object? b) => PropertyValueConverter.ValuesEqual(a, b);
        public abstract void ApplyPreview(object? value);
        public abstract void ExecuteCommitted(object? before, object? after, string label);
        public abstract void PushAppliedCommit(object? before, object? after, string label);
        public virtual void NotifyDirty() { }
        public virtual long GetRevision() => 0;
    }

    /// <summary>以委托桥接任意模型/会话的通用 Binding；纯控件不接触这些委托。</summary>
    public sealed class DelegatePropertyBinding<T> : PropertyBindingBase
    {
        private readonly Func<T?> _getValue;
        private readonly Action<T?> _applyPreview;
        private readonly Action<T?, T?, string>? _execute;
        private readonly Action<T?, T?, string>? _push;
        private readonly Action? _notifyDirty;
        private readonly Func<long>? _revision;
        private readonly PropertyFieldDescriptor _descriptor;

        public DelegatePropertyBinding(
            PropertyFieldDescriptor descriptor,
            Func<T?> getValue,
            Action<T?> applyPreview,
            Action<T?, T?, string>? executeCommitted = null,
            Action<T?, T?, string>? pushAppliedCommit = null,
            Action? notifyDirty = null,
            FieldCommitPolicy commitPolicy = FieldCommitPolicy.DraftOnly,
            string stateTargetKey = "",
            Func<long>? revision = null)
        {
            _descriptor = descriptor ?? throw new ArgumentNullException(nameof(descriptor));
            _getValue = getValue ?? throw new ArgumentNullException(nameof(getValue));
            _applyPreview = applyPreview ?? throw new ArgumentNullException(nameof(applyPreview));
            _execute = executeCommitted;
            _push = pushAppliedCommit;
            _notifyDirty = notifyDirty;
            _revision = revision;
            CommitPolicy = commitPolicy;
            StateTargetKey = stateTargetKey ?? string.Empty;
        }

        public override PropertyFieldDescriptor Descriptor => _descriptor;
        public override string StateTargetKey { get; }
        public override object? GetValue() => _getValue();
        public override void ApplyPreview(object? value) => _applyPreview(Cast(value));
        public override void NotifyDirty() => _notifyDirty?.Invoke();
        public override long GetRevision() => _revision?.Invoke() ?? 0;

        public override void ExecuteCommitted(object? before, object? after, string label)
        {
            if (_execute != null)
            {
                _execute(Cast(before), Cast(after), label);
                return;
            }
            // 未提供 execute 时沿用「先应用，再补栈」的保守语义。
            _applyPreview(Cast(after));
            _push?.Invoke(Cast(before), Cast(after), label);
        }

        public override void PushAppliedCommit(object? before, object? after, string label)
            => _push?.Invoke(Cast(before), Cast(after), label);

        private static T? Cast(object? value)
        {
            if (value is T typed) return typed;
            if (value == null) return default;
            try { return (T)Convert.ChangeType(value, typeof(T), System.Globalization.CultureInfo.InvariantCulture); }
            catch { return default; }
        }
    }
}
