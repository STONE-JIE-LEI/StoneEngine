using System;
using System.Reflection;
using Microsoft.Xna.Framework;
using StoneEngine.SceneAssets;
using XnaVector2 = Microsoft.Xna.Framework.Vector2;

namespace StoneEngine.Editor.UI.PropertyEditors
{
    /// <summary>
    /// [ScriptField] 字段适配。首期仅映射旧 Inspector 已支持的 6 类
    /// （float/int/bool/string/enum（含 Flags）/Vector2）；其余类型仍由 Inspector 显示原「暂不支持」文案。
    /// 读写统一走 EditorApp.GetScriptFieldValue/SetScriptFieldValue，撤销与文档同步保持原路径。
    /// </summary>
    public sealed class ScriptFieldBinding : PropertyBindingBase
    {
        private readonly EditorApp _app;
        private readonly SceneNodeData _node;
        private readonly string _scriptName;
        private readonly FieldInfo _field;
        private readonly PropertyFieldDescriptor _descriptor;

        public ScriptFieldBinding(
            EditorApp app,
            SceneNodeData node,
            string scriptName,
            FieldInfo field)
        {
            _app = app ?? throw new ArgumentNullException(nameof(app));
            _node = node ?? throw new ArgumentNullException(nameof(node));
            _scriptName = scriptName ?? string.Empty;
            _field = field ?? throw new ArgumentNullException(nameof(field));
            _descriptor = BuildDescriptor(node, scriptName, field);
        }

        public override PropertyFieldDescriptor Descriptor => _descriptor;
        public override FieldCommitPolicy CommitPolicy => FieldCommitPolicy.ExecuteImmediate;
        public override string StateTargetKey => $"{_node.Guid:N}/Script/{_scriptName}";

        /// <summary>旧 DrawScriptFields 的 6 个分支；Color/Vector3/Quaternion/Size 等保留旧「暂不支持」提示。</summary>
        public static bool IsSupported(FieldInfo field)
        {
            if (field == null) return false;
            Type t = Nullable.GetUnderlyingType(field.FieldType) ?? field.FieldType;
            return t == typeof(float) || t == typeof(int) || t == typeof(bool) || t == typeof(string)
                || t.IsEnum || t == typeof(XnaVector2);
        }

        /// <summary>旧脚本行的样式/步进：float 0.05、int 步进 1 无范围、Vector2 半宽 70/均分、string 512。</summary>
        public static PropertyFieldOptions BuildOptions(FieldInfo field)
        {
            Type t = Nullable.GetUnderlyingType(field.FieldType) ?? field.FieldType;
            var options = new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.InspectorStacked,
                NumericMode = NumericFieldMode.Drag,
                ShowClearButton = false,
                ShowRevertOverrideButton = false,
                FullWidthVectorComponents = true,
                MaxLengthOverride = t == typeof(string) ? 512 : 0,
                FallbackStep = t == typeof(float) ? 0.05 : null,
                NumericStepOverride = t == typeof(float) ? 0.05 : null,
                FormatOverride = t == typeof(float) ? "%.3f" : null,
            };
            if (t == typeof(XnaVector2))
            {
                // 旧 Script 分支：两个分量同排、各占 (可用宽度 - 间距)/2，步进 0.01、格式 %.2f。
                options = options with
                {
                    VectorLayout = VectorRowLayout.HalfRowPairs,
                    HalfRowFillWidth = true,
                    VectorStepOverride = 0.01,
                    VectorFormatOverride = "%.2f",
                };
            }
            return options;
        }

        private static PropertyFieldDescriptor BuildDescriptor(SceneNodeData node, string scriptName, FieldInfo field)
        {
            Type raw = field.FieldType;
            Type t = Nullable.GetUnderlyingType(raw) ?? raw;
            PropertyFieldKind kind = t switch
            {
                _ when t == typeof(bool) => PropertyFieldKind.Bool,
                _ when t == typeof(int) => PropertyFieldKind.Int,
                _ when t == typeof(float) => PropertyFieldKind.Float,
                _ when t == typeof(string) => PropertyFieldKind.String,
                _ when t.IsEnum => StoneEngine.Core.ScenePropertyFlags.IsFlagsEnum(t)
                    ? PropertyFieldKind.Flags
                    : PropertyFieldKind.Enum,
                _ when t == typeof(XnaVector2) => PropertyFieldKind.Vector2,
                _ => PropertyFieldKind.ReadOnlyText,
            };
            return new PropertyFieldDescriptor
            {
                Key = field.Name,
                Label = field.Name,
                ValueType = t,
                Kind = kind,
                NullableUnderlyingType = Nullable.GetUnderlyingType(raw),
                // 旧脚本分支无范围限制：DragFloat/DragInt 传 0,0（ImGui = 不夹取）。
                Min = 0,
                Max = 0,
                Step = t == typeof(int) ? 1 : 0,
                MaxLength = 512,
                Hint = null,
                HoverTip = null,
                Category = null,
                Order = 0,
                IsReadOnly = false,
                // 旧脚本字段没有 Nullable 清除按钮，也不参与 EnabledWhen/模板覆盖。
                IsEnabled = true,
                IsNullable = false,
                EnumType = t.IsEnum ? t : null,
            };
        }

        public override object? GetValue()
        {
            object? value = _app.GetScriptFieldValue(_node.Guid, _scriptName, _field.Name);
            if (value == null && _descriptor.ValueType == typeof(string)) return string.Empty;
            return value;
        }

        public override object? SnapshotValue(object? value)
        {
            if (value == null) return null;
            try
            {
                System.Text.Json.JsonElement? json = SceneAssetSerializer.ValueToJson(value, _field.FieldType);
                if (json.HasValue) return SceneAssetSerializer.ValueToClr(json, _field.FieldType);
            }
            catch { /* 回退基类 */ }
            return base.SnapshotValue(value);
        }

        public override void ApplyPreview(object? value)
        {
            // Script fields currently use ExecuteImmediate only. Keep this safe if ever called directly:
            // SetScriptFieldValue is the existing atomic write path (it computes old + pushes).
            _app.SetScriptFieldValue(_node.Guid, _scriptName, _field.Name, value);
        }

        public override void ExecuteCommitted(object? before, object? after, string label)
            => _app.SetScriptFieldValue(_node.Guid, _scriptName, _field.Name, after);

        public override void PushAppliedCommit(object? before, object? after, string label)
        {
            // Not used with ExecuteImmediate; SetScriptFieldValue already owns undo. Deliberately a no-op
            // so a future PreviewThenPush migration must add a true silent path instead of double-pushing.
        }
    }
}
