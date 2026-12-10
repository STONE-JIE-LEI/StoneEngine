using System;
using System.Collections.Generic;
using System.Linq;
using StoneEngine.Core;

namespace StoneEngine.GUI
{
    /// <summary>
    /// 控件集合：管理 <see cref="Control"/> 子项的有序集合。
    /// <para>
    /// ★ 2026-12-02（B3）：继承 <see cref="EngineCollection{T}"/>，获得
    /// <c>Added / Removed / Replaced / Cleared</c> 四个变更事件；并把原本只存在于
    /// <c>Control.AddControl</c> 里的级联逻辑下沉到集合钩子，使
    /// <c>parent.Controls.Add(child)</c> 与 <c>parent.AddControl(child)</c> <b>行为完全一致</b>
    /// （设置父引用、分配 ZOrder、递归传播 Desktop 引用）。
    /// </para>
    /// <para>
    /// <b>为什么控件集合仍然公开</b>：GUI 建树 API（<c>Controls.Add</c>）是对标 WinForms 的
    /// 公开契约，是 UI 代码的核心写法；收口会让所有建树代码改写却不增加安全性。
    /// 改为"缝合入口"：集合钩子已保证任何 Add/Remove 路径都走同一套校验与级联，
    /// 因此公开集合不再是不受控的裸容器。
    /// </para>
    /// </summary>
    public class ControlCollection : EngineCollection<Control>
    {
        private readonly Control? _owner;

        /// <summary>创建控件集合。</summary>
        /// <param name="owner">宿主控件（用于设置子控件的 <c>Parent</c> 与 Desktop 传播）；桌面级集合传 null。</param>
        public ControlCollection(Control? owner = null) => _owner = owner;

        /// <summary>
        /// 插入前校验：空引用、自引用、跨桌面、已有其他父容器、祖先环 —— 全部拒绝。
        /// </summary>
        /// <param name="item">待插入控件。</param>
        protected override void ValidateInsert(Control item)
        {
            if (item == null) throw new ArgumentNullException(nameof(item));
            if (_owner == null) return;

            if (ReferenceEquals(item, _owner))
                throw new InvalidOperationException("[ControlCollection] 控件不能把自己加为自己的子控件。");

            if (item.Desktop != null && _owner.Desktop != null && !ReferenceEquals(item.Desktop, _owner.Desktop))
                throw new InvalidOperationException("Cannot add controls that already exist in another desktop.");

            if (item.Parent != null && !ReferenceEquals(item.Parent, _owner))
                throw new InvalidOperationException(
                    $"控件 '{item.Name}' 已属于其他父容器，请先从原父容器 RemoveControl 后再添加。");

            // 防环：_owner 不能是 item 的后代（否则把祖先挂到自己的子树里）
            for (Control? p = _owner.Parent; p != null; p = p.Parent)
            {
                if (ReferenceEquals(p, item))
                    throw new InvalidOperationException(
                        $"[ControlCollection] 不能把祖先控件 '{item.Name}' 加为自己的子控件（会形成环）。");
            }
        }

        /// <inheritdoc />
        protected override void InsertItem(int index, Control item)
        {
            ValidateInsert(item);

            if (_owner != null)
            {
                // 顺序与旧 AddControl 一致：先挂父（触发锚定），再分配 ZOrder，最后传播 Desktop。
                item.Parent = _owner;
                item.ZOrder = Count > 0 ? this[Count - 1].ZOrder + 1 : 0;
                Control.SetDesktopRecursive(item, _owner.Desktop);
            }

            base.InsertItem(index, item);
        }

        /// <inheritdoc />
        protected override void RemoveItem(int index)
        {
            Control item = this[index];

            // 旧 RemoveControl 的 ZOrder 收拢规则：移除的不是最上层时，其后的兄弟整体 -1。
            if (Count > 1 && item.ZOrder != this.Max(c => c.ZOrder))
            {
                for (int i = index + 1; i < Count; i++)
                {
                    this[i].ZOrder--;
                }
            }

            base.RemoveItem(index);

            if (_owner != null)
            {
                Control.SetDesktopRecursive(item, null);
                item.Parent = null;
            }
        }
    }
}
