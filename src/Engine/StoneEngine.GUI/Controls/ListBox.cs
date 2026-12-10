using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine;
using StoneEngine.Rendering.Text;
using System;
using System.Collections;
using System.Collections.Generic;

namespace StoneEngine.GUI.Controls
{
    /// <summary>
    /// 列表控件：垂直排列一组可选项，支持悬停高亮、单选、滚轮滚动与数据绑定。
    /// 自渲染控件（非容器）：项不是子控件，由本控件统一测量/命中/绘制。
    /// </summary>
    public partial class ListBox : Control
    {
        protected readonly List<ListBoxItem> items = new List<ListBoxItem>();
        protected int selectedIndex = -1;
        protected int hoverIndex = -1;
        protected float verticalOffset = 0;
        protected event EventHandler selectedIndexChanged;

        public override ControlType ControlType => ControlType.ClippingControl;

        /// <summary>文本与边框的水平内边距（像素）。</summary>
        protected const float ItemPaddingX = 8f;

        /// <summary>每项的额外垂直内边距（像素），项高 = LineSpacing + ItemPaddingY*2。</summary>
        public const float ItemPaddingY = 4f;

        /// <summary>项文本字体（未显式设置时，由挂载回退解析为父容器或桌面默认字体）。</summary>
        public override IFont Font { get => base.Font; set => base.Font = value; }

        private Color? _foregroundColor;

        /// <summary>常规项文本颜色（null = 跟随主题 Text）。</summary>
        public Color ForegroundColor { get => _foregroundColor ?? Theme.Text; set => _foregroundColor = value; }

        private Color? _selectedForegroundColor;

        /// <summary>选中项文本颜色（null = 跟随主题 Text）。</summary>
        public Color SelectedForegroundColor { get => _selectedForegroundColor ?? Theme.Text; set => _selectedForegroundColor = value; }

        private Color? _selectedItemBackgroundColor;

        /// <summary>选中项背景色（null = 跟随主题 AccentSubtle）。</summary>
        public Color SelectedItemBackgroundColor { get => _selectedItemBackgroundColor ?? Theme.AccentSubtle; set => _selectedItemBackgroundColor = value; }

        private Color? _hoverBackgroundColor;

        /// <summary>悬停项背景色（null = 跟随主题 AccentMuted）。</summary>
        public Color HoverBackgroundColor { get => _hoverBackgroundColor ?? Theme.AccentMuted; set => _hoverBackgroundColor = value; }

        /// <summary>选择模式（当前仅支持单选/不可选）。</summary>
        public ListBoxSelectionMode SelectionMode { get; set; } = ListBoxSelectionMode.Single;

        private Color? _selectedMarkColor;

        /// <summary>选中的高亮条颜色（左侧竖条标记，null = 跟随主题 Accent）。</summary>
        public Color SelectedMarkColor { get => _selectedMarkColor ?? Theme.Accent; set => _selectedMarkColor = value; }

        /// <summary>当前选中项索引（-1 = 未选中）。</summary>
        public int SelectedIndex
        {
            get => selectedIndex;
            set
            {
                if (value >= -1 && value < items.Count && value != selectedIndex)
                {
                    selectedIndex = value;
                    EnsureSelectedVisible();
                    OnSelectedIndexChanged(this, EventArgs.Empty);
                }
            }
        }

        /// <summary>当前选中项关联的数据对象（未选中为 null）。</summary>
        public object SelectedItem => selectedIndex >= 0 && selectedIndex < items.Count ? items[selectedIndex].Value : null;

        /// <summary>当前选中项的显示文本（未选中为空字符串）。</summary>
        public string SelectedText => selectedIndex >= 0 && selectedIndex < items.Count ? items[selectedIndex].Text : string.Empty;

        /// <summary>项的总数。</summary>
        public int Count => items.Count;

        /// <summary>选中项变化时触发。</summary>
        public event EventHandler SelectedIndexChanged
        {
            add { selectedIndexChanged += value; }
            remove { selectedIndexChanged -= value; }
        }

        public ListBox(IFont font = null)
        {
            Font = font;
            Size = new Point(260, 300);
            BorderStyle = BorderStyle.Normal;
            Name = "ListBox";
        }

        // ---------- 数据源 ----------

        /// <summary>添加一项。text 为显示文本，value 为关联数据（可省略，默认等于 text）。</summary>
        public void AddItem(string text, object value = null)
        {
            items.Add(new ListBoxItem { Text = text, Value = value ?? text });
            if (selectedIndex == -1 && SelectionMode == ListBoxSelectionMode.Single && items.Count == 1)
            {
                SelectedIndex = 0;
            }
        }

        /// <summary>批量填充数据源（清空后逐项添加）。itemToString 为空时调用 ToString()。</summary>
        public void SetItems(IEnumerable source, Func<object, string> itemToString = null)
        {
            items.Clear();
            selectedIndex = -1;
            hoverIndex = -1;
            verticalOffset = 0;
            if (source != null)
            {
                foreach (var obj in source)
                {
                    items.Add(new ListBoxItem
                    {
                        Text = itemToString != null ? itemToString(obj) : obj?.ToString() ?? string.Empty,
                        Value = obj,
                    });
                }
            }
            if (SelectionMode == ListBoxSelectionMode.Single && items.Count > 0)
            {
                SelectedIndex = 0;
            }
            else
            {
                OnSelectedIndexChanged(this, EventArgs.Empty);
            }
        }

        /// <summary>移除指定索引的项；若移除的是选中项，选中项顺延或清空。</summary>
        public void RemoveItemAt(int index)
        {
            if (index < 0 || index >= items.Count) return;
            items.RemoveAt(index);
            if (items.Count == 0)
            {
                selectedIndex = -1;
                verticalOffset = 0;
                OnSelectedIndexChanged(this, EventArgs.Empty);
            }
            else if (index < selectedIndex)
            {
                selectedIndex--;
                OnSelectedIndexChanged(this, EventArgs.Empty);
            }
            else if (index == selectedIndex)
            {
                selectedIndex = Math.Min(selectedIndex, items.Count - 1);
                EnsureSelectedVisible();
                OnSelectedIndexChanged(this, EventArgs.Empty);
            }
            hoverIndex = -1;
            ClampScroll();
        }

        /// <summary>清空所有项。</summary>
        public void Clear()
        {
            items.Clear();
            selectedIndex = -1;
            hoverIndex = -1;
            verticalOffset = 0;
            OnSelectedIndexChanged(this, EventArgs.Empty);
        }

        // ---------- 布局辅助 ----------

        /// <summary>单项高度：字号行高 + 上下内边距（未挂载时 Font 为 null，用默认行高兜底）。</summary>
        public float ItemHeight => (Font?.LineSpacing ?? 20f) + ItemPaddingY * 2;

        /// <summary>内容总高度。</summary>
        protected float TotalHeight => items.Count * ItemHeight;

        /// <summary>内容区（扣除边框内侧）。</summary>
        protected Rectangle ContentBounds => new Rectangle(Bounds.X + 1, Bounds.Y + 1, Bounds.Width - 2, Bounds.Height - 2);

        /// <summary>滚动偏移 clamp：内容顶部不超过内容区顶部，底部不超过内容区底部（内容小于视口时归零）。</summary>
        protected void ClampScroll()
        {
            if (TotalHeight <= ContentBounds.Height)
            {
                verticalOffset = 0;
                return;
            }
            // verticalOffset <= 0；内容底部 = ContentBounds.Bottom + verticalOffset >= ContentBounds.Bottom
            float minOffset = ContentBounds.Height - TotalHeight; // 负值
            if (verticalOffset > 0) verticalOffset = 0;
            if (verticalOffset < minOffset) verticalOffset = minOffset;
        }

        /// <summary>选中项滚出可视区时（代码设置 SelectedIndex），滚动使其可见。</summary>
        protected void EnsureSelectedVisible()
        {
            if (selectedIndex < 0 || selectedIndex >= items.Count) return;
            float itemTop = selectedIndex * ItemHeight + verticalOffset;
            float itemBottom = itemTop + ItemHeight;
            if (itemTop < 0)
            {
                verticalOffset += -itemTop;
            }
            else if (itemBottom > ContentBounds.Height)
            {
                verticalOffset -= itemBottom - ContentBounds.Height;
            }
            ClampScroll();
        }

        /// <summary>鼠标位置对应的项索引；不在任何项上返回 -1。</summary>
        protected int HitTestIndex(Point designPosition)
        {
            Rectangle content = ContentBounds;
            if (!content.Contains(designPosition)) return -1;
            float localY = designPosition.Y - content.Y - verticalOffset;
            int index = (int)(localY / ItemHeight);
            if (index < 0 || index >= items.Count) return -1;
            return index;
        }

        // ---------- 更新 ----------

        protected override void UpdateCore(GameTime gameTime, ref InputState input)
        {
            base.UpdateCore(gameTime, ref input);
            // base.Update 会派发 OnClicked 等事件，处理器可能移除本控件（如主题切换重建 UI），移除后停止处理
            if (Desktop == null) return;

            Point mouse = Desktop.ScreenLocationToDesign(CurrentMouseState.Position);
            bool isHover = Bounds.Contains(mouse) && Desktop.HoveredControl == this;

            // 悬停高亮
            hoverIndex = isHover ? HitTestIndex(mouse) : -1;

            // 滚轮滚动
            if (isHover)
            {
                int scrollDelta = CurrentMouseState.ScrollWheelValue - PreviousMouseState.ScrollWheelValue;
                if (scrollDelta != 0)
                {
                    // 标准化：每滚轮档位（120）滚动 3 项
                    int delta = (int)Math.Round(scrollDelta / 120f * 3 * ItemHeight);
                    if (delta != 0)
                    {
                        verticalOffset += delta;
                        ClampScroll();
                    }
                    // 内容可滚动时消费本帧滚轮，阻止冒泡到父级滚动容器（Panel AutoScroll）
                    if (TotalHeight > ContentBounds.Height)
                    {
                        Desktop.WheelConsumed = true;
                    }
                }
            }
        }

        protected internal override void OnClicked(object sender, ClickEventArgs e)
        {
            if (SelectionMode == ListBoxSelectionMode.Single && Desktop != null)
            {
                Point mouse = Desktop.ScreenLocationToDesign(CurrentMouseState.Position);
                int index = HitTestIndex(mouse);
                if (index >= 0 && index != selectedIndex)
                {
                    SelectedIndex = index;
                }
            }
            base.OnClicked(sender, e);
        }

        protected internal virtual void OnSelectedIndexChanged(object sender, EventArgs e)
        {
            selectedIndexChanged?.Invoke(sender, e);
            RaiseBindablePropertyChanged(nameof(SelectedIndex));
            RaiseBindablePropertyChanged(nameof(SelectedItem));
        }

        // ---------- 绘制 ----------

        protected override void DrawCore(GameTime gameTime, UIDrawContext ctx)
        {
            // 内容：裁剪到列表范围（PushClip 自动与祖先裁剪取交集）
            using (ctx.PushClip(Bounds))
            {
                ctx.BeginBatch();
                {
                    ctx.FillRectangle(Bounds, BackgroundColor);

                    Rectangle content = ContentBounds;
                    for (int i = 0; i < items.Count; i++)
                    {
                        float y = content.Y + verticalOffset + i * ItemHeight;
                        // 剔除视口外的项
                        if (y + ItemHeight < content.Y || y > content.Bottom) continue;

                        var itemBounds = new Rectangle(content.X, (int)y, content.Width, (int)ItemHeight);
                        bool isSelected = i == selectedIndex && SelectionMode != ListBoxSelectionMode.None;

                        // 背景：选中 > 悬停；最终由控件工作区 RT 遮罩统一裁剪。
                        if (isSelected)
                        {
                            ctx.FillRectangle(itemBounds, SelectedItemBackgroundColor);
                        }
                        else if (i == hoverIndex)
                        {
                            ctx.FillRectangle(itemBounds, HoverBackgroundColor);
                        }

                        // 选中标记：左侧 3px 竖条
                        if (isSelected)
                        {
                            ctx.FillRectangle(
                                new Rectangle(itemBounds.X, itemBounds.Y, 3, itemBounds.Height),
                                SelectedMarkColor);
                        }

                        // 文本：垂直居中
                        float textY = itemBounds.Y + (itemBounds.Height - Font.LineSpacing) / 2f;
                        ctx.DrawString(
                            Font,
                            items[i].Text,
                            new Vector2(itemBounds.X + ItemPaddingX + 3, textY),
                            isSelected ? SelectedForegroundColor : ForegroundColor);
                    }

                    // 占位提示：无项时显示
                    if (items.Count == 0)
                    {
                        ctx.DrawString(
                            Font,
                            "(empty)",
                            new Vector2(content.X + ItemPaddingX, content.Y + ItemPaddingY),
                            Theme.TextMuted);
                    }
                }
                ctx.EndBatch();
            }

            // 边框（不受裁剪影响）
            if (BorderStyle == BorderStyle.Normal)
            {
                ctx.BeginBatch();
                ctx.DrawRectangle(Bounds, BorderColor, thickness: Theme.BorderThickness);
                ctx.EndBatch();
            }
        }
    }

    /// <summary>ListBox 的一个列表项：显示文本 + 关联数据。</summary>
    public class ListBoxItem
    {
        /// <summary>显示文本。</summary>
        public string Text { get; set; }

        /// <summary>绑定的数据对象（未提供时与 Text 相同）。</summary>
        public object Value { get; set; }
    }
}
