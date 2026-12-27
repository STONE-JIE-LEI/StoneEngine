using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using StoneEngine.Core;
using StoneEngine.Runtime;

namespace StoneEngine.Editor.Data
{
    /// <summary>
    /// 编辑器工程（.smgproj）：工程名、Content 根、场景清单。纯 JSON，保存于 <see cref="RootPath"/>。
    /// 目录约定：<code>ProjectRoot/Content/…（资源）</code>、<code>ProjectRoot/Scenes/*.scene.json</code>。
    /// </summary>
    public sealed class EditorProject
    {
        /// <summary>文件扩展名。</summary>
        public const string FileExtension = ".smgproj";

        /// <summary>当前工程文件格式版本（v2：增加引擎功能模块接入配置；旧 v1 自动迁移）。</summary>
        public const int CurrentFormatVersion = 2;

        /// <summary>
        /// 工程文件格式版本。高于 <see cref="CurrentFormatVersion"/> 的文件由更新版本引擎写入，
        /// 当前引擎拒绝打开并提示升级，避免用旧版本静默丢字段。
        /// </summary>
        public int FormatVersion { get; set; } = CurrentFormatVersion;

        /// <summary>工程名（显示用）。</summary>
        public string Name { get; set; } = "NewProject";

        /// <summary>场景清单（相对 Scenes 目录的 *.scene.json 路径）。</summary>
        public List<string> Scenes { get; set; } = new();

        /// <summary>
        /// 启动场景（相对 <see cref="ScenesDir"/>，使用 <c>/</c> 分隔）。
        /// F5 独立运行时从这里开始；为空时回退 <see cref="Scenes"/> 第一项。
        /// </summary>
        public string EntryScene { get; set; } = string.Empty;

        /// <summary>独立运行窗口/虚拟分辨率设置（F5 写入 game.json）。</summary>
        public GameWindowSettings PlayWindow { get; set; } = new();

        /// <summary>
        /// 上次会话打开的场景标签（相对 <see cref="RootPath"/>，<c>/</c> 分隔；入口标签不在此列 ——
        /// 它恒由 <see cref="EntryScene"/> 推导）。打开工程时按此恢复，缺失文件跳过。
        /// </summary>
        public List<string> LastOpenSceneTabs { get; set; } = new();

        /// <summary>
        /// 工程级引擎运行配置（物理/音频/场景/粒子/输入/脚本等）。
        /// 仅在 F6 预览与 F5/Player 运行期应用，不修改编辑器编辑态。
        /// </summary>
        public EngineSettings EngineSettings { get; set; } = new();

        /// <summary>工程级后处理链配置（内置效果 + .ppef 自定义效果；F5 写入 game.json）。</summary>
        public PostProcessingSettings PostProcessing { get; set; } = new();

        /// <summary>
        /// 工程级渲染设置（色彩空间 / HDR / tonemap / 曝光；F5 写入 game.json）。
        /// 编辑器打开工程时应用；构建时以<b>当前运行时值</b>写入清单，保证"视口所见 = 构建产物"。
        /// </summary>
        public RenderingSettingsSnapshot Rendering { get; set; } = new();

        /// <summary>构建配置列表（M1）；旧工程加载时自动补一个 Default。</summary>
        public List<BuildProfile> BuildProfiles { get; set; } = new();

        /// <summary>当前构建配置名（BuildProfiles 内的 Name）。</summary>
        public string ActiveBuildProfileName { get; set; } = "Default";

        /// <summary>
        /// 引擎功能模块接入配置（ID 见 <see cref="StoneEngine.Core.EngineModuleCatalog"/>）。
        /// <para>
        /// <c>null</c> = 旧工程/未配置，兼容为启用全部模块；显式列表由新建向导或模块设置写入，
        /// 保存前自动补齐必要模块与依赖闭包。该配置是脚本 csproj 的 ProjectReference
        /// 与游戏构建输出的唯一事实来源。
        /// </para>
        /// </summary>
        public List<string>? EnabledModules { get; set; }

        /// <summary>把显式模块列表规范化为必要模块 + 依赖闭包；null（旧工程全量）保持 null。</summary>
        public void NormalizeEnabledModules()
        {
            if (EnabledModules == null) return;
            EnabledModules = EngineModuleCatalog.ResolveEnabled(EnabledModules).ToList();
        }

        /// <summary>有效启用模块 ID（旧工程 null = 全部模块）。</summary>
        public IReadOnlyList<string> GetEnabledModules()
            => EngineModuleCatalog.ResolveEnabled(EnabledModules);

        public bool IsModuleEnabled(string moduleId)
            => GetEnabledModules().Contains(moduleId, StringComparer.OrdinalIgnoreCase);

        /// <summary>取当前构建配置；缺失时创建并返回 Default。</summary>
        public BuildProfile GetActiveBuildProfile()
        {
            BuildProfiles ??= new List<BuildProfile>();
            var profile = BuildProfiles.FirstOrDefault(p =>
                string.Equals(p.Name, ActiveBuildProfileName, StringComparison.Ordinal));
            if (profile != null)
            {
                profile.Normalize();
                return profile;
            }

            if (BuildProfiles.Count == 0)
            {
                profile = new BuildProfile { Name = "Default" };
                BuildProfiles.Add(profile);
            }
            else
            {
                profile = BuildProfiles[0];
            }
            ActiveBuildProfileName = profile.Name;
            profile.Normalize();
            return profile;
        }

        /// <summary>打开/创建该工程时是否弹出欢迎面板（用户勾选「不再提示」后置 false）。</summary>
        public bool ShowWelcomeOnOpen { get; set; } = true;

        /// <summary>
        /// <b>图层配置统一表</b>（内置层覆盖 + 自定义层，按名称区分；
        /// 加载时内置层就地覆盖、未知名走 <c>RegisterCustom</c>）。这是新的唯一落盘入口。
        /// </summary>
        public List<LayerDefinition> LayerSettings { get; set; } = new();

        /// <summary>
        /// 【旧字段】仅用于读取旧工程做迁移（新写入一律走 <see cref="LayerSettings"/>）。
        /// 打开工程时若 <see cref="LayerSettings"/> 为空而本字段非空 ⇒ 以本字段为输入源。
        /// </summary>
        public List<LayerDefinition> CustomLayers { get; set; } = new();

        /// <summary>
        /// 用户自定义枚举预设（「自定义枚举」面板定义；键 = 枚举类型全名，值 = 该类型的预设列表）。
        /// 编辑器启动/打开工程时重放进 <c>ScenePropertyFlags</c> 注册表，检查器的枚举编辑器即可列出。
        /// </summary>
        public Dictionary<string, List<EnumOptionDefinition>> CustomEnumOptions { get; set; } = new();

        /// <summary>
        /// <b>瓦片地图自定义占位色板</b>：键 = 地图资产名（未绑定资产时为 <c>node:&lt;Guid&gt;</c>），
        /// 值 = RGB 打包色（<c>0xRRGGBB</c>）列表；索引 i 对应 <c>GID = 9 + i</c>。
        /// <para>
        /// 只存编辑器工程文件，<b>不写进 .setmx</b>：这样外部导入/WinForms 导出的资产字节布局完全不变。
        /// 打开同一工程时颜色按同一顺序恢复 ⇒ 已画在地图上的 GID 不会变色。
        /// </para>
        /// </summary>
        public Dictionary<string, List<uint>> CustomTilePalettes { get; set; } = new();

        // ========== 新建脚本模板（工程级；空/未启用 = 内置模板；随 .smgproj 保存） ==========

        /// <summary>行为脚本是否使用自定义模板（需同时存在合法 <see cref="CustomScriptTemplateBehaviour"/>）。</summary>
        public bool UseCustomScriptTemplateBehaviour { get; set; }

        /// <summary>行为脚本自定义模板源码（占位符：<c>{{ClassName}}</c> 必填、<c>{{Namespace}}</c>、<c>{{ProjectName}}</c>）。</summary>
        public string CustomScriptTemplateBehaviour { get; set; } = string.Empty;

        /// <summary>全局脚本是否使用自定义模板（需同时存在合法 <see cref="CustomScriptTemplateGlobal"/>）。</summary>
        public bool UseCustomScriptTemplateGlobal { get; set; }

        /// <summary>全局脚本自定义模板源码（占位符同上）。</summary>
        public string CustomScriptTemplateGlobal { get; set; } = string.Empty;

        // ========== 编辑器状态（保存工程时快照，打开工程时恢复界面布局） ==========

        /// <summary>层级面板可见。</summary>
        public bool ShowHierarchy { get; set; } = true;
        /// <summary>检查器面板可见。</summary>
        public bool ShowInspector { get; set; } = true;
        /// <summary>内容面板可见。</summary>
        public bool ShowContentView { get; set; }
        /// <summary>控制台面板可见。</summary>
        public bool ShowConsole { get; set; } = true;
        /// <summary>场景（组合场景管理）面板可见。</summary>
        public bool ShowScenePanel { get; set; } = true;
        /// <summary>项目文件面板可见。</summary>
        public bool ShowProjectBrowser { get; set; }
        /// <summary>存档测试面板可见。</summary>
        public bool ShowSavePanel { get; set; }
        /// <summary>后处理链面板可见。</summary>
        public bool ShowPostProcessing { get; set; }
        /// <summary>运行设置面板可见。</summary>
        public bool ShowProjectSettings { get; set; }
        /// <summary>引擎设置面板可见。</summary>
        public bool ShowEngineSettings { get; set; }
        /// <summary>主题编辑器面板可见。</summary>
        public bool ShowThemeEditor { get; set; }
        /// <summary>AI 工作台面板可见（导航网格 / 追击预览 / 状态机；随工程保存）。</summary>
        public bool ShowAIWorkbench { get; set; }
        /// <summary>图层管理面板可见。</summary>
        public bool ShowLayerManager { get; set; }
        /// <summary>自定义枚举面板可见。</summary>
        public bool ShowEnumOptions { get; set; }
        /// <summary>欢迎面板下次打开是否显示。</summary>
        public bool ShowWelcomeOnEditStart { get; set; } = true;
        /// <summary>视口背景网格是否显示（瓦片编辑模式下会自动隐藏）。</summary>
        public bool ShowGrid { get; set; } = true;
        /// <summary>
        /// 选择穿透：点击处命中多个节点时在鼠标旁列出全部候选节点（随工程保存）。
        /// 默认关；开启且仅命中一个节点时仍直接选中。
        /// </summary>
        public bool SelectionPenetrate { get; set; }
        /// <summary>
        /// 节点选择排序方向（随工程保存）：0 = 倒序（高层/高 Order 优先，默认），1 = 正序（低层/低 Order 优先）。
        /// 排序键 = 图层绘制顺序 → 对象 Order，与层级面板的父子/兄弟顺序无关。
        /// </summary>
        public int SelectionOrderDirection { get; set; }
        /// <summary>视口背景网格颜色（0xRRGGBB）。</summary>
        public uint GridColorRgb { get; set; } = 0xFFFFFF;
        /// <summary>瓦片编辑网格是否显示（与背景网格独立）。</summary>
        public bool ShowTileGrid { get; set; } = true;
        /// <summary>进入 GUI 编辑（选中 GUIDesktop）时自动关闭视口背景网格，默认开。</summary>
        public bool GuiHideGridOnGui { get; set; } = true;
        /// <summary>未选中/未编辑 GUIDesktop 时隐藏界面，默认开（F6 预览不受影响）。</summary>
        public bool GuiHideWhenNotSelected { get; set; } = true;
        /// <summary>GUI 编辑模式的控件列表（Toolbox）窗口是否打开（随工程保存）。</summary>
        public bool ShowGuiToolbox { get; set; } = true;
        /// <summary>内容面板列表/详情分栏比例。</summary>
        public float ContentSplitRatio { get; set; } = 0.58f;

        // ---------- 视口叠加层（编辑期显示，随工程保存以免每次重开工程都要重设） ----------

        /// <summary>碰撞体调试叠加。</summary>
        public bool ShowPhysicsDebug { get; set; }
        /// <summary>触发器范围叠加。</summary>
        public bool ShowTriggerOverlay { get; set; }
        /// <summary>光照范围叠加。</summary>
        public bool ShowLightOverlay { get; set; }
        /// <summary>粒子发射器边界叠加。</summary>
        public bool ShowParticleBounds { get; set; }
        /// <summary>非编辑相机视锥叠加。</summary>
        public bool ShowCameraFrustum { get; set; }
        /// <summary>视口预览（F6）运行时使用编辑器自由相机作为主相机（默认关闭 = 场景主相机）。</summary>
        public bool PlayUseEditorCamera { get; set; }
        /// <summary>音频监听器叠加。</summary>
        public bool ShowAudioListener { get; set; }
        /// <summary>画布边界/设计尺寸叠加。</summary>
        public bool ShowCanvasOverlay { get; set; } = true;
        /// <summary>画布图元轮廓（选中时）叠加。</summary>
        public bool ShowCanvasShapeOutlines { get; set; }
        /// <summary>AI 调试叠加（选中节点的追击/感知/状态机可视化；网格阻挡、路径、视锥、听觉圈、当前状态）。</summary>
        public bool ShowAIDebug { get; set; }
        /// <summary>骨骼调试叠加（P4；SkeletalDebugDraw；默认关）。</summary>
        public bool ShowSkeletonDebug { get; set; }
        /// <summary>骨骼调试叠加范围：true=全部已绑定骨架；false=仅选中节点（默认）。</summary>
        public bool ShowSkeletonDebugAll { get; set; }
        /// <summary>骨骼调试叠加图层位掩码（SkeletalDebugLayer；默认 All=127）。</summary>
        public int SkeletonDebugLayers { get; set; } = (int)StoneEngine.Skeletal.SkeletalDebugLayer.All;

        // ---------- GUI / 画布编辑偏好（吸附、设计框、轮廓） ----------

        /// <summary>GUI 编辑器显示设计框。</summary>
        public bool GuiShowDesignFrame { get; set; } = true;
        /// <summary>GUI 控件未选中也描边。</summary>
        public bool GuiShowControlOutlines { get; set; }
        /// <summary>GUI 拖动/缩放吸附网格。</summary>
        public bool GuiSnapEnabled { get; set; } = true;
        /// <summary>GUI 吸附步长（设计像素）。</summary>
        public int GuiSnapStep { get; set; } = 8;
        /// <summary>画布内容编辑吸附。</summary>
        public bool CanvasSnapEnabled { get; set; } = true;
        /// <summary>画布拖动时显示吸附锚点。</summary>
        public bool ShowCanvasSnapAnchors { get; set; } = true;
        /// <summary>画布网格吸附步长（0 = 只做对象对齐）。</summary>
        public float CanvasGridStep { get; set; }
        /// <summary>画布吸附阈值（屏幕像素）。</summary>
        public float CanvasSnapThresholdPx { get; set; } = 8f;

        /// <summary>
        /// <b>图层配置项</b>（内置层与自定义层通用）：名称 + 全部行为属性。
        /// 缺省值对齐引擎默认（旧工程缺字段时按默认值解析）。
        /// </summary>
        public sealed class LayerDefinition
        {
            public string Name { get; set; } = "";
            public int Order { get; set; }

            /// <summary>是否可见（会话视图开关；本字段落盘以便恢复用户配置）。</summary>
            public bool Visible { get; set; } = true;

            /// <summary>渲染处理模式（缺省 Single——旧工程无此字段时用默认值）。</summary>
            public StoneEngine.Rendering.RendererProcessMode ProcessMode { get; set; }
                = StoneEngine.Rendering.RendererProcessMode.Single;

            /// <summary>是否渲染到中间纹理（缺省 true）。</summary>
            public bool OutputToTexture { get; set; } = true;

            /// <summary>是否应用相机视图矩阵（缺省 true——旧工程无此字段时用默认值）。</summary>
            public bool ApplyCameraTransform { get; set; } = true;

            /// <summary>是否需要上一层输入（<b>预留属性</b>：当前引擎无消费者）。</summary>
            public bool NeedsInput { get; set; }

            /// <summary>
            /// 层内按世界 Y 排序（阶段 5；缺省 false = 保持原次序，旧工程无此字段即默认关闭）。
            /// 语义：层内显式 Order 优先，Order 相等时世界 Y 小的先画（靠上=远），Y 大的后画（靠下=近）。
            /// </summary>
            public bool YSortEnabled { get; set; }

            /// <summary>
            /// 视差系数 X（阶段 5-2；缺省 1 = 与相机同速）。0 = 钉在相机上，0.5 = 半速远景，&gt;1 = 近景。
            /// </summary>
            public float ParallaxX { get; set; } = 1f;

            /// <summary>视差系数 Y（同上；典型 2D 仅横向视差时保持 1）。</summary>
            public float ParallaxY { get; set; } = 1f;

            /// <summary>
            /// 白名单类型全名列表（<c>Type.FullName</c>）。
            /// <b>null = 该层未受类型过滤管理</b>（加载时保留引擎当前值，内置层即出厂白名单）；
            /// <b>空列表 = 显式清空</b>（⇒ 不过滤）。
            /// </summary>
            public List<string>? AllowedTypes { get; set; }

            /// <summary>排除列表类型全名列表（同 null 语义；与白名单互斥，加载时以白名单为准）。</summary>
            public List<string>? ExcludedTypes { get; set; }
        }

        /// <summary>
        /// 自定义枚举预设的持久化定义。
        /// <para>
        /// <see cref="Members"/> 存<b>成员名</b>而非位掩码：可读、可手编，且枚举值被重新定义后
        /// 仍能按名解析（解析不到的名字会被跳过并告警，不让整条预设失效）。
        /// </para>
        /// </summary>
        public sealed class EnumOptionDefinition
        {
            public string Name { get; set; } = "";
            public List<string> Members { get; set; } = new();
        }

        // ========== 内存态（不序列化） ==========

        /// <summary>
        /// 工程磁盘根目录（打开/新建时填充；不写盘）。
        /// 新布局：<c>Data/{Scenes,Content}</c>、<c>CSharpProject-NET8.0/{Scripts,*.csproj,*.slnx}</c>、
        /// <c>Builds/{Debug|Release}</c>；旧布局（Root/Scenes、Root/Content、Root/Scripts）只读兼容。
        /// </summary>
        [JsonIgnore]
        public string RootPath { get; set; } = "";

        /// <summary>NET 版本标识（与脚本工程的 TargetFramework 同步）。</summary>
        public const string TargetFrameworkVersion = "NET8.0";

        /// <summary>Data 目录。</summary>
        [JsonIgnore]
        public string DataDir => System.IO.Path.Combine(RootPath, "Data");

        /// <summary>Content 目录（Data/Content；旧工程回退 Root/Content）。</summary>
        [JsonIgnore]
        public string ContentDir
        {
            get
            {
                string modern = System.IO.Path.Combine(DataDir, "Content");
                string legacy = System.IO.Path.Combine(RootPath, "Content");
                return Directory.Exists(modern) || !Directory.Exists(legacy) ? modern : legacy;
            }
        }

        /// <summary>场景目录（Data/Scenes；旧工程回退 Root/Scenes）。</summary>
        [JsonIgnore]
        public string ScenesDir
        {
            get
            {
                string modern = System.IO.Path.Combine(DataDir, "Scenes");
                string legacy = System.IO.Path.Combine(RootPath, "Scenes");
                return Directory.Exists(modern) || !Directory.Exists(legacy) ? modern : legacy;
            }
        }

        /// <summary>C# 工程目录（CSharpProject-NET8.0）。</summary>
        [JsonIgnore]
        public string CSharpProjectDir
            => System.IO.Path.Combine(RootPath, "CSharpProject-" + TargetFrameworkVersion);

        /// <summary>脚本目录（始终为新布局 CSharpProject-NET8.0/Scripts）。</summary>
        [JsonIgnore]
        public string ScriptsDir => System.IO.Path.Combine(CSharpProjectDir, "Scripts");

        /// <summary>旧布局脚本目录（仅迁移用）。</summary>
        [JsonIgnore]
        public string LegacyScriptsDir => System.IO.Path.Combine(RootPath, "Scripts");

        /// <summary>脚本 csproj 路径。</summary>
        [JsonIgnore]
        public string ScriptProjectPath => System.IO.Path.Combine(CSharpProjectDir, Name + ".Scripts.csproj");

        /// <summary>脚本 .slnx 路径。</summary>
        [JsonIgnore]
        public string ScriptSolutionPath => System.IO.Path.Combine(CSharpProjectDir, Name + ".Scripts.slnx");

        /// <summary>
        /// 引擎内容默认根（<c>Content/EngineContent</c>）。
        /// <para>★ 只是给用户存放默认内容的约定目录，引擎/编辑器扫描仍递归遍历整个 Content，
        /// 不要求这些目录存在，也不把资产引用固定到这些路径。</para>
        /// </summary>
        [JsonIgnore]
        public string EngineContentDir => System.IO.Path.Combine(ContentDir, "EngineContent");

        /// <summary>引擎内容默认子目录（Saves/Presets/AnimationStateMachines/Animations/Setmxs/Atlas）。</summary>
        public static readonly string[] EngineContentFolders =
        {
            "Saves", "Presets", "AnimationStateMachines", "Animations", "Setmxs", "Atlas",
        };

        /// <summary>取某个默认引擎内容子目录（不检查存在；调用方可按需 CreateDirectory）。</summary>
        public string EngineContentFolder(string folder)
            => System.IO.Path.Combine(EngineContentDir, folder);

        /// <summary>创建默认的 <c>Content/EngineContent/…</c> 目录树（失败只记诊断，不影响工程打开）。</summary>
        public void EnsureEngineContentFolders()
        {
            if (string.IsNullOrWhiteSpace(RootPath)) return;
            try
            {
                Directory.CreateDirectory(EngineContentDir);
                foreach (string folder in EngineContentFolders)
                    Directory.CreateDirectory(EngineContentFolder(folder));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[EditorProject] 创建 EngineContent 默认目录失败：{ex.Message}");
            }
        }

        /// <summary>存档根（Content/Saves；旧工程回退 Root/Saves）。</summary>
        [JsonIgnore]
        public string SavesDir
        {
            get
            {
                string modern = System.IO.Path.Combine(ContentDir, "Saves");
                string legacy = System.IO.Path.Combine(RootPath, "Saves");
                return Directory.Exists(modern) || !Directory.Exists(legacy) ? modern : legacy;
            }
        }

        /// <summary>
        /// 把旧布局（Root/Content、Root/Scenes、Root/Scripts、Root/Saves）迁移到新布局。
        /// 只移动缺失的目标；目标已存在时保留两边，避免覆盖用户数据。
        /// </summary>
        public void MigrateLegacyLayout()
        {
            if (string.IsNullOrWhiteSpace(RootPath)) return;
            try
            {
                string data = DataDir;
                Directory.CreateDirectory(data);
                MoveDirectoryIfMissing(Path.Combine(RootPath, "Content"), Path.Combine(data, "Content"));
                MoveDirectoryIfMissing(Path.Combine(RootPath, "Scenes"), Path.Combine(data, "Scenes"));
                MoveDirectoryIfMissing(LegacyScriptsDir, ScriptsDir);
                string legacySaves = Path.Combine(RootPath, "Saves");
                MoveDirectoryIfMissing(legacySaves, Path.Combine(data, "Content", "Saves"));
                Directory.CreateDirectory(Path.Combine(data, "Content"));
                Directory.CreateDirectory(Path.Combine(data, "Scenes"));
                EnsureEngineContentFolders();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[EditorProject] 旧布局迁移失败：{ex.Message}");
            }
        }

        private static void MoveDirectoryIfMissing(string source, string destination)
        {
            if (!Directory.Exists(source) || Directory.Exists(destination)) return;
            string? parent = System.IO.Path.GetDirectoryName(destination);
            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
            Directory.Move(source, destination);
        }

        /// <summary>创建新工程骨架（Data/Scenes、Data/Content、CSharpProject-NET8.0/Scripts）。</summary>
        public static EditorProject Create(string rootPath, string name)
        {
            string dataDir = System.IO.Path.Combine(rootPath, "Data");
            Directory.CreateDirectory(System.IO.Path.Combine(dataDir, "Content"));
            Directory.CreateDirectory(System.IO.Path.Combine(dataDir, "Scenes"));
            Directory.CreateDirectory(System.IO.Path.Combine(rootPath,
                "CSharpProject-" + TargetFrameworkVersion, "Scripts"));
            string assets = System.IO.Path.Combine(dataDir, "Content", "assets.json");
            if (!File.Exists(assets))
            {
                // ★ 必须是合法 JSON：ResourceManager 启动时会直接反序列化它；
                //   旧占位里的 // 注释会让解析失败（被静默捕获 ⇒ 独立运行时所有资产都未注册）。
                File.WriteAllText(assets, "{\n  \"basePath\": \"\",\n  \"assets\": []\n}\n");
            }
            var project = new EditorProject { Name = name, RootPath = rootPath };
            project.EnsureEngineContentFolders();
            return project;
        }

        /// <summary>保存工程文件到 RootPath/&lt;Name&gt;.smgproj。</summary>
        /// <summary>
        /// <b>宿主写盘闸门</b>：为 <c>true</c> 时 <see cref="Save"/> 直接返回，不写 .smgproj。
        /// <para>编辑器视口预览（F6）期间打开，由宿主成对设置。放在这里是为了覆盖
        /// 所有 <c>Project.Save()</c> 直调点（图层/枚举/布局等设置面板会在改值当帧直接保存）。</para>
        /// </summary>
        public static bool WritesBlocked { get; set; }

        public void Save()
        {
            if (WritesBlocked)
            {
                DebugLog.Warn("[工程] 运行时预览中，已跳过工程写盘（改动仅存内存）。");
                return;
            }
            if (string.IsNullOrEmpty(RootPath)) throw new InvalidOperationException("[Editor] 工程未绑定磁盘根目录。");
            MigrateFormatVersion();
            Scenes ??= new List<string>();
            EntryScene ??= string.Empty;
            LastOpenSceneTabs ??= new List<string>();
            PlayWindow ??= new GameWindowSettings();
            PlayWindow.Normalize();
            EngineSettings ??= new EngineSettings();
            PostProcessing ??= new PostProcessingSettings();
            NormalizeEnabledModules();
            NormalizeBuildProfiles();
            CustomTilePalettes ??= new();
            CustomScriptTemplateBehaviour ??= string.Empty;
            CustomScriptTemplateGlobal ??= string.Empty;
            string path = System.IO.Path.Combine(RootPath, Name + FileExtension);
            File.WriteAllText(path, JsonSerializer.Serialize(this, Options));
        }

        /// <summary>从磁盘加载工程文件。</summary>
        public static EditorProject Load(string projFilePath)
        {
            var proj = JsonSerializer.Deserialize<EditorProject>(File.ReadAllText(projFilePath), Options)
                ?? throw new InvalidOperationException($"[Editor] 工程文件解析失败：{projFilePath}");
            proj.MigrateFormatVersion();
            proj.RootPath = System.IO.Path.GetDirectoryName(projFilePath) ?? "";
            proj.Scenes ??= new List<string>();
            proj.EntryScene ??= string.Empty;
            proj.PlayWindow ??= new GameWindowSettings();
            proj.PlayWindow.Normalize();
            proj.EngineSettings ??= new EngineSettings();
            proj.PostProcessing ??= new PostProcessingSettings();
            proj.NormalizeEnabledModules();
            proj.NormalizeBuildProfiles();
            proj.CustomTilePalettes ??= new();
            proj.LastOpenSceneTabs ??= new List<string>();
            proj.CustomScriptTemplateBehaviour ??= string.Empty;
            proj.CustomScriptTemplateGlobal ??= string.Empty;
            return proj;
        }

        /// <summary>
        /// 工程格式版本校验与迁移：旧文件归一化到当前版本，未来版本直接拒绝。
        /// 后续新增格式版本时，在这里按版本逐级迁移字段。
        /// </summary>
        private void MigrateFormatVersion()
        {
            if (FormatVersion <= 0) FormatVersion = CurrentFormatVersion;
            if (FormatVersion > CurrentFormatVersion)
            {
                throw new InvalidOperationException(
                    $"工程文件格式版本 v{FormatVersion} 高于当前支持 v{CurrentFormatVersion}，请升级引擎后再打开。");
            }
            if (FormatVersion < CurrentFormatVersion)
            {
                // v1 之前的无版本旧文件（仅补齐版本号）；未来 v1→v2 等迁移在此逐级执行。
                FormatVersion = CurrentFormatVersion;
            }
        }

        /// <summary>确保至少有一个 Default 配置且 Active 指向有效项。</summary>
        public void NormalizeBuildProfiles()
        {
            BuildProfiles ??= new List<BuildProfile>();
            foreach (var profile in BuildProfiles) profile?.Normalize();
            if (BuildProfiles.Count == 0)
                BuildProfiles.Add(new BuildProfile { Name = "Default" });
            if (BuildProfiles.All(p => !string.Equals(p.Name, ActiveBuildProfileName, StringComparison.Ordinal)))
                ActiveBuildProfileName = BuildProfiles[0].Name;
        }

        private static readonly JsonSerializerOptions Options = new()
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true,
        };
    }
}
