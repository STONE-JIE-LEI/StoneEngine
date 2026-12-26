using System;
using StoneEngine.Rendering.PostProcessing;
using XnaColor = Microsoft.Xna.Framework.Color;
using XnaVector2 = Microsoft.Xna.Framework.Vector2;
using XnaVector3 = Microsoft.Xna.Framework.Vector3;
using XnaVector4 = Microsoft.Xna.Framework.Vector4;

namespace StoneEngine.Editor.UI.PropertyEditors
{
    /// <summary>
    /// .ppef 参数适配：参数网格是“标签列 + 值列”，所以用 TableRowValueOnly；改动只写
    /// PpefEffect.SetParameter + 面板 Dirty 标记（DraftOnly，无撤销；与原面板一致）。
    /// </summary>
    public sealed class PpefParameterBinding : PropertyBindingBase
    {
        private readonly PpefEffect _effect;
        private readonly PpefParameter _parameter;
        private readonly Action _onChanged;
        private readonly PropertyFieldDescriptor _descriptor;

        public PpefParameterBinding(PpefEffect effect, PpefParameter parameter, Action onChanged)
        {
            _effect = effect ?? throw new ArgumentNullException(nameof(effect));
            _parameter = parameter ?? throw new ArgumentNullException(nameof(parameter));
            _onChanged = onChanged ?? throw new ArgumentNullException(nameof(onChanged));
            _descriptor = BuildDescriptor(effect, parameter);
        }

        public override PropertyFieldDescriptor Descriptor => _descriptor;
        public override FieldCommitPolicy CommitPolicy => FieldCommitPolicy.DraftOnly;

        // AssetName 是 .ppef 的稳定引用键；同名的多个实例按参数名区分字段。
        public override string StateTargetKey => "Ppef/" + (_effect.AssetName ?? string.Empty);

        private static PropertyFieldDescriptor BuildDescriptor(PpefEffect effect, PpefParameter parameter)
        {
            Type t = parameter.Type switch
            {
                PpefParameterType.Float => typeof(float),
                PpefParameterType.Int => typeof(int),
                PpefParameterType.Bool => typeof(bool),
                PpefParameterType.Vector2 => typeof(XnaVector2),
                PpefParameterType.Vector3 => typeof(XnaVector3),
                PpefParameterType.Vector4 => typeof(XnaVector4),
                PpefParameterType.Color => typeof(XnaColor),
                _ => typeof(string),
            };
            PropertyFieldKind kind = parameter.Type switch
            {
                PpefParameterType.Float => PropertyFieldKind.Float,
                PpefParameterType.Int => PropertyFieldKind.Int,
                PpefParameterType.Bool => PropertyFieldKind.Bool,
                PpefParameterType.Vector2 => PropertyFieldKind.Vector2,
                PpefParameterType.Vector3 => PropertyFieldKind.Vector3,
                PpefParameterType.Vector4 => PropertyFieldKind.Vector4,
                PpefParameterType.Color => PropertyFieldKind.Color,
                _ => PropertyFieldKind.String,
            };
            return new PropertyFieldDescriptor
            {
                Key = "ppef." + parameter.Name,
                Label = parameter.Name,
                ValueType = t,
                Kind = kind,
                // 旧 PPEF 拖拽无范围；给 0,0 表示 ImGui 不夹取（与 DragFloat/DragInt 默认一致）。
                Min = 0,
                Max = 0,
                Step = 0,
                MaxLength = 256,
                Hint = null,
                HoverTip = null,
                IsReadOnly = false,
                IsEnabled = true,
                IsNullable = false,
                HostComponentTypeKey = effect.AssetName,
            };
        }

        public static PropertyFieldOptions BuildOptions(PpefParameter parameter, float valueWidth, float complexWidth)
        {
            var options = new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.TableRowValueOnly,
                ShowClearButton = false,
                ShowRevertOverrideButton = false,
                HexFormatHint = "RGBA",
            };
            switch (parameter.Type)
            {
                case PpefParameterType.Float:
                    return options with
                    {
                        ExplicitControlWidth = valueWidth,
                        NumericMode = NumericFieldMode.Drag,
                        NumericStepOverride = 0.01,
                        FormatOverride = "%.3f",
                    };
                case PpefParameterType.Int:
                    // 旧 Int 分支没有显式 SetNextItemWidth，沿用默认宽度；步进 1、无范围。
                    return options with { NumericStepOverride = 1 };
                case PpefParameterType.Vector2:
                case PpefParameterType.Vector3:
                case PpefParameterType.Vector4:
                    return options with
                    {
                        ExplicitControlWidth = complexWidth,
                        VectorLayout = VectorRowLayout.NativeDragN,
                        VectorStepOverride = 0.01,
                        VectorFormatOverride = "%.3f",
                    };
                case PpefParameterType.Color:
                    return options with
                    {
                        ExplicitControlWidth = complexWidth,
                        ColorLayout = ColorRowLayout.DirectColorEdit,
                        ColorFlags = 0,
                    };
                case PpefParameterType.Texture:
                    return options with { ExplicitControlWidth = complexWidth, MaxLengthOverride = 256 };
                default:
                    return options;
            }
        }

        public override object? GetValue()
        {
            return _effect.Values.TryGetValue(_parameter.Name, out object? current) && current != null
                ? current
                : _parameter.DefaultValue;
        }

        public override void ApplyPreview(object? value)
        {
            _effect.SetParameter(_parameter.Name, value);
            // 旧面板在控件返回 true 后总是 Dirty=true（即使 Coerce 失败）；保持同一时机。
            _onChanged();
        }

        public override void ExecuteCommitted(object? before, object? after, string label) => ApplyPreview(after);

        public override void PushAppliedCommit(object? before, object? after, string label) => ApplyPreview(after);

        public override void NotifyDirty() { }
    }
}
