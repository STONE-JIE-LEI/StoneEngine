using System;
using System.Diagnostics;
using StoneEngine.Core.Pooling;
using StoneEngine.Nodes;

namespace StoneEngine.Pooling
{
    /// <summary>
    /// 针对 Node 子树的对象池扩展方法，用于让场景代码从 ObjectPoolManager 中获取 / 归还节点，
    /// 并在必要时将节点自动挂到指定父节点下。默认父节点为 Scene 的根节点。
    /// </summary>
    public static class NodePoolingExtensions
    {
        /// <summary>
        /// 从对象池取出一个类型为 <typeparamref name="T"/> 的节点并挂到 Scene.Root 下。
        /// 若对应池尚未注册，则自动注册（使用无参构造 + 特性 <see cref="PooledObjectAttribute"/> 的参数）。
        /// </summary>
        /// <typeparam name="T">节点类型（需 public 无参构造）。</typeparam>
        /// <param name="scene">所属场景（节点挂到其根节点下）。</param>
        /// <param name="poolKey">池别名（与注册时一致）。</param>
        /// <returns>借出的节点实例（已挂载到根节点）。</returns>
        public static T SpawnFromPool<T>(this Scene scene, string poolKey = "") where T : Node, new()
        {
            if (scene == null) throw new ArgumentNullException(nameof(scene));
            return SpawnFromPool<T>(scene, scene.Nodes.Root, poolKey);
        }

        /// <summary>
        /// 从对象池取出一个节点并挂到指定父节点下。
        /// </summary>
        /// <typeparam name="T">节点类型（需 public 无参构造）。</typeparam>
        /// <param name="scene">所属场景。</param>
        /// <param name="parent">目标父节点。</param>
        /// <param name="poolKey">池别名。</param>
        /// <returns>借出的节点实例（已挂载到 <paramref name="parent"/> 下）。</returns>
        public static T SpawnFromPool<T>(this Scene scene, Node parent, string poolKey = "") where T : Node, new()
        {
            if (scene == null) throw new ArgumentNullException(nameof(scene));
            if (parent == null) throw new ArgumentNullException(nameof(parent));

            var mgr = ObjectPoolManager.Instance;
            var pool = mgr.GetPool<T>(poolKey);
            if (pool == null)
            {
                // 尝试读取特性参数
                var attr = (PooledObjectAttribute?)Attribute.GetCustomAttribute(typeof(T), typeof(PooledObjectAttribute));
                int preallocate = attr?.Preallocate ?? 0;
                int maxIdle = attr?.MaxIdle ?? int.MaxValue;
                string registeredKey = !string.IsNullOrEmpty(attr?.PoolKey) ? attr.PoolKey : poolKey ?? string.Empty;
                pool = mgr.RegisterPool<T>(
                    createFunc: static () => new T(),
                    maxIdle: maxIdle,
                    preallocate: preallocate,
                    poolKey: registeredKey
                );
            }

            var node = pool.Rent();
            try
            {
                parent.AddChild(node);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[NodePoolingExtensions.SpawnFromPool] {typeof(T).Name} 挂载失败，归还池：{ex.Message}");
                pool.Return(node);
                throw;
            }
            return node;
        }

        /// <summary>
        /// 将节点归还到对象池。会先从父节点摘下，再走 OnReturnedToPool 流程。
        /// 若对应池不存在（本节点从未通过池化生成），则退化为从父节点 Remove + Dispose。
        /// </summary>
        /// <typeparam name="T">节点类型。</typeparam>
        /// <param name="scene">所属场景。</param>
        /// <param name="node">要归还的节点。</param>
        /// <param name="poolKey">池别名。</param>
        public static void DespawnToPool<T>(this Scene scene, T node, string poolKey = "") where T : Node
        {
            if (scene == null) throw new ArgumentNullException(nameof(scene));
            if (node == null) return;

            var mgr = ObjectPoolManager.Instance;
            var pool = mgr.GetPool<T>(poolKey);
            if (pool == null)
            {
                // 未注册池：降级为 Remove + Dispose
                if (node.Parent != null)
                {
                    node.Parent.RemoveChild(node);
                }
                ((StoneEngine.Core.IEngineDisposable)node).Dispose();
                return;
            }
            // ObjectPool<T>.Return 内部会调用 node.OnReturnedToPool()，其已负责从父节点摘除
            pool.Return(node);
        }

        /// <summary>
        /// 在场景初始化时显式注册节点池（批量、可指定预热数量、最大空闲数、自定义工厂）。
        /// </summary>
        /// <typeparam name="T">节点类型（需 public 无参构造）。</typeparam>
        /// <param name="scene">所属场景。</param>
        /// <param name="createFunc">自定义构造工厂（默认 <c>new T()</c>）。</param>
        /// <param name="onAfterSpawn">借出后回调（等价 onRent）。</param>
        /// <param name="onBeforeDespawn">归还前回调（等价 onReturn）。</param>
        /// <param name="maxIdle">最大空闲数。</param>
        /// <param name="preallocate">预热数量。</param>
        /// <param name="poolKey">池别名。</param>
        /// <returns>注册的池。</returns>
        public static ObjectPool<T> RegisterNodePool<T>(this Scene scene, Func<T>? createFunc = null, Action<T>? onAfterSpawn = null, Action<T>? onBeforeDespawn = null, int maxIdle = int.MaxValue, int preallocate = 0, string poolKey = "") where T : Node, new()
        {
            if (scene == null) throw new ArgumentNullException(nameof(scene));
            return ObjectPoolManager.Instance.RegisterPool(
                createFunc ?? (static () => new T()),
                onRent: onAfterSpawn,
                onReturn: onBeforeDespawn,
                maxIdle: maxIdle,
                preallocate: preallocate,
                poolKey: poolKey
            );
        }
    }
}
