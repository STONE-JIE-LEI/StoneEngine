using System.Collections.Generic;

namespace StoneEngine.Rendering.Lighting.Shadows
{
    /// <summary>
    /// 全局阴影投射体注册表。所有实现了 <see cref="IShadowCaster"/> 的物件在
    /// 启用时注册、禁用/销毁时注销；Light2DRenderer 每帧在打光前遍历此表来自动刷新
    /// 屏幕空间遮挡遮罩（OcclusionRT），所有启用阴影的光源在 light.fx 中通过
    /// 步进采样该遮罩产生 2D 动态阴影。
    /// 线程安全：引擎所有更新/渲染都在主线程，不需要加锁。
    /// </summary>
    public static class ShadowCasterRegistry
    {
        private static readonly HashSet<IShadowCaster> _entries = new HashSet<IShadowCaster>();

        /// <summary>只读视图缓存（注册表变化时失效；读路径零分配）。</summary>
        private static IReadOnlyCollection<IShadowCaster>? _entriesView;

        /// <summary>
        /// 当前已注册的阴影投射体集合。
        /// <para>★ 2026-12-02（P2）：返回只读视图，外部无法强转为可变集合；注册/注销走 Register/Unregister。</para>
        /// </summary>
        public static IReadOnlyCollection<IShadowCaster> Entries
            => _entriesView ??= new List<IShadowCaster>(_entries).AsReadOnly();

        /// <summary>注册一个阴影投射体（重复注册会被 HashSet 去重）。</summary>
        public static void Register(IShadowCaster entry)
        {
            if (entry == null) return;
            if (_entries.Add(entry)) _entriesView = null;
        }

        /// <summary>注销一个阴影投射体（不存在时无副作用）。</summary>
        public static void Unregister(IShadowCaster entry)
        {
            if (entry == null) return;
            if (_entries.Remove(entry)) _entriesView = null;
        }

        /// <summary>清空注册表（仅用于单元测试或场景卸载等显式清理）。</summary>
        public static void Clear()
        {
            _entries.Clear();
            _entriesView = null;
        }
    }
}
