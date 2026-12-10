using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;

namespace StoneEngine.Core.Pooling
{
    /// <summary>
    /// 通用泛型对象池。线程安全（ConcurrentStack），支持：
    /// <list type="bullet">
    /// <item>自定义构造工厂 <c>createFunc</c>（默认 new T()）</item>
    /// <item>可选的 <c>onRent / onReturn</c> 钩子（除了 IPoolable 自身回调外附加调用）</item>
    /// <item>最大空闲数上限：超过后归还的实例直接丢弃，避免内存无限增长</item>
    /// <item>批量预热（Prewarm）</item>
    /// </list>
    /// </summary>
    /// <typeparam name="T">被池化元素的类型，必须是引用类型。</typeparam>
    public class ObjectPool<T> where T : class
    {
        private readonly ConcurrentStack<T> _stack;
        private readonly Func<T> _createFunc;
        private readonly Action<T>? _onRent;
        private readonly Action<T>? _onReturn;

        private int _currentIdle;   // 当前空闲计数（与 ConcurrentStack.Count 近似，避免重复枚举）
        private readonly int _maxIdle;
        private readonly bool _isPoolable;

        public int MaxIdle => _maxIdle;
        public int IdleCount => _currentIdle;
        public Type ItemType => typeof(T);

        private long _rentCount;
        private long _returnCount;
        private long _createCount;
        private long _dropCount;

        public long RentCount => _rentCount;
        public long ReturnCount => _returnCount;
        public long CreateCount => _createCount;
        public long DropCount => _dropCount;

        public ObjectPool(Func<T>? createFunc = null, Action<T>? onRent = null, Action<T>? onReturn = null, int maxIdle = int.MaxValue)
        {
            _stack = new ConcurrentStack<T>();
            _createFunc = createFunc ?? (() => Activator.CreateInstance<T>() ?? throw new InvalidOperationException($"无法创建池化类型 {typeof(T).Name} 的实例（无默认构造或返回 null）。"));
            _onRent = onRent;
            _onReturn = onReturn;
            _maxIdle = maxIdle > 0 ? maxIdle : int.MaxValue;
            _isPoolable = typeof(IPoolable).IsAssignableFrom(typeof(T));
        }

        /// <summary>从池中取出一个实例；池空时新建。</summary>
        public T Rent()
        {
            T? item;
            if (_stack.TryPop(out item))
            {
                System.Threading.Interlocked.Decrement(ref _currentIdle);
            }
            else
            {
                item = _createFunc();
                System.Threading.Interlocked.Increment(ref _createCount);
            }

            System.Threading.Interlocked.Increment(ref _rentCount);

            try
            {
                if (_isPoolable && item is IPoolable poolable)
                    poolable.IsInUse = true;
                _onRent?.Invoke(item);
                if (_isPoolable && item is IPoolable p2)
                    p2.OnRentedFromPool();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[ObjectPool<{typeof(T).Name}>.Rent] 钩子异常：{ex.Message}");
            }

            return item!;
        }

        /// <summary>归还实例到池中。若已达最大空闲数则丢弃。禁止重复归还同一个实例。</summary>
        public void Return(T item)
        {
            if (item == null) return;

            if (_isPoolable && item is IPoolable poolable)
            {
                if (!poolable.IsInUse)
                {
                    Debug.WriteLine($"[ObjectPool<{typeof(T).Name}>.Return] 警告：尝试重复归还或归还从未借出的实例（IsInUse=false）。");
                    return;
                }
            }

            try
            {
                if (_isPoolable && item is IPoolable p1)
                    p1.OnReturnedToPool();
                _onReturn?.Invoke(item);
                if (_isPoolable && item is IPoolable p2)
                    p2.IsInUse = false;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[ObjectPool<{typeof(T).Name}>.Return] 钩子异常：{ex.Message}");
            }

            System.Threading.Interlocked.Increment(ref _returnCount);

            if (_currentIdle < _maxIdle)
            {
                _stack.Push(item);
                System.Threading.Interlocked.Increment(ref _currentIdle);
            }
            else
            {
                // 超出空闲上限 → 丢弃，尝试让 GC 回收
                System.Threading.Interlocked.Increment(ref _dropCount);
                if (item is IDisposable d)
                {
                    try { d.Dispose(); } catch (Exception ex) { Debug.WriteLine($"[ObjectPool<{typeof(T).Name}>.Return] Dispose 异常：{ex.Message}"); }
                }
            }
        }

        /// <summary>预分配 count 个空闲实例放入池中。</summary>
        public void Prewarm(int count)
        {
            if (count <= 0) return;
            count = Math.Min(count, _maxIdle);
            for (int i = 0; i < count; i++)
            {
                T item = _createFunc();
                System.Threading.Interlocked.Increment(ref _createCount);
                if (_isPoolable && item is IPoolable p) p.IsInUse = false;
                _stack.Push(item);
                System.Threading.Interlocked.Increment(ref _currentIdle);
            }
        }

        /// <summary>清空池中所有空闲实例（对实现了 IDisposable 的实例进行 Dispose）。</summary>
        public void Clear()
        {
            while (_stack.TryPop(out var item))
            {
                System.Threading.Interlocked.Decrement(ref _currentIdle);
                if (item is IDisposable d)
                {
                    try { d.Dispose(); } catch { /* 忽略 */ }
                }
            }
        }
    }
}
