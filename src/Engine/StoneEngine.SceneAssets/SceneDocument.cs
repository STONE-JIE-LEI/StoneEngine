using System;
using System.Collections.Generic;
using System.Text.Json;
using StoneEngine.Core;

namespace StoneEngine.SceneAssets
{
    /// <summary>
    /// 场景资产文档（.scene.json 的内存模型）。
    /// 声明式描述：场景元数据 + 单一根节点（Root），所有场景对象均为 Root 的子节点。
    /// 与 Save 模块的二进制 world.sav 完全解耦：本格式可手编、可 diff、编辑器与运行时共用。
    /// </summary>
    public sealed class SceneDocument
    {
        /// <summary>格式版本（编辑器/运行时按此做兼容迁移）。新建文档默认写当前版本。</summary>
        public int FormatVersion { get; set; } = SceneAssetSerializer.CurrentFormatVersion;

        /// <summary>场景名。</summary>
        public string Name { get; set; } = "Scene";

        /// <summary>场景身份（保留跨会话稳定；加载时写回给 Scene）。</summary>
        public Guid Guid { get; set; } = Guid.NewGuid();

        /// <summary>活动相机节点名（可选；未指定时引擎用默认相机规则）。</summary>
        public string? ActiveCamera { get; set; }

        /// <summary>清屏色（可选；不写为 null，运行场景链继承）。</summary>
        public string? ClearColor { get; set; }

        /// <summary>是否启用物理模拟（默认 true；装配 RigidBody2D 后立即参与求解，按场景需要可关闭）。</summary>
        public bool UsePhysics { get; set; } = true;

        /// <summary>
        /// <b>场景级时间流速</b>（默认 1.0）：装载时写入运行场景 <see cref="StoneEngine.Scene.TimeScale"/>，
        /// 影响整棵节点树的更新（1=正常，0.5=半速，0=暂停更新但<b>仍参与显示</b>）。
        /// <para>
        /// 场景级 + 可序列化，与「冻结」互补：冻结是运行期即时开关（不进档），本字段是"这场景天生该慢/该停"。
        /// 子场景各自独立生效（引擎 <c>Scene.Update</c> 按场景应用，不重复计算层级）。负值非法。
        /// </para>
        /// </summary>
        public float TimeScale { get; set; } = 1.0f;

        /// <summary>
        /// 子场景引用列表（可选；默认空 = 纯单场景文档，行为与旧版本完全一致）。
        /// <para>
        /// 每项引用另一个 <c>.scene.json</c> 文件，装载时**每个引用实例化一份独立 Scene**
        /// （引擎的 <c>Scene.AddSubScene</c> 要求一个场景只能有一个父场景，故同一文件被两处引用 = 两个实例）。
        /// </para>
        /// <para>
        /// 装配顺序 = 按 <see cref="SceneSubSceneRef.Order"/> 升序依次调用 <c>AddSubScene</c>；
        /// 父场景 <c>DoInitialize</c> 会自动级联初始化/加载全部子场景。
        /// </para>
        /// </summary>
        public List<SceneSubSceneRef> SubScenes { get; set; } = new();

        /// <summary>
        /// 场景根节点（只读容器）。所有场景对象均为 Root 的子节点。
        /// Root 本身不可删除、不可重命名、不可在层级树中编辑。
        /// </summary>
        public SceneNodeData Root { get; set; } = new() { Name = "Root" };

        /// <summary>
        /// 旧格式兼容字段：根节点列表。
        /// 反序列化时若存在 Nodes，将自动合并到 <see cref="Root"/>.Children，随后置空。
        /// 新文档不会写入此字段。
        /// </summary>
        [System.Text.Json.Serialization.JsonPropertyName("Nodes")]
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public List<SceneNodeData>? LegacyNodes { get; set; }

        /// <summary>
        /// 反序列化后调用：将旧格式 Nodes 列表迁移到 Root.Children。
        /// 由 SceneAssetSerializer 在 Load 后自动触发；手动构造文档无需调用。
        /// </summary>
        // ========== 关卡槽（外壳场景按需挂载一关；关卡候选在 .lvlset 资产里） ==========

        /// <summary>
        /// 本场景作为"外壳"时挂载的关卡目录资产名（相对 Content，含 <c>.lvlset</c>；null = 没有关卡槽）。
        /// <para>
        /// ★ 关卡<b>不是</b> <see cref="SubScenes"/>：子场景会在装配期全部实例化；关卡只挂载被选中的一关
        /// （运行期由 SceneDirector、编辑器由"预览关卡"驱动）。
        /// </para>
        /// </summary>
        public string? LevelSlotCatalog { get; set; }

        /// <summary>关卡槽默认关卡 Id（空 = 目录里的默认项）。</summary>
        public string? LevelSlotDefault { get; set; }


        public void MigrateLegacyNodes()
        {
            if (LegacyNodes == null || LegacyNodes.Count == 0) return;
            Root ??= new SceneNodeData { Name = "Root" };
            foreach (var node in LegacyNodes)
            {
                if (!Root.Children.Contains(node))
                    Root.Children.Add(node);
            }
            LegacyNodes = null;
        }
    }

    /// <summary>场景中的一个节点（递归：Children 为子树）。</summary>
    public sealed class SceneNodeData
    {
        /// <summary>节点名（层级树显示）。</summary>
        public string Name { get; set; } = "Node";

        /// <summary>
        /// <b>节点类型全名</b>（如 <c>StoneEngine.Tilemap.TileMap</c>）。
        /// <para>
        /// 空 / null = 普通 <see cref="StoneEngine.Nodes.Node"/>；非空时装载器按该类型用
        /// <c>Activator.CreateInstance(type, guid)</c> 创建实例 —— 与存档系统的"稳定身份重建"同一套约定
        /// （派生节点都提供 <c>(Guid)</c> 或无参构造）。
        /// </para>
        /// <para>可选字段：旧场景文件读入为 null，行为与之前完全一致（普通节点）。</para>
        /// </summary>
        public string? NodeType { get; set; }

        /// <summary>不可变身份 Guid（加载时 new Node(guid) 注入）。</summary>
        public Guid Guid { get; set; } = Guid.NewGuid();

        /// <summary>运行时数字 Id（调试/引用用，默认 0）。</summary>
        public long Id { get; set; } = 0;

        /// <summary>是否启用。</summary>
        public bool Enabled { get; set; } = true;

        /// <summary>是否只读（只读节点不可在编辑器中删除/修改子节点；普通节点固定为 false 且不可改）。</summary>
        public bool IsReadOnly { get; set; } = false;

        /// <summary>时间缩放模式。</summary>
        public TimeScaleMode TimeScaleMode { get; set; } = TimeScaleMode.Multiply;

        /// <summary>本地时间缩放系数（默认 1.0）。</summary>
        public float TimeScale { get; set; } = 1.0f;

        /// <summary>
        /// <b>节点自身</b>的 <c>[SceneProperty]</c> 属性（属性名 → JSON 值），与
        /// <see cref="SceneComponentData.Properties"/> <b>同构</b>。
        /// <para>
        /// 用途：节点类型自己声明的可检查属性 —— 例如 <c>TileMap.MapAssetName</c>（地图数据）。
        /// 「地图数据是 TileMap 的固有属性」，塞进 <c>TileMapRenderer</c> 会让节点语义跑到组件上；
        /// 走这条通路后，检查器以「节点属性」区块原样暴露，与组件属性共用同一套读写/撤销/落盘。
        /// </para>
        /// <para>普通 <see cref="StoneEngine.Nodes.Node"/> 没有任何 <c>[SceneProperty]</c> ⇒ 该字典恒为空。</para>
        /// </summary>
        public Dictionary<string, JsonElement?> Properties { get; set; } = new();

        /// <summary>组件列表（类型键 + 属性字典）。</summary>
        public List<SceneComponentData> Components { get; set; } = new();

        /// <summary>子节点。</summary>
        public List<SceneNodeData> Children { get; set; } = new();

        // ========== 模板实例标记（P1；全部可空/默认 false ⇒ 旧档解析后行为与今天完全一致） ==========

        /// <summary>
        /// 本节点所属的<b>模板资产名</b>（如 <c>Templates/Player</c>，无扩展名；null = 普通节点）。
        /// <para>模板实例的每个节点都带本字段；<b>只有实例根</b>落盘（详见 <see cref="IsTemplateRoot"/>）。</para>
        /// </summary>
        public string? TemplateAsset { get; set; }

        /// <summary>
        /// 本节点对应模板内的<b>节点 Id</b>（模板文件里该节点的 <see cref="Guid"/>）。
        /// <para>它是覆盖表与同步的唯一寻址依据 —— <b>不用路径下标</b>（模板增删节点后下标会错位）。</para>
        /// </summary>
        public Guid? TemplateNodeId { get; set; }

        /// <summary>本节点是否为模板实例的<b>根</b>（只有根持有覆盖表，也只有根需要落盘）。</summary>
        public bool IsTemplateRoot { get; set; }

        /// <summary>装载时看到的模板版本（陈旧提示用；不参与逻辑判断）。</summary>
        public int TemplateRevision { get; set; }

        /// <summary>
        /// 用户附件节点的<b>挂载点</b>（实例内某个模板节点的 <see cref="TemplateNodeId"/>；
        /// null = 挂在实例根下）。仅对 <see cref="TemplateAsset"/> 为 null 的节点有意义。
        /// </summary>
        public Guid? TemplateAttachTo { get; set; }

        /// <summary>实例根的<b>覆盖表</b>（属性/字段覆盖；只在实例根上有效）。</summary>
        public List<TemplatePropertyOverride>? TemplateOverrides { get; set; }

        // ========== 跨场景节点引用（只允许引用"直接父场景"的节点；不落盘为克隆内容） ==========

        /// <summary>
        /// 引用根：目标<b>父场景</b>里的节点 Guid（null = 普通节点）。
        /// <para>
        /// ★ 语义：这是<b>指针</b>，不是拷贝。装载时把父场景该节点（整棵子树）克隆进<b>本子场景</b>，
        /// 只在本子场景的 <c>Scene</c> 里跑初始化/更新/渲染/脚本；在子场景里对它的删除/销毁/子节点增删
        /// <b>只作用于本场景内的这份引用实例</b>，父场景与其它子场景完全不受影响。
        /// </para>
        /// <para>v1 只允许直接父场景 ⇒ 不需要场景路径字段（父场景由组合图的父子关系唯一确定）。</para>
        /// </summary>
        public Guid? ReferenceNodeGuid { get; set; }

        /// <summary>
        /// 克隆节点：来源（父场景内）节点 Guid。**只存在于内存展开态**，折叠时随克隆内容一起被剥掉。
        /// <para>用途：覆盖表寻址、折叠时区分"克隆体"与"用户临时子节点"。</para>
        /// </summary>
        public Guid? ReferenceSourceGuid { get; set; }

        /// <summary>用户临时子节点挂在目标子树里的哪个节点（null = 挂在引用根下；父场景节点 Guid）。</summary>
        public Guid? ReferenceAttachTo { get; set; }

        /// <summary>
        /// 用户加在引用节点下的「临时子节点」集合（<b>只属于子场景</b>；磁盘态存这里，展开时并入 Children）。
        /// <para>
        /// ★ 用 <see cref="ReferenceChildCollection"/>（<c>EngineCollection</c> 家族）而不是裸 List：
        /// 这些子节点在运行期的增删/销毁必须走同一套可订阅的集合流程，且与"目标自带子节点（克隆体）"
        /// 物理分离 —— 折叠时只搬走这一袋，克隆体整棵丢弃。
        /// </para>
        /// </summary>
        public ReferenceChildCollection? ReferenceChildren { get; set; }

        /// <summary>内存态：引用已展开（不落盘，幂等用）。</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public bool ReferenceExpanded { get; set; }

        /// <summary>内存态：本节点所属的"引用实例根"（父场景引用）/模板实例根统一指针，覆盖判断 O(1)。</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public SceneNodeData? ReferenceInstanceRoot { get; set; }

        /// <summary>
        /// 内存态标记：本实例已经展开过（<b>不落盘</b>）。
        /// <para>
        /// ★ 存在的理由：<see cref="SceneDocument"/> 在内存里<b>恒为展开态</b>，而磁盘上恒为折叠态。
        /// 展开后实例根仍带 <see cref="IsTemplateRoot"/> 标记，若再次 Inflate（同一份文档被重复装载/
        /// 测试代码手动调用）会二次展开并产生重复子树 —— 这个标记让 Inflate 幂等。
        /// </para>
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public bool TemplateExpanded { get; set; }

        /// <summary>
        /// 运行时快捷指针：本节点所属的<b>实例根</b>（仅模板派生节点非空；<b>不落盘</b>）。
        /// <para>
        /// ★ 存在的理由：检查器每帧要为每个属性判断"是否被覆盖"，若每次沿文档树反查实例根，
        /// 单帧成本是 O(属性数 × 节点数)。展开时一次性挂好指针，判断退化为 O(覆盖数)。
        /// 装载/展开一定会重建这棵树 ⇒ 指针不会失效。
        /// </para>
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public SceneNodeData? TemplateInstanceRoot { get; set; }
    }

    /// <summary>
    /// 一条模板覆盖：实例内某个节点（<see cref="NodeId"/>）的某宿主（组件/<c>$node</c>）的某属性/字段。
    /// <para>
    /// ★ <see cref="Value"/> 为 <c>null</c> 表示"显式清空该键"（回退默认值）——
    /// 因为记录本身存在，所以 null 不会被误读成"没有覆盖"。
    /// </para>
    /// </summary>
    public sealed class TemplatePropertyOverride
    {
        /// <summary>覆盖目标节点（模板内节点 Id）。</summary>
        public Guid NodeId { get; set; }

        /// <summary><c>property</c> = [SceneProperty] 属性；<c>field</c> = 节点自有字段（Name/Enabled/…）。</summary>
        public string Kind { get; set; } = TemplateOverrideKinds.Property;

        /// <summary>宿主组件类型键；节点自有字段用 <see cref="TemplateOverrideHosts.Node"/>。</summary>
        public string Host { get; set; } = string.Empty;

        /// <summary>属性/字段名。</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>覆盖值（JSON）；<c>null</c> = 清空该键。</summary>
        public System.Text.Json.JsonElement? Value { get; set; }
    }

    /// <summary>
    /// 「引用节点的临时子节点」集合：只保存用户在<b>子场景</b>里给父场景引用节点追加的子节点。
    /// <para>与目标子树（克隆体）分离，折叠时整袋搬走、克隆体丢弃，因此不会污染父场景。</para>
    /// </summary>
    public sealed class ReferenceChildCollection : StoneEngine.Core.EngineCollection<SceneNodeData>
    {
    }

    /// <summary>模板覆盖的种类常量。</summary>
    public static class TemplateOverrideKinds
    {
        /// <summary>[SceneProperty] 属性覆盖。</summary>
        public const string Property = "property";

        /// <summary>节点自有字段覆盖（Name / Enabled / TimeScale / TimeScaleMode）。</summary>
        public const string Field = "field";
    }

    /// <summary>模板覆盖的宿主常量。</summary>
    public static class TemplateOverrideHosts
    {
        /// <summary>节点自身（非组件）。</summary>
        public const string Node = "$node";
    }

    /// <summary>一个组件实例的持久化数据。</summary>
    public sealed class SceneComponentData
    {
        /// <summary>稳定类型键（如 "StoneEngine.Components.Transform" 或注册表自定义键）。</summary>
        public string Type { get; set; } = string.Empty;

        /// <summary>属性名 → JSON 值（[SceneProperty] 标注的白名单属性）。</summary>
        public Dictionary<string, JsonElement?> Properties { get; set; } = new();
    }

    /// <summary>
    /// 子场景引用：父场景文档通过它引用另一份 <c>.scene.json</c>。
    /// <para>
    /// <b>路径语义</b>：<see cref="Path"/> 为<b>相对引用方文档所在目录</b>的路径（可含 <c>..</c>），
    /// 由 <see cref="SceneDocumentGraphLoader"/> 在装载时解析为绝对路径。
    /// 存相对路径是为了让工程整体可迁移（换盘符/换目录后仍能打开）。
    /// </para>
    /// </summary>
    public sealed class SceneSubSceneRef
    {
        /// <summary>子场景文件路径（相对本引用方文档所在目录；支持 <c>/</c> 与 <c>\</c> 混写）。</summary>
        public string Path { get; set; } = string.Empty;

        /// <summary>显示名（编辑器场景树用；为空则回退被引用文档的 <see cref="SceneDocument.Name"/>）。</summary>
        public string? Name { get; set; }

        /// <summary>装配顺序（升序；决定 <c>AddSubScene</c> 的调用次序）。</summary>
        public int Order { get; set; }

        /// <summary>
        /// 是否参与装配（默认 true）。false 表示该子场景被禁用：编辑期不显示、不参与拾取，
        /// 运行期也不加载 —— 用于临时关掉某个图层（如 UI 子场景）而不删除引用。
        /// </summary>
        public bool Enabled { get; set; } = true;

        /// <summary>
        /// 是否允许本子场景声明主相机（默认 false）。
        /// <para>
        /// 为 false 时，其 <c>MainCameraNode</c> 上的相机不参与 <c>SceneManager</c> 的主相机选举
        /// （Tag 会被置为 <c>"SubSceneCamera"</c>、Priority 归零），避免多场景并存时多个
        /// 优先级 999 的相机竞争导致选举结果取决于节点遍历顺序。
        /// 根场景的 <c>MainCameraNode</c> 不受此限制。
        /// </para>
        /// </summary>
        public bool DeclaresMainCamera { get; set; }
    }
}