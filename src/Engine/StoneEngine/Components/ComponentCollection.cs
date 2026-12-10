using Microsoft.Xna.Framework;
using StoneEngine.Core;
using StoneEngine.Nodes;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace StoneEngine.Components
{
    /// <summary>
    /// 组件集合：管理挂载到节点上的所有 <see cref="IComponent"/>。
    /// 支持 [UniqueComponent] 类型去重（重复添加抛 <see cref="InvalidOperationException"/>）、
    /// [RequiredComponent] 类型禁止移除、按类型查询（<see cref="Get{T}"/> / <see cref="GetAll{T}"/>），
    /// 以及维护「按 UpdateOrder 排序的可更新组件列表」供 Node 每帧驱动。
    /// 添加/移除时触发 <see cref="Added"/> / <see cref="Removed"/> 事件。
    /// <para>
    /// <b>本类标注了 <see cref="EngineBottomAttribute"/>（类型级）</b>：它是节点组件表本体，
    /// <b>public继承 <see cref="Collection{T}"/></b> ⇒ 脚本若能拿到实例即可 <c>Clear()</c> /
    /// <c>RemoveAt()</c> 直接破坏节点结构。标注只封「脚本主动调用」，引擎内部使用不受影响。
    /// </para>
    /// </summary>
    [EngineBottom(EngineBottomCategory.Traversal,
        "节点组件表本体，继承 Collection<IComponent>，脚本可直接 Clear()/RemoveAt() 破坏节点结构。"
        + "脚本请用 Node.Components 的查询与 Node.AddComponent/RemoveComponent 做结构变更。")]
    public class ComponentCollection : Collection<IComponent>
    {
        private readonly Dictionary<Type, IComponent> _uniqueComponents = new();
        private readonly Node? _hostNode;

        private List<IComponent> _updateOrderedComponents = new List<IComponent>();   // 缓存排序后的完整列表

        private Dictionary<IComponent, int> _cachedUpdateOrder = new Dictionary<IComponent, int>(); // 记录每个可更新组件的上次UpdateOrder
        
        private bool _updateOrderDirty = true;

        /// <summary>
        /// 创建组件集合。
        /// </summary>
        /// <param name="hostNode">宿主节点，用于检查特性是否对该节点生效。</param>
        public ComponentCollection(Node? hostNode = null)
        {
            _hostNode = hostNode;
        }

        /// <summary>
        /// 检查组件的特性是否对指定节点生效。
        /// </summary>
        /// <typeparam name="TAttribute">特性类型</typeparam>
        /// <param name="componentType">组件类型</param>
        /// <param name="node">目标节点</param>
        /// <returns>是否生效</returns>
        internal static bool IsComponentAttributeActiveForNode<TAttribute>(Type componentType, Node node) where TAttribute : Attribute
        {
            var attr = (TAttribute?)Attribute.GetCustomAttribute(componentType, typeof(TAttribute));
            if (attr == null) return false;

            var targetNodeTypeProperty = typeof(TAttribute).GetProperty(nameof(UniqueComponentAttribute.TargetNodeType));
            if (targetNodeTypeProperty == null) return true;

            var targetType = targetNodeTypeProperty.GetValue(attr) as Type;
            if (targetType == null) return true;

            return targetType.IsInstanceOfType(node);
        }

        /// <summary>
        /// 当组件被添加到集合后触发的事件
        /// </summary>
        public event EventHandler<ComponentCollectionEventArgs> Added;

        /// <summary>
        /// 当组件从集合内部删除后触发的事件
        /// </summary>
        public event EventHandler<ComponentCollectionEventArgs> Removed;

        /// <summary>
        /// 根据指定类型从集合中查找并返回一个与之相同类型的组件，指定的类型必须实现IComponent接口，如果未找到有效元素则返回默认结果
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <returns></returns>
        public T Get<T>() where T : IComponent
        {
            if (_uniqueComponents.TryGetValue(typeof(T), out var comp))
            {
                return (T)comp;
            }
            return Items.OfType<T>().FirstOrDefault(); 
        }

        /// <summary>
        /// 根据指定类型从集合中查找并返回所有与之相同类型的组件，指定的类型必须实现IComponent接口
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <returns></returns>
        public IEnumerable<T> GetAll<T>() where T : class, IComponent
        {
            return Items.OfType<T>();
        }

        protected override void InsertItem(int index, IComponent item)
        {

            Type type = item.GetType();
            // 功能节点白名单：Transform / ScriptComponent 等 IUniversalComponent 不受限制。
            if (_hostNode != null && item is not IUniversalComponent)
            {
                var onlyAccept = (OnlyAcceptComponentAttribute?)Attribute.GetCustomAttribute(
                    _hostNode.GetType(), typeof(OnlyAcceptComponentAttribute), inherit: true);
                if (onlyAccept != null && !onlyAccept.Allows(type))
                {
                    throw new InvalidOperationException(
                        $"节点 '{_hostNode.GetType().Name}' 只接受 [{string.Join(", ", onlyAccept.Types.Select(t => t.Name))}] " +
                        $"，不能添加组件 '{type.Name}'。");
                }
            }

            if (Attribute.IsDefined(type, typeof(UniqueComponentAttribute)))
            {
                // 只有当特性对当前宿主节点生效时才检查唯一性
                if (_hostNode == null || IsComponentAttributeActiveForNode<UniqueComponentAttribute>(type, _hostNode))
                {
                    if (_uniqueComponents.ContainsKey(type))
                    {
                        throw new InvalidOperationException($"Component '{type.Name}' is unique and already exists on node '{_uniqueComponents[type].MountNode?.Name ?? "unknown"}'.");
                    }
                    _uniqueComponents[type] = item;
                }
            }
            base.InsertItem(index, item);
            OnAdded(this, new ComponentCollectionEventArgs(item));
            // 如果组件需要更新，则加入可更新列表并标记脏
            // （驱动面优先，兼容期回退旧接口）
            if (IsUpdateableComponent(item))
            {
                _updateOrderDirty = true;
            }
        }

        protected override void RemoveItem(int index)
        {
            IComponent item = Items[index];
            Type type = item.GetType();
            if (Attribute.IsDefined(type, typeof(RequiredComponentAttribute)))
            {
                // 只有当特性对当前宿主节点生效时才禁止移除
                if (_hostNode == null || IsComponentAttributeActiveForNode<RequiredComponentAttribute>(type, _hostNode))
                {
                    throw new InvalidOperationException($"Component '{type.Name}' is required and cannot be removed from node '{item.MountNode?.Name ?? "unknown"}'.");
                }
            }
            if (_uniqueComponents.ContainsKey(type))
            {
                _uniqueComponents.Remove(type);
            }
            base.RemoveItem(index);
            OnRemoved(this, new ComponentCollectionEventArgs(item));
            // 如果组件曾在可更新列表中，需要重新筛选
            if (IsUpdateableComponent(item))
            {
                _updateOrderDirty = true;
            }
        }

        protected override void ClearItems()
        {
            for (int i = 0; i < Count; i++)
            {
                OnRemoved(this, new ComponentCollectionEventArgs(Items[i]));
            }
            base.ClearItems();
        }

        protected virtual void OnAdded(object sender, ComponentCollectionEventArgs e)
        {
            Added?.Invoke(sender, e);
        }

        protected virtual void OnRemoved(object sender, ComponentCollectionEventArgs e)
        {
            Removed?.Invoke(sender, e);
        }

        internal IReadOnlyList<IComponent> GetUpdateOrderedComponents()
        {
            EnsureOrdered();
            return _updateOrderedComponents;
        }

        private void EnsureOrdered()
        {
            // 1. 如果有增删标记，直接重建全列表
            if (_updateOrderDirty)
            {
                RebuildFullOrderedList();
                return;
            }

            // 2. 检查所有可更新组件的 UpdateOrder 是否有变化（O(n)）
            bool orderChanged = false;
            foreach (var comp in Items)
            {
                // 业务面优先（脚本可写的那两个）；兼容期回退旧接口
                if (comp is IUpdatableSettings us && us.Enabled)
                {
                    if (!_cachedUpdateOrder.TryGetValue(comp, out var last) || last != us.UpdateOrder)
                    {
                        orderChanged = true;
                        break;
                    }
                }
                else if (comp is IFixedUpdateableSettings fs && fs.Enabled)
                {
                    if (!_cachedUpdateOrder.TryGetValue(comp, out var last) || last != fs.UpdateOrder)
                    {
                        orderChanged = true;
                        break;
                    }
                }
                else if (comp is IUpdatable external && external is IComponent)
                {
                    if (!_cachedUpdateOrder.TryGetValue((IComponent)comp, out var last2)
                        || last2 != external.UpdateOrder)
                    {
                        orderChanged = true;
                        break;
                    }
                }
                else if (comp is IFixedUpdatable fixedExternal && fixedExternal is IComponent)
                {
                    if (!_cachedUpdateOrder.TryGetValue((IComponent)comp, out var last3)
                        || last3 != fixedExternal.UpdateOrder)
                    {
                        orderChanged = true;
                        break;
                    }
                }
                else if (comp is IUpdateable upd && upd is IComponent ic)
                {
                    if (!_cachedUpdateOrder.TryGetValue(ic, out var last) || last != upd.UpdateOrder)
                    {
                        orderChanged = true;
                        break;
                    }
                }
                else if (comp is IFixedUpdateable fup && fup is IComponent ic2)
                {
                    if (!_cachedUpdateOrder.TryGetValue(ic2, out var last) || last != fup.UpdateOrder)
                    {
                        orderChanged = true;
                        break;
                    }
                }
            }

            if (orderChanged)
            {
                RebuildFullOrderedList();
            }
        }

        private void RebuildFullOrderedList()
        {
            // 分离可更新组件和其他组件
            var updateableList = new List<IComponent>();
            var othersList = new List<IComponent>();

            foreach (var comp in Items)
            {
                if (IsUpdateableComponent(comp))
                {
                    updateableList.Add(comp);
                }
                else
                {
                    othersList.Add(comp);
                }
            }

            // 对可更新组件进行排序
            updateableList.Sort((a, b) =>
            {
                int orderA = GetUpdateOrder(a);
                int orderB = GetUpdateOrder(b);
                bool aNeg = orderA < 0;
                bool bNeg = orderB < 0;
                if (aNeg != bNeg) return aNeg ? -1 : 1;
                return orderB.CompareTo(orderA);
            });

            // 构建完整列表：可更新组件在前，其他组件在后
            _updateOrderedComponents.Clear();
            _updateOrderedComponents.AddRange(updateableList);
            _updateOrderedComponents.AddRange(othersList);

            // 更新缓存字典
            _cachedUpdateOrder.Clear();
            foreach (var comp in updateableList)
            {
                _cachedUpdateOrder[comp] = GetUpdateOrder(comp);
            }

            _updateOrderDirty = false;
        }

        /// <summary>
        /// 取组件的更新排序值。<b>业务面接口优先</b>（脚本可读写的那两个），
        /// 其后是外部兼容面（<see cref="IUpdatable"/> / <see cref="IFixedUpdatable"/>），
        /// 最后兼容期回退旧契约。
        /// </summary>
        /// <param name="component">目标组件。</param>
        /// <returns>排序值（数值越小越先执行）。</returns>
        private static int GetUpdateOrder(IComponent component)
        {
            // 优先读业务面（直连阶段脚本改这两个属性即生效）
            if (component is IUpdatableSettings us) return us.UpdateOrder;
            if (component is IFixedUpdateableSettings fs) return fs.UpdateOrder;
            // 外部兼容面（脚本/游戏自定义组件）
            if (component is IUpdatable up) return up.UpdateOrder;
            if (component is IFixedUpdatable fup) return fup.UpdateOrder;
            // 兼容期回退：旧接口（仅 get）
            if (component is IUpdateable upd) return upd.UpdateOrder;
            if (component is IFixedUpdateable legacy) return legacy.UpdateOrder;
            throw new InvalidOperationException("Component does not support UpdateOrder");
        }

        /// <summary>
        /// 判定组件是否参与「可更新组件」排序分组。
        /// <b>内部驱动面优先</b>（<see cref="IUpdatableDriver"/> / <see cref="IFixedUpdateDriver"/>），
        /// 其次是外部兼容面（<see cref="IUpdatable"/> / <see cref="IFixedUpdatable"/>），
        /// 最后兼容期回退旧契约。
        /// </summary>
        /// <param name="component">目标组件。</param>
        /// <returns>参与排序返回 true。</returns>
        private static bool IsUpdateableComponent(IComponent component) =>
            component is IUpdatableDriver || component is IFixedUpdateDriver
            || component is IUpdatable || component is IFixedUpdatable
            || component is IUpdateable || component is IFixedUpdateable; // 兼容期回退
    }

    /// <summary>组件集合变化事件参数，携带发生变化的组件。</summary>
    public class ComponentCollectionEventArgs : EventArgs
    {
        /// <summary>发生添加/移除的组件。</summary>
        public IComponent Component { get; }

        /// <summary>构造事件参数。</summary>
        /// <param name="component">相关组件。</param>
        public ComponentCollectionEventArgs(IComponent component)
        {
            Component = component;
        }
    }
}
