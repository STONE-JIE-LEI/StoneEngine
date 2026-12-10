using System.Drawing;
using System.Xml.Serialization;

namespace StoneEngine.TilemapEditor.Models;

/// <summary>
///  单个动画帧：显示哪个瓦片（通过帧瓦片 Id 引用同 Layer 的 Tile）+ 持续多久（毫秒）。
///  映射到引擎 TileAnimationFrameData{ LocalTileId, DurationMs }。
/// </summary>
public sealed class EditorTileAnimationFrame
{
    /// <summary>显示的目标瓦片 Id（同 Layer 内 <Tile id="...">）。</summary>
    [XmlAttribute("tileid")]
    public int TileId { get; set; }

    /// <summary>该帧持续毫秒数；至少 1ms 避免 TotalDuration 为 0 导致除零。</summary>
    [XmlAttribute("duration")]
    public int DurationMs { get; set; } = 200;
}

/// <summary>
///  瓦片动画：帧序列循环播放。仅放在作为"动画主控"的 EditorTile 上。
/// </summary>
public sealed class EditorTileAnimation
{
    /// <summary>帧序列（按播放顺序）。</summary>
    [XmlElement("Frame")]
    public List<EditorTileAnimationFrame> Frames { get; set; } = new();

    /// <summary>所有帧总时长毫秒（循环取模用）。</summary>
    [XmlIgnore]
    public int TotalDurationMs
    {
        get
        {
            int sum = 0;
            foreach (var f in Frames)
                sum += Math.Max(1, f.DurationMs);
            return sum;
        }
    }

    /// <summary>深拷贝（对话框取消回滚用）。</summary>
    public EditorTileAnimation Clone()
    {
        var c = new EditorTileAnimation();
        foreach (var f in Frames)
            c.Frames.Add(new EditorTileAnimationFrame { TileId = f.TileId, DurationMs = f.DurationMs });
        return c;
    }
}

/// <summary>
///  可编辑瓦片定义。镜像引擎 <c>StoneEngine.Tilemap.XmlParsing.TileXml</c> 字段
///  （id / name / tile_type / texture），另含运行期 <see cref="Thumbnail"/> 与可选 <see cref="Animation"/>。
/// </summary>
public sealed class EditorTile
{
    /// <summary>全局唯一瓦片 ID（Data 网格中引用）。</summary>
    public int Id { get; set; }

    /// <summary>瓦片名（通常 = 文件名去扩展名）。</summary>
    public string Name { get; set; } = "";

    /// <summary>瓦片类型：StaticTile 或 AnimatedTile（TileMapXmlSerializer 据 IsAnimated 自动赋值）。</summary>
    public string TileType { get; set; } = "StaticTile";

    /// <summary>纹理绝对路径（导出 XML 的 texture 属性）。</summary>
    public string TexturePath { get; set; } = "";

    /// <summary>是否为图集导入产生的动画瓦片（false=普通动画/静态；true=图集来源，UI 显示不同角标+来源路径）。</summary>
    [XmlAttribute("atlas")] public bool IsAtlasBased { get; set; }

    /// <summary>图集原始 PNG 绝对路径（保存 XML 时附带保存；reload 后可用于重新切割/调节参数）。</summary>
    [XmlAttribute("atlas_src")] public string? AtlasSourcePath { get; set; }

    /// <summary>导入图集时的单帧切割宽度（px），默认 16。</summary>
    [XmlAttribute("atlas_tile_w")] public int AtlasTileWidth { get; set; } = 16;

    /// <summary>导入图集时的单帧切割高度（px），默认 16。</summary>
    [XmlAttribute("atlas_tile_h")] public int AtlasTileHeight { get; set; } = 16;

    /// <summary>导入图集时的帧间间隔像素（默认 0 = 无间隔）。</summary>
    [XmlAttribute("atlas_spacing")] public int AtlasSpacing { get; set; } = 0;

    /// <summary>导入图集时默认每帧播放间隔 (ms)（后续可在动画编辑器逐帧修改）。</summary>
    [XmlAttribute("atlas_interval")] public int AtlasIntervalMs { get; set; } = 200;

    /// <summary>动画定义；null / Frames 空 = 静态瓦片。</summary>
    public EditorTileAnimation? Animation { get; set; }

    /// <summary>是否为动画主控瓦片（有 Animation 且 Frames 非空）。</summary>
    [XmlIgnore]
    public bool IsAnimated => Animation != null && Animation.Frames.Count > 0;

    /// <summary>
    ///  运行期缩略图（UI 渲染用）。不参与序列化。
    ///  <para>由 TileMapXmlSerializer.Load 或调色板导入时按 TexturePath 加载。</para>
    /// </summary>
    [XmlIgnore]
    public Bitmap? Thumbnail { get; set; }

    /// <summary>加载缩略图（若未加载且 TexturePath 存在）。</summary>
    public void EnsureThumbnailLoaded()
    {
        if (Thumbnail != null) return;
        if (string.IsNullOrEmpty(TexturePath) || !File.Exists(TexturePath)) return;
        try
        {
            using var fs = new FileStream(TexturePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            Thumbnail = new Bitmap(fs);
        }
        catch
        {
            // 加载失败留空，渲染时绘制占位方块
        }
    }

    /// <summary>释放缩略图资源。</summary>
    public void DisposeThumbnail()
    {
        Thumbnail?.Dispose();
        Thumbnail = null;
    }
}
