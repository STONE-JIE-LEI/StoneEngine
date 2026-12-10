using StoneEngine.Core;
using StoneEngine.Tilemap;
using StoneEngine.Tilemap.Setmx;
using StoneEngine.Tilemap.XmlParsing;
using StoneEngine.TilemapEditor.Models;
using System.Collections.Generic;

namespace StoneEngine.TilemapEditor.IO;

/// <summary>
///  导出 .setmx 运行时二进制格式。
///  <para>复用引擎 <c>XmlMapLoader.Construct</c> 完成 XML→TileMapData 转换，
///  再用 <c>SetmxWriter.Write</c> 写入 .setmx。这样 .setmx 内容与引擎从 .xml 加载的结果一致
///  （firstgid/PerTile/路径相对化逻辑统一）。</para>
///  <para>
///  ★ 注意：<c>SetmxWriter</c> 写的是 <b>v5 整图格式</b>，它<b>没有</b>「图层 ↔ 瓦片集」绑定字段。
///  <c>XmlMapLoader</c> 现在会逐层写上 <c>TileLayerData.TilesetName</c>（图层用哪个瓦片集），
///  但 v5 装不下 ⇒ 导出时会产生告警（<see cref="LastWarnings"/>）。绑定要落盘请用引擎编辑器
///  保存（它走 <c>SetmxChunkWriter</c> 的 v8 分块格式）。
///  </para>
/// </summary>
public static class SetmxExporter
{
    /// <summary>最近一次导出产生的告警（如"v5 承载不了图层绑定"）；无告警为空列表。</summary>
    public static IReadOnlyList<string> LastWarnings => _lastWarnings;
    private static readonly List<string> _lastWarnings = new();

    /// <summary>
    ///  将编辑器地图导出为 .setmx 文件。
    /// </summary>
    /// <param name="map">编辑器地图模型。</param>
    /// <param name="xmlPath">对应的 .xml 文件路径（用于解析 BaseDirectory 以相对化纹理路径）。</param>
    /// <param name="setmxPath">输出 .setmx 文件路径。</param>
    public static void Export(EditorTileMap map, string xmlPath, string setmxPath)
    {
        // 1. EditorTileMap → XML 字节
        byte[] xmlBytes = TileMapXmlSerializer.ToBytes(map);

        // 2. 构造 ResourceContext（BaseDirectory = .xml 所在目录）
        string? dir = Path.GetDirectoryName(xmlPath);
        var ctx = new ResourceContext
        {
            Uri = xmlPath,
            BaseDirectory = dir ?? "",
        };

        // 3. XmlMapLoader.Construct → TileMapData（复用引擎已测试的转换逻辑）
        var loader = new XmlMapLoader();
        TileMapData data = loader.Construct(xmlBytes, ctx);

        // 4. SetmxWriter.Write → .setmx（告警收集起来给调用方/日志，不静默吞）
        _lastWarnings.Clear();
        SetmxWriter.Write(data, setmxPath, _lastWarnings);
    }
}
