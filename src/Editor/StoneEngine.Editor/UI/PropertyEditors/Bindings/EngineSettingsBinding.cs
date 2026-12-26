using System;
using StoneEngine.Core;
using StoneEngine.Runtime;
using XnaColor = Microsoft.Xna.Framework.Color;
using XnaRectangle = Microsoft.Xna.Framework.Rectangle;
using XnaVector2 = Microsoft.Xna.Framework.Vector2;
using XnaVector3 = Microsoft.Xna.Framework.Vector3;

namespace StoneEngine.Editor.UI.PropertyEditors
{
    /// <summary>
    /// 引擎设置草稿字段适配。旧面板直接写 project.EngineSettings（EngineSettingsApplier.Set），
    /// 仅运行期经 ApplyEngineSettingLive 即时作用于 live 组件；没有撤销栈/显式 dirty 标志。
    /// 这里用 DraftOnly 保留同一时机：ApplyPreview = Set +（播放时才）live 应用。
    /// </summary>
    public sealed class EngineSettingsBinding : PropertyBindingBase
    {
        private readonly EditorApp _app;
        private readonly EngineSettingsTarget _target;
        private readonly EngineSettings _settings;
        private readonly ScenePropertyInfo _info;
        private readonly PropertyFieldDescriptor _descriptor;

        public EngineSettingsBinding(
            EditorApp app,
            EngineSettingsTarget target,
            EngineSettings settings,
            ScenePropertyInfo info)
        {
            _app = app ?? throw new ArgumentNullException(nameof(app));
            _target = target ?? throw new ArgumentNullException(nameof(target));
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _info = info ?? throw new ArgumentNullException(nameof(info));
            _descriptor = BuildDescriptor(target, info);
        }

        public override PropertyFieldDescriptor Descriptor => _descriptor;
        public override FieldCommitPolicy CommitPolicy => FieldCommitPolicy.DraftOnly;
        public override string StateTargetKey => _target.Key;

        /// <summary>EngineSettings 的旧行样式：标签 + -1 全宽；double Input、矢量 NativeDragN、无工具提示。</summary>
        public static PropertyFieldOptions BuildOptions(ScenePropertyInfo info)
        {
            Type t = Nullable.GetUnderlyingType(info.PropertyType) ?? info.PropertyType;
            return new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.EngineSettingsRow,
                NumericMode = t == typeof(double) ? NumericFieldMode.Input : NumericFieldMode.Drag,
                VectorLayout = t == typeof(XnaRectangle)
                    ? VectorRowLayout.BareStackedComponents
                    : VectorRowLayout.NativeDragN,
                ColorLayout = ColorRowLayout.DirectColorEdit,
                ColorFlags = 0,
                InputTextFlags = 0,
                ShowBoolYesNoSuffix = false,
                ShowClearButton = false,
                ShowRevertOverrideButton = false,
                AllowEmptyAsset = true,
                FallbackStep = t == typeof(float) || t == typeof(double) ? 0.01 : null,
                FormatOverride = t == typeof(float) ? "%.3f" : (t == typeof(double) ? "%.6f" : null),
                VectorStepOverride = (t == typeof(XnaVector2) || t == typeof(XnaVector3)) ? 0.1 : null,
                VectorFormatOverride = null,
                MaxLengthOverride = t == typeof(string) ? 512 : 0,
                HexFormatHint = "RGBA",
                ReadOnlyFormatter = PropertyValueConverter.FormatReadOnlyEngineSettings,
            };
        }

        private static PropertyFieldDescriptor BuildDescriptor(EngineSettingsTarget target, ScenePropertyInfo info)
        {
            Type t = Nullable.GetUnderlyingType(info.PropertyType) ?? info.PropertyType;
            PropertyFieldKind kind = t switch
            {
                _ when t == typeof(bool) => PropertyFieldKind.Bool,
                _ when t == typeof(int) => PropertyFieldKind.Int,
                _ when t == typeof(long) => PropertyFieldKind.Long,
                _ when t == typeof(float) => PropertyFieldKind.Float,
                _ when t == typeof(double) => PropertyFieldKind.Double,
                _ when t == typeof(string) => PropertyFieldKind.String,
                // 旧 EngineSettings 把所有枚举（含 Flags）一概画成单选 Combo；保留该现状，不擅自换 Flags 多选。
                _ when t.IsEnum => PropertyFieldKind.Enum,
                _ when t == typeof(XnaVector2) => PropertyFieldKind.Vector2,
                _ when t == typeof(XnaVector3) => PropertyFieldKind.Vector3,
                _ when t == typeof(XnaColor) => PropertyFieldKind.Color,
                _ when t == typeof(XnaRectangle) => PropertyFieldKind.Rectangle,
                _ => PropertyFieldKind.ReadOnlyText,
            };
            return new PropertyFieldDescriptor
            {
                Key = info.Name,
                Label = info.Label,
                ValueType = t,
                Kind = kind,
                NullableUnderlyingType = Nullable.GetUnderlyingType(info.PropertyType),
                Min = info.Min,
                Max = info.Max,
                Step = info.Step,
                MaxLength = 512,
                Hint = null,
                HoverTip = null,
                Category = info.Category,
                Order = info.Order,
                IsReadOnly = !info.CanWriteEffective,
                IsEnabled = true,
                IsNullable = Nullable.GetUnderlyingType(info.PropertyType) != null,
                EnumType = t.IsEnum ? t : null,
                HostComponentTypeKey = target.Key,
                AssetType = ScenePropertyAssetType.None,
            };
        }

        public override object? GetValue() => ResolveValue(_app, _target, _settings, _info);

        /// <summary>旧 ResolveValue 顺序：工程草稿 → 引擎默认快照 → 实况反射。</summary>
        public static object? ResolveValue(
            EditorApp app,
            EngineSettingsTarget target,
            EngineSettings settings,
            ScenePropertyInfo info)
        {
            if (EngineSettingsApplier.TryGet(settings, target.Key, info, out object? stored)) return stored;
            if (EngineSettingsApplier.TryGet(app.EngineDefaults, target.Key, info, out object? fallback)) return fallback;
            return ScenePropertyReflection.GetValue(target.Target, info);
        }

        public override void ApplyPreview(object? value)
        {
            Type t = Nullable.GetUnderlyingType(_info.PropertyType) ?? _info.PropertyType;
            if (EngineSettingsApplier.Set(_settings, _target.Key, _info, value))
                _app.ApplyEngineSettingLive(_target.Target, _info, value);
            else
                DebugLog.Warn($"[引擎设置] 无法写入 {_target.Key}.{_info.Name}（类型 {t.Name}）");
        }

        public override void ExecuteCommitted(object? before, object? after, string label) => ApplyPreview(after);

        public override void PushAppliedCommit(object? before, object? after, string label) => ApplyPreview(after);

        public override void NotifyDirty() { }
    }
}
