using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace StoneEngine.Nodes
{
    /// <summary>
    /// 节点子集合：继承 <see cref="Collection{T}"/>，在插入/移除/清空时触发
    /// <see cref="Added"/> / <see cref="Removed"/> 事件（NodeTree 与 Node 据此做订阅、初始化与卸载）。
    /// 移除只读节点会抛 <see cref="InvalidOperationException"/>。
    /// </summary>
    public class NodeCollection : Collection<Node>
    {
        /// <summary>节点加入集合时触发。</summary>
        public event EventHandler<NodeCollectionEventArgs> Added;

        /// <summary>节点从集合移除时触发。</summary>
        public event EventHandler<NodeCollectionEventArgs> Removed;

        /// <summary>浅拷贝克隆集合（共享节点引用）。</summary>
        /// <returns>新集合。</returns>
        public NodeCollection Clone()
        {
            NodeCollection newCollection = new NodeCollection();
            for(int i = 0; i < Items.Count; i++)
            {
                newCollection.Add(Items[i]);
            }
            return newCollection;
        }

        /// <summary>插入时触发 <see cref="Added"/>。</summary>
        protected override void InsertItem(int index, Node item)
        {
            base.InsertItem(index, item);
            OnAdded(this, new NodeCollectionEventArgs(item));
        }

        /// <summary>移除时触发 <see cref="Removed"/>（只读节点抛异常）。</summary>
        protected override void RemoveItem(int index)
        {
            Node item = Items[index];
            if (item.IsReadOnly)
            {
                throw new InvalidOperationException($"Cannot remove read-only node '{item.Name}'.");
            }
            base.RemoveItem(index);
            OnRemoved(this, new NodeCollectionEventArgs(item));
        }

        /// <summary>清空时逐项触发 <see cref="Removed"/>。</summary>
        protected override void ClearItems()
        {
            for (int i = 0; i < Count; i++)
            {
                OnRemoved(this, new NodeCollectionEventArgs(Items[i]));
            }
            base.ClearItems();
        }

        /// <summary>触发 <see cref="Added"/>。</summary>
        protected virtual void OnAdded(object sender, NodeCollectionEventArgs e)
        {
            Added?.Invoke(sender, e);
        }

        /// <summary>触发 <see cref="Removed"/>。</summary>
        protected virtual void OnRemoved(object sender, NodeCollectionEventArgs e)
        {
            Removed?.Invoke(sender, e);
        }
    }

    /// <summary>节点集合变化事件参数，携带相关节点。</summary>
    public class NodeCollectionEventArgs : EventArgs
    {
        /// <summary>发生变化的节点。</summary>
        public Node Node { get; }
        
        /// <summary>构造事件参数。</summary>
        /// <param name="node">相关节点。</param>
        public NodeCollectionEventArgs(Node node)
        {
            Node = node;
        }
    }
}
