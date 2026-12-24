using System;
using System.Collections.Generic;
using StoneEngine.Core;

namespace StoneEngine.Editor.Data
{
    /// <summary>
    /// <b>资源 → 编辑器编辑视图 的能力表与路由</b>：资源引用下拉框「编辑」按钮的<b>单一判据来源</b>。
    /// <para>
    /// 两条独立的判据，分开是为了"能编辑"与"本进程已接上打开动作"都能被诊断，而不是静默不显示按钮：
    /// </para>
    /// <list type="number">
    /// <item><description><b>能力</b>（<see cref="IsEditable"/>）：该资源种类在编辑器里<b>有可打开且能保存</b>的编辑视图。
    ///       纯数据 ⇒ 无窗口可验证。当前：<c>.anim</c>（动画剪辑）、<c>.asm</c>（动画状态机）。</description></item>
    /// <item><description><b>路由</b>（<see cref="IsRegistered"/> / <see cref="TryOpen"/>）：打开动作由 <c>EditorUi</c>
    ///       在构造时注入（面板实例都在 EditorUi 上）。未注册 ⇒ 按钮不显示并给出原因（自检/无头环境）。</description></item>
    /// </list>
    /// <para>
    /// <b>为什么按"能力表 + 路由"两层</b>：纹理 / 字体 / 音频 / TileMap / Shader 等只有<b>查看器</b>或只能靠
    /// 外部工具重编（<c>.fx</c> 走 <c>tools/recompile-shaders.sh</c>），不满足"编辑并保存"⇒ 天然不显示按钮；
    /// 而新增一种可编辑资源时只需在能力表加一行 + EditorUi 注册一次动作，<b>下拉框代码不用改</b>。
    /// </para>
    /// </summary>
    public static class AssetEditorRegistry
    {
        /// <summary>一种资源种类的路由（只存打开动作；名称/tooltip 由能力表统一提供）。</summary>
        private sealed class Route
        {
            public Action<string>? Open;
        }

        private static readonly Dictionary<AssetCatalog.AssetKind, Route> Routes = new();

        /// <summary>
        /// <b>能力表</b>：哪些资源种类"在编辑器内可编辑并保存"，以及它们的编辑视图名 / 按钮提示。
        /// 键 = 资产种类；值 = (编辑视图名, 按钮 tooltip 模板，{0} 会被替换成资源显示名)。
        /// <para><b>新增一种可编辑资源只需在这里加一行</b>（+ <see cref="Register"/> 一个打开动作），
        /// 下拉框与节点图的按钮逻辑不用改。</para>
        /// </summary>
        private static readonly Dictionary<AssetCatalog.AssetKind, (string Editor, string Tooltip)> Capabilities =
            new()
            {
                [AssetCatalog.AssetKind.Animation] = ("动画编辑面板",
                    "在动画编辑面板中编辑《{0}》（帧轨 / 时间轴 / 事件 / 属性轨道）"),
                [AssetCatalog.AssetKind.StateMachine] = ("状态机编辑器",
                    "在状态机编辑器中编辑《{0}》（状态 / 过渡 / 触发条件）"),
                [AssetCatalog.AssetKind.TileMap] = ("瓦片地图面板",
                    "在瓦片地图面板中编辑《{0}》（画笔/橡皮/矩形/直线/油漆桶 + 图层 + 撤销 + 写回 .setmx）"),
                [AssetCatalog.AssetKind.Sepa] = ("图集分割面板",
                    "在图集分割面板中编辑《{0}》（自动切帧 / 区域增删与调整 / 保存 .sepa）"),
                [AssetCatalog.AssetKind.Gui] = ("GUI 控件编辑器",
                    "进入界面编辑《{0}》（检查器界面资产/控件属性 + 控件树 + 视口控件编辑 + 保存 .gui）"),
                [AssetCatalog.AssetKind.CompositeControl] = ("组合控件编辑器",
                    "编辑组合控件《{0}》（根面板 + 已知控件组合，保存 .comc）"),
                [AssetCatalog.AssetKind.CanvasShape] = ("矢量画布编辑器",
                    "编辑矢量内容《{0}》（图元增删/拖拽/改色 + 图层 + 保存 .cvsh）"),
                [AssetCatalog.AssetKind.NavGrid] = ("AI 工作台 · 导航网格",
                    "在 AI 工作台中编辑《{0}》（导航网格绘制 / 从 TileMap 生成 / A* 路径测试 / 保存 .ainav）"),
                [AssetCatalog.AssetKind.AIStateMachine] = ("AI 工作台 · 状态机",
                    "在 AI 工作台中编辑《{0}》（状态 / 过渡 / 条件 / 参数测试 / 保存 .aifsm）"),
            };

        /// <summary>
        /// <b>只读能力表</b>（P4）：只有「查看/预览」而没有「编辑并保存」的资源种类。
        /// 与 <see cref="Capabilities"/> <b>严格分开</b>——只读预览绝不加入可编辑能力表，
        /// 因此 <see cref="IsEditable"/> / <see cref="ShouldShowEditButton"/> 对它们仍为 false（不会出现失实的「编辑」按钮）。
        /// 目前只有骨骼资产 <c>.skel/.skelb</c> → 只读骨骼预览（<c>SkeletonViewerPanel</c>；不保存关键帧）。
        /// </summary>
        private static readonly Dictionary<AssetCatalog.AssetKind, (string Viewer, string Tooltip)> ReadOnlyCapabilities =
            new()
            {
                [AssetCatalog.AssetKind.Skeleton] = ("骨骼预览（只读）",
                    "在只读骨骼预览中查看《{0}》（动画 / 皮肤 / 插槽 / 时间轴 / 事件标记 / 调试叠加；不保存关键帧）"),
            };

        private sealed class ReadOnlyRoute
        {
            public Action<string>? Open;
        }

        private static readonly Dictionary<AssetCatalog.AssetKind, ReadOnlyRoute> ReadOnlyRoutes = new();

        /// <summary>注入某资源种类的<b>只读查看</b>动作（由 <c>EditorUi</c> 构造时调用；重复注册以最后一次为准）。</summary>
        public static void RegisterReadOnly(AssetCatalog.AssetKind kind, Action<string> open)
        {
            if (open == null) throw new ArgumentNullException(nameof(open));
            ReadOnlyRoutes[kind] = new ReadOnlyRoute { Open = open };
        }

        /// <summary>该资源种类是否有只读查看器（≠ 可编辑）。</summary>
        public static bool IsReadOnly(AssetCatalog.AssetKind kind) => ReadOnlyCapabilities.ContainsKey(kind);

        /// <summary>本进程是否已注册该种类的只读打开动作。</summary>
        public static bool IsReadOnlyRegistered(AssetCatalog.AssetKind kind)
            => ReadOnlyRoutes.TryGetValue(kind, out var r) && r.Open != null;

        /// <summary>是否应显示只读「预览」按钮（= 有只读能力 ∧ 已注册只读路由）。</summary>
        public static bool ShouldShowViewButton(AssetCatalog.AssetKind kind)
            => IsReadOnly(kind) && IsReadOnlyRegistered(kind);

        /// <summary>打开某资源的只读查看器（不会调用编辑路由；不可编辑的资源种类在这里是合法入口）。</summary>
        public static bool TryOpenReadOnly(AssetCatalog.AssetKind kind, string uri, out string reason)
        {
            reason = string.Empty;
            if (string.IsNullOrEmpty(uri)) { reason = "资源路径为空"; return false; }
            if (!IsReadOnly(kind)) { reason = $"{kind} 没有只读查看器"; return false; }
            if (!ReadOnlyRoutes.TryGetValue(kind, out var route) || route.Open == null)
            {
                reason = $"{kind} 的只读查看器尚未在本进程注册";
                return false;
            }
            route.Open(uri);
            return true;
        }

        /// <summary>只读「预览」按钮 tooltip（{0} 已替换为资源显示名）。</summary>
        public static string ViewButtonTooltip(AssetCatalog.AssetKind kind, string? displayName)
        {
            if (!ReadOnlyCapabilities.TryGetValue(kind, out var cap)) return "该资源没有只读查看器";
            string name = string.IsNullOrEmpty(displayName) ? "该资源" : displayName;
            return string.IsNullOrEmpty(cap.Tooltip) ? $"在{cap.Viewer}中查看{name}" : cap.Tooltip.Replace("{0}", name);
        }

        /// <summary>只读查看的资源种类（诊断/自检用）。</summary>
        public static IEnumerable<AssetCatalog.AssetKind> ReadOnlyKinds => ReadOnlyCapabilities.Keys;

        /// <summary>注入某资源种类的打开动作（由 <c>EditorUi</c> 构造时调用；重复注册以最后一次为准）。</summary>
        /// <param name="kind">资源种类。</param>
        /// <param name="open">打开动作（参数 = 资产绝对路径）。</param>
        public static void Register(AssetCatalog.AssetKind kind, Action<string> open)
        {
            if (open == null) throw new ArgumentNullException(nameof(open));
            Routes[kind] = new Route { Open = open };
        }

        /// <summary>该资源种类是否有"可编辑并保存"的编辑视图（★ 按钮显示的第一判据）。</summary>
        /// <param name="kind">资源种类。</param>
        public static bool IsEditable(AssetCatalog.AssetKind kind) => Capabilities.ContainsKey(kind);

        /// <summary>本进程是否已注册该种类的打开动作（按钮显示的第二判据）。</summary>
        /// <param name="kind">资源种类。</param>
        public static bool IsRegistered(AssetCatalog.AssetKind kind)
            => Routes.TryGetValue(kind, out var r) && r.Open != null;

        /// <summary>是否应当在下拉框右侧显示「编辑」按钮（= 有能力表 ∧ 已注册路由）。</summary>
        /// <param name="kind">资源种类。</param>
        public static bool ShouldShowEditButton(AssetCatalog.AssetKind kind)
            => IsEditable(kind) && IsRegistered(kind);

        /// <summary>打开某资源的编辑视图。</summary>
        /// <param name="kind">资源种类。</param>
        /// <param name="uri">资产绝对路径。</param>
        /// <param name="reason">失败原因（成功时为空串）。</param>
        /// <returns>成功打开返回 true。</returns>
        public static bool TryOpen(AssetCatalog.AssetKind kind, string uri, out string reason)
        {
            reason = string.Empty;
            if (string.IsNullOrEmpty(uri)) { reason = "资源路径为空"; return false; }
            if (!IsEditable(kind)) { reason = $"{kind} 没有可编辑并保存的编辑器视图"; return false; }
            if (!Routes.TryGetValue(kind, out var route) || route.Open == null)
            {
                reason = $"{kind} 的编辑视图尚未在本进程注册";
                return false;
            }
            route.Open(uri);
            return true;
        }

        /// <summary>按钮 tooltip（{0} 已替换为资源显示名）。</summary>
        /// <param name="kind">资源种类。</param>
        /// <param name="displayName">资源显示名（文件名+扩展名）。</param>
        public static string EditButtonTooltip(AssetCatalog.AssetKind kind, string? displayName)
        {
            if (!Capabilities.TryGetValue(kind, out var cap)) return "该资源没有可编辑并保存的编辑器视图";
            string name = string.IsNullOrEmpty(displayName) ? "该资源" : displayName;
            return string.IsNullOrEmpty(cap.Tooltip) ? $"在{cap.Editor}中编辑{name}" : cap.Tooltip.Replace("{0}", name);
        }

        /// <summary>可编辑的资源种类（诊断/自检用）。</summary>
        public static IEnumerable<AssetCatalog.AssetKind> EditableKinds => Capabilities.Keys;

        /// <summary>
        /// <b>场景属性声明的资源类型 → 资产目录种类</b>（资源下拉框用它取候选与能力判据）。
        /// <c>Script</c>（运行时脚本类）不是磁盘资产 ⇒ 映射为 <see cref="AssetCatalog.AssetKind.Other"/>（无编辑视图）。
        /// </summary>
        /// <param name="assetType">属性声明的资源类型。</param>
        public static AssetCatalog.AssetKind ToAssetKind(ScenePropertyAssetType assetType) => assetType switch
        {
            ScenePropertyAssetType.Texture => AssetCatalog.AssetKind.Texture,
            ScenePropertyAssetType.Audio => AssetCatalog.AssetKind.Audio,
            ScenePropertyAssetType.Video => AssetCatalog.AssetKind.Video,
            ScenePropertyAssetType.TileMap => AssetCatalog.AssetKind.TileMap,
            ScenePropertyAssetType.Json => AssetCatalog.AssetKind.Json,
            ScenePropertyAssetType.Gui => AssetCatalog.AssetKind.Gui,
            ScenePropertyAssetType.Font => AssetCatalog.AssetKind.Font,
            ScenePropertyAssetType.Animation => AssetCatalog.AssetKind.Animation,
            ScenePropertyAssetType.Sepa => AssetCatalog.AssetKind.Sepa,
            ScenePropertyAssetType.StateMachine => AssetCatalog.AssetKind.StateMachine,
            ScenePropertyAssetType.Shader => AssetCatalog.AssetKind.Shader,
            ScenePropertyAssetType.CanvasShape => AssetCatalog.AssetKind.CanvasShape,
            ScenePropertyAssetType.NavGrid => AssetCatalog.AssetKind.NavGrid,
            ScenePropertyAssetType.AIStateMachine => AssetCatalog.AssetKind.AIStateMachine,
            // 骨骼资产：P0 只做资源下拉过滤；骨骼预览面板是 P4 的只读查看（不保存），
            // ★ 不加入上方 Capabilities（能力表语义 =「可编辑并保存」，加了会显示失实的「编辑」按钮）。
            ScenePropertyAssetType.Skeleton => AssetCatalog.AssetKind.Skeleton,
            _ => AssetCatalog.AssetKind.Other,
        };
    }
}
