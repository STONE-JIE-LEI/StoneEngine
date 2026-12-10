using System;
using System.Collections.Generic;
using System.Linq;
using ImGuiNET;
using StoneEngine.Core;
using StoneEngine.Editor.Commands;
using StoneEngine.Physics;
using StoneEngine.Tilemap.Functional;

namespace StoneEngine.Editor.UI
{
    // ★ 别名必须放 namespace 声明内：外层 StoneEngine.ImGui 命名空间会遮蔽 ImGuiNET.ImGui 类型
    using ImGui = ImGuiNET.ImGui;
    // ★ 瓦片类型的短名别名：编辑器侧还有 StoneEngine.Editor.Tilemap 子命名空间，直接 using 两个命名空间有歧义风险
    using TileLayer = StoneEngine.Tilemap.TileLayer;
    using TileLayerMask = StoneEngine.Tilemap.TileLayerMask;
    using TileMap = StoneEngine.Tilemap.TileMap;

    /// <summary>
    /// <b>「生成碰撞体」对话框的编辑草稿</b>（瓦片地图版；纯数据，可被 ConsoleVerify 直接断言）。
    /// <para>字段 = <see cref="TileMapCollision2D"/> 上全部"影响产物"的可编辑项；默认值取自组件。</para>
    /// </summary>
    public sealed class TilemapColliderOptions
    {
        /// <summary>合并模式（见 <see cref="CollisionBodyMode"/>）。</summary>
        public CollisionBodyMode BodyMode { get; set; } = CollisionBodyMode.Union;

        /// <summary>Union 专用：是否丢弃边界环上的 180 度共线中间点。</summary>
        public bool MergeCollinearPoints { get; set; } = true;

        /// <summary>碰撞体所属碰撞层（物理分类；对话框不直接编辑，只原值回写保证撤销完整）。</summary>
        public CollisionCategory CollisionCategories { get; set; } = CollisionCategory.Ground;

        /// <summary>能与哪些物理分类发生碰撞。</summary>
        public CollisionCategory CollidesWith { get; set; } = CollisionCategory.All;

        /// <summary>摩擦系数（0..1）。</summary>
        public float Friction { get; set; } = 0.2f;

        /// <summary>弹性系数（0..1）。</summary>
        public float Restitution { get; set; }

        /// <summary>
        /// 没有任何图层带「碰撞」掩码时，是否退化为用带「渲染」掩码的图层生成碰撞体
        /// （对应 <see cref="TileMapCollision2D.FallbackToRenderLayers"/> 的实况值）。
        /// <para>★ 用户在本对话框里显式勾选过图层后会被置 false ⇒ 只有勾选的层产生碰撞。</para>
        /// </summary>
        public bool FallbackToRenderLayers { get; set; } = true;

        /// <summary>
        /// <b>参与碰撞的瓦片图层下标</b>（= <c>map.Layers</c> 里的位置）。
        /// <para>勾选 ⇒ 该层自动获得「碰撞」掩码；未勾选 ⇒ 清掉该层的「碰撞」掩码（其它位不动）。</para>
        /// </summary>
        public HashSet<int> CollisionLayers { get; } = new();

        /// <summary>
        /// 用户是否<b>显式改过</b>层勾选。
        /// <para>★ false ⇒ 本次写回<b>完全不碰</b>任何图层掩码（打开对话框只看不改不该改动地图数据）。</para>
        /// </summary>
        public bool LayerSelectionExplicit { get; set; }

        /// <summary>拷贝（取消时丢弃草稿、不改组件）。★ 集合必须深拷贝，否则污染 <c>_draft</c>。</summary>
        public TilemapColliderOptions Clone()
        {
            var copy = new TilemapColliderOptions
            {
                BodyMode = BodyMode,
                MergeCollinearPoints = MergeCollinearPoints,
                CollisionCategories = CollisionCategories,
                CollidesWith = CollidesWith,
                Friction = Friction,
                Restitution = Restitution,
                FallbackToRenderLayers = FallbackToRenderLayers,
                LayerSelectionExplicit = LayerSelectionExplicit,
            };
            foreach (int i in CollisionLayers) copy.CollisionLayers.Add(i);
            return copy;
        }
    }

    /// <summary>
    /// 瓦片图层的只读快照（下标 / 层名 / 生效掩码）。
    /// <para>★ 用具名记录而不是三元组：同型元组在 <c>SnapshotLayers</c> ↔ <c>PlanLayerMasks</c>
    /// 之间对接时极易把 <c>Index</c> 与 <c>Mask</c> 的位置写反（项目里出过同型事故）。</para>
    /// </summary>
    public readonly record struct TileLayerInfo(int Index, string Name, TileLayerMask Mask);

    /// <summary>
    /// <b>「生成碰撞体」对话框（瓦片地图版）</b>：把 <see cref="TileMapCollision2D"/> 的"换形状 + 选层"收敛成
    /// <b>一次明确的「选参数 + 重建」动作</b>。
    /// <para>
    /// 交互模型与 <see cref="ColliderGenerateDialog"/> 一致：<b>名义 modal</b>（独立 window，非
    /// <c>BeginPopupModal</c> —— 后者会锁住 ImGui 输入）＋ 每帧由 <c>EditorUi.Draw</c> 调用。
    /// </para>
    /// <para>
    /// 写回约定：确定时把草稿折成<b>一次</b>「属性包 + 图层掩码计划」，由编辑器合成
    /// <b>一个</b>撤销单元（Ctrl+Z 一步回退），随后重建产物并落盘 <c>.setmx</c>。
    /// </para>
    /// <para>
    /// 布局约定（2026-10-17 重做）：<b>一个 2 列表格</b>（标签列固定 <see cref="LabelColumnWidth"/> +
    /// 控件列 Stretch）+ 所有控件 <c>SetNextItemWidth(-1f)</c> ⇒ 左/右边界各是同一像素；
    /// 分组只用 <c>SeparatorText</c>；说明行放在<b>控件列</b>里换行 ⇒ 与控件同起止。
    /// 旧实现的"标签在上 / 标签在左 SameLine / Slider 标签在右"三套对齐模型并存，是"排版不对齐"的根因。
    /// </para>
    /// </summary>
    public static class TilemapColliderDialog
    {
        /// <summary>窗口标题（同时用作 ImGui 窗口 ID）。</summary>
        public const string WindowTitle = "生成碰撞体（瓦片地图）";

        /// <summary>目标组件类型键（= <c>type.FullName</c>，注册表键的一半）。</summary>
        public const string TypeKey = "StoneEngine.Tilemap.Functional.TileMapCollision2D";

        /// <summary>动作方法名（注册表键的另一半）。</summary>
        public const string ActionName = "GenerateCollider";

        // ==================== 布局常量（自检断言 + 高度预算的唯一真源） ====================

        /// <summary>窗口宽（px）。</summary>
        public const float WindowWidth = 480f;

        /// <summary>窗口高（px）。= 正文 <see cref="EstimateContentHeight"/> + 标题栏 + 内边距 + 余量。</summary>
        public const float WindowHeight = 500f;

        /// <summary>标签列宽（px）。"碰撞对象" 4 字 ≈ 72px，留出边距取 100。</summary>
        public const float LabelColumnWidth = 100f;

        /// <summary>对话框左下角固定位置（自检期）：避开视口中心采样矩形与右侧检查器。</summary>
        private const float SelfCheckPosX = 14f;
        private const float SelfCheckPosY = 340f;

        private static readonly System.Numerics.Vector4 HintColor = new(0.62f, 0.62f, 0.62f, 1f);
        private static readonly System.Numerics.Vector4 ErrorColor = new(1f, 0.55f, 0.45f, 1f);

        // ==================== 打开状态（对话框自持，不进文档） ====================

        private static bool _open;
        private static Guid _node = Guid.Empty;
        private static string _typeKey = TypeKey;
        private static TilemapColliderOptions _draft = new();

        /// <summary>是否可以确定（找不到实况组件 / 地图未就绪时为 false，且给出原因）。</summary>
        private static string _blocked = string.Empty;

        /// <summary>对话框是否打开（自检断言用）。</summary>
        public static bool IsOpen => _open;

        /// <summary>当前草稿（自检断言用；仅打开期间有意义）。</summary>
        public static TilemapColliderOptions Draft => _draft;

        /// <summary>
        /// 打开对话框（由 <c>[SceneAction]</c> 处理器调用）：把实况组件的当前值读成草稿，
        /// 用户取消时组件<b>零改动</b>（草稿只在确定时才写回）。
        /// </summary>
        /// <param name="app">编辑器应用。</param>
        /// <param name="nodeGuid">目标节点 Guid（<b>发起时锁定</b>，避免对话框开着时改选中写错节点）。</param>
        /// <param name="typeKey">目标组件类型键。</param>
        public static void Request(EditorApp app, Guid nodeGuid, string typeKey)
        {
            if (app == null) return;
            _node = nodeGuid;
            _typeKey = string.IsNullOrEmpty(typeKey) ? TypeKey : typeKey;

            var live = FindLive(app, _node);
            var map = app.FindLiveNode(_node) as TileMap;

            _draft = live == null
                ? new TilemapColliderOptions()
                : new TilemapColliderOptions
                {
                    BodyMode = live.BodyMode,
                    MergeCollinearPoints = live.MergeCollinearPoints,
                    CollisionCategories = live.CollisionCategories,
                    CollidesWith = live.CollidesWith,
                    Friction = live.Friction,
                    Restitution = live.Restitution,
                    FallbackToRenderLayers = live.FallbackToRenderLayers,
                };
            // ★ 打开时"只看不改"：不置 Explicit ⇒ 确定时完全不碰层掩码
            _draft.LayerSelectionExplicit = false;
            if (map != null)
            {
                var snap = SnapshotLayers(map.Layers);
                foreach (int i in InitialLayerSelection(snap, live?.FallbackToRenderLayers ?? true))
                    _draft.CollisionLayers.Add(i);
            }

            _blocked = live == null ? "当前节点上没有找到 TileMapCollision2D 的实况组件（场景未装载？）" : string.Empty;
            _open = true;
            DebugLog.Info($"[瓦片碰撞体] 打开对话框：节点 {_node:N}（模式 {_draft.BodyMode}，"
                + $"层 {_draft.CollisionLayers.Count} 个，兜底 {_draft.FallbackToRenderLayers}）");
        }

        /// <summary>关闭对话框（取消 / × / 确定后都必须调用）。</summary>
        public static void Close()
        {
            _open = false;
            _node = Guid.Empty;
            _blocked = string.Empty;
        }

        // ==================== 纯函数（CV 可断言） ====================

        /// <summary>三种模式的显示标签（顺序 = 枚举值顺序：Simple / Merged / Union）。</summary>
        public static readonly string[] BodyModeLabels =
        {
            "逐格（Simple）", "按行合并（Merged）", "区域合并（Union）",
        };

        /// <summary>
        /// 物理碰撞分类的显示名（16 位，下标 = 位序号）。
        /// <para>内置别名来自 <see cref="CollisionCategory"/> 的同值别名：
        /// Category1=Default、Category2=Ground、Category3=Player、Category4=Enemy、
        /// Category5=Pickup、Category6=Trigger；其余沿用 <c>CategoryN</c>。</para>
        /// <para>★ 不再显示"层 N"（旧实现）：那与瓦片图层混为一谈，是本次报障的诱因之一。</para>
        /// </summary>
        public static readonly string[] CategoryLabels =
        {
            "Category1", "Ground", "Player", "Enemy", "Pickup", "Trigger",
            "Category7", "Category8", "Category9", "Category10",
            "Category11", "Category12", "Category13", "Category14", "Category15", "Category16",
        };

        /// <summary>单个别名的取法（越界返回 <c>Category?</c>）。</summary>
        /// <param name="bitIndex">位序号（0..15）。</param>
        public static string CategoryLabel(int bitIndex)
            => bitIndex >= 0 && bitIndex < CategoryLabels.Length ? CategoryLabels[bitIndex] : "Category?";

        /// <summary>
        /// 模式的一句话说明（显示在模式下方的灰字行；对每个枚举值都必须有落点）。
        /// <para>★ 只用中文与 ASCII：字体图集来自 <c>GetGlyphRangesChineseFull()</c>，**箭号区
        /// （U+2190-21FF，含 → / ⇒）不在图集内**，写进去会渲染成 "?"（2026-10-16 截帧实测）。</para>
        /// </summary>
        /// <param name="mode">合并模式。</param>
        public static string DescribeBodyMode(CollisionBodyMode mode) => mode switch
        {
            CollisionBodyMode.Simple => "每颗非空瓦片一个静态刚体；最精确也最重，适合少量不规则碰撞。",
            CollisionBodyMode.Merged => "同一行内连续 Box 瓦片合并成长条；轻量、边界为水平长条。",
            CollisionBodyMode.Union => "同一片连通区域合并成一个大闭环多边形（n 个隔空区域就有 n 个多边形）。",
            _ => "（未知模式）",
        };

        /// <summary>
        /// 说明行的最终文案：错位朝向 + Union 时<b>替换</b>为回退提示（不新增行 ⇒ 窗口高度不抖动）。
        /// </summary>
        /// <param name="mode">当前模式。</param>
        /// <param name="staggeredUnion">是否「错位朝向 + Union」。</param>
        public static string BuildModeHint(CollisionBodyMode mode, bool staggeredUnion)
        {
            if (staggeredUnion)
                return "该地图是错位（Staggered）朝向：格纵向互相搭接，无法精确区域合并，将自动回退为「按行合并」。";
            return DescribeBodyMode(mode);
        }

        /// <summary>
        /// <b>草稿 → 一次写回的属性包</b>（7 项；全部合法才返回 true）。
        /// <para>★ 校验必须在这里做：一次写回是原子撤销单元，不能把非法值写进文档。</para>
        /// </summary>
        /// <param name="o">草稿。</param>
        /// <param name="props">属性包（名 = <see cref="TileMapCollision2D"/> 的属性名）。</param>
        /// <param name="error">失败原因（成功为 null）。</param>
        public static bool TryBuildProps(TilemapColliderOptions? o,
            out (string Name, object? Value)[] props, out string? error)
        {
            props = Array.Empty<(string, object?)>();
            if (!Validate(o, out error)) return false;

            props = new (string, object?)[]
            {
                (nameof(TileMapCollision2D.BodyMode), o!.BodyMode),
                (nameof(TileMapCollision2D.MergeCollinearPoints), o.MergeCollinearPoints),
                (nameof(TileMapCollision2D.CollisionCategories), o.CollisionCategories),
                (nameof(TileMapCollision2D.CollidesWith), o.CollidesWith),
                (nameof(TileMapCollision2D.Friction), o.Friction),
                (nameof(TileMapCollision2D.Restitution), o.Restitution),
                (nameof(TileMapCollision2D.FallbackToRenderLayers), o.FallbackToRenderLayers),
            };
            return true;
        }

        /// <summary>
        /// 草稿合法性校验（唯一判据；<see cref="TryBuildProps"/> 与「生成」按钮的禁用态都读它）。
        /// <para>★ 顺序有讲究：先查数值范围（既有负例先命中），最后才查"至少选一层"。</para>
        /// </summary>
        /// <param name="o">草稿。</param>
        /// <param name="error">失败原因（成功为 null）。</param>
        public static bool Validate(TilemapColliderOptions? o, out string? error)
        {
            error = null;
            if (o == null) { error = "选项为空"; return false; }
            if (o.Friction < 0f || o.Friction > 1f)
            {
                error = $"摩擦系数超出 0..1（{o.Friction:0.##}）";
                return false;
            }
            if (o.Restitution < 0f || o.Restitution > 1f)
            {
                error = $"弹性系数超出 0..1（{o.Restitution:0.##}）";
                return false;
            }
            if (o.CollisionCategories == CollisionCategory.None)
            {
                error = "碰撞层不能为空（None = 不与任何东西碰撞）";
                return false;
            }
            if (o.CollidesWith == CollisionCategory.None)
            {
                error = "碰撞对象不能为空（None = 不与任何东西碰撞）";
                return false;
            }
            if (!o.FallbackToRenderLayers && o.CollisionLayers.Count == 0)
            {
                error = "至少勾选一个参与碰撞的图层（已关闭用渲染层兜底）";
                return false;
            }
            return true;
        }

        /// <summary>碰撞层掩码的简短预览（<b>旧版</b>按钮文字；CV ⑥b 语料，UI 已改用 <see cref="PreviewCategories"/>）。</summary>
        /// <param name="mask">掩码。</param>
        public static string PreviewFlags(CollisionCategory mask)
        {
            if (mask == CollisionCategory.None) return "（无）";
            if (mask == CollisionCategory.All) return "全部（16 层）";
            var parts = new List<string>(4);
            for (int i = 0; i < 16; i++)
            {
                var bit = (CollisionCategory)(1 << i);
                if ((mask & bit) != 0) parts.Add("层" + (i + 1));
                if (parts.Count == 4) { parts.Add("…"); break; }
            }
            return string.Join("+", parts);
        }

        /// <summary>物理分类掩码的预览（下拉收起时的按钮文字；用真实别名）。</summary>
        /// <param name="mask">掩码。</param>
        public static string PreviewCategories(CollisionCategory mask)
        {
            if (mask == CollisionCategory.None) return "（无）";
            if (mask == CollisionCategory.All) return "全部（16 类）";
            var parts = new List<string>(4);
            for (int i = 0; i < 16; i++)
            {
                if ((mask & (CollisionCategory)(1 << i)) == 0) continue;
                if (parts.Count == 3) { parts.Add("…"); break; }
                parts.Add(CategoryLabel(i));
            }
            return string.Join("+", parts);
        }

        /// <summary>图层快照（下标 / 层名 / 生效掩码）；层名为空时回落 <c>第 N 层</c>。</summary>
        /// <param name="layers">实况图层集合（null ⇒ 空数组）。</param>
        public static TileLayerInfo[] SnapshotLayers(IEnumerable<TileLayer>? layers)
        {
            if (layers == null) return Array.Empty<TileLayerInfo>();
            var list = new List<TileLayerInfo>(8);
            int i = 0;
            foreach (var layer in layers)
            {
                string name = string.IsNullOrWhiteSpace(layer?.Data?.Name)
                    ? $"第 {i} 层"
                    : layer!.Data!.Name!;
                list.Add(new TileLayerInfo(i, name, layer?.Mask ?? TileLayerMask.None));
                i++;
            }
            return list.ToArray();
        }

        /// <summary>
        /// 打开对话框时的初始勾选（三层回退）：
        /// ① 有层带「碰撞」⇒ 只取它们（真实语义）；
        /// ② 全都没有 + 兜底开 ⇒ 取带「渲染」的层（= 当前实际在产生碰撞的层）；
        /// ③ 全都没有 + 兜底关 ⇒ 空（真实语义就是"什么都不碰"）。
        /// </summary>
        /// <param name="layers">图层快照。</param>
        /// <param name="fallbackToRender">组件上的兜底开关实况值。</param>
        public static int[] InitialLayerSelection(IReadOnlyList<TileLayerInfo>? layers, bool fallbackToRender)
        {
            if (layers == null || layers.Count == 0) return Array.Empty<int>();
            var withCollision = layers.Where(l => (l.Mask & TileLayerMask.Collision) != 0)
                                      .Select(l => l.Index).ToArray();
            if (withCollision.Length > 0) return withCollision;
            if (!fallbackToRender) return Array.Empty<int>();
            return layers.Where(l => (l.Mask & TileLayerMask.Render) != 0).Select(l => l.Index).ToArray();
        }

        /// <summary>
        /// <b>层掩码写回计划</b>（唯一判定入口）：勾选 ⇒ 加「碰撞」位；未勾选 ⇒ 清「碰撞」位；
        /// <b>其它位一律不动</b>。只返回真正变化的项，按层下标升序。
        /// <para>★ 未勾选就要清位：否则"取消勾选"是空操作（旧行为不可改）。
        /// ★ 集合里不存在的下标（图层被删/重排）被忽略，不抛。</para>
        /// </summary>
        /// <param name="layers">图层快照。</param>
        /// <param name="selected">勾选的层下标集合（null ⇒ 全不选）。</param>
        public static LayerMaskEdit[] PlanLayerMasks(
            IReadOnlyList<TileLayerInfo>? layers, IReadOnlyCollection<int>? selected)
        {
            if (layers == null || layers.Count == 0) return Array.Empty<LayerMaskEdit>();
            var set = selected == null ? new HashSet<int>() : new HashSet<int>(selected);
            var list = new List<LayerMaskEdit>(layers.Count);
            foreach (var l in layers.OrderBy(l => l.Index))
            {
                var now = l.Mask;
                var next = set.Contains(l.Index)
                    ? (now | TileLayerMask.Collision)
                    : (now & ~TileLayerMask.Collision);
                if (next == now) continue;
                list.Add(new LayerMaskEdit(l.Index, l.Name, now, next));
            }
            return list.ToArray();
        }

        /// <summary>层勾选的预览（下拉收起时的按钮文字）。</summary>
        /// <param name="layers">图层快照。</param>
        /// <param name="selected">勾选的层下标集合。</param>
        public static string PreviewLayerSelection(
            IReadOnlyList<TileLayerInfo>? layers, IReadOnlyCollection<int>? selected)
        {
            if (layers == null || layers.Count == 0) return "（地图没有图层）";
            var set = selected == null ? new HashSet<int>() : new HashSet<int>(selected);
            if (set.Count == 0) return "（未选择）";
            var names = layers.Where(l => set.Contains(l.Index)).OrderBy(l => l.Index)
                              .Select(l => l.Name).ToList();
            if (names.Count == 0) return "（未选择）";
            if (names.Count == 1) return names[0];
            if (names.Count == 2) return $"{names[0]}、{names[1]}";
            return $"{names[0]}、{names[1]} 等 {names.Count} 层";
        }

        /// <summary>生效掩码的可读描述（下拉每行的 tooltip）。</summary>
        /// <param name="mask">层掩码。</param>
        public static string DescribeLayerMask(TileLayerMask mask)
        {
            if (mask == TileLayerMask.None) return "（无）";
            var parts = new List<string>(5);
            if ((mask & TileLayerMask.Render) != 0) parts.Add("渲染");
            if ((mask & TileLayerMask.Collision) != 0) parts.Add("碰撞");
            if ((mask & TileLayerMask.Event) != 0) parts.Add("事件");
            if ((mask & TileLayerMask.Object) != 0) parts.Add("对象");
            if ((mask & TileLayerMask.Shadow) != 0) parts.Add("阴影");
            return parts.Count == 0 ? "（自定义位）" : string.Join(" / ", parts);
        }

        /// <summary>
        /// 按显示列宽截断（ASCII=1 列、其余=2 列），超宽时保留整字并追加 <c>…</c>（U+2026 在图集内）。
        /// <para>★ 不能让 ImGui 裸裁：会从半个汉字处切开（美术/中文层名尤其明显）。</para>
        /// </summary>
        /// <param name="text">原文。</param>
        /// <param name="maxColumns">最大显示列数（不含尾部省略号的额外宽度）。</param>
        public static string Ellipsize(string? text, int maxColumns)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            if (maxColumns <= 2) return "…";
            if (DisplayColumns(text!) <= maxColumns) return text!;

            var sb = new System.Text.StringBuilder(text!.Length);
            int width = 0;
            foreach (char c in text!)
            {
                int w = c < 128 ? 1 : 2;
                if (width + w + 2 > maxColumns) break;   // 留 2 列给省略号（全角）
                sb.Append(c);
                width += w;
            }
            return sb.ToString() + "…";
        }

        /// <summary>显示列宽（ASCII=1 列，其余=2 列）。</summary>
        /// <param name="text">文本。</param>
        public static int DisplayColumns(string? text)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            int w = 0;
            foreach (char c in text!) w += c < 128 ? 1 : 2;
            return w;
        }

        /// <summary>
        /// 正文高度预算（px）。改动布局时先改这里，让 <see cref="WindowHeight"/> 的余量断言守住
        /// "底部按钮永远可见"（旧实现写死 470，加两行告警就把按钮挤出可视区）。
        /// </summary>
        public static int EstimateContentHeight()
        {
            const int header = 44;        // 顶部两行灰字
            const int sectionTitle = 22;  // SeparatorText 一组
            const int shapeTable = 108;   // 模式行 + 说明行 + 共线简化行
            const int collisionTable = 172; // 层 / 层提示 / 对象 / 摩擦 / 弹性
            const int spacing = 4;
            const int status = 40;        // 固定状态槽（合法/非法同高）
            const int buttons = 24;
            return header + sectionTitle + shapeTable + sectionTitle
                 + collisionTable + spacing + status + buttons;
        }

        // ==================== 绘制 ====================

        /// <summary>
        /// 对话框绘制（由 <c>EditorUi.Draw</c> 每帧调用一次）。
        /// </summary>
        /// <param name="app">编辑器应用。</param>
        /// <param name="confirm">确定回调：<c>(节点 Guid, 组件类型键, 草稿)</c>；写回由编辑器负责。</param>
        public static void Draw(EditorApp app, Action<Guid, string, TilemapColliderOptions>? confirm)
        {
            if (app == null || !_open) return;
            if (app.ImGui == null) return;

            const ImGuiWindowFlags flags = ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.NoCollapse;
            var size = new System.Numerics.Vector2(WindowWidth, WindowHeight);
            if (app.IsSelfCheck)
            {
                // 自检期：强制浮动 + 固定位置/尺寸 + 置顶（与 ColliderGenerateDialog 同款手法：
                // 位置选左下，右边界的 494 < 视口中心采样区左界，不会给"中心区非黑"注入 UI 像素）
                ImGui.SetNextWindowDockID(0, ImGuiCond.Always);
                ImGui.SetNextWindowPos(new System.Numerics.Vector2(SelfCheckPosX, SelfCheckPosY), ImGuiCond.Always);
                ImGui.SetNextWindowSize(size, ImGuiCond.Always);
                ImGui.SetNextWindowFocus();
            }
            else
            {
                // ★ 高度 = 正文 436 + 标题栏/内边距 + 24px 余量：条件文案折到 3 行也不出滚动条
                //   （给 470 时「生成/取消」会被挤到可视区外、只能滚动找 —— 2026-10-16 截帧实测踩过）
                ImGui.SetNextWindowSize(size, ImGuiCond.FirstUseEver);
            }

            bool open = true;
            if (!ImGui.Begin(WindowTitle, ref open, flags))
            {
                ImGui.End();                       // 折叠时 Begin 返回 false，仍需配对 End
                if (!open) Close();
                return;
            }

            try
            {
                var live = FindLive(app, _node);
                var node = app.FindLiveNode(_node);
                var map = node as TileMap;
                var layers = SnapshotLayers(map?.Layers);

                // ---- 顶部：目标 / 产物；地图概况 ----
                ImGui.TextDisabled($"目标：{node?.Name ?? "(节点丢失)"}"
                    + $"　产物：{(live == null ? "-" : live.AllArtifactCount + " 个")}");
                ImGui.TextDisabled(map?.Data == null
                    ? "地图：未绑定"
                    : $"地图：{map.Data.Width}x{map.Data.Height} 格 · "
                      + $"{map.Data.TileWidth}x{map.Data.TileHeight} px · {layers.Length} 层");

                // ---- 形状 ----
                ImGui.SeparatorText("形状");
                DrawShapeTable(map);

                // ---- 碰撞 ----
                ImGui.SeparatorText("碰撞");
                DrawCollisionTable(layers, map != null && layers.Length > 0);

                // ---- 底部：固定状态槽 + 按钮 ----
                ImGui.Spacing();
                bool propsOk = TryBuildProps(_draft, out _, out string? propError);
                bool mapOk = live != null && map != null && layers.Length > 0;
                bool valid = propsOk && mapOk;
                string blocked = valid
                    ? string.Empty
                    : (!propsOk ? propError ?? string.Empty
                                : (live == null ? _blocked : "地图未绑定或没有任何图层"));

                if (valid)
                {
                    ImGui.TextDisabled(Ellipsize(
                        $"产物 {live!.AllArtifactCount} 个 · 生成后可用 Ctrl+Z 一步撤销", StatusColumns));
                }
                else
                {
                    ImGui.PushStyleColor(ImGuiCol.Text, ErrorColor);
                    ImGui.TextDisabled(Ellipsize("不可写入：" + blocked, StatusColumns));
                    ImGui.PopStyleColor();
                    if (ImGui.IsItemHovered()) ImGui.SetTooltip("不可写入：" + blocked);
                }

                ImGui.Spacing();
                ImGui.BeginDisabled(!valid);
                bool confirmed = ImGui.Button("生成##tcd_confirm", new System.Numerics.Vector2(120f, 0f));
                ImGui.EndDisabled();
                if (!valid && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                    ImGui.SetTooltip(blocked);
                ImGui.SameLine(0f, 8f);            // ★ 0 偏移 = 顺序布局（禁止右对齐偏移写法）
                if (ImGui.Button("取消##tcd_cancel", new System.Numerics.Vector2(120f, 0f))) { Close(); return; }

                if (confirmed && valid)
                {
                    Guid nodeGuid = _node;
                    string typeKey = _typeKey;
                    var draft = _draft.Clone();
                    Close();
                    confirm?.Invoke(nodeGuid, typeKey, draft);
                    return;
                }
            }
            finally
            {
                ImGui.End();
                if (!open) Close();                // × 关闭 → 同步开关
            }
        }

        /// <summary>状态行可用的显示列数（≈ 内容宽 / 半个汉字宽）。</summary>
        private static int StatusColumns => 46;

        /// <summary>「形状」组：合并模式 + 一句说明 + 共线简化。</summary>
        private static void DrawShapeTable(TileMap? map)
        {
            // 合并模式
            RowLabel("合并模式");
            int modeIndex = Math.Clamp((int)_draft.BodyMode, 0, BodyModeLabels.Length - 1);
            ImGui.SetNextItemWidth(-1f);
            if (ImGui.Combo("##tcd_mode", ref modeIndex, BodyModeLabels, BodyModeLabels.Length))
                _draft.BodyMode = (CollisionBodyMode)modeIndex;
            if (ImGui.IsItemHovered()) ImGui.SetTooltip(DescribeBodyMode(_draft.BodyMode));

            // 说明行：从**控件列**起排并换行到右边界 ⇒ 左边界与控件同起点、右边界同为止点
            HintRow(BuildModeHint(_draft.BodyMode,
                _draft.BodyMode == CollisionBodyMode.Union
                && map?.Data != null
                && map.Data.Orientation == StoneEngine.Tilemap.TileMapOrientation.Staggered));

            // 共线简化（非 Union 置灰 + tooltip 说明，避免"勾了没反应"）
            RowLabel("共线简化");
            bool unionOnly = _draft.BodyMode == CollisionBodyMode.Union;
            bool merge = _draft.MergeCollinearPoints;
            ImGui.BeginDisabled(!unionOnly);
            if (ImGui.Checkbox("丢弃直线上的多余中间点##tcd_merge", ref merge))
                _draft.MergeCollinearPoints = merge;
            ImGui.EndDisabled();
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip(unionOnly
                    ? "只删 180 度共线点，物理形状逐位不变（长直墙顶点数可减半）"
                    : "仅「区域合并（Union）」使用；其余模式按行/按格生成，没有边界环可简化");
        }

        /// <summary>「碰撞」组：碰撞层（瓦片层多选）+ 提示 + 碰撞对象（物理分类多选）+ 摩擦/弹性。</summary>
        private static void DrawCollisionTable(IReadOnlyList<TileLayerInfo> layers, bool layersReady)
        {
            // 碰撞层（瓦片地图的层；勾选即自动加「碰撞」掩码）
            RowLabel("碰撞层");
            if (DrawLayerCombo("##tcd_layers", layers, _draft.CollisionLayers, layersReady))
            {
                _draft.LayerSelectionExplicit = true;   // 从此本次写回要动层掩码
                _draft.FallbackToRenderLayers = false;  // 已确认语义：只有勾选的层产生碰撞
            }

            // 层提示（控件列，与控件同起止；压成单行，避免句号被挤到第二行）
            HintRow(_draft.CollisionLayers.Count == 0 && _draft.FallbackToRenderLayers
                ? "尚未勾选任何层，当前按渲染层兜底。"
                : "勾选即加「碰撞」掩码；未勾选不生成。");

            // 碰撞对象（物理分类）
            RowLabel("碰撞对象");
            var with = _draft.CollidesWith;
            if (DrawCategoryCombo("##tcd_with", ref with)) _draft.CollidesWith = with;

            // 摩擦
            RowLabel("摩擦");
            float friction = _draft.Friction;
            ImGui.SetNextItemWidth(-1f);
            if (ImGui.SliderFloat("##tcd_friction", ref friction, 0f, 1f, "%.2f"))
                _draft.Friction = friction;

            // 弹性
            RowLabel("弹性");
            float restitution = _draft.Restitution;
            ImGui.SetNextItemWidth(-1f);
            if (ImGui.SliderFloat("##tcd_restitution", ref restitution, 0f, 1f, "%.2f"))
                _draft.Restitution = restitution;
        }

        /// <summary>
        /// 标签列：文字画在行首，然后把光标**固定**推到 <see cref="LabelColumnWidth"/>。
        /// <para>
        /// ★ 用固定左偏移（标签列），<b>不是</b>右对齐偏移 —— 后者（<c>SameLine(可用宽 - 文本宽)</c>）
        /// 是项目明令禁止的写法（窗口缩放时会抖/被裁）。这里每个控件行的左边界恒为同一像素。
        /// </para>
        /// <para>
        /// ★ 不用 <c>BeginTable</c>：实测在自检浮窗里 2 列表格的 stretch 列会被压成 ~10px
        /// （文字竖排、控件挤成一条），高度预算也跟着失控。
        /// </para>
        /// </summary>
        private static void RowLabel(string text)
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(text);
            ImGui.SameLine(LabelColumnWidth);
        }

        /// <summary>说明行：与控件列同起点、换行到右边界（灰字）。</summary>
        private static void HintRow(string text)
        {
            // ★ SetCursorPosX 与 SameLine(offset) 用同一坐标系（窗口左边界）⇒ 与控件列严格同一起点
            ImGui.SetCursorPosX(LabelColumnWidth);
            ImGui.PushStyleColor(ImGuiCol.Text, HintColor);
            ImGui.PushTextWrapPos(0f);
            ImGui.TextWrapped(text);
            ImGui.PopTextWrapPos();
            ImGui.PopStyleColor();
        }

        /// <summary>
        /// 碰撞层多选下拉（瓦片地图的层）。返回 true = 勾选发生变化。
        /// <para>点选不关闭（与 <c>InspectorPanel.DrawFlagsEnumEditor</c> 同一范式）；顶部全选/清空、底部已选计数。</para>
        /// </summary>
        private static bool DrawLayerCombo(string id, IReadOnlyList<TileLayerInfo> layers,
            HashSet<int> selected, bool enabled)
        {
            bool changed = false;
            ImGui.SetNextItemWidth(-1f);
            ImGui.BeginDisabled(!enabled);
            if (ImGui.BeginCombo(id, Ellipsize(PreviewLayerSelection(layers, selected), PreviewColumns)))
            {
                try
                {
                    if (ImGui.SmallButton("全选##" + id))
                    {
                        foreach (var l in layers) changed |= selected.Add(l.Index);
                    }
                    ImGui.SameLine(0f, 8f);
                    if (ImGui.SmallButton("清空##" + id))
                    {
                        if (selected.Count > 0) { selected.Clear(); changed = true; }
                    }
                    ImGui.Separator();
                    foreach (var l in layers)
                    {
                        bool on = selected.Contains(l.Index);
                        if (ImGui.Checkbox(l.Name + "##" + id + "_" + l.Index, ref on))
                        {
                            if (on) selected.Add(l.Index); else selected.Remove(l.Index);
                            changed = true;
                        }
                        if (ImGui.IsItemHovered())
                            ImGui.SetTooltip($"第 {l.Index} 层 · 当前掩码 {DescribeLayerMask(l.Mask)}");
                    }
                    ImGui.Separator();
                    ImGui.TextDisabled($"已选 {selected.Count} / {layers.Count} 层");
                }
                finally
                {
                    ImGui.EndCombo();
                }
            }
            ImGui.EndDisabled();
            return changed;
        }

        /// <summary>
        /// 碰撞对象多选下拉（物理分类 16 位）。返回 true = 掩码变化。
        /// <para>★ 位切换 = 勾选/取消，<b>非 XOR 翻滚</b>。</para>
        /// </summary>
        private static bool DrawCategoryCombo(string id, ref CollisionCategory mask)
        {
            bool changed = false;
            ImGui.SetNextItemWidth(-1f);
            if (ImGui.BeginCombo(id, Ellipsize(PreviewCategories(mask), PreviewColumns)))
            {
                try
                {
                    if (ImGui.SmallButton("全选##" + id))
                    {
                        if (mask != CollisionCategory.All) { mask = CollisionCategory.All; changed = true; }
                    }
                    ImGui.SameLine(0f, 8f);
                    if (ImGui.SmallButton("清空##" + id))
                    {
                        if (mask != CollisionCategory.None) { mask = CollisionCategory.None; changed = true; }
                    }
                    ImGui.Separator();
                    for (int i = 0; i < 16; i++)
                    {
                        var bit = (CollisionCategory)(1 << i);
                        bool on = (mask & bit) != 0;
                        if (ImGui.Checkbox(CategoryLabel(i) + "##" + id + "_" + i, ref on))
                        {
                            mask = on ? (mask | bit) : (mask & ~bit);
                            changed = true;
                        }
                    }
                    ImGui.Separator();
                    ImGui.TextDisabled($"已选 {CountBits(mask)} / 16 类");
                }
                finally
                {
                    ImGui.EndCombo();
                }
            }
            return changed;
        }

        /// <summary>下拉预览可用的显示列数（控件列宽约 340px，半个汉字约 9px）。</summary>
        private const int PreviewColumns = 34;

        /// <summary>掩码里置位的个数（只数低 16 位）。</summary>
        /// <param name="mask">掩码。</param>
        public static int CountBits(CollisionCategory mask)
        {
            int n = 0;
            int v = (int)mask;
            for (int i = 0; i < 16; i++)
            {
                if ((v & (1 << i)) != 0) n++;
            }
            return n;
        }

        /// <summary>取实况组件（编辑模式 / Play 模式均可：经节点 + 类型键匹配）。</summary>
        private static TileMapCollision2D? FindLive(EditorApp app, Guid nodeGuid)
        {
            if (nodeGuid == Guid.Empty) return null;
            var node = app.FindLiveNode(nodeGuid);
            return node?.Components.OfType<TileMapCollision2D>().FirstOrDefault();
        }
    }

    /// <summary>
    /// <b>「生成碰撞体」（瓦片版）的编辑器处理器</b>：把 <see cref="TileMapCollision2D.GenerateCollider"/>
    /// 这个 <see cref="SceneActionKind.OpenDialog"/> 动作接到 <see cref="TilemapColliderDialog"/>。
    /// </summary>
    public sealed class TilemapColliderActionHandler : ISceneActionHandler
    {
        /// <inheritdoc />
        public bool CanHandle(SceneActionContext ctx)
            => string.Equals(ctx.Info?.Name, TilemapColliderDialog.ActionName, StringComparison.Ordinal)
               && string.Equals(ctx.TypeKey, TilemapColliderDialog.TypeKey, StringComparison.Ordinal);

        /// <inheritdoc />
        public bool Invoke(SceneActionContext ctx, out string? error)
        {
            error = null;
            try
            {
                TilemapColliderDialog.Request(ctx.App, ctx.NodeGuid, ctx.TypeKey);
                return true;
            }
            catch (Exception ex)
            {
                error = $"打开「生成碰撞体（瓦片地图）」对话框失败：{ex.GetType().Name}: {ex.Message}";
                return false;
            }
        }
    }
}
