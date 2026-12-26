using System;
using Microsoft.Xna.Framework;
using XnaVector2 = Microsoft.Xna.Framework.Vector2;
using XnaVector3 = Microsoft.Xna.Framework.Vector3;
using XnaVector4 = Microsoft.Xna.Framework.Vector4;

namespace StoneEngine.Editor.UI.PropertyEditors
{
    /// <summary>
    /// 容器子字段的样式预设，统一由纯控件层使用，避免面板/字段里散落各面板默认值。
    /// 序列元素沿用旧 EditValueInPlace 的紧凑默认值；嵌套成员在旧 RowLabel+EditValueInPlace 外观上
    /// 继承 [SceneProperty] 的范围/AssetType/枚举信息。
    /// </summary>
    internal static class PropertyFieldOptionsPresets
    {
        public static PropertyFieldOptions ForSequenceElement(PropertyFieldDescriptor d)
        {
            Type t = d.ValueType;
            var options = new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.InspectorStacked,
                NumericMode = t == typeof(double) ? NumericFieldMode.Input : NumericFieldMode.Drag,
                ShowClearButton = false,
                ShowRevertOverrideButton = false,
                FullWidthVectorComponents = true,
                HexFormatHint = "RGBA",
                FallbackStep = t == typeof(float) ? 0.05 : (t == typeof(double) ? 0.01 : null),
                NumericStepOverride = t == typeof(float) ? 0.05 : null,
                FormatOverride = t == typeof(float) ? "%.3f" : (t == typeof(double) ? "%.6f" : null),
                MaxLengthOverride = t == typeof(string) ? 256 : 0,
            };
            if (t == typeof(XnaVector2) || t == typeof(XnaVector3) || t == typeof(XnaVector4))
            {
                options = options with
                {
                    VectorLayout = t == typeof(XnaVector2)
                        ? VectorRowLayout.HalfRowPairs
                        : VectorRowLayout.StackedComponents,
                    HalfRowFillWidth = false,
                    VectorStepOverride = 0.01,
                    VectorFormatOverride = "%.2f",
                };
            }
            return options;
        }

        public static PropertyFieldOptions ForNestedMember(PropertyFieldDescriptor d)
        {
            Type t = d.ValueType;
            var options = new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.InspectorStacked,
                NumericMode = t == typeof(double) ? NumericFieldMode.Input : NumericFieldMode.Drag,
                ShowClearButton = false,
                ShowRevertOverrideButton = false,
                AllowEmptyAsset = d.AssetType != StoneEngine.Core.ScenePropertyAssetType.TileMap,
                FullWidthVectorComponents = true,
                HexFormatHint = "RGBA",
                FallbackStep = t == typeof(float) ? 0.1 : (t == typeof(double) ? 0.01 : null),
                FormatOverride = t == typeof(float) ? "%.3f" : (t == typeof(double) ? "%.6f" : null),
                MaxLengthOverride = t == typeof(string) ? 256 : 0,
            };
            if (t == typeof(XnaVector2) || t == typeof(XnaVector3) || t == typeof(XnaVector4))
            {
                options = options with
                {
                    VectorLayout = t == typeof(XnaVector2)
                        ? VectorRowLayout.HalfRowPairs
                        : VectorRowLayout.StackedComponents,
                    HalfRowFillWidth = false,
                    VectorStepOverride = 0.01,
                    VectorFormatOverride = "%.2f",
                };
            }
            return options;
        }
    }
}
