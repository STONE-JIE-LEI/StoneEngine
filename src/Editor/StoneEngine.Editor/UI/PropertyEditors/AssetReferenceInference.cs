using System;
using StoneEngine.Core;
using StoneEngine.Editor.Data;

namespace StoneEngine.Editor.UI.PropertyEditors
{
    /// <summary>
    /// 资产引用识别：把「看起来是资产、但没在 [SceneProperty] 上显式标 AssetType」的字符串属性
    /// 统一识别为资产下拉（共享 AssetReferenceField），避免退化成让用户手输资产名字的文本框。
    /// <para>
    /// 规则：<see cref="ScenePropertyAssetType"/> 已标注的保持原样；空值/未设置时按强命名后缀
    /// （Shader/TextureName/FontName/...）识别；有当前字符串值时再按资产目录反查真实资产种类。
    /// 只读属性和非 string 属性不参与，避免把普通文本误变成资产选择器。
    /// </para>
    /// </summary>
    public static class AssetReferenceInference
    {
        public static ScenePropertyAssetType Infer(
            AssetCatalog? catalog,
            Type? componentType,
            ScenePropertyInfo info,
            string? currentValue)
        {
            if (info == null) return ScenePropertyAssetType.None;
            if (info.AssetType != ScenePropertyAssetType.None) return info.AssetType;
            if ((Nullable.GetUnderlyingType(info.PropertyType) ?? info.PropertyType) != typeof(string))
                return ScenePropertyAssetType.None;
            if (!info.CanWriteEffective) return ScenePropertyAssetType.None;

            // 无当前值（或尚未配置）时，靠强命名后缀仍能给出正确的资产下拉。
            string name = info.Name ?? string.Empty;
            if (name.EndsWith("Shader", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith("ShaderName", StringComparison.OrdinalIgnoreCase))
                return ScenePropertyAssetType.Shader;
            if (name.EndsWith("TextureName", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith("TextureUri", StringComparison.OrdinalIgnoreCase))
                return ScenePropertyAssetType.Texture;
            if (name.EndsWith("FontName", StringComparison.OrdinalIgnoreCase))
                return ScenePropertyAssetType.Font;
            if (name.EndsWith("GuiAsset", StringComparison.OrdinalIgnoreCase))
                return ScenePropertyAssetType.Gui;

            // 当前字符串能命中目录资产：按该资产真实种类推导（例如某个手写的资源名字段）。
            if (catalog != null && !string.IsNullOrWhiteSpace(currentValue))
            {
                AssetCatalog.AssetEntry? entry = catalog.Find(currentValue!.Trim());
                if (entry != null && TryMap(entry.Kind, out ScenePropertyAssetType inferred))
                    return inferred;
            }
            return ScenePropertyAssetType.None;
        }

        /// <summary>资产目录种类 → 场景属性资产类型；没有对应场景引用种类的（主题/模板等）返回 false。</summary>
        public static bool TryMap(AssetCatalog.AssetKind kind, out ScenePropertyAssetType type)
        {
            type = kind switch
            {
                AssetCatalog.AssetKind.Texture => ScenePropertyAssetType.Texture,
                AssetCatalog.AssetKind.Audio => ScenePropertyAssetType.Audio,
                AssetCatalog.AssetKind.Video => ScenePropertyAssetType.Video,
                AssetCatalog.AssetKind.TileMap => ScenePropertyAssetType.TileMap,
                AssetCatalog.AssetKind.Json => ScenePropertyAssetType.Json,
                AssetCatalog.AssetKind.Gui => ScenePropertyAssetType.Gui,
                AssetCatalog.AssetKind.Font => ScenePropertyAssetType.Font,
                AssetCatalog.AssetKind.Animation => ScenePropertyAssetType.Animation,
                AssetCatalog.AssetKind.Sepa => ScenePropertyAssetType.Sepa,
                AssetCatalog.AssetKind.StateMachine => ScenePropertyAssetType.StateMachine,
                AssetCatalog.AssetKind.Shader => ScenePropertyAssetType.Shader,
                AssetCatalog.AssetKind.CanvasShape => ScenePropertyAssetType.CanvasShape,
                AssetCatalog.AssetKind.NavGrid => ScenePropertyAssetType.NavGrid,
                AssetCatalog.AssetKind.AIStateMachine => ScenePropertyAssetType.AIStateMachine,
                AssetCatalog.AssetKind.Skeleton => ScenePropertyAssetType.Skeleton,
                _ => ScenePropertyAssetType.None,
            };
            return type != ScenePropertyAssetType.None;
        }
    }
}
