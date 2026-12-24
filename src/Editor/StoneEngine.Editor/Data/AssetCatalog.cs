using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using StoneEngine.Core;

namespace StoneEngine.Editor.Data
{
    /// <summary>
    /// 资产目录（content pipeline 的编辑端）：扫描工程 Content 目录 → 建立
    /// 「名称（相对路径去扩展名）→ 绝对 URI」的资产索引，注册进 <see cref="IResourceManager"/>
    /// （Play 预览按名加载），并维护 <c>Content/assets.json</c> 清单（引擎启动可自动注册）。
    /// </summary>
    public sealed class AssetCatalog
    {
        /// <summary>资源种类（由扩展名分类）。</summary>
        /// <summary>
        /// 资产类别。<b>Sepa（图集切割数据）与 Animation（.anim 动画剪辑）刻意分离</b>：
        /// .sepa 不含动画时序、不可被 Animator 引用，混在同一类别会让检查器「剪辑」下拉
        /// 出现永远播不了的 .sepa 条目（曾踩）。
        /// </summary>
        public enum AssetKind { Texture, Audio, Video, TileMap, Json, Gui, CompositeControl, Font, Animation, Sepa, StateMachine, PostProcessEffect, Shader, Theme, CanvasShape, NodeTemplate, LevelCatalog, NavGrid, AIStateMachine, Skeleton, SkeletonAtlas, Other }

        /// <summary>单个资产条目。</summary>
        public sealed record AssetEntry(string RelativePath, string Name, string Uri, string Extension, AssetKind Kind)
        {
            /// <summary>是否为纹理类资产（png/jpg/jpeg）。</summary>
            public bool IsTexture => Kind == AssetKind.Texture;

            /// <summary>
            /// 检查器下拉<b>显示名</b>：文件名+扩展名（如 <c>msyh.ttf</c>、<c>sprite_tint.fx</c>），
            /// 不带子目录前缀 —— 资源树通常很浅，完整相对路径只会把下拉撑宽淹没有效信息。
            /// <para>
            /// ★ 仅供 UI 展示。<b>写回场景文档 / 资源管理器的存储值恒为 <see cref="Name"/></b>
            /// （相对路径去扩展名）：它是 IResourceManager 注册名、<see cref="Find"/> 查询键、
            /// 旧场景落盘格式，三者同源不可改，否则全部旧档资源引用失联。
            /// 不同子目录同名文件会显示重名（取舍：选中后写回的仍是各自完整 Name，绑定不会错）。
            /// </para>
            /// </summary>
            public string DisplayName => System.IO.Path.GetFileName(RelativePath);
        }

        private readonly List<AssetEntry> _assets = new();

        /// <summary>当前工程。</summary>
        public EditorProject? Project { get; private set; }

        /// <summary>全部资产（按名称排序）。</summary>
        public IReadOnlyList<AssetEntry> Assets => _assets;

        /// <summary>纹理类资产（供 Inspector 纹理下拉）。</summary>
        public IReadOnlyList<AssetEntry> Textures => _assets.Where(a => a.Kind == AssetKind.Texture).ToList();

        /// <summary>音频类资产（.wav/.ogg/.mp3，供音频属性下拉）。</summary>
        public IReadOnlyList<AssetEntry> AudioClips => _assets.Where(a => a.Kind == AssetKind.Audio).ToList();

        /// <summary>视频类资产（.mp4/.mov/.webm/.mkv/.avi 等，供 MediaPlayer 的视频下拉）。</summary>
        public IReadOnlyList<AssetEntry> Videos => _assets.Where(a => a.Kind == AssetKind.Video).ToList();

        /// <summary>瓦片地图资产（.setmx）。</summary>
        public IReadOnlyList<AssetEntry> TileMaps => _assets.Where(a => a.Kind == AssetKind.TileMap).ToList();

        /// <summary>JSON 数据资产（.json）。</summary>
        public IReadOnlyList<AssetEntry> JsonFiles => _assets.Where(a => a.Kind == AssetKind.Json).ToList();

        /// <summary>GUI 控件树资产（.gui；旧版 .gui.json 兼容归入）。</summary>
        public IReadOnlyList<AssetEntry> GuiFiles => _assets.Where(a => a.Kind == AssetKind.Gui).ToList();

        /// <summary>组合控件资产（.comc；可被 Composite 实例引用）。</summary>
        public IReadOnlyList<AssetEntry> CompositeControls => _assets.Where(a => a.Kind == AssetKind.CompositeControl).ToList();

        /// <summary>字体资产（.ttf/.otf）。</summary>
        public IReadOnlyList<AssetEntry> Fonts => _assets.Where(a => a.Kind == AssetKind.Font).ToList();

        /// <summary>动画剪辑资产（.anim）。</summary>
        public IReadOnlyList<AssetEntry> Animations => _assets.Where(a => a.Kind == AssetKind.Animation).ToList();

        /// <summary>动画状态机资产（.asm，JSON）。</summary>
        public IReadOnlyList<AssetEntry> StateMachines => _assets.Where(a => a.Kind == AssetKind.StateMachine).ToList();

        /// <summary>后处理效果定义（.ppef，JSON）。</summary>
        public IReadOnlyList<AssetEntry> PostProcessEffects => _assets.Where(a => a.Kind == AssetKind.PostProcessEffect).ToList();

        /// <summary>图集切割数据（.sepa）——供动画编辑面板「选择源图集」等使用；<b>不可被 Animator 引用</b>。</summary>
        public IReadOnlyList<AssetEntry> Sepas => _assets.Where(a => a.Kind == AssetKind.Sepa).ToList();

        /// <summary>
        /// 着色器资产（<c>Content/Shaders/**/*.fx</c> 的<b>源码</b>）。
        /// <para>
        /// 只登记 .fx（人是编辑源码的）；同目录编译产物 <c>.mgfxo</c> 由 ShaderLibrary 按名解析，
        /// 不进资源下拉 —— 否则列表里会出现两份同名条目（.fx 与 .mgfxo）。
        /// </para>
        /// </summary>
        public IReadOnlyList<AssetEntry> Shaders => _assets.Where(a => a.Kind == AssetKind.Shader).ToList();

        /// <summary>主题 XML 资产（.uith；GUI 资产级 theme 下拉用）。</summary>
        public IReadOnlyList<AssetEntry> Themes => _assets.Where(a => a.Kind == AssetKind.Theme).ToList();

        /// <summary>画布矢量内容资产（.cvsh；CanvasNode 的「矢量内容」下拉用）。</summary>
        public IReadOnlyList<AssetEntry> CanvasShapes => _assets.Where(a => a.Kind == AssetKind.CanvasShape).ToList();

        /// <summary>节点模板资产（.sntpl；场景节点可另存为模板并重复实例化）。</summary>
        public IReadOnlyList<AssetEntry> NodeTemplates => _assets.Where(a => a.Kind == AssetKind.NodeTemplate).ToList();

        /// <summary>关卡目录（.lvlset；外壳场景的关卡槽引用）。</summary>
        public IReadOnlyList<AssetEntry> LevelCatalogs => _assets.Where(a => a.Kind == AssetKind.LevelCatalog).ToList();

        /// <summary>AI 导航网格资产（.ainav；ChaseAgentComponent / AIPerceptionComponent / AI 工作台导航页使用）。</summary>
        public IReadOnlyList<AssetEntry> NavGrids => _assets.Where(a => a.Kind == AssetKind.NavGrid).ToList();

        /// <summary>AI 状态机资产（.aifsm；AIStateMachineComponent / AI 工作台状态机页使用）。</summary>
        public IReadOnlyList<AssetEntry> AIStateMachines => _assets.Where(a => a.Kind == AssetKind.AIStateMachine).ToList();

        /// <summary>2D 骨骼动画资产（.skel JSON v1 / 未来 .skelb；SkeletonRenderer.SkeletonAsset 下拉用）。</summary>
        public IReadOnlyList<AssetEntry> Skeletons => _assets.Where(a => a.Kind == AssetKind.Skeleton).ToList();

        /// <summary>骨骼图集资产（.skatlas；SkeletonData.AtlasName 按名引用，不直接作为场景属性下拉）。</summary>
        public IReadOnlyList<AssetEntry> SkeletonAtlases => _assets.Where(a => a.Kind == AssetKind.SkeletonAtlas).ToList();

        /// <summary>按名称查资产。</summary>
        public AssetEntry? Find(string name) => _assets.FirstOrDefault(a => a.Name == name);
        /// <summary>2026-12-21：按种类查找，避免 .skatlas/.skel/.png 同名时 Find 返回非纹理资产。</summary>
        public AssetEntry? Find(string name, AssetKind kind) => _assets.FirstOrDefault(a => a.Kind == kind && a.Name == name);

        /// <summary>按种类取资产（Inspector 资源下拉统一入口）。</summary>
        public IReadOnlyList<AssetEntry> AssetsOf(AssetKind kind) => kind switch
        {
            AssetKind.Texture => Textures,
            AssetKind.Audio => AudioClips,
            AssetKind.Video => Videos,
            AssetKind.TileMap => TileMaps,
            AssetKind.Json => JsonFiles,
            AssetKind.Gui => GuiFiles,
            AssetKind.CompositeControl => CompositeControls,
            AssetKind.Font => Fonts,
            AssetKind.Animation => Animations,
            AssetKind.StateMachine => StateMachines,
            AssetKind.PostProcessEffect => PostProcessEffects,
            AssetKind.Sepa => Sepas,
            AssetKind.Shader => Shaders,
            AssetKind.Theme => Themes,
            AssetKind.CanvasShape => CanvasShapes,
            AssetKind.NodeTemplate => NodeTemplates,
            AssetKind.LevelCatalog => LevelCatalogs,
            AssetKind.NavGrid => NavGrids,
            AssetKind.AIStateMachine => AIStateMachines,
            AssetKind.Skeleton => Skeletons,
            AssetKind.SkeletonAtlas => SkeletonAtlases,
            _ => _assets,
        };

        /// <summary>扩展名 → 资源种类（与清单 MapType 同一约定）。</summary>
        public static AssetKind ClassifyExtension(string ext) => AssetKindRegistry.Classify(ext);

        /// <summary>Stone 的 .skel 是 JSON（可有 BOM/空白）；Spine 二进制 .skel 是二进制头。用于把导入源从骨骼资产目录中排除。</summary>
        private static bool LooksLikeStoneSkeleton(string path)
        {
            try
            {
                using FileStream fs = File.OpenRead(path);
                int b;
                while ((b = fs.ReadByte()) >= 0)
                {
                    if (b == 0xEF || b == 0xBB || b == 0xBF) continue; // UTF-8 BOM（逐字节忽略）
                    if (b == ' ' || b == '\t' || b == '\r' || b == '\n') continue;
                    return b == '{';
                }
            }
            catch { /* 读失败不隐藏；让既有加载器给出错误 */ return true; }
            return false;
        }

        /// <summary>重新扫描工程 Content 建立索引。</summary>
        public void Load(EditorProject project)
        {
            Project = project ?? throw new ArgumentNullException(nameof(project));
            _assets.Clear();
            foreach (var rel in AssetImporter.ListAssets(project))
            {
                string ext = Path.GetExtension(rel).ToLowerInvariant();
                string name = rel[..^ext.Length].Replace('\\', '/');
                string abs = Path.Combine(project.ContentDir, rel.Replace('/', Path.DirectorySeparatorChar));
                AssetKind kind = ext == ".json" && rel.EndsWith(".gui.json", StringComparison.OrdinalIgnoreCase)
                    ? AssetKind.Gui
                    : ClassifyExtension(ext);
                // Spine 二进制 .skel 是导入源，不是 Stone 运行时资产：不登记为 SkeletonData（避免编辑器把它当坏骨骼显示/注册）。
                // 用「资产 → 导入 Spine 数据…」把它转成 Content/Skeletal 下的内部缓存即可。
                if (kind == AssetKind.Skeleton && ext == ".skel" && !LooksLikeStoneSkeleton(abs)) continue;
                _assets.Add(new AssetEntry(rel, name, abs, ext, kind));
            }
            _assets.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
        }

        /// <summary>把全部资产注册进资源管理器（幂等：同名覆盖注册）。未启用资源管理器时静默跳过。</summary>
        public void RegisterAll(IResourceManager? rm)
        {
            if (rm == null) return;
            foreach (var asset in _assets)
            {
                try
                {
                    // 类型由单一注册表给（与白名单/清单同源）
                    // ★ 编辑器本地目录允许绝对路径（工程可能在临时目录）；运行时清单仍走相对 URI 白名单。
                    if (rm is StoneEngine.Resources.ResourceManager concrete) concrete.AllowAbsoluteUris = true;
                    Type assetType = AssetKindRegistry.RuntimeType(asset.Kind);
                    rm.Register(asset.Name, asset.Uri, assetType);
                }
                catch { /* 同名/异常注册忽略，Load 时兜底 */ }
            }
        }

        /// <summary>写 Content/assets.json 清单（引擎启动可经 ResourceManager 自动注册）。</summary>
        public void WriteManifest()
        {
            if (Project == null) return;
            var entries = _assets.Select(a => new
            {
                name = a.Name,
                type = MapType(a.Kind),
                uri = a.RelativePath,
            });
            var doc = new { basePath = "", assets = entries };
            string json = JsonSerializer.Serialize(doc, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(Path.Combine(Project.ContentDir, "assets.json"), json);
        }

        private static string MapType(AssetKind kind) => AssetKindRegistry.ManifestType(kind);
    }
}
