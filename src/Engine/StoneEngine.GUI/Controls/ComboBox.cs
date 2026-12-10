using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine;
using StoneEngine.Rendering.Text;
using System;
using System.Collections.Generic;
using System.Linq;

namespace StoneEngine.GUI.Controls
{
    /// <summary>
    /// 下拉组合框控件：显示当前选中项文本，点击右侧下拉按钮展开选项列表，点击选项完成选择。
    /// 选项由 <see cref="ComboBoxItem"/> 承载（可绑定任意业务对象），选择变化触发 <see cref="SelectedIndexChanged"/>。
    /// </summary>
    public partial class ComboBox : Control
    {
        /// <summary>启用裁剪的光栅状态（下拉列表超出控件区域时裁剪）。</summary>

        /// <summary>下拉列表是否展开。</summary>
        protected bool isDropdownVisible = false;

        /// <summary>当前选中项索引（-1 = 未选择）。</summary>
        protected int selectedIndex = -1;

        /// <summary>鼠标是否悬停在下拉按钮上。</summary>
        protected bool isDropHover = false;

        /// <summary>内部选择变化事件（对外暴露为 <see cref="SelectedIndexChanged"/>）。</summary>
        protected event EventHandler selectedIndexChanged;

        /// <summary>选项列表。</summary>
        protected List<ComboBoxItem> items = new List<ComboBoxItem>();

        /// <inheritdoc/>
        public override ControlType ControlType => ControlType.ClippingControl;

        /// <summary>选项文本字体（未显式设置时，由挂载回退解析为父容器或桌面默认字体）。</summary>
        public override IFont Font { get => base.Font; set => base.Font = value; }

        private Color? _foregroundColor;

        /// <summary>选项文本颜色（null = 跟随主题 Text）。</summary>
        public Color ForegroundColor { get => _foregroundColor ?? Theme.Text; set => _foregroundColor = value; }

        private Color? _itemHoverBackgroundColor;

        /// <summary>下拉项**悬停**背景色（null = 跟随主题 AccentSubtle）。与选中色分开配置。</summary>
        public Color ItemHoverBackgroundColor
        {
            get => _itemHoverBackgroundColor ?? Theme.AccentSubtle;
            set => _itemHoverBackgroundColor = value;
        }

        private Color? _selectedItemBackgroundColor;

        /// <summary>选中项/悬停项的背景色（null = 跟随主题 AccentSubtle）。</summary>
        public Color SelectedItemBackgroundColor { get => _selectedItemBackgroundColor ?? Theme.AccentSubtle; set => _selectedItemBackgroundColor = value; }

        /// <summary>下拉列表是否展开（编辑期驱动/查询用）。</summary>
        public bool IsDropDownOpen => isDropdownVisible;

        /// <summary>下拉列表的绝对矩形（未展开时为空），编辑期命中/高亮用。</summary>
        public Rectangle DropDownArea
        {
            get
            {
                if (!isDropdownVisible) return Rectangle.Empty;
                UpdateItemsPosition();
                return DropListBounds;
            }
        }

        /// <summary>
        /// 展开/收起下拉（编辑期直接驱动；运行时仍走 <c>OnClicked</c>）。
        /// 展开时同步刷新各项折行、定位并置顶，避免绘图溢出后被后画控件盖住。
        /// </summary>
        public void SetDropDownOpen(bool open)
        {
            if (isDropdownVisible == open) return;
            isDropdownVisible = open;
            if (!open) return;
            for (int i = 0; i < items.Count; i++)
            {
                items[i].UpdateLines();
                items[i].IsMouseHover = false;
            }
            if (SelectedObject != null) SelectedObject.IsMouseHover = true;
            UpdateItemsPosition();
            BringToFront();
        }

        /// <summary>命中下拉项：返回项索引（-1 = 未展开或未命中）。</summary>
        public int HitTestDropDownItem(Point absolutePoint)
        {
            if (!isDropdownVisible) return -1;
            UpdateItemsPosition();
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i].Bounds.Contains(absolutePoint)) return i;
            }
            return -1;
        }

        /// <summary>按索引选中并收起下拉（编辑期点选列表项用）。</summary>
        public bool CommitDropDownSelection(int index)
        {
            if (index < 0 || index >= items.Count) return false;
            SelectedIndex = index;
            isDropdownVisible = false;
            return true;
        }

        /// <summary>右侧下拉按钮区域边界。</summary>
        private Rectangle DropBounds
        {
            get
            {
                const int DROOP_WIDTH = 30;
                var scaledSize = new Point(DROOP_WIDTH, Size.Y);
                var position = new Point(AbsoluteLocation.X + Size.X - DROOP_WIDTH, AbsoluteLocation.Y);
                return new Rectangle(position, scaledSize);
            }
        }

        /// <summary>展开后下拉列表区域边界。</summary>
        private Rectangle DropListBounds
        {
            get
            {
                var totalHeight = items.Sum(comboBoxItem => comboBoxItem.Bounds.Height);
                return new Rectangle(BoxBounds.X, BoxBounds.Bottom + 5, BoxBounds.Width, totalHeight);
            }
        }

        /// <summary>主显示框区域边界。</summary>
        private Rectangle BoxBounds
        {
            get
            {
                return new Rectangle(AbsoluteLocation, Size);
            }
        }

        /// <summary>选中文本显示区域边界（不含下拉按钮区）。</summary>
        private Rectangle DisplayTextBounds
        {
            get { return new Rectangle(BoxBounds.X, BoxBounds.Y, BoxBounds.Width - DropBounds.Width, BoxBounds.Height); }
        }

        /// <summary>控件总边界（下拉展开时包含下拉列表部分）。</summary>
        public override Rectangle Bounds
        {
            get
            {
                if (!isDropdownVisible)
                {
                    return base.Bounds;
                }
                return new Rectangle(AbsoluteLocation, new Point(BoxBounds.Width, BoxBounds.Height + DropListBounds.Height + 5));
            }
        }

        private Color? _hoverDropColor;

        /// <summary>下拉按钮悬停高亮色（null = 跟随主题 AccentSubtle）。</summary>
        /// <summary>右侧下拉按钮的悬停背景色（null = 跟随主题 AccentSubtle）。</summary>
        public Color DropButtonHoverColor
        {
            get => _hoverDropColor ?? Theme.AccentSubtle;
            set => _hoverDropColor = value;
        }

        /// <summary>下拉按钮区域的悬停态（编辑态由宿主驱动：桌面输入被禁用时控件自身收不到鼠标）。</summary>
        public bool IsDropButtonHovered
        {
            get => isDropHover;
            set => isDropHover = value;
        }

        /// <summary>某绝对点是否落在右侧下拉按钮区域内（编辑态命中用）。</summary>
        public bool DropButtonContains(Point absolutePoint) => DropBounds.Contains(absolutePoint);

        /// <summary>当前选中项索引（-1 = 未选择；赋值自动切换选中状态并触发 <see cref="SelectedIndexChanged"/>）。</summary>
        public int SelectedIndex
        {
            get => selectedIndex;
            set
            {
                if (value >= 0 && value < items.Count)
                {
                    if (selectedIndex != -1 && SelectedObject != null)
                    {
                        SelectedObject.IsSelected = false;
                    }
                    selectedIndex = value;
                    if (SelectedObject != null)
                    {
                        SelectedObject.IsSelected = true;
                    }
                    OnSelectedIndexChanged(this, EventArgs.Empty);
                }
            }
        }

        /// <summary>当前选中项绑定的业务对象（未选择时为 null）。</summary>
        public object SelectedItem => SelectedObject?.Item;

        /// <summary>当前选中项文本（未选择时为空字符串）。</summary>
        public string SelectedText => SelectedObject?.Text ?? string.Empty;

        /// <summary>当前选中项控件（内部辅助）。</summary>
        private ComboBoxItem SelectedObject => selectedIndex >= 0 && selectedIndex < items.Count ? items[selectedIndex] : null;

        /// <summary>显示文本（当前选中项文本，未选择时为空）。</summary>
        public string Text
        {
            get
            {
                return SelectedObject != null ? SelectedObject.Text : string.Empty;
            }
        }

        /// <summary>显示文本测量尺寸（像素）。</summary>
        public Point TextSize
        {
            get
            {
                // 资产构建期 Font 可能还没解析（先设 Text 后挂载）：用等宽估算兜底，避免整个编辑器崩。
                if (Font == null) return new Point(Math.Max(8, (Text?.Length ?? 0) * 8), 20);
                return Font.MeasureString(Text).ToPoint();
            }
        }

        /// <summary>选中项变化时触发。</summary>
        public event EventHandler SelectedIndexChanged
        {
            add { selectedIndexChanged += value; }
            remove { selectedIndexChanged -= value; }
        }

        /// <summary>创建下拉组合框（默认 400×45、主题配色）。</summary>
        /// <param name="font">选项文本字体（可为 null，挂载时回退父容器或桌面默认字体）。</param>
        public ComboBox(IFont font = null)
        {
            Font = font;
            Size = new Point(400, 45);
        }

        /// <summary>组合框背景色主题回退：输入表面色。</summary>
        protected override Color DefaultBackgroundColor => Theme.SurfaceInput;

        /// <summary>添加一个选项（首个选项自动选中）。</summary>
        /// <param name="text">显示文本。</param>
        /// <param name="item">绑定的业务对象（可为 null）。</param>
        public void AddItem(string text, object item)
        {
            var itemControl = new ComboBoxItem(this)
            {
                Text = text,
                Item = item,
            };
            items.Add(itemControl);
            if (items.Count == 1)
            {
                SelectedIndex = 0;
            }
        }

        /// <summary>清空所有选项（选中索引复位为 -1）。资产重建/活预览同步用。</summary>
        public void ClearItems()
        {
            items.Clear();
            selectedIndex = -1;
        }

        /// <summary>
        /// 挂载到桌面后重新折行所有选项：选项可能是在未挂载（Font 未解析）时由资产构建填进来的，
        /// 那时刻意跳过折行（否则 MeasureString NRE），这里补一次。
        /// </summary>
        protected internal override void OnGotDesktop(object sender, EventArgs e)
        {
            base.OnGotDesktop(sender, e);
            foreach (ComboBoxItem item in items) item.UpdateLines();
        }

        /// <inheritdoc/>
        protected override void UpdateCore(GameTime gameTime, ref InputState input)
        {
            base.UpdateCore(gameTime, ref input);
            // base.Update 会派发 OnClicked 等事件，处理器可能移除本控件（如主题切换重建 UI），移除后停止处理
            if (Desktop == null) return;
            // ★ 主动判定（原来只有"离开就清"，全靠 OnMouseMove 置位。
            //   但**编辑模式不该有悬停反馈**：GUI 编辑期 Desktop.InputEnabled=false，这里直接跳过。
            isDropHover = Desktop.InputEnabled
                && DropBounds.Contains(Desktop.ScreenLocationToDesign(CurrentMouseState.Position));
            if (isDropdownVisible)
            {
                UpdateItemsPosition();
            }
        }

        /// <summary>点击处理：切换下拉展开/收起；点击列表项时选中并收起。</summary>
        protected internal override void OnClicked(object sender, ClickEventArgs e)
        {
            if (items.Count > 0)
            {
                if (DropBounds.Contains(Desktop.ScreenLocationToDesign(CurrentMouseState.Position)))
                {
                    isDropdownVisible = !isDropdownVisible;
                    if (isDropdownVisible)
                    {
                        for (int i = 0; i < items.Count; i++)
                        {
                            items[i].UpdateLines();
                            items[i].IsMouseHover = false;
                        }
                        if (SelectedObject != null)
                            SelectedObject.IsMouseHover = true;
                        BringToFront();
                    }
                }
                if (DropListBounds.Contains(Desktop.ScreenLocationToDesign(CurrentMouseState.Position)))
                {
                    for (int i = 0; i < items.Count; i++)
                    {
                        if (items[i].Bounds.Contains(Desktop.ScreenLocationToDesign(CurrentMouseState.Position)) && (Desktop.HoveredControl == GetTopParent() || Desktop.HoveredControl == this))
                        {
                            SelectedIndex = i;
                            isDropdownVisible = false;
                        }
                    }
                }
            }
            base.OnClicked(sender, e);
        }

        /// <inheritdoc/>
        protected override void DrawCore(GameTime gameTime, UIDrawContext ctx)
        {
            // 1. 主框 + 下拉按钮 + 下拉列表：继承祖先裁剪（下拉列表刻意不裁剪到控件自身——
            //    展开时必须能溢出控件边界）
            ctx.BeginBatch();
            {
                // ★ 主框自己按圆角画：外层圆角遮罩在展开时会跟着 Bounds（含下拉列表）变大，
                //   主框会从圆角退回矩形（用户报障）。这里自己画圆角后与外层遮罩无关。
                int boxRadius = HasRoundedCorners ? AppearanceEffect.EffectiveRadius(BoxBounds) : 0;
                if (boxRadius > 0)
                {
                    ctx.FillRoundedRectangle(BoxBounds, boxRadius, BackgroundColor);
                    DrawBackgroundImageLayer(ctx.SpriteBatch, BoxBounds);
                }
                else
                {
                    ctx.FillRectangle(BoxBounds, BackgroundColor);
                    DrawBackgroundImageLayer(ctx.SpriteBatch, BoxBounds);
                    ctx.DrawRectangle(BoxBounds, BorderColor);
                }
                // —— 下拉按钮区：悬停高亮与边框样式/圆角无关 ——
                // ★ 原来这两件事都塞在 `if (!HasRoundedCorners)` + `BorderStyle == Normal` 里，
                //   而 ComboBox 一旦配了圆角外观（资产默认就这样），整段被跳过 ⇒
                //   **悬停色从来没被画出来过**（用户反复反馈"没有任何作用"的真因）。
                if (isDropHover)
                {
                    // 直角矩形填充即可：右侧两个圆角由主框外观遮罩统一裁出。
                    // 这里再叠一层圆角遮罩会把整块按钮变成胶囊、还会盖住主框右角（用户反馈"改成全圆角了"）。
                    ctx.FillRectangle(DropBounds, DropButtonHoverColor);
                }
                if (HasRoundedCorners)
                {
                    ctx.DrawLine(new Vector2(DropBounds.Left, DropBounds.Top + 4),
                        new Vector2(DropBounds.Left, DropBounds.Bottom - 4), BorderColor, 1f);
                }
                else if (BorderStyle == BorderStyle.Normal)
                {
                    ctx.DrawRectangle(DropBounds, BorderColor);
                }
                else
                {
                    ctx.DrawLine(new Vector2(DropBounds.Left, DropBounds.Top + 4),
                        new Vector2(DropBounds.Left, DropBounds.Bottom - 4), BorderColor, 1f);
                }
                // 绘制下拉指示符
                Vector2 linePosition = new Vector2(BoxBounds.X + BoxBounds.Width - 15, BoxBounds.Y + BoxBounds.Height / 2f);
                DrawHorizontalLine(ctx, linePosition);

                if (isDropdownVisible)
                {
                    // ★ 绘制前必须重算一次：编辑态桌面 Update 不跑，Location 会全停在 (0,0)，
                    //   表现为"所有选项文字叠在 ComboBox 原本的位置"。
                    UpdateItemsPosition();
                    for (int i = 0; i < items.Count; i++)
                    {
                        items[i].Render(gameTime, ctx);
                    }
                    ctx.DrawRectangle(DropListBounds, BorderColor);
                }
            }
            ctx.EndBatch();

            // 2. 显示文本：裁剪到文本显示区（PushClip 自动与祖先裁剪取交集）
            using (ctx.PushClip(DisplayTextBounds))
            {
                ctx.BeginBatch();
                {
                    Vector2 textPosition = new Vector2(BoxBounds.X + 10, BoxBounds.Y + (BoxBounds.Height - Font.LineSpacing) / 2f);
                    ctx.DrawString(Font, Text, textPosition, ForegroundColor);
                }
                ctx.EndBatch();
            }

            // 3. 边框（不受裁剪影响）
            if (BorderStyle == BorderStyle.Normal)
            {
                ctx.BeginBatch();
                int borderRadius = HasRoundedCorners ? AppearanceEffect.EffectiveRadius(BoxBounds) : 0;
                if (borderRadius > 0)
                {
                    // 圆角边框只描主框（与背景同一半径），展开时形状不变。
                    RoundedRectangleMask.DrawBorder(ctx.SpriteBatch, BoxBounds, borderRadius, BorderColor, 1f);
                }
                else
                {
                    // 方角：展开时 Bounds 会包含下拉列表，只描主框，避免下拉被框成一整块。
                    ctx.DrawRectangle(isDropdownVisible ? BoxBounds : Bounds, BorderColor, thickness: 1, layerDepth: 0);
                }
                ctx.EndBatch();
            }
        }

        /// <summary>绘制下拉指示横线（位于下拉按钮中央）。</summary>
        protected void DrawHorizontalLine(UIDrawContext ctx, Vector2 position)
        {
            // 绘制横线
            const float lineLength = 20f;
            const float lineThickness = 2f;
            Vector2 startPoint = position - new Vector2(lineLength / 2, 0);
            Vector2 endPoint = position + new Vector2(lineLength / 2, 0);
            ctx.DrawLine(startPoint, endPoint, ForegroundColor, lineThickness);
        }

        /// <summary>下拉展开时逐项排列位置（从主框底部向下堆叠）。</summary>
        protected void UpdateItemsPosition()
        {
            int itemY = BoxBounds.Height + 5;
            // 兜底行高：字体缺失/文本为空时 item.Height 可能为 0，
            // 那样所有项会堆在同一个 Y 上（"所有选项文字叠在 ComboBox 原地"）。
            int fallbackHeight = Math.Max(16, (int)(Font?.LineSpacing ?? 20f));
            foreach (var item in items)
            {
                item.Location = new Point(0, itemY);
                int height = item.Height;
                if (height <= 0) height = fallbackHeight;
                itemY += height;
            }
        }

        /// <summary>鼠标移动：更新下拉按钮悬停态与选项悬停态。</summary>
        protected internal override void OnMouseMove(object sender, MouseEventArgs e)
        {
            if (DropBounds.Contains(Desktop.ScreenLocationToDesign(CurrentMouseState.Position)) && (Desktop.HoveredControl == GetTopParent() || Desktop.HoveredControl == this))
            {
                isDropHover = true;
            }
            if (isDropdownVisible)
            {
                if (DropListBounds.Contains(Desktop.ScreenLocationToDesign(CurrentMouseState.Position)) && (Desktop.HoveredControl == GetTopParent() || Desktop.HoveredControl == this))
                {
                    for (int i = 0; i < items.Count; i++)
                    {
                        if (!items[i].Bounds.Contains(Desktop.ScreenLocationToDesign(CurrentMouseState.Position)) || !(Desktop.HoveredControl == GetTopParent() || Desktop.HoveredControl == this))
                        {
                            items[i].IsMouseHover = false;
                        }
                        else if (items[i].Bounds.Contains(Desktop.ScreenLocationToDesign(CurrentMouseState.Position)) && (Desktop.HoveredControl == GetTopParent() || Desktop.HoveredControl == this))
                        {
                            items[i].IsMouseHover = true;
                        }
                    }
                }
            }
            base.OnMouseMove(sender, e);
        }

        /// <inheritdoc/>
        protected internal override void OnEnter(object sender, EventArgs e)
        {
            base.OnEnter(sender, e);
        }

        /// <inheritdoc/>
        protected internal override void OnLeave(object sender, EventArgs e)
        {
            base.OnLeave(sender, e);
        }

        /// <summary>触发 <see cref="SelectedIndexChanged"/> 并广播可绑定属性变化（供数据绑定使用）。</summary>
        protected internal virtual void OnSelectedIndexChanged(object sender, EventArgs e)
        {
            selectedIndexChanged?.Invoke(sender, e);
            RaiseBindablePropertyChanged(nameof(SelectedIndex));
        }
    }

    /// <summary>
    /// 组合框单项：承载显示文本（支持 \n 多行与超宽自动折行）与绑定的业务对象，
    /// 由 <see cref="ComboBox"/> 在展开时统一渲染。
    /// </summary>
    public class ComboBoxItem
    {
        /// <summary>显示文本。</summary>
        protected string _text;

        /// <summary>折行后的文本行集合。</summary>
        protected List<string> _lines;

        /// <summary>行距系数（相对字体行高）。</summary>
        protected readonly float _lineSpacing = 1.0f;

        /// <summary>所属组合框。</summary>
        protected ComboBox _comboBox;

        /// <summary>显示文本（赋值时自动重新折行）。</summary>
        public string Text
        {
            get { return _text; }
            set
            {
                _text = value;
                UpdateLines();
            }
        }

        /// <summary>绑定的业务对象（可为任意类型）。</summary>
        public object Item { get; set; }

        /// <summary>相对组合框的位置偏移。</summary>
        public Point Location { get; set; }

        /// <summary>鼠标是否悬停在本项上。</summary>
        public bool IsMouseHover { get; set; }

        /// <summary>创建组合框项。</summary>
        /// <param name="comboBox">所属组合框。</param>
        public ComboBoxItem(ComboBox comboBox)
        {
            _comboBox = comboBox;
            _lines = new List<string>();
        }

        /// <summary>是否当前选中项。</summary>
        public bool IsSelected { get; set; }

        private Color? _selectedItemBackgroundColor;

        /// <summary>选中/悬停背景色（null = 跟随所属组合框主题的 Accent）。</summary>
        public Color SelectedItemBackgroundColor { get => _selectedItemBackgroundColor ?? _comboBox.Theme.Accent; set => _selectedItemBackgroundColor = value; }

        /// <summary>文本测量尺寸（像素）。</summary>
        public Point TextSize
        {
            get
            {
                if (_comboBox.Font == null) return new Point(Math.Max(8, (Text?.Length ?? 0) * 8), 20);
                return _comboBox.Font.MeasureString(Text).ToPoint();
            }
        }

        /// <summary>项在世界坐标的边界。</summary>
        public Rectangle Bounds
        {
            get
            {
                return new Rectangle(_comboBox.AbsoluteLocation + Location, Size);
            }
        }

        /// <summary>项尺寸（多行时按行数×行距计算，否则贴合文本）。</summary>
        public Point Size
        {
            get
            {
                if (_lines.Count > 1)
                {
                    float spacing = _comboBox.Font?.LineSpacing ?? 20f;
                    return new Point(_comboBox.Width, (int)(spacing * _lines.Count * _lineSpacing));
                }
                return new Point(_comboBox.Width, TextSize.Y);
            }
        }

        /// <summary>宽度（像素）。</summary>
        public int Width { get { return Size.X; } }

        /// <summary>高度（像素）。</summary>
        public int Height { get { return Size.Y; } }

        /// <summary>渲染该项（背景 + 悬停高亮 + 多行文本）。</summary>
        public void Render(GameTime gameTime, UIDrawContext ctx)
        {
            ctx.FillRectangle(Bounds, _comboBox.BackgroundColor);
            if (IsMouseHover)
            {
                ctx.FillRectangle(Bounds, _comboBox.ItemHoverBackgroundColor);
            }
            if (_lines.Count > 0 && _comboBox.Font != null)
            {
                float lineHeight = _comboBox.Font.LineSpacing;
                float startX = Bounds.X + 10;
                float startY = Bounds.Y;
                for (int i = 0; i < _lines.Count; i++)
                {
                    ctx.DrawString(
                       _comboBox.Font,
                        _lines[i],
                        new Vector2(startX, startY + i * lineHeight * _lineSpacing),
                        _comboBox.ForegroundColor
                    );
                }
            }
        }

        /// <summary>按 \n 拆段并逐段折行，重建 <see cref="_lines"/>。</summary>
        internal void UpdateLines()
        {
            if (!string.IsNullOrEmpty(Text))
            {
                _lines.Clear();
                // ★ 未挂载（Font 尚未解析）时不做折行：构建资产/编辑器预览会在 AddControl 之前
                //   填选项，此时 MeasureString 会 NRE（曾导致下拉项全部丢失）。挂载时 OnGotDesktop 重折行。
                if (_comboBox.Font == null)
                {
                    foreach (string raw in Text.Split('\n'))
                    {
                        if (!string.IsNullOrEmpty(raw)) _lines.Add(raw);
                    }
                    return;
                }
                // 将文本按换行符分割
                var paragraphs = Text.Split(new char[] { '\n' }, StringSplitOptions.None);
                foreach (string paragraph in paragraphs)
                {
                    if (!string.IsNullOrEmpty(paragraph))
                    {
                        // 处理每一段文本
                        ProcessParagraph(paragraph);
                    }
                }
            }
        }

        /// <summary>单段文本按宽度折行（递归处理超出部分）。</summary>
        private void ProcessParagraph(string paragraph)
        {
            Vector2 paragraphSize = _comboBox.Font.MeasureString(paragraph);
            Vector2 averageSize = paragraphSize / paragraph.Length;
            int excessIndex = -1;   //记录首个超出的字符的索引
            for (int i = 0; i < paragraph.Length; i++)
            {
                if (i * averageSize.X >= Bounds.Width - averageSize.X / 2 - 10)
                {
                    excessIndex = i;
                    break;
                }
            }
            if (excessIndex != -1)
            {
                //对超出的部分进行分割
                string result = paragraph.Substring(0, excessIndex);
                string excess = paragraph.Substring(excessIndex);
                _lines.Add(result);
                ProcessParagraph(excess);
            }
            else
            {
                _lines.Add(paragraph);
                return;
            }
        }
    }
}
