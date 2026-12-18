using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Text.Json;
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
                // 逻辑尺寸保持原样，但贴图是 8 倍高分辨率；用 Absolute 尺寸锁住世界大小。
                sprite.Properties["SizeMode"] = SceneAssetSerializer.ValueToJson(
                    SpriteSizeMode.Absolute, typeof(SpriteSizeMode));
                sprite.Properties["SizeAbsolute"] = SceneAssetSerializer.ValueToJson(
                    new Size2(preset.Width, preset.Height), typeof(Size2?));
                // 几何图形放大需要平滑过滤；普通 Sprite 仍默认 Inherit（PointClamp 像素风）。
                sprite.Properties["TextureFilter"] = SceneAssetSerializer.ValueToJson(
                    SpriteTextureFilter.Linear, typeof(SpriteTextureFilter));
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

        bool created = false;
        string? fileError = EnsureGeometryShapeFile(preset, out created, out string? regeneratedPath);
        if (fileError != null)
        {
            error = fileError;
            DebugLog.Warn("[几何节点] " + error);
            return null;
        }
        if (created)
        {
            // 旧 1× 贴图被高分辨率版本替换：丢掉旧的 GPU/缓存条目，重绑时重新读盘。
            GetService<IResourceManager>()?.Invalidate(preset.AssetName);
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

    /// <summary>
    /// 确保形状 PNG 存在且不是旧的 1× 低分辨率版本（旧文件尺寸 == 逻辑尺寸时升级成 8×）。
    /// </summary>
    /// <param name="preset">几何预设。</param>
    /// <param name="generated">是否生成/重写文件。</param>
    /// <param name="path">最终文件路径。</param>
    /// <returns>错误文本；成功 null。</returns>
    private string? EnsureGeometryShapeFile(GeometryNodePreset preset, out bool generated, out string? path)
    {
        generated = false;
        path = null;
        if (Project == null) return "请先打开工程";

        path = Path.Combine(Project.ContentDir,
            preset.RelativePath.Replace('/', Path.DirectorySeparatorChar));
        bool exists = File.Exists(path);
        bool legacyLowRes = false;
        if (exists && (preset.TextureWidth != preset.Width || preset.TextureHeight != preset.Height))
        {
            try
            {
                using Image probe = Image.FromFile(path);
                legacyLowRes = probe.Width == preset.Width && probe.Height == preset.Height;
            }
            catch
            {
                legacyLowRes = false;
            }
        }
        if (exists && !legacyLowRes) return null;

        try
        {
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            GenerateGeometryShapePng(preset, path);
            generated = true;
            return null;
        }
        catch (Exception ex)
        {
            return $"生成几何图形素材失败：{preset.Label}（{ex.GetType().Name}: {ex.Message}）";
        }
    }

    /// <summary>
    /// 旧几何节点迁移（ReloadScene 在装配前调用）：
    /// 早期版本生成的是 1× 贴图 + Sprite 默认 SizeMode.None + 采样器默认 PointClamp，
    /// 放大后必然出现大块锯齿。这里把已存在的几何 Sprite 补成
    /// <c>TextureFilter=Linear</c> + <c>SizeMode=Absolute</c>（逻辑尺寸不变），
    /// 并把旧的 1× 形状 PNG 重生成成 8× 高分辨率版本；已有的显式设置不被覆盖。
    /// </summary>
    /// <returns>是否有场景文档被迁移（调用方会标脏）。</returns>
    private bool TryUpgradeLegacyGeometryNodes(SceneWorkspace ws)
    {
        if (ws?.Graph == null || Project == null) return false;
        string spriteKey = SceneComponentRegistry.DefaultKey(typeof(Sprite));
        bool anyDocChanged = false;
        bool foundGeometry = false;

        foreach (SceneGraphNode graphNode in ws.Graph.EnumeratePreOrder())
        {
            SceneDocument? doc = graphNode.Document;
            if (doc?.Root == null) continue;
            bool docChanged = false;
            var stack = new Stack<SceneNodeData>();
            stack.Push(doc.Root);
            while (stack.Count > 0)
            {
                SceneNodeData node = stack.Pop();
                foreach (SceneNodeData child in node.Children) stack.Push(child);
                foreach (SceneComponentData comp in node.Components)
                {
                    if (comp.Type != spriteKey) continue;
                    if (!comp.Properties.TryGetValue("TextureName", out JsonElement? texEl)
                        || texEl is not JsonElement tex
                        || tex.ValueKind != JsonValueKind.String) continue;
                    GeometryNodePreset? preset = GeometryNodePresets.FindByAssetName(tex.GetString());
                    if (preset == null) continue;

                    foundGeometry = true;
                    if (!comp.Properties.ContainsKey("TextureFilter"))
                    {
                        comp.Properties["TextureFilter"] = SceneAssetSerializer.ValueToJson(
                            SpriteTextureFilter.Linear, typeof(SpriteTextureFilter));
                        docChanged = true;
                    }

                    SpriteSizeMode mode = SpriteSizeMode.None;
                    if (comp.Properties.TryGetValue("SizeMode", out JsonElement? modeEl)
                        && modeEl is JsonElement modeValue)
                    {
                        if (modeValue.ValueKind == JsonValueKind.String
                            && Enum.TryParse(modeValue.GetString(), ignoreCase: true, out SpriteSizeMode parsed))
                            mode = parsed;
                        else if (modeValue.TryGetInt32(out int raw)) mode = (SpriteSizeMode)raw;
                    }
                    if (mode == SpriteSizeMode.None)
                    {
                        comp.Properties["SizeMode"] = SceneAssetSerializer.ValueToJson(
                            SpriteSizeMode.Absolute, typeof(SpriteSizeMode));
                        comp.Properties["SizeAbsolute"] = SceneAssetSerializer.ValueToJson(
                            new Size2(preset.Width, preset.Height), typeof(Size2?));
                        docChanged = true;
                    }
                }
            }

            if (docChanged)
            {
                ws.MarkDirty(graphNode);
                anyDocChanged = true;
            }
        }

        if (!foundGeometry) return anyDocChanged;

        // 有几何节点就检查一次旧 1× PNG：命中旧尺寸才重写（用户自定义尺寸的贴图不会被覆盖）。
        foreach (GeometryNodePreset preset in GeometryNodePresets.All)
        {
            try
            {
                string? fileError = EnsureGeometryShapeFile(preset, out bool generated, out _);
                if (generated)
                    GetService<IResourceManager>()?.Invalidate(preset.AssetName);
                else if (fileError != null)
                    DebugLog.Warn("[几何节点] 贴图升级失败：" + fileError);
            }
            catch (Exception ex)
            {
                DebugLog.Warn($"[几何节点] 贴图升级异常：{preset.Key} {ex.GetType().Name}: {ex.Message}");
            }
        }
        return anyDocChanged;
    }

    /// <summary>生成抗锯齿的白色形状 PNG（透明底）；尺寸与文件路径由预设决定。</summary>
    private static void GenerateGeometryShapePng(GeometryNodePreset preset, string path)
    {
        int w = preset.TextureWidth;
        int h = preset.TextureHeight;
        float scale = GeometryNodePreset.TextureScale;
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
                {
                    float pad = 1.5f * scale;
                    g.FillEllipse(brush, pad, pad, fw - pad * 2f, fh - pad * 2f);
                    break;
                }

                case GeometryNodePresetKind.Ellipse:
                {
                    float pad = 1.5f * scale;
                    g.FillEllipse(brush, pad, pad, fw - pad * 2f, fh - pad * 2f);
                    break;
                }

                case GeometryNodePresetKind.Triangle:
                {
                    float pad = 2f * scale;
                    g.FillPolygon(brush, new[]
                    {
                        new PointF(fw * 0.5f, pad),
                        new PointF(fw - pad, fh - pad),
                        new PointF(pad, fh - pad)
                    });
                    break;
                }

                case GeometryNodePresetKind.Rectangle:
                case GeometryNodePresetKind.Square:
                    g.FillRectangle(brush, 0f, 0f, fw, fh);
                    break;

                case GeometryNodePresetKind.RoundedRectangle:
                {
                    float r = MathF.Min(fw, fh) * 0.22f;
                    float d = r * 2f;
                    float inset = 1f * scale;
                    using var rounded = new GraphicsPath();
                    rounded.AddArc(inset, inset, d, d, 180f, 90f);
                    rounded.AddArc(fw - inset - d, inset, d, d, 270f, 90f);
                    rounded.AddArc(fw - inset - d, fh - inset - d, d, d, 0f, 90f);
                    rounded.AddArc(inset, fh - inset - d, d, d, 90f, 90f);
                    rounded.CloseFigure();
                    g.FillPath(brush, rounded);
                    break;
                }

                case GeometryNodePresetKind.Diamond:
                {
                    float pad = 2f * scale;
                    g.FillPolygon(brush, new[]
                    {
                        new PointF(fw * 0.5f, pad),
                        new PointF(fw - pad, fh * 0.5f),
                        new PointF(fw * 0.5f, fh - pad),
                        new PointF(pad, fh * 0.5f)
                    });
                    break;
                }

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
