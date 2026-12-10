using System.Collections.Generic;

namespace StoneEngine.Tilemap.Tiled
{
    /// <summary>
    /// Tiled 地图编辑器导出的 JSON（.tmj/.json）反序列化内部 DTO。
    /// 字段名匹配 Tiled JSON 导出格式（全小写）；仅本模块用，不公开。
    /// </summary>
    internal sealed class TiledMapJson
    {
        /// <summary>地图宽（瓦片数）。</summary>
        public int width { get; set; }

        /// <summary>地图高（瓦片数）。</summary>
        public int height { get; set; }

        /// <summary>单瓦片像素宽。</summary>
        public int tilewidth { get; set; }

        /// <summary>单瓦片像素高。</summary>
        public int tileheight { get; set; }

        /// <summary>方向（orthogonal/isometric/staggered）。</summary>
        public string orientation { get; set; } = "orthogonal";

        /// <summary>背景色（"#RRGGBB"，可空）。</summary>
        public string? backgroundcolor { get; set; }

        /// <summary>瓦片集列表。</summary>
        public List<TiledTilesetJson> tilesets { get; set; } = new();

        /// <summary>图层列表。</summary>
        public List<TiledLayerJson> layers { get; set; } = new();
    }

    /// <summary>Tiled 瓦片集 JSON DTO。</summary>
    internal sealed class TiledTilesetJson
    {
        /// <summary>瓦片集名称。</summary>
        public string name { get; set; } = "";

        /// <summary>首个全局瓦片 ID。</summary>
        public int firstgid { get; set; }

        /// <summary>单瓦片像素宽。</summary>
        public int tilewidth { get; set; }

        /// <summary>单瓦片像素高。</summary>
        public int tileheight { get; set; }

        /// <summary>瓦片间像素间隔。</summary>
        public int spacing { get; set; }

        /// <summary>瓦片集外边距。</summary>
        public int margin { get; set; }

        /// <summary>瓦片总数。</summary>
        public int tilecount { get; set; }

        /// <summary>每行列数。</summary>
        public int columns { get; set; }

        /// <summary>Tiled 1.5+ 用 image 节点；旧格式用 image 字符串字段。</summary>
        public TiledImageJson? image { get; set; }

        /// <summary>图片像素宽（兼容旧格式 image 字符串时取此字段）。</summary>
        public int imagewidth { get; set; }

        /// <summary>图片像素高。</summary>
        public int imageheight { get; set; }

        /// <summary>
        /// 瓦片集内单瓦片节点（Tiled <c>tiles[]</c> 数组，属性/碰撞承载位；可空 = 无逐瓦片节点）。
        /// 引擎约定：由此解析瓦片碰撞剖面（collision/oneway/friction/restitution/poly 属性）。
        /// </summary>
        public List<TiledTileJson>? tiles { get; set; }
    }

    /// <summary>Tiled 瓦片集内单瓦片 JSON DTO（tiles[] 元素）。</summary>
    internal sealed class TiledTileJson
    {
        /// <summary>瓦片局部 ID（相对瓦片集，= gid - firstgid）。</summary>
        public int id { get; set; }

        /// <summary>自定义属性列表（可空 = 无属性）。</summary>
        public List<TiledTilePropertyJson>? properties { get; set; }
    }

    /// <summary>Tiled 属性键值 JSON DTO。value 按 Tiled 约定可为 bool/int/float/string，用 object 承载（实际为 JsonElement）。</summary>
    internal sealed class TiledTilePropertyJson
    {
        /// <summary>属性名。</summary>
        public string name { get; set; } = "";

        /// <summary>属性类型（string/int/float/bool，可空）。</summary>
        public string? type { get; set; }

        /// <summary>属性值（JsonElement 承载，类型由 ValueKind 判定）。</summary>
        public object? value { get; set; }
    }

    /// <summary>Tiled 瓦片集图片 JSON DTO。</summary>
    internal sealed class TiledImageJson
    {
        /// <summary>图片相对路径（相对 .tmj 所在目录）。</summary>
        public string source { get; set; } = "";

        /// <summary>图片像素宽。</summary>
        public int width { get; set; }

        /// <summary>图片像素高。</summary>
        public int height { get; set; }
    }

    /// <summary>Tiled 图层 JSON DTO。</summary>
    internal sealed class TiledLayerJson
    {
        /// <summary>图层名称。</summary>
        public string name { get; set; } = "";

        /// <summary>图层类型（tilelayer/objectgroup/imagelayer/group；首版仅取 tilelayer）。</summary>
        public string type { get; set; } = "tilelayer";

        /// <summary>图层宽（瓦片数）。</summary>
        public int width { get; set; }

        /// <summary>图层高（瓦片数）。</summary>
        public int height { get; set; }

        /// <summary>GID 数组（Tiled JSON 默认 int[]；base64 编码作为扩展位）。</summary>
        public List<int> data { get; set; } = new();

        /// <summary>不透明度（0~1）。</summary>
        public float opacity { get; set; } = 1f;

        /// <summary>是否可见。</summary>
        public bool visible { get; set; } = true;

        /// <summary>图层像素 X 偏移。</summary>
        public int offsetx { get; set; }

        /// <summary>图层像素 Y 偏移。</summary>
        public int offsety { get; set; }
    }
}
