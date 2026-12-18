using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Editor.Commands;
using StoneEngine.Editor.Data;
using StoneEngine.Editor.Scenes;
using StoneEngine.Rendering.Sprites;
using StoneEngine.SceneAssets;
using XnaColor = Microsoft.Xna.Framework.Color;

namespace StoneEngine.Editor;

/// <summary>
/// 2D 几何节点预设：在场景文档里创建「普通 Node + 现有 Sprite」节点，
/// 纹理由编辑器按需生成到 <c>Content/EngineContent/Shapes/*.png</c>。
/// <para>
/// 不新增引擎节点/组件类型：形状是白色透明 PNG，由 Sprite.Color 着色，保存/重开/构建
/// 都走既有资产与 Sprite 管线；用户可以继续用 Sprite 检查器改颜色、缩放、旋转、排序。
/// </para>
/// </summary>
public sealed partial class EditorApp
{
    /// <summary>几何节点 Sprite 的默认着色（贴图为白色，便于直接改 Sprite.Color）。</summary>
    private static readonly XnaColor GeometryNodeDefaultColor = new(138, 198, 255, 255);

    /// <summary>
    /// 添加一个 2D 几何预设节点（加到 <paramref name="parentGuid"/> 下；null = 根节点）。
    /// </summary>
    /// <param name="parentGuid">父节点 Guid；null 表示挂到根节点。</param>
    /// <param name="kind">几何预设种类。</param>
    /// <param name="worldPosition">可选：视口右键落点的世界坐标；会换算为相对父节点的本地坐标。</param>
    public Guid? AddGeometryNode(Guid? parentGuid, GeometryNodePresetKind kind, Vector3? worldPosition = null)
    {
        if (Document == null || Project == null)
        {
            ShowToast("请先打开工程", 3f);
            return null;
        }
        if (IsPlaying || IsPlayBuilding)
        {
            ShowToast("运行中不能添加节点", 3f);
            return null;
        }

        GeometryNodePreset preset;
        try
        {
            preset = GeometryNodePresets.Get(kind);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }

        SceneNodeData? parentDoc = null;
        List<SceneNodeData> siblings;
        if (parentGuid is Guid pg)
        {
            parentDoc = FindDocNode(Document, pg);
            if (parentDoc == null)
            {
                ShowToast("父节点不存在", 3f);
                return null;
            }
            siblings = parentDoc.Children;
        }
        else
        {
            siblings = Document.Root.Children;
        }

        string? assetName = EnsureGeometryShapeAsset(preset, out string? assetError);
        if (assetName == null)
        {
            ShowToast(assetError ?? "生成几何图形素材失败", 4f);
            return null;
        }

        Vector3 localPosition = worldPosition ?? Vector3.Zero;
        if (worldPosition is Vector3 world && parentGuid is Guid liveParentGuid
            && FindLiveNode(liveParentGuid) is StoneEngine.Nodes.Node parentLive
            && parentLive.Transform != null)
        {
            localPosition = parentLive.Transform.WorldToLocal(new Vector3(world.X, world.Y, 0f));
        }

        string nodeName = NextSpriteNodeName(siblings, preset.Label);
        Guid createdGuid = Guid.NewGuid();
        int order = NodeOrdering.NextSiblingOrder(SiblingOrders(siblings));

        PushStructuralCommand(new DocSnapshotCommand("添加几何节点：" + preset.Label, Document, BindActiveSceneApply(), () =>
        {
            SceneNodeData node = BuildSpriteNodeData(createdGuid, nodeName, assetName, localPosition, order);
            string spriteKey = SceneComponentRegistry.DefaultKey(typeof(Sprite));
            SceneComponentData? sprite = node.Components.Find(c => c.Type == spriteKey);
            if (sprite != null)
            {
                sprite.Properties["Color"] = SceneAssetSerializer.ValueToJson(
                    GeometryNodeDefaultColor, typeof(XnaColor));
            }
            siblings.Add(node);
            SelectedNodeGuid = createdGuid;
        }));
        ReloadScene();
        return createdGuid;
    }

    /// <summary>
    /// 确保预设对应的白色形状 PNG 存在、已进入资源目录并且能被纹理加载器读取。
    /// 返回 Sprite.TextureName 要写入的资源键；失败返回 null 并填 <paramref name="error"/>。
    /// </summary>
    private string? EnsureGeometryShapeAsset(GeometryNodePreset preset, out string? error)
    {
        error = null;
        if (Project == null)
        {
            error = "请先打开工程";
            return null;
        }

        string path = Path.Combine(Project.ContentDir,
            preset.RelativePath.Replace('/', Path.DirectorySeparatorChar));
        bool created = false;
        if (!File.Exists(path))
        {
            try
            {
                string? dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                GenerateGeometryShapePng(preset, path);
                created = true;
            }
            catch (Exception ex)
            {
                error = $"生成几何图形素材失败：{preset.Label}（{ex.GetType().Name}: {ex.Message}）";
                DebugLog.Warn("[几何节点] " + error);
                return null;
            }
        }

        AssetCatalog.AssetEntry? asset = Catalog.Find(preset.AssetName);
        if (created || asset == null)
        {
            RefreshCatalog();
            asset = Catalog.Find(preset.AssetName);
        }
        if (asset == null || !asset.IsTexture)
        {
            error = $"几何图形素材未进入资源目录：{preset.AssetName}";
            DebugLog.Warn("[几何节点] " + error);
            return null;
        }

        // 与 CreateSpriteFromTexture 同一道保险：贴图无法解码就不创建“永远空白”的节点。
        if (GetService<IResourceManager>()?.Load<Texture2D>(asset.Name) == null)
        {
            error = "几何图形素材加载失败：" + asset.Name;
            DebugLog.Warn("[几何节点] " + error);
            return null;
        }
        return asset.Name;
    }

    /// <summary>生成抗锯齿的白色形状 PNG（透明底）；尺寸与文件路径由预设决定。</summary>
    private static void GenerateGeometryShapePng(GeometryNodePreset preset, string path)
    {
        int w = preset.Width;
        int h = preset.Height;
        using var bitmap = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(bitmap))
        {
            g.Clear(System.Drawing.Color.Transparent);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.CompositingQuality = CompositingQuality.HighQuality;
            using var brush = new SolidBrush(System.Drawing.Color.White);

            float fw = w;
            float fh = h;
            switch (preset.Kind)
            {
                case GeometryNodePresetKind.Circle:
                    g.FillEllipse(brush, 1.5f, 1.5f, fw - 3f, fh - 3f);
                    break;

                case GeometryNodePresetKind.Ellipse:
                    g.FillEllipse(brush, 1.5f, 1.5f, fw - 3f, fh - 3f);
                    break;

                case GeometryNodePresetKind.Triangle:
                    g.FillPolygon(brush, new[]
                    {
                        new PointF(fw * 0.5f, 2f),
                        new PointF(fw - 2f, fh - 2f),
                        new PointF(2f, fh - 2f)
                    });
                    break;

                case GeometryNodePresetKind.Rectangle:
                case GeometryNodePresetKind.Square:
                    g.FillRectangle(brush, 0f, 0f, fw, fh);
                    break;

                case GeometryNodePresetKind.RoundedRectangle:
                {
                    float r = MathF.Min(fw, fh) * 0.22f;
                    float d = r * 2f;
                    using var rounded = new GraphicsPath();
                    rounded.AddArc(1f, 1f, d, d, 180f, 90f);
                    rounded.AddArc(fw - 1f - d, 1f, d, d, 270f, 90f);
                    rounded.AddArc(fw - 1f - d, fh - 1f - d, d, d, 0f, 90f);
                    rounded.AddArc(1f, fh - 1f - d, d, d, 90f, 90f);
                    rounded.CloseFigure();
                    g.FillPath(brush, rounded);
                    break;
                }

                case GeometryNodePresetKind.Diamond:
                    g.FillPolygon(brush, new[]
                    {
                        new PointF(fw * 0.5f, 2f),
                        new PointF(fw - 2f, fh * 0.5f),
                        new PointF(fw * 0.5f, fh - 2f),
                        new PointF(2f, fh * 0.5f)
                    });
                    break;

                case GeometryNodePresetKind.Line:
                {
                    float r = fh * 0.5f;
                    using var line = new GraphicsPath();
                    line.AddArc(0f, 0f, fh, fh, 90f, 180f);
                    line.AddArc(fw - fh, 0f, fh, fh, -90f, 180f);
                    line.CloseFigure();
                    g.FillPath(brush, line);
                    break;
                }
            }
        }
        bitmap.Save(path, ImageFormat.Png);
    }
}
