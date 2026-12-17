using System.Globalization;
using StoneEngine.Tilemap;

namespace StoneEngine.TilemapEditor.Models;

/// <summary>
///  可编辑图层。镜像 <c>StoneEngine.Tilemap.XmlParsing.LayerXml</c> 的可序列化字段，
///  另含 UI 运行期状态：<see cref="Visible"/> / <see cref="Locked"/> / <see cref="Grid"/>。
/// </summary>
public sealed class EditorLayer
{
    /// <summary>图层名（默认 "Tile Layer1"）。</summary>
    public string Name { get; set; } = "Tile Layer1";

    /// <summary>渲染深度（小=底，大=上）。导出时按升序排列。图层顺序变化后由 RenumberDepth() 统一重设为 0..N。</summary>
    public int Depth { get; set; } = 0;

    /// <summary>
    /// 图层中心偏移 "(x,y)" 字符串（世界坐标像素，浮点）。
    /// <para>语义：图层有效矩形边界（Width×GridWidth, Height×GridHeight）中心相对世界原点 (0,0) 的偏移。
    /// 引擎渲染时图层中心默认对齐世界原点（屏幕中心），此值在其上额外平移；默认 "(0,0)" = 居中。</para>
    /// </summary>
    public string Origin { get; set; } = "(0,0)";

    /// <summary>
    /// 图层中心偏移单位：
    ///  · <see cref="TileLayerOffsetUnit.Pixels"/>（默认）：<see cref="OffsetX"/>/<see cref="OffsetY"/> 即世界坐标像素偏移；
    ///  · <see cref="TileLayerOffsetUnit.Tile"/>：偏移以"当前图层瓦片单格大小"为单位的倍数，
    ///    实际像素 = (OffsetX × <see cref="GridWidth"/>, OffsetY × <see cref="GridHeight"/>)。
    /// 注意：<see cref="Origin"/> 字符串始终保存"解析后的像素偏移"（与引擎契约一致），本属性只决定 UI 输入/展示的单位。
    /// </summary>
    public TileLayerOffsetUnit OffsetUnit { get; set; } = TileLayerOffsetUnit.Pixels;

    /// <summary>
    /// 图层中心偏移 X（按 <see cref="OffsetUnit"/> 计：Pixels 模式=世界坐标像素；Tile 模式=瓦片单格宽度 GridWidth 的倍数）。
    /// <para>读写与 <see cref="Origin"/> 字符串同步：setter 会把"当前单位下的值"换算成解析像素写回 <see cref="Origin"/>；
    /// getter 从 <see cref="Origin"/>（像素）反算回当前单位下的值。默认 0 = 居中。</para>
    /// </summary>
    public float OffsetX
    {
        get => OffsetUnit == TileLayerOffsetUnit.Tile
            ? (GridWidth != 0 ? ParseOffset().X / GridWidth : 0f)
            : ParseOffset().X;
        set => Origin = FormatOffset(
            OffsetUnit == TileLayerOffsetUnit.Tile ? value * GridWidth : value,
            ParseOffset().Y);
    }

    /// <summary>
    /// 图层中心偏移 Y（按 <see cref="OffsetUnit"/> 计：Pixels 模式=世界坐标像素；Tile 模式=瓦片单格高度 GridHeight 的倍数）。
    /// 语义见 <see cref="OffsetX"/>。世界坐标系 Y 轴向下，正值表示向下偏移。
    /// </summary>
    public float OffsetY
    {
        get => OffsetUnit == TileLayerOffsetUnit.Tile
            ? (GridHeight != 0 ? ParseOffset().Y / GridHeight : 0f)
            : ParseOffset().Y;
        set => Origin = FormatOffset(
            ParseOffset().X,
            OffsetUnit == TileLayerOffsetUnit.Tile ? value * GridHeight : value);
    }

    /// <summary>解析后的实际像素偏移 X（= <see cref="Origin"/> 的 X 分量，已含单位换算）。供需要像素值的场景（如导出预览）使用。</summary>
    public float ResolvedOffsetX => ParseOffset().X;

    /// <summary>解析后的实际像素偏移 Y（= <see cref="Origin"/> 的 Y 分量，已含单位换算）。</summary>
    public float ResolvedOffsetY => ParseOffset().Y;

    /// <summary>解析 <see cref="Origin"/> 为 (X, Y) 浮点（已解析像素）；格式不符或缺失时回退 (0,0)。与引擎 XmlMapLoader.ParseOrigin 保持一致（InvariantCulture）。</summary>
    private (float X, float Y) ParseOffset()
    {
        if (string.IsNullOrWhiteSpace(Origin)) return (0f, 0f);
        string s = Origin.Trim();
        if (s.Length >= 2 && s.StartsWith("(") && s.EndsWith(")"))
        {
            var parts = s.Substring(1, s.Length - 2).Split(',');
            if (parts.Length == 2 &&
                float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float x) &&
                float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float y))
                return (x, y);
        }
        return (0f, 0f);
    }

    /// <summary>格式化为 "(x,y)"（InvariantCulture），与引擎解析约定一致。</summary>
    private static string FormatOffset(float x, float y)
    {
        var ci = CultureInfo.InvariantCulture;
        return "(" + x.ToString(ci) + "," + y.ToString(ci) + ")";
    }

    /// <summary>该层瓦片像素宽（导出到 layer.grid_width）。</summary>
    public int GridWidth { get; set; } = 16;

    /// <summary>该层瓦片像素高（导出到 layer.grid_height）。</summary>
    public int GridHeight { get; set; } = 16;

    /// <summary>该层瓦片集定义（Tileset 的 Tile 列表）。</summary>
    public List<EditorTile> Tiles { get; } = new();

    /// <summary>该层数据网格（-1 = 空瓦片）。</summary>
    public EditorTileGrid Grid { get; set; } = new(12, 12);

    /// <summary>是否可见（UI 用，点击眼睛图标切换；当前不写入 XML）。</summary>
    public bool Visible { get; set; } = true;

    /// <summary>是否锁定（锁定后画布禁止涂画该层；仅 UI 态不写入 XML）。</summary>
    public bool Locked { get; set; } = false;

    /// <summary>
    ///  图层掩码（位标志）：标识该层用途。五个主要掩码——Render（渲染）/ Collision（碰撞）/ Event（事件）/ Object（对象）/ Shadow（阴影遮挡）；
    ///  其余为自定义扩展位，由用户自由约定（如"不可通行的墙壁"）。Ground/Wall 等旧掩码语义重复，已移除。
    ///  默认 <see cref="TileLayerMask.Render"/>。序列化时写入 XML 独立的 <c>mask</c> 属性
    ///  （逗号分隔的名称，如 <c>mask="Collision,Event"</c>），与 <see cref="Tag"/> 互不影响；
    ///  引擎 <c>XmlMapLoader.ParseMask</c> 从 <c>mask</c> 属性读取。
    ///  含 Shadow 位的图层在运行时参与阴影遮挡（<c>TileMapRenderer.CastsShadow=true</c> 时烘焙进 OcclusionRT）。
    /// </summary>
    public TileLayerMask Mask { get; set; } = TileLayerMask.Render;

    /// <summary>用户自定义字符串标签（UserTag），原样写入 XML 独立的 <c>Tag</c> 属性，不参与掩码解析。可空/可空字符串。</summary>
    public string Tag { get; set; } = "";

    /// <summary>查找指定 id 的瓦片定义。</summary>
    public EditorTile? FindTile(int id) =>
        Tiles.FirstOrDefault(t => t.Id == id);

    /// <summary>下一个可用 id（= 最大 id + 1，或 1 当列表为空）。</summary>
    public int NextTileId() => Tiles.Count == 0 ? 1 : Tiles.Max(t => t.Id) + 1;

    /// <summary>掩码 → 逗号分隔的名称字符串（写 XML Tag 用；None → 空串，与引擎默认一致）。</summary>
    public static string MaskToTag(TileLayerMask mask)
    {
        if (mask == TileLayerMask.None) return "";
        var names = new List<string>();
        foreach (var flag in Enum.GetValues<TileLayerMask>())
        {
            if (flag == TileLayerMask.None) continue;
            if ((mask & flag) == flag) names.Add(flag.ToString());
        }
        return string.Join(",", names);
    }

    /// <summary>
    ///  Tag 字符串 → 掩码。与引擎 <c>XmlMapLoader.ParseMask</c> 语义一致：
    ///  逗号/分号/竖线分隔、大小写不敏感、按名称逐段 OR；空或全部无法识别 → <see cref="TileLayerMask.Render"/>。
    /// </summary>
    public static TileLayerMask ParseMask(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return TileLayerMask.Render;
        TileLayerMask result = TileLayerMask.None;
        foreach (var p in tag.Split(new[] { ',', ';', '|' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (Enum.TryParse<TileLayerMask>(p.Trim(), true, out var flag))
                result |= flag;
        }
        return result == TileLayerMask.None ? TileLayerMask.Render : result;
    }

}