using System;
using System.Collections.Generic;
using System.Linq;
using StoneEngine.Core;
using StoneEngine.Editor.Data;

namespace StoneEngine.Editor.UI.PropertyEditors
{
    /// <summary>
    /// 编辑器宿主的窄服务实现：封装资产目录/脚本回调/资产编辑视图，纯控件不直接持有 EditorApp。
    /// </summary>
    public sealed class EditorPropertyEditorServices : IPropertyEditorServices
    {
        private readonly EditorApp _app;

        public EditorPropertyEditorServices(EditorApp app)
        {
            _app = app ?? throw new ArgumentNullException(nameof(app));
        }

        public IReadOnlyList<AssetCandidateItem> GetAssetCandidates(PropertyFieldDescriptor descriptor)
        {
            ScenePropertyAssetType assetType = descriptor.AssetType;
            if (assetType == ScenePropertyAssetType.Script)
            {
                IReadOnlyList<Type> types = StoneEngine.Script.Scripts.BehaviourTypes;
                var list = new List<AssetCandidateItem>(types.Count);
                foreach (Type type in types)
                {
                    string name = type.FullName ?? type.Name;
                    list.Add(new AssetCandidateItem(name, name, type.FullName));
                }
                return list;
            }

            if (assetType == ScenePropertyAssetType.EventCallback || assetType == ScenePropertyAssetType.TimerCallback)
            {
                List<Type> extraTypes = _app.Registry.Enumerate().Select(e => e.Type).ToList();
                IReadOnlyList<StoneEngine.SceneAssets.EventMethodOption> options = assetType == ScenePropertyAssetType.EventCallback
                    ? InspectorPanel.EventCallbackOptions(() => extraTypes)
                    : InspectorPanel.TimerCallbackOptions(() => extraTypes);
                var list = new List<AssetCandidateItem>(options.Count);
                foreach (StoneEngine.SceneAssets.EventMethodOption option in options)
                    list.Add(new AssetCandidateItem(option.Name, option.DisplayTitle, option.Description));
                return list;
            }

            IReadOnlyList<AssetCatalog.AssetEntry> entries = assetType switch
            {
                ScenePropertyAssetType.Texture => _app.Catalog.Textures,
                ScenePropertyAssetType.Audio => _app.Catalog.AudioClips,
                ScenePropertyAssetType.Video => _app.Catalog.Videos,
                ScenePropertyAssetType.TileMap => _app.Catalog.TileMaps,
                ScenePropertyAssetType.Json => _app.Catalog.JsonFiles,
                ScenePropertyAssetType.Gui => _app.Catalog.GuiFiles,
                ScenePropertyAssetType.Font => _app.Catalog.Fonts,
                ScenePropertyAssetType.Animation => _app.Catalog.Animations,
                ScenePropertyAssetType.Sepa => _app.Catalog.Sepas,
                ScenePropertyAssetType.StateMachine => _app.Catalog.StateMachines,
                ScenePropertyAssetType.Shader => _app.Catalog.Shaders,
                ScenePropertyAssetType.CanvasShape => _app.Catalog.CanvasShapes,
                ScenePropertyAssetType.NavGrid => _app.Catalog.NavGrids,
                ScenePropertyAssetType.AIStateMachine => _app.Catalog.AIStateMachines,
                ScenePropertyAssetType.Skeleton => _app.Catalog.Skeletons,
                _ => _app.Catalog.Assets,
            };
            var result = new List<AssetCandidateItem>(entries.Count);
            foreach (AssetCatalog.AssetEntry entry in entries)
                result.Add(new AssetCandidateItem(entry.Name, entry.DisplayName));
            return result;
        }

        public string? GetAssetActionLabel(PropertyFieldDescriptor descriptor, string? currentStoredValue)
        {
            if (string.IsNullOrEmpty(currentStoredValue)) return null;
            if (descriptor.AssetType == ScenePropertyAssetType.Script
                || descriptor.AssetType == ScenePropertyAssetType.EventCallback
                || descriptor.AssetType == ScenePropertyAssetType.TimerCallback)
                return null;
            AssetCatalog.AssetKind kind = ResolveAssetKind(descriptor);
            if (AssetEditorRegistry.ShouldShowEditButton(kind)) return "编辑";
            if (AssetEditorRegistry.ShouldShowViewButton(kind)) return "预览";
            return null;
        }

        public void OpenOrPreviewAsset(string storedAssetValue)
        {
            // 无 descriptor 的重载无法判定资源类型；从目录反查后按只读/编辑能力尽力打开。
            AssetCatalog.AssetEntry? entry = _app.Catalog.Find(storedAssetValue);
            if (entry == null)
            {
                DebugLog.Warn($"[资源] 目录里找不到《{storedAssetValue}》，无法打开");
                return;
            }
            AssetCatalog.AssetKind kind = entry.Kind;
            if (AssetEditorRegistry.ShouldShowEditButton(kind))
            {
                if (!AssetEditorRegistry.TryOpen(kind, entry.Uri, out string why))
                    DebugLog.Warn($"[资源] 打开编辑器失败：{why}");
            }
            else if (AssetEditorRegistry.ShouldShowViewButton(kind))
            {
                if (!AssetEditorRegistry.TryOpenReadOnly(kind, entry.Uri, out string why))
                    DebugLog.Warn($"[资源] 打开只读预览失败：{why}");
            }
        }

        public void OpenOrPreviewAsset(PropertyFieldDescriptor descriptor, string storedAssetValue)
        {
            AssetCatalog.AssetEntry? entry = _app.Catalog.Find(storedAssetValue);
            if (entry == null)
            {
                DebugLog.Warn($"[资源] 目录里找不到《{storedAssetValue}》，无法打开");
                return;
            }
            AssetCatalog.AssetKind kind = ResolveAssetKind(descriptor, entry.Kind);
            if (AssetEditorRegistry.ShouldShowEditButton(kind))
            {
                if (!AssetEditorRegistry.TryOpen(kind, entry.Uri, out string why))
                    DebugLog.Warn($"[资源] 打开编辑器失败：{why}");
            }
            else if (AssetEditorRegistry.ShouldShowViewButton(kind))
            {
                if (!AssetEditorRegistry.TryOpenReadOnly(kind, entry.Uri, out string why))
                    DebugLog.Warn($"[资源] 打开只读预览失败：{why}");
            }
        }

        public bool TryGetAssetThumbnail(string storedAssetValue, out nint handle)
        {
            handle = 0;
            return false;
        }

        public string FormatReadOnly(object? value, Type type)
            => PropertyValueConverter.FormatReadOnly(value, type);

        private AssetCatalog.AssetKind ResolveAssetKind(PropertyFieldDescriptor descriptor)
            => ResolveAssetKind(descriptor, AssetCatalog.AssetKind.Other);

        private static AssetCatalog.AssetKind ResolveAssetKind(
            PropertyFieldDescriptor descriptor,
            AssetCatalog.AssetKind fallback)
        {
            if (descriptor.AssetType != ScenePropertyAssetType.None)
                return AssetEditorRegistry.ToAssetKind(descriptor.AssetType);
            if (!string.IsNullOrWhiteSpace(descriptor.AssetKindFilter)
                && Enum.TryParse(descriptor.AssetKindFilter, ignoreCase: true, out AssetCatalog.AssetKind parsed))
                return parsed;
            return fallback;
        }
    }
}
