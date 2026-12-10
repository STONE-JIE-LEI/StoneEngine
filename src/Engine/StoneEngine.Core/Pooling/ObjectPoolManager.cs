using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;

namespace StoneEngine.Core.Pooling
{
    /// <summary>
    /// 全局对象池管理器（单例 + 类型字典）。
    /// 主要能力：
    /// <list type="bullet">
    /// <item>按 <c>Type + string poolKey</c> 注册 / 获取 ObjectPool</item>
    /// <item>GetPool / Rent / Return 泛型与非泛型重载，方便反射、工厂方法使用</item>
    /// <item>ScanAssembly / ScanType 扫描 <see cref="PooledObjectAttribute"/> 自动注册池</item>
    /// <item>输出诊断信息（池大小、命中、丢弃计数）</item>
    /// <item>ClearAll / ClearType 在场景销毁或资源卸载时清理</item>
    /// </list>
    /// </summary>
    public sealed class ObjectPoolManager
    {
        public static ObjectPoolManager Instance { get; } = new ObjectPoolManager();

        private readonly ConcurrentDictionary<(Type Type, string Key), object> _pools = new();

        private ObjectPoolManager() { }

        // ─────────────── 注册 ───────────────

        /// <summary>
        /// 注册指定类型（和可选 key）的泛型池；若已存在则返回已有池。
        ///
        /// ⚠️ <b>两条硬性使用建议（否则会出现 120 对象崩坏、200 对象 OOM / 碰撞体残留）：</b>
        /// <list type="number">
        /// <item>
        /// <term><b>永远给 maxIdle 一个合理上限，不要用 int.MaxValue（默认值仅为了兼容旧代码）。</b></term>
        /// <description>
        /// maxIdle=∞ 意味着"历史上最多生成过多少个，池就永久囤积多少个空闲实例"
        /// — Node 子树、Sprite、RigidBody2D、Aether Fixture、Text、HP 子节点统统常驻。
        /// 推荐经验值：
        ///   • 普通敌人 / NPC：64~128
        ///   • 子弹 / 炮弹 / 粒子：256~512
        ///   • Boss / 精英：4~8
        ///   • 碰撞方块：32~64
        /// 超过 maxIdle 的归还会通过 <c>IDisposable</c> 真正释放（避免把池当内存黑洞）。
        /// </description>
        /// </item>
        /// <item>
        /// <term><b>池化对象是 Node 子类时：优先继承 PooledNode2D 并规范 Initialize。</b></term>
        /// <description>
        /// 详见 <see cref="IPoolable"/> 和 <see cref="StoneEngine.Nodes.Node.Initialize"/> 的注释文档
        /// （含"结构守卫 / 共享资源 static 双检锁 / 归还顺序"等 5 条强制性规范）。
        /// 如果你的类是 Node 子类却跳过了这些规范，<see cref="StoneEngine.Nodes.Node.Initialize"/> 会
        /// 因 Rent 时被重跑而多次 AddComponent → 组件叠加爆炸 → 渲染器/物理世界只增不减 → 崩溃。
        /// </description>
        /// </item>
        /// </list>
        /// </summary>
        /// <param name="createFunc">构造新实例的工厂；若为 null，则走无参构造 <c>Activator.CreateInstance&lt;T&gt;()</c>。</param>
        /// <param name="onRent">每次从池借出时的回调。常用于随机颜色、随机属性。</param>
        /// <param name="onReturn">每次归还入池时的回调。常用于卸载挂载的订阅 / 运行时引用。</param>
        /// <param name="maxIdle">允许的最大空闲实例数（超出的归还调用会走 Dispose 真正释放）。禁止填 int.MaxValue 作为长期策略。</param>
        /// <param name="preallocate">预分配实例数（预热避免首波卡顿）。</param>
        /// <param name="poolKey">同类型多池时的区分 key（默认为空）。</param>
        public ObjectPool<T> RegisterPool<T>(Func<T>? createFunc = null, Action<T>? onRent = null, Action<T>? onReturn = null, int maxIdle = int.MaxValue, int preallocate = 0, string poolKey = "") where T : class
        {
            var key = (typeof(T), poolKey ?? string.Empty);
            return (ObjectPool<T>)_pools.GetOrAdd(key, _ =>
            {
                var pool = new ObjectPool<T>(createFunc, onRent, onReturn, maxIdle);
                if (preallocate > 0) pool.Prewarm(preallocate);
                return pool;
            });
        }

        // ─────────────── 获取池 ───────────────

        public ObjectPool<T>? GetPool<T>(string poolKey = "") where T : class
        {
            if (_pools.TryGetValue((typeof(T), poolKey ?? string.Empty), out var pool))
                return (ObjectPool<T>)pool;
            return null;
        }

        /// <summary>非泛型获取池（反射路径）。</summary>
        public object? GetPool(Type type, string poolKey = "")
        {
            _pools.TryGetValue((type, poolKey ?? string.Empty), out var pool);
            return pool;
        }

        /// <summary>取出或延迟创建对应池。</summary>
        public ObjectPool<T> GetOrCreatePool<T>(string poolKey = "", int maxIdle = int.MaxValue) where T : class, new()
        {
            var key = (typeof(T), poolKey ?? string.Empty);
            return (ObjectPool<T>)_pools.GetOrAdd(key, _ => new ObjectPool<T>(maxIdle: maxIdle));
        }

        // ─────────────── Rent / Return 快捷方法 ───────────────

        public T Rent<T>(string poolKey = "") where T : class, new()
        {
            return GetOrCreatePool<T>(poolKey).Rent();
        }

        public void Return<T>(T item, string poolKey = "") where T : class
        {
            if (item == null) return;
            var pool = GetPool<T>(poolKey);
            if (pool == null)
            {
                // 未注册池：如果是 IPoolable，就按类型去 GetPool 非泛型查一次，避免由于泛型推导错误导致无法归还。
                var raw = GetPool(typeof(T), poolKey);
                if (raw == null)
                {
                    Debug.WriteLine($"[ObjectPoolManager.Return] 未找到 {typeof(T).Name} 池（key='{poolKey}'），已忽略归还。");
                    return;
                }
                // 通过反射调用 Return
                raw.GetType().GetMethod("Return", new[] { typeof(T) })?.Invoke(raw, new object?[] { item });
                return;
            }
            pool.Return(item);
        }

        // ─────────────── 扫描 PooledObjectAttribute 自动注册 ───────────────

        /// <summary>
        /// 扫描给定程序集中所有打了 <see cref="PooledObjectAttribute"/> 的类，按特性配置注册池。
        /// 仅注册「无参构造可用」的类型；失败时写 Debug 输出，不抛异常。
        /// </summary>
        public int ScanAssembly(Assembly assembly)
        {
            if (assembly == null) return 0;
            int registered = 0;
            Type[] types;
            try { types = assembly.GetTypes(); }
            catch (ReflectionTypeLoadException ex) { types = ex.Types.Where(t => t != null).ToArray()!; }

            foreach (var t in types)
            {
                if (t.IsAbstract || t.IsInterface || !t.IsClass) continue;
                var attr = t.GetCustomAttribute<PooledObjectAttribute>();
                if (attr == null) continue;
                try
                {
                    RegisterByType(t, attr.PoolKey, attr.Preallocate, attr.MaxIdle);
                    registered++;
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[ObjectPoolManager.ScanAssembly] 注册 {t.Name} 失败：{ex.Message}");
                }
            }
            return registered;
        }

        /// <summary>非泛型注册池。</summary>
        public object RegisterByType(Type type, string poolKey = "", int preallocate = 0, int maxIdle = int.MaxValue)
        {
            if (type == null) throw new ArgumentNullException(nameof(type));
            var key = (type, poolKey ?? string.Empty);
            return _pools.GetOrAdd(key, _ =>
            {
                var poolType = typeof(ObjectPool<>).MakeGenericType(type);
                var ctor = poolType.GetConstructor(new[]
                {
                    typeof(Func<>).MakeGenericType(type),
                    typeof(Action<>).MakeGenericType(type),
                    typeof(Action<>).MakeGenericType(type),
                    typeof(int)
                });
                if (ctor == null) throw new InvalidOperationException($"未找到 ObjectPool<{type.Name}> 的构造函数。");

                // createFunc：Activator.CreateInstance
                var createDelegateType = typeof(Func<>).MakeGenericType(type);
                Delegate? create = null;
                try
                {
                    var method = new Func<object?>(() => Activator.CreateInstance(type, true)).GetMethodInfo();
                    create = method.CreateDelegate(createDelegateType, null);
                }
                catch
                {
                    // 无法构建时延迟在 Rent 时再抛
                }

                object? pool = create != null
                    ? ctor.Invoke(new object?[] { create, null, null, maxIdle })
                    : ctor.Invoke(new object?[] { null, null, null, maxIdle });

                if (preallocate > 0)
                {
                    var prewarm = poolType.GetMethod("Prewarm");
                    prewarm?.Invoke(pool, new object[] { preallocate });
                }
                return pool!;
            });
        }

        // ─────────────── 清理 / 诊断 ───────────────

        public void ClearType<T>(string poolKey = "")
        {
            var key = (typeof(T), poolKey ?? string.Empty);
            if (_pools.TryRemove(key, out var pool))
            {
                // 移除池注册 + 清空当前空闲实例
                var clear = pool.GetType().GetMethod("Clear");
                clear?.Invoke(pool, null);
            }
        }

        /// <summary>
        /// 只清空 T 池中的「空闲」实例并释放内存，不注销池注册本身。
        /// 下次 Rent 仍然会沿用原池的 maxIdle / onRent / onReturn / createFunc 等配置。
        /// 适用于 UI 的「释放内存」按钮或关卡切换后降低内存水位的场景。
        /// </summary>
        public void ClearTypeIdle<T>(string poolKey = "") where T : class
        {
            var pool = GetPool<T>(poolKey);
            pool?.Clear();
        }

        /// <summary>
        /// 只清空当前所有池中的「空闲」实例，不注销任何池注册。
        /// 之后的 Rent / Return 仍走原有已注册的池，保留 maxIdle / 预热 / 工厂等配置。
        /// 适合用于用户点击「清空池 / 释放」这类临时降低内存水位的操作。
        /// </summary>
        public void ClearAllIdle()
        {
            foreach (var kv in _pools)
            {
                var clear = kv.Value.GetType().GetMethod("Clear");
                clear?.Invoke(kv.Value, null);
            }
        }

        /// <summary>
        /// 彻底清除所有对象池注册信息 + 清空所有空闲实例。
        /// 调用后所有先前 RegisterPool 的池（包括 maxIdle / onRent / onReturn / preallocate / createFunc）都会丢失，
        /// 下次 Rent 时会按默认参数重新注册（通常 maxIdle = int.MaxValue，无预热）。
        /// 仅适用于引擎关闭 / 全局资源彻底卸载，不适合作为「释放内存」按钮。
        /// 若只想暂时清空空闲实例保留注册，请使用 <see cref="ClearAllIdle"/>。
        /// </summary>
        public void ClearAll()
        {
            foreach (var kv in _pools)
            {
                var clear = kv.Value.GetType().GetMethod("Clear");
                clear?.Invoke(kv.Value, null);
            }
            _pools.Clear();
        }

        /// <summary>返回所有池的诊断快照，用于调试面板。</summary>
        public IReadOnlyList<PoolStats> GetStats()
        {
            var list = new List<PoolStats>(_pools.Count);
            foreach (var kv in _pools)
            {
                var p = kv.Value;
                var t = p.GetType();
                list.Add(new PoolStats
                {
                    TypeName = kv.Key.Type.FullName ?? kv.Key.Type.Name,
                    PoolKey = kv.Key.Key,
                    IdleCount = (int?)t.GetProperty("IdleCount")?.GetValue(p) ?? 0,
                    MaxIdle = (int?)t.GetProperty("MaxIdle")?.GetValue(p) ?? 0,
                    RentCount = (long?)t.GetProperty("RentCount")?.GetValue(p) ?? 0,
                    ReturnCount = (long?)t.GetProperty("ReturnCount")?.GetValue(p) ?? 0,
                    CreateCount = (long?)t.GetProperty("CreateCount")?.GetValue(p) ?? 0,
                    DropCount = (long?)t.GetProperty("DropCount")?.GetValue(p) ?? 0,
                });
            }
            return list;
        }
    }

    /// <summary>对象池运行时统计快照。</summary>
    public sealed class PoolStats
    {
        public string TypeName { get; init; } = string.Empty;
        public string PoolKey { get; init; } = string.Empty;
        public int IdleCount { get; init; }
        public int MaxIdle { get; init; }
        public long RentCount { get; init; }
        public long ReturnCount { get; init; }
        public long CreateCount { get; init; }
        public long DropCount { get; init; }
        public long InUse => RentCount - ReturnCount;
        public double HitRate => RentCount == 0 ? 0 : (RentCount - CreateCount) * 1.0 / RentCount;
    }
}
