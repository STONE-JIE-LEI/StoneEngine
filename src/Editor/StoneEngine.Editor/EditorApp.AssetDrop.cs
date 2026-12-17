using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Editor.Commands;
using StoneEngine.Editor.Data;
using StoneEngine.Rendering.Sprites;
using StoneEngine.SceneAssets;

namespace StoneEngine.Editor;

/// <summary>
/// 编辑器资产拖放动作：把内容面板的纹理拖入视口，在落点创建一个绑定该纹理的 Sprite 节点。
/// 与菜单/节点模板入口共用文档快照命令（单步撤销/重做）、选中态和场景重载链路。
/// </summary>
public sealed partial class EditorApp
{
    /// <summary>
    /// 以纹理资产为内容创建根级 Sprite 节点并选中它。
    /// </summary>
    /// <param name="assetName">资源管理器键名（<see cref="AssetCatalog.AssetEntry.Name"/>，相对 Content 去扩展名）。</param>
    /// <param name="worldPosition">节点 Transform 的世界坐标（视口落点换算结果）。</param>
    /// <returns>新节点 Guid；失败返回 null。</returns>
    public Guid? CreateSpriteFromTexture(string assetName, Vector3 worldPosition)
    {
        if (Document == null || Project == null)
        {
            ShowToast("请先打开工程", 3f);
            return null;
        }
        if (string.IsNullOrWhiteSpace(assetName))
        {
            return null;
        }

        AssetCatalog.AssetEntry? asset = Catalog.Find(assetName);
        if (asset == null)
        {
            // 文件刚导入/复制进 Content、目录索引尚未刷新时，补一次扫描再查。
            RefreshCatalog();
            asset = Catalog.Find(assetName);
        }
        if (asset == null || !asset.IsTexture)
        {
            ShowToast("纹理资产不存在：" + assetName, 4f);
            return null;
        }
        // 预先加载一次，避免把明明无法解码的纹理绑成“节点创建成功但永远是空白”的假成功。
        if (GetService<IResourceManager>()?.Load<Microsoft.Xna.Framework.Graphics.Texture2D>(asset.Name) == null)
        {
            ShowToast("纹理加载失败：" + asset.Name, 4f);
            return null;
        }

        string baseName = Path.GetFileNameWithoutExtension(asset.DisplayName);
        if (string.IsNullOrWhiteSpace(baseName)) baseName = "Sprite";
        string nodeName = NextSpriteNodeName(Document.Root.Children, baseName);
        Guid createdGuid = Guid.NewGuid();
        int order = NodeOrdering.NextSiblingOrder(SiblingOrders(Document.Root.Children));

        PushStructuralCommand(new DocSnapshotCommand("拖入纹理创建 Sprite", Document, BindActiveSceneApply(), () =>
        {
            Document.Root.Children.Add(BuildSpriteNodeData(createdGuid, nodeName, asset.Name, worldPosition, order));
            SelectedNodeGuid = createdGuid;
        }));
        ReloadScene();
        return createdGuid;
    }

    /// <summary>
    /// 构造“纹理拖入创建”的根级 Sprite 节点文档数据（Transform 位置 + Sprite 纹理名 + 绘制顺序）。
    /// 不修改文档；创作动作与回归断言共用同一份构造逻辑。
    /// </summary>
    public static SceneNodeData BuildSpriteNodeData(Guid guid, string nodeName, string assetName,
        Vector3 worldPosition, int order)
    {
        string transformKey = SceneComponentRegistry.DefaultKey(typeof(Transform));
        string spriteKey = SceneComponentRegistry.DefaultKey(typeof(Sprite));
        var node = new SceneNodeData
        {
            Name = nodeName,
            Guid = guid,
        };
        var transform = new SceneComponentData { Type = transformKey };
        transform.Properties["Position"] = SceneAssetSerializer.ValueToJson(worldPosition, typeof(Vector3));
        node.Components.Add(transform);

        var sprite = new SceneComponentData { Type = spriteKey };
        sprite.Properties["TextureName"] = SceneAssetSerializer.ValueToJson(assetName, typeof(string));
        WriteOrderProperty(sprite, order);
        node.Components.Add(sprite);
        return node;
    }

    /// <summary>根节点下生成不重复的 Sprite 节点名（名称来自纹理名，冲突时追加序号）。</summary>
    public static string NextSpriteNodeName(IReadOnlyList<SceneNodeData> siblings, string baseName)
    {
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (SceneNodeData sibling in siblings)
        {
            if (!string.IsNullOrEmpty(sibling.Name)) used.Add(sibling.Name);
        }
        if (!used.Contains(baseName)) return baseName;
        for (int i = 2; i < 10000; i++)
        {
            string candidate = baseName + " " + i;
            if (!used.Contains(candidate)) return candidate;
        }
        return baseName;
    }
}
