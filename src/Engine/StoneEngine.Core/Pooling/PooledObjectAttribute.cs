using System;

namespace StoneEngine.Core.Pooling
{
    /// <summary>
    /// 标记一个类型默认使用对象池创建，并可提供池化参数。
    /// 场景：对 Dummy / 子弹 / 粒子 / 敌人 等高频创建销毁的 Node 或 Component 打标签，
    /// ObjectPoolManager 可通过扫描此特性自动注册池。
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
    public sealed class PooledObjectAttribute : Attribute
    {
        /// <summary>预加载实例数量（预热池）。默认 0 表示不预热。</summary>
        public int Preallocate { get; set; } = 0;

        /// <summary>池中最多保留的空闲实例数，超过将被丢弃（避免长时间无限制堆积内存）。默认 int.MaxValue 不限制。</summary>
        public int MaxIdle { get; set; } = int.MaxValue;

        /// <summary>池别名，支持同一类型多池（例如不同武器的子弹池分别命名）。空字符串表示按类型默认池。</summary>
        public string PoolKey { get; set; } = string.Empty;
    }
}
