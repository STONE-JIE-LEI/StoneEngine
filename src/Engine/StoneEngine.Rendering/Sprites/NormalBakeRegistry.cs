using System.Collections.Generic;

namespace StoneEngine.Rendering.Sprites
{
    /// <summary>
    /// 全局法线烘焙注册表。所有实现了 <see cref="INormalBakeable"/> 的物件在
    /// 启用时注册、禁用/销毁时注销；Light2DRenderer 每帧遍历此表来自动刷新
    /// 屏幕空间法线 RT，从而让"法线贴图挂到每个 Sprite 上"成为框架内置能力。
    /// 线程安全：引擎所有更新/渲染都在主线程，不需要加锁。
    /// </summary>
    public static class NormalBakeRegistry
    {
        private static readonly HashSet<INormalBakeable> _entries = new HashSet<INormalBakeable>();

        /// <summary>只读视图缓存（注册表变化时失效；读路径零分配）。</summary>
        private static IReadOnlyCollection<INormalBakeable>? _entriesView;

        /// <summary>
        /// 当前已注册的法线烘焙对象集合。
        /// <para>★ 2026-12-02（P2）：返回只读视图，外部无法强转为可变集合；注册/注销走 Register/Unregister。</para>
        /// </summary>
        public static IReadOnlyCollection<INormalBakeable> Entries
            => _entriesView ??= new List<INormalBakeable>(_entries).AsReadOnly();

        /// <summary>注册一个对象（重复注册会被 HashSet 去重）。</summary>
        public static void Register(INormalBakeable entry)
        {
            if (entry == null) return;
            if (_entries.Add(entry)) _entriesView = null;
        }

        /// <summary>注销一个对象（不存在时无副作用）。</summary>
        public static void Unregister(INormalBakeable entry)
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
