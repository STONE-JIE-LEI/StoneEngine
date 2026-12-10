using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace StoneEngine.Tilemap
{
    /// <summary>瓦片地图方向。首版仅实现 <see cref="Orthogonal"/>；其余为扩展位。</summary>
    public enum TileMapOrientation
    {
        /// <summary>正交（方格）方向。首版支持。</summary>
        Orthogonal,

        /// <summary>等距方向（扩展位，首版未实现渲染分支）。</summary>
        Isometric,

        /// <summary>交错方向（扩展位，首版未实现渲染分支）。</summary>
        Staggered
    }
    /// <summary>
    /// 瓦片图层掩码（位标志）。五个主要用途掩码，其余位作为自定义扩展位由用户自由定义。
    /// <para>主要掩码：<see cref="Render"/>（渲染）/ <see cref="Collision"/>（碰撞）/ <see cref="Event"/>（事件）/ <see cref="Object"/>（对象）/ <see cref="Shadow"/>（阴影遮挡）。</para>
    /// <para>Ground（地面）、Wall（墙壁）等旧掩码语义重复（皆为碰撞的细分），已移除；若需"可行走/不可通行"等区分，请用自定义位 <see cref="Custom1"/>~<see cref="Custom3"/> 自行约定。</para>
    /// <para>XML 中通过独立 <c>mask="Collision,Event"</c> 属性（逗号分隔的枚举名）设置，与 <c>Tag</c>（用户自定义字符串）互不干扰；.setmx 中以 int 存储。</para>
    /// <para>运行期可通过 <see cref="TileLayer.EnableMask"/> / <see cref="TileLayer.DisableMask"/> 动态增删生效掩码（见 <see cref="TileLayer.Mask"/>）。</para>
    /// </summary>
    [Flags]
    public enum TileLayerMask
    {
        /// <summary>无标志（默认值，纯渲染层）。</summary>
        None = 0,

        /// <summary>渲染层（参与画面绘制）。默认所有层都隐含此标志。</summary>
        Render = 1 << 0,

        /// <summary>碰撞层（参与碰撞检测）。</summary>
        Collision = 1 << 1,

        /// <summary>事件层（触发器/交互区域）。</summary>
        Event = 1 << 2,

        /// <summary>对象层（装饰/道具）。</summary>
        Object = 1 << 3,

        /// <summary>自定义扩展位 1（用户自由约定用途，如"不可通行的墙壁"）。</summary>
        Custom1 = 1 << 4,

        /// <summary>自定义扩展位 2（用户自由约定用途）。</summary>
        Custom2 = 1 << 5,

        /// <summary>自定义扩展位 3（用户自由约定用途）。</summary>
        Custom3 = 1 << 6,

        /// <summary>
        /// 阴影层（参与阴影遮挡烘焙）。
        /// 含此掩码的图层的非空瓦片会按"实心矩形"写入 OcclusionRT，
        /// 参与 <c>ILight2D.CastsShadow=true</c> 光源的动态阴影计算。
        /// 与 <see cref="Render"/> 相互独立：可做出"只挡光不显示"的隐形遮挡层。
        /// </summary>
        Shadow = 1 << 7,
    }

    /// <summary>
    /// 格式无关的瓦片地图数据模型（加载器产出，<see cref="TileMap"/> 组件消费）。
    /// 纯数据 POCO，无 GPU 资源引用，无逻辑。任何加载器（Tiled JSON / 自定义 JSON / 程序化构造）
    /// 只需产出此模型即可接入渲染管线——这是「为后续支持自定义 JSON 格式做铺垫」的关键解耦点。
    /// </summary>
    public sealed class TileMapData
    {
        /// <summary>地图宽（瓦片数）。</summary>
        public int Width { get; set; }

        /// <summary>地图高（瓦片数）。</summary>
        public int Height { get; set; }

        /// <summary>单瓦片像素宽。</summary>
        public int TileWidth { get; set; }

        /// <summary>单瓦片像素高。</summary>
        public int TileHeight { get; set; }

        /// <summary>地图方向。首版仅 <see cref="TileMapOrientation.Orthogonal"/>。</summary>
        public TileMapOrientation Orientation { get; set; } = TileMapOrientation.Orthogonal;

        /// <summary>地图包含的瓦片集数据（按 firstgid 升序）。</summary>
        public List<TilesetData> Tilesets { get; set; } = new();

        /// <summary>地图包含的瓦片图层数据（按渲染顺序：后者覆盖前者）。</summary>
        public List<TileLayerData> Layers { get; set; } = new();

        /// <summary>背景色（可选，Tiled 的 backgroundColor 字段；首版可不参与渲染）。</summary>
        public Color? BackgroundColor { get; set; }

        /// <summary>地图文件所在目录（用于解析 PerTileImageUris 中的相对路径；null 时回退到运行器目录）。</summary>
        public string? BaseDirectory { get; set; }

        /// <summary>
        /// 居中参考矩形（默认 <see cref="TileMapCenterReference.LayerGrid"/>）：
        /// 决定载入时各层对齐世界原点的矩形中心取「整块网格」还是「非空瓦片包围盒」。
        /// 配合 <see cref="CenterScope"/> 使用。
        /// </summary>
        public TileMapCenterReference CenterReference { get; set; } = TileMapCenterReference.LayerGrid;

        /// <summary>
        /// 居中作用范围（默认 <see cref="TileMapCenterScope.PerLayer"/>）：
        /// 决定各层「逐层独立居中」还是「共用整图中心统一居中」（层间相对位置保持）。
        /// 配合 <see cref="CenterReference"/> 使用。
        /// </summary>
        public TileMapCenterScope CenterScope { get; set; } = TileMapCenterScope.PerLayer;

        /// <summary>v6 分块格式的块边长（瓦片数；v5 整图加载时为 TileLayer 切片用默认值）。</summary>
        public int ChunkSize { get; set; } = 64;

        /// <summary>
        /// 【运行时派生，不参与序列化】v6 加载时记录的"每层每块在源文件中的字节偏移"。
        /// <para>外层 List 下标 = 图层索引；内层数组下标 = cy*chunkCols+cx；
        /// 值 = 该块 isEmpty 字节所在流位置，-1 = 空块（无数据段）。
        /// 供 ChunkManager 流式模式按偏移重新读取块数据；整图常驻模式用不到。</para>
        /// </summary>
        public List<long[]>? LayerChunkOffsets { get; set; }

        /// <summary>【运行时派生】v6 加载来源 URI（流式模式重新打开源文件用）。</summary>
        public string? SourceUri { get; set; }

        /// <summary>【运行时派生】v6 加载来源基目录。</summary>
        public string? SourceBaseDirectory { get; set; }
    }

    /// <summary>动画单帧：显示哪个 localId + 持续多久。</summary>
    public sealed class TileAnimationFrameData
    {
        /// <summary>该帧显示的瓦片在 tileset 内的局部 ID。</summary>
        public int LocalTileId { get; set; }

        /// <summary>该帧持续时间（毫秒）。</summary>
        public int DurationMs { get; set; }
    }

    /// <summary>瓦片动画：帧序列循环播放。</summary>
    public sealed class TileAnimationData
    {
        /// <summary>动画帧序列（按播放顺序）。</summary>
        public List<TileAnimationFrameData> Frames { get; set; } = new();

        /// <summary>所有帧的总时长（毫秒），用于取模循环。由加载器或 SetmxWriter 计算。</summary>
        public int TotalDurationMs { get; set; }
    }

    /// <summary>
    /// 瓦片集数据（对应 Tiled tileset 节点）。<see cref="FirstGid"/> 起该瓦片集的全局瓦片 ID。
    /// <para>两种模式：</para>
    /// <list type="number">
    /// <item>图集模式（Tiled 默认）：<see cref="ImageUri"/> 单图集 PNG，按 <c>localId = gid - FirstGid</c> 网格切片；</item>
    /// <item>Per-Tile 模式（编辑器 XML 适配）：<see cref="PerTileImageUris"/> 非空，每个 GID 独立 PNG 文件。</item>
    /// </list>
    /// </summary>
    public sealed class TilesetData
    {
        /// <summary>瓦片集名称。</summary>
        public string Name { get; set; } = "";

        /// <summary>该瓦片集的首个全局瓦片 ID（Tiled firstgid）。</summary>
        public int FirstGid { get; set; }

        /// <summary>单瓦片像素宽。</summary>
        public int TileWidth { get; set; }

        /// <summary>单瓦片像素高。</summary>
        public int TileHeight { get; set; }

        /// <summary>瓦片间像素间隔（Tiled spacing）。</summary>
        public int Spacing { get; set; }

        /// <summary>瓦片集外边距（Tiled margin）。</summary>
        public int Margin { get; set; }

        /// <summary>瓦片总数。</summary>
        public int TileCount { get; set; }

        /// <summary>每行列数（= imageWidth / (tileWidth + spacing)）。图集模式下用于源矩形切片。</summary>
        public int Columns { get; set; }

        /// <summary>图片资源标识（图集模式：Tiled image 相对路径，加载器解析为引擎 URI）。
        /// Per-Tile 模式下此字段保留为空或可选的"代表图"。</summary>
        public string ImageUri { get; set; } = "";

        /// <summary>图片像素宽（图集模式）。</summary>
        public int ImageWidth { get; set; }

        /// <summary>图片像素高（图集模式）。</summary>
        public int ImageHeight { get; set; }

        /// <summary>Per-Tile 模式：GID → 独立图片资源 Uri 字典。
        /// 非空即表示该瓦片集为"每瓦片独立 PNG"模式（典型如 StoneEngine.TilemapEditor 导出的 XML）。
        /// Key 为"局部瓦片 ID"，即 <c>gid - FirstGid</c>。</summary>
        public Dictionary<int, string>? PerTileImageUris { get; set; }

        /// <summary>瓦片动画：localTileId → 动画数据。null/空 = 无动画。</summary>
        public Dictionary<int, TileAnimationData>? Animations { get; set; }

        /// <summary>
        /// 瓦片碰撞剖面：localTileId → 碰撞形状/材质配置（斜坡/半砖/单边平台/自定义多边形）。
        /// null/空 = 全部瓦片使用默认实心盒。键为"局部瓦片 ID"，即 <c>gid - FirstGid</c>。
        /// </summary>
        public Dictionary<int, TileCollisionProfile>? TileCollisionProfiles { get; set; }
    }

    /// <summary>
    /// 图层中心偏移的单位模式。
    ///  · <see cref="Pixels"/>：偏移量以世界坐标像素计（OffsetX/OffsetY 直接是像素）。
    ///  · <see cref="Tile"/>：偏移量以"当前图层瓦片单格大小"的倍数计；
    ///    实际像素 = (OffsetX × 单层瓦片宽, OffsetY × 单层瓦片高)。
    /// 序列化到 .setmx（Layer 段一枚 int）与编辑器 XML 的 <c>offset_unit</c> 属性（默认 Pixels 以兼容旧文件）。
    /// </summary>
    public enum TileLayerOffsetUnit
    {
        /// <summary>像素（默认）。OffsetX/OffsetY 即世界坐标像素偏移。</summary>
        Pixels,

        /// <summary>瓦片倍数。OffsetX/OffsetY 为相对当前图层瓦片单格大小的倍数；实际像素 = 倍数 × 单格尺寸。</summary>
        Tile,
    }

    /// <summary>
    /// 图层居中时采用的「参考矩形」：决定对齐世界原点的那个矩形中心从哪来。
    /// </summary>
    public enum TileMapCenterReference
    {
        /// <summary>图层整块网格矩形（Width×TileWidth, Height×TileHeight）的中心。各层尺寸一致时即整图中心。</summary>
        LayerGrid,

        /// <summary>非空瓦片包围盒（仅含实际放置瓦片的最小矩形）的中心。「有效矩形边界」的另一种理解。</summary>
        NonEmptyBounds,
    }

    /// <summary>
    /// 图层居中的「作用范围」：决定各层是各自居中还是共用一个整图中心。
    /// </summary>
    public enum TileMapCenterScope
    {
        /// <summary>逐层独立：每层按自身参考矩形中心对齐世界原点（各层可能因此彼此错位，但各自居中）。</summary>
        PerLayer,

        /// <summary>整图统一：所有层共用整图参考矩形中心对齐世界原点（层间相对位置保持不变）。</summary>
        WholeMap,
    }

    /// <summary>
    /// 瓦片图层数据（对应 Tiled layer 节点）。
    /// <see cref="Data"/> 为 GID 行优先一维数组（0 = 空瓦片）。
    /// </summary>
    public sealed class TileLayerData
    {
        /// <summary>图层名称。</summary>
        public string Name { get; set; } = "";

        /// <summary>图层宽（瓦片数）。</summary>
        public int Width { get; set; }

        /// <summary>图层高（瓦片数）。</summary>
        public int Height { get; set; }

        /// <summary>GID 数组（行优先，0 = 空瓦片）。</summary>
        public int[] Data { get; set; } = Array.Empty<int>();

        /// <summary>
        /// 行优先 ushort GID 数组（0 = 空瓦片；v6 分块格式直填路径，语义同 <see cref="Data"/>）。
        /// <para>非 null 时分块模式的 <see cref="TileLayer"/> 优先用它切片装载，
        /// 省去 int 中转（千万级图层约省一半装载内存峰值）。加载后同样可通过
        /// <see cref="TileLayer.ReleaseSourceData"/> 置空释放。</para>
        /// </summary>
        public ushort[]? ChunkSource { get; set; }

        /// <summary>不透明度（0~1）。</summary>
        public float Opacity { get; set; } = 1f;

        /// <summary>是否可见。</summary>
        public bool Visible { get; set; } = true;

        /// <summary>
        /// 图层中心 X 偏移（浮点，世界坐标像素）。
        /// <para>语义统一为「图层自身有效矩形边界（Width×TileWidth, Height×TileHeight）的中心点，
        /// 相对世界原点 (0,0) 的 X 偏移量」。渲染时图层中心默认对齐世界原点（即屏幕中心，
        /// 引擎默认锚点 0.5,0.5 / 相机原点在屏幕中心），此值在该基础上额外平移。
        /// 默认 0 = 居中显示。</para>
        /// </summary>
        public float OffsetX { get; set; }

        /// <summary>
        /// 图层中心 Y 偏移（浮点，世界坐标像素）。
        /// <para>语义见 <see cref="OffsetX"/>。世界坐标系 Y 轴向下，正值表示向下偏移。</para>
        /// </summary>
        public float OffsetY { get; set; }

        /// <summary>
        /// 图层中心偏移的单位模式（Pixels=像素 / Tile=瓦片单格大小倍数）。
        /// <para>运行时渲染只认 <see cref="OffsetX"/>/<see cref="OffsetY"/>（已解析像素），本字段仅用于编辑源往返
        /// （.setmx 携带，使编辑器重新载入时能还原"倍数"输入模式，而非被当成大像素值）。默认 Pixels。</para>
        /// </summary>
        public TileLayerOffsetUnit OffsetUnit { get; set; } = TileLayerOffsetUnit.Pixels;

        /// <summary>该图层对应瓦片集的 firstgid（编辑器 XML 适配辅助字段；图集模式可留 0）。
        /// 渲染时通过此 GID 快速定位到对应 Tileset，避免跨层重复相同 ID 冲突。</summary>
        public int FirstGid { get; set; }

        /// <summary>
        /// <b>本图层使用的瓦片集名</b>（对应 <see cref="TilesetData.Name"/>）。
        /// <para>
        /// 空 = 老数据 / 未绑定 ⇒ 解析时回退到「全局 GID 查找」（<see cref="TileMap.FindTilesetForGid(int)"/>）。
        /// </para>
        /// <para>
        /// ★ 为什么用<b>名字</b>而不是索引：<see cref="TilesetData.Name"/> 已存在且已持久化；索引在瓦片集
        /// 重排/增删后会<b>静默错配</b>，而名字稳定、可读、用户可见可改。
        /// </para>
        /// <para>
        /// ★ 为什么需要它：多层各自的瓦片集可以有相同的 <see cref="TilesetData.FirstGid"/>
        /// （WinForms 编辑器导出的 XML 就是"每层一个瓦片集，firstgid = 该层最小 id"），
        /// 此时"GID → 瓦片集"是<b>多义</b>的 —— 只能由图层自己说了算。
        /// </para>
        /// </summary>
        public string TilesetName { get; set; } = string.Empty;

        /// <summary>图层掩码（位标志）：标识该层的用途（碰撞/地面/墙壁等）。</summary>
        public TileLayerMask Mask { get; set; } = TileLayerMask.Render;

        /// <summary>用户自定义标签字符串（原样保留 XML Tag 字段的原始值，用于游戏逻辑查询）。</summary>
        public string UserTag { get; set; } = "";

        /// <summary>
        /// 图层中心偏移向量（OffsetX, OffsetY）。
        /// <para>表示图层有效矩形边界中心相对世界原点 (0,0) 的偏移（世界坐标像素）。
        /// 渲染时图层中心默认对齐世界原点（屏幕中心），此向量在其上额外平移。</para>
        /// </summary>
        public Vector2 Offset { get { return new Vector2(OffsetX, OffsetY); } }
    }
}
