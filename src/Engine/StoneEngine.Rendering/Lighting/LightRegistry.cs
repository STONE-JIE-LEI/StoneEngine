using StoneEngine.Nodes;
using System.Collections.Generic;

namespace StoneEngine.Rendering.Lighting
{
    /// <summary>
    /// 全局 2D 光源注册表。所有 <see cref="ILight2D"/> 实例（Point/Spot/Texture/DirectionalLight 等）
    /// 在挂载到场景节点时注册、卸载/销毁时注销。与 <see cref="Shadows.ShadowCasterRegistry"/>
    /// 完全同构，核心目的是让 <see cref="Light2DRenderer"/> 在不扫节点树的情况下快速
    /// 回答一个关键问题：「当前场景中是否声明过至少一盏灯组件」。
    /// <para>
    /// 这个问题决定了三分类（A/B/C）逻辑（来自 2026-09 用户正式设计）：
    /// <list type="number">
    /// <item>A. 0 盏灯声明 → <b>不启用光照管道</b>（BatchRender 不跑，返回原 Albedo；
    ///      无光源的主菜单/关卡 SubScene/纯 UI 场景不被环境光染色污染）</item>
    /// <item>B. ≥1 盏灯声明，但它们全部 disabled/invisible → 依据
    ///      <see cref="Light2DRenderer.AmbientLightEnabled"/> 决定是否跑 lighting pass
    ///      （仅渲染环境光覆盖层，无 per-light 贡献）</item>
    /// <item>C. ≥1 盏灯 enabled/visible → 正常光照（per-light 贡献 + 环境光按开关叠加）</item>
    /// </list>
    /// </para>
    /// 注意：<b>注册不代表光源启用</b>。注册表只表示「场景里挂过这个灯组件」。
    /// Enabled/Visible 过滤由 <see cref="Light2DRenderer.BatchRender"/> 内部做有效计数
    /// （Category B vs C 的区分点）。线程安全：引擎所有更新/渲染都在主线程。
    /// </summary>
    public static class LightRegistry
    {
        private static readonly HashSet<ILight2D> _entries = new HashSet<ILight2D>();

        /// <summary>
        /// 注册集合变动时触发：用于 Light2DRenderer 在 A→B/C 边界切换时
        /// 动态挂/摘 ambient virtual light，从而让 Category A 场景的 Lighting bucket
        /// 为空（RenderManager 不调 BatchRender，零成本跳过）。
        /// </summary>
        public static event System.EventHandler Changed;

        /// <summary>只读视图缓存（注册表变化时失效；读路径零分配）。</summary>
        private static IReadOnlyCollection<ILight2D>? _entriesView;

        /// <summary>
        /// 当前已注册光源集合。
        /// <para>★ 2026-12-02（P2）：返回<b>只读视图</b>而非底层 <c>HashSet</c> ——
        /// 旧实现返回 <c>IEnumerable</c> 但底层是 <c>HashSet</c>，外部强转即可增删。
        /// 现在 <c>((IList&lt;ILight2D&gt;)Entries).Add(...)</c> 会抛 <c>NotSupportedException</c>。
        /// 注册/注销请走 <see cref="Register"/> / <see cref="Unregister"/>。</para>
        /// </summary>
        public static IReadOnlyCollection<ILight2D> Entries
            => _entriesView ??= new List<ILight2D>(_entries).AsReadOnly();

        /// <summary>当前注册数量（= 场景中声明过多少个 ILight2D 组件，不管 enabled/disabled）。</summary>
        public static int Count => _entries.Count;

        /// <summary>场景是否声明过至少一盏 ILight2D 组件。A 类 → false；B/C → true。</summary>
        public static bool Any => _entries.Count > 0;

        /// <summary>
        /// 判断指定场景（含其全部后代子场景，与 RenderManager 的递归收集语义一致）
        /// 是否挂载过至少一盏 ILight2D 组件（不管 Enabled/Visible）。
        /// <para>
        /// 三分类的 A/B 判定必须用本方法而不是全局 <see cref="Any"/>：
        /// SceneManager.Pop 使用 KeepInMemory 缓存弹出场景（其灯组件仍然挂载、仍在本注册表中），
        /// 全局 Any 会把"缓存场景里有灯"误判成"当前场景有灯"，导致 ambient virtual light
        /// 被错误挂到无灯的主场景上。本方法沿每盏灯的 MountNode 向上爬到所属节点树根，
        /// 与目标场景（或其子场景）的 Root 比对，得到真正的按场景归属。
        /// </para>
        /// </summary>
        public static bool AnyInScene(Scene scene)
        {
            if (scene == null || _entries.Count == 0) return false;
            if (ContainsLightOfSceneTree(scene)) return true;
            // 递归子场景：RenderManager 收集 renderables 时会递归子场景节点，
            // 挂在子场景里的灯同样属于"当前场景的可见光照声明"。
            for (int i = 0; i < scene.SubScenes.Count; i++)
            {
                if (AnyInScene(scene.SubScenes[i])) return true;
            }
            return false;
        }

        private static bool ContainsLightOfSceneTree(Scene scene)
        {
            var root = scene.Nodes?.Root;
            if (root == null) return false;
            foreach (var l in _entries)
            {
                if (l is StoneEngine.Components.Component c && c.MountNode != null)
                {
                    var n = c.MountNode;
                    while (n.Parent != null) n = n.Parent;
                    if (ReferenceEquals(n, root)) return true;
                }
            }
            return false;
        }

        /// <summary>注册一盏灯（HashSet 去重，多次 Register 无副作用）。</summary>
        public static void Register(ILight2D entry)
        {
            if (entry == null) return;
            bool added = _entries.Add(entry);
            if (added)
            {
                _entriesView = null;
                Changed?.Invoke(null, System.EventArgs.Empty);
            }
        }

        /// <summary>注销一盏灯（不存在时无副作用）。</summary>
        public static void Unregister(ILight2D entry)
        {
            if (entry == null) return;
            bool removed = _entries.Remove(entry);
            if (removed)
            {
                _entriesView = null;
                Changed?.Invoke(null, System.EventArgs.Empty);
            }
        }

        /// <summary>清空注册表（仅单元测试/引擎关闭时使用）。</summary>
        public static void Clear()
        {
            if (_entries.Count == 0) return;
            _entries.Clear();
            _entriesView = null;
            Changed?.Invoke(null, System.EventArgs.Empty);
        }
    }
}
