using System;
using System.Collections.Generic;
using StoneEngine.Core;

namespace StoneEngine.Editor.UI.PropertyEditors
{
    /// <summary>
    /// 纯控件唯一可见的窄服务接口。实现放在 Editor 宿主（EditorPropertyEditorServices），
    /// 供字段取候选、打开资产、格式化只读文本；不得把 EditorApp 传进 Fields/。
    /// </summary>
    public interface IPropertyEditorServices
    {
        IReadOnlyList<AssetCandidateItem> GetAssetCandidates(PropertyFieldDescriptor descriptor)
            => Array.Empty<AssetCandidateItem>();

        void OpenOrPreviewAsset(string storedAssetValue)
        {
        }

        bool TryGetAssetThumbnail(string storedAssetValue, out nint handle)
        {
            handle = 0;
            return false;
        }

        /// <summary>资源下拉右侧动作按钮的文案（"编辑" / "预览"）；null 表示不显示。</summary>
        string? GetAssetActionLabel(PropertyFieldDescriptor descriptor, string? currentStoredValue) => null;

        IReadOnlyList<FlagPresetItem> GetFlagPresets(PropertyFieldDescriptor descriptor)
            => Array.Empty<FlagPresetItem>();

        string FormatReadOnly(object? value, Type type)
            => PropertyValueConverter.FormatReadOnly(value, type);
    }

    /// <summary>无候选/无宿主的测试或最小场景用实现。</summary>
    public sealed class NullPropertyEditorServices : IPropertyEditorServices
    {
        public static readonly NullPropertyEditorServices Instance = new();
    }
}
