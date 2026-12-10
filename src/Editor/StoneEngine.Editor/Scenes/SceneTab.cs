using System;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using StoneEngine.Editor.Commands;
using StoneEngine.SceneAssets;

namespace StoneEngine.Editor.Scenes
{
    /// <summary>标签种类（模板标签在 P2 接入；P0 只创建 Scene）。</summary>
    public enum TabKind
    {
        /// <summary>场景标签（.scene.json 工作区）。</summary>
        Scene,

        /// <summary>模板标签（.sntpl，P2）。</summary>
        Template,
    }

    /// <summary>标签装载状态。</summary>
    public enum TabLoadState
    {
        /// <summary>正常装载。</summary>
        Ok,

        /// <summary>文件不存在（入口标签的常见态：工程配置指向的文件还没建）。</summary>
        Missing,

        /// <summary>装载抛异常（解析失败/IO 错误）。</summary>
        Error,
    }

    /// <summary>
    /// 一个场景标签：<b>文档 + 撤销栈 + 视图状态</b>三层绑在一起。
    /// <para>
    /// ★ 分层理由：全局只有一个活场景（<see cref="StoneEngine.SceneManager.Change"/> 会销毁历史场景），
    /// 所以"标签"不是"多个场景同时在跑"，而是"同一时刻只有一个标签参与装配，其余标签只持有数据"。
    /// 视图状态必须跟着标签走 —— 否则切回去相机/选择全丢，标签就退化成"打开记录"。
    /// </para>
    /// </summary>
    public sealed class SceneTab
    {
        /// <summary>入口标签的固定 Id（全工程唯一，且不随文件名变化）。</summary>
        public const string EntryTabId = "entry";

        /// <summary>稳定 Id（ImGui 标签的 <c>###</c> 后缀；不随标题/路径变化）。</summary>
        public string Id { get; }

        /// <summary>标签种类。</summary>
        public TabKind Kind { get; }

        /// <summary>显示标题（如 <c>Main.scene</c>）。</summary>
        public string Title { get; internal set; }

        /// <summary>规范化绝对路径；null = 纯内存文档（未落盘）。</summary>
        public string? CanonicalPath { get; private set; }

        /// <summary>是否为入口标签（常驻、不可关闭、恒在首位）。</summary>
        public bool IsPinned { get; internal set; }

        /// <summary>本标签持有的场景工作区（文档 + 子场景图）。</summary>
        public SceneWorkspace? Workspace { get; internal set; }

        /// <summary>本标签独立的撤销/重做栈（切标签互不污染）。</summary>
        public CommandStack Commands { get; } = new();

        /// <summary>本标签的视图状态（相机/选择/活动子场景/编辑会话）。</summary>
        public TabViewState View { get; } = new();

        /// <summary>本标签当前选中的节点。</summary>
        public Guid? SelectedNodeGuid { get; internal set; }

        /// <summary>装载状态。</summary>
        public TabLoadState LoadState { get; internal set; } = TabLoadState.Ok;

        /// <summary>装载错误摘要（<see cref="LoadState"/> 非 Ok 时有值）。</summary>
        public string? LoadError { get; internal set; }

        /// <summary>该标签需要在下一次激活时重建（模板同步/外部改动用；P0 仅占位）。</summary>
        public bool NeedsReload { get; set; }

        /// <summary>
        /// 本标签是否为"<b>共享父标签工作区的子场景视图</b>"。
        /// <para>
        /// ★ 子场景标签<b>不是</b>另一份文档：<see cref="Workspace"/> 与父标签是<b>同一个实例</b>，
        /// 在任何一边改动都是改同一份数据；它没有自己的编辑器相机（活场景只有父组合那一棵）。
        /// </para>
        /// </summary>
        public bool IsSharedSubSceneTab { get; internal set; }

        /// <summary>本标签是否拥有自己的工作区（根场景标签/模板标签 = true；共享子场景视图 = false）。</summary>
        public bool OwnsWorkspace => !IsSharedSubSceneTab;

        /// <summary>
        /// 本标签各模板资产的"戳"（文件 mtime+size）。用于检测<b>编辑器外部</b>改了模板：
        /// 激活标签时比对，变化则标 <see cref="NeedsReload"/> 并从磁盘刷新。
        /// </summary>
        public Dictionary<string, long> TemplateStamps { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>本标签工作区里各 <c>.scene.json</c> 的"戳"（mtime ^ size），用于检测外部修改。</summary>
        public Dictionary<string, long> SceneFileStamps { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// 检测到"磁盘被外部修改，而本标签有未保存改动"。置位后保存全部会跳过本标签、单独保存会二次确认，
        /// 避免静默覆盖外部内容（覆盖是破坏性操作，必须显式）。
        /// </summary>
        public bool ExternalChangeDetected { get; set; }

        /// <summary>是否存在未保存改动。</summary>
        public bool IsDirty => Workspace?.HasUnsavedChanges ?? false;

        /// <summary>是否为纯内存文档（尚无磁盘路径）。</summary>
        public bool IsMemoryOnly => string.IsNullOrEmpty(CanonicalPath);

        /// <summary>构造标签。</summary>
        public SceneTab(string id, TabKind kind, string title, string? canonicalPath)
        {
            Id = string.IsNullOrEmpty(id) ? "tab:" + Guid.NewGuid().ToString("N") : id;
            Kind = kind;
            Title = string.IsNullOrEmpty(title) ? "Untitled.scene" : title;
            CanonicalPath = string.IsNullOrEmpty(canonicalPath) ? null : Path.GetFullPath(canonicalPath);
        }

        /// <summary>把标签重新绑定到新路径（另存为/入口改文件时用；Id 保持稳定）。</summary>
        public void RebindPath(string? path)
        {
            CanonicalPath = string.IsNullOrEmpty(path) ? null : Path.GetFullPath(path);
            Title = TitleFor(CanonicalPath);
        }

        /// <summary>按文件路径生成显示标题：<c>Main.scene.json → Main.scene</c>。</summary>
        public static string TitleFor(string? path)
        {
            if (string.IsNullOrEmpty(path)) return "Untitled.scene";
            string name = Path.GetFileName(path);
            if (name.EndsWith(".scene.json", StringComparison.OrdinalIgnoreCase))
                return name[..^".json".Length];
            return name;
        }

        /// <inheritdoc/>
        public override string ToString() => $"{(IsPinned ? "[入口]" : "")}{Title}";
    }

    /// <summary>
    /// 标签视图状态：切走时抓、切回时还原。
    /// <para>
    /// ★ 只装"跟人走"的东西（相机、选择、活动子场景、编辑会话）。
    /// 网格/叠加层/吸附等属于<b>工程偏好</b>，全局共享 —— 若装进标签，切一次标签就会看到
    /// 网格"莫名开关"，用户会以为是 bug。
    /// </para>
    /// </summary>
    public sealed class TabViewState
    {
        /// <summary>离开时的编辑器相机位置。</summary>
        public Vector2 CameraPosition { get; set; }

        /// <summary>离开时的编辑器相机缩放。</summary>
        public float CameraZoom { get; set; } = 1f;

        /// <summary>是否已抓到过相机（false = 用默认取景）。</summary>
        public bool HasCamera { get; set; }

        /// <summary>离开时活动的子场景面包屑（<see cref="SceneGraphNode.PathLabel"/>）。</summary>
        public string? ActiveScenePathLabel { get; set; }

        /// <summary>离开时的瓦片编辑节点（null = 未进入瓦片编辑）。</summary>
        public Guid? TileEditNodeGuid { get; set; }

        /// <summary>离开时的瓦片编辑活动层。</summary>
        public int TileEditActiveLayer { get; set; }
    }

    /// <summary>
    /// 拖拽负载的共享通道：ImGui 的 payload 只负责"拖拽会话"，真实路径走静态字段（零拷贝）。
    /// <para>照 <c>HierarchyPanel</c> 既有做法：payload 里那 4 字节无意义，只用来让 ImGui 认为"有负载"。</para>
    /// </summary>
    public static class SceneTabDragDrop
    {
        /// <summary>拖拽负载标识（场景文件 → 标签栏）。</summary>
        public const string PayloadId = "DSH_SCENE_TAB";

        /// <summary>拖拽中的场景文件绝对路径。</summary>
        public static string? PendingScenePath;

        /// <summary>payload 用的 4 字节缓冲（进程生命周期内不释放）。</summary>
        public static readonly nint PayloadBuffer =
            Marshal.AllocHGlobal(sizeof(int));

        /// <summary>设置拖拽源（在 <c>BeginDragDropSource</c> 里调用）。</summary>
        public static void SetSource(string path)
        {
            PendingScenePath = path;
            ImGuiNET.ImGui.SetDragDropPayload(PayloadId, PayloadBuffer, sizeof(int));
            ImGuiNET.ImGui.TextUnformatted("在标签页打开：" + Path.GetFileName(path));
        }

        /// <summary>清空拖拽源（鼠标松开后调用）。</summary>
        public static void Clear() => PendingScenePath = null;
    }
}
