using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StoneEngine;
using StoneEngine.Core;
using StoneEngine.GUI;
using StoneEngine.GUI.Controls;
using StoneEngine.Nodes;
using StoneEngine.Rendering;
using StoneEngine.Rendering.Text;
using System;
using System.Linq;

namespace GameDemo
{
    /// <summary>
    /// 组合控件（CompositeControl）演示/自检场景：
    /// 引擎内置 NumericUpDown 数值微调输入框（可编辑 + 步进 + 数值过滤）
    /// 与 PlayerStatusCard 组合状态卡的复用演示。F1 进入，ESC 返回。
    ///
    /// [组合控件清单]
    /// NumericUpDown（引擎内置，基于 CompositeControl）——同类型两实例复用：
    ///   实例 A（整数 0~10，步进 1）/ 实例 B（小数 -5~10，步进 0.25，两位小数）；
    /// PlayerStatusCard（演示场景内定义）——两实例复用，FitToContent 自适应。
    /// [输入过滤]
    /// 输入框仅接受数字字符（负号/小数点按范围与位数放行），其余输入全部拦截；
    /// 回车提交 / ESC 还原 / 失焦自动提交，无效文本自动回退；上下方向键微调。
    /// [单元语义]
    /// 「整体禁用」「整体隐藏」CheckBox → 实例A + 卡A 级联（子控件同步 Enabled/Visible）。
    /// [自检]
    /// Start 时执行 6 项结构/布局/语义断言（Console + 状态标签输出 PASS/FAIL）。
    /// </summary>
    public class CompositeControlDemoScene : Scene
    {
        private Node _uiNode;
        private UIDesktop _uiDesktop;
        private Desktop _desktop;
        private FontStashSharpFont _font;
        private Label _statusLabel;

        private NumericUpDown _numericA;
        private NumericUpDown _numericB;
        private PlayerStatusCard _cardA;
        private PlayerStatusCard _cardB;

        public CompositeControlDemoScene(EngineGame game) : base(game)
        {
        }

        protected override void InitializeCore()
        {
            base.InitializeCore();

            Game.IsMouseVisible = true;
            _font = FontLoader.LoadBuiltinFont(24);
            _font.FontResolutionFactor = 2;

            // UI 桌面：节点 + UIDesktop 桥接组件（渲染进 RenderLayer.UI）
            _uiNode = new Node("CompositeControlUIDesktop");
            AddNode(_uiNode);
            _uiDesktop = _uiNode.AddComponent<UIDesktop>();
            _desktop = _uiDesktop.Desktop;
            _desktop.Theme = UITheme.Dark;
            ScreenClearColor = _desktop.Theme.SurfaceWindow;

            BuildUI();
            RunSelfCheck();
        }

        protected override void Update(GameTime gameTime)
        {
            base.Update(gameTime);

            var kb = Keyboard.GetState();
            // 数值输入框处于输入态时 ESC 用于还原输入（NumericInputBox 消费），
            // 仅在非输入态时 ESC 才退出场景
            bool editing = _desktop.FocusedControl is ITextInputControl textInput && textInput.IsInputting;
            if (kb.IsKeyDown(Keys.Escape) && !editing)
            {
                Game.Scenes.Pop();
            }
        }

        private void SetStatus(string text)
        {
            if (_statusLabel != null) _statusLabel.Text = text;
            Console.WriteLine($"[CompositeControlDemo] {text}");
        }

        // ==================== UI 构建 ====================

        private void BuildUI()
        {
            var desktop = _desktop;

            // 顶部状态栏
            _statusLabel = new Label(_font)
            {
                Name = "StatusLabel",
                Text = "组合控件 + 数值微调输入框演示 —— [ESC] 返回",
                Location = new Point(16, 8),
            };
            desktop.AddControl(_statusLabel);

            BuildNumericGroup(desktop);   // 上：NumericUpDown 数值微调输入框（两实例复用）
            BuildCardGroup(desktop);      // 下：PlayerStatusCard 状态卡 + 单元级联开关
        }

        private void BuildNumericGroup(Desktop desktop)
        {
            var group = new GroupBox(_font)
            {
                Name = "NumericGroup",
                Text = "NumericUpDown 数值微调输入框（同一类型复用两实例）",
                Location = new Point(16, 48),
                Size = new Point(560, 264),
            };
            desktop.AddControl(group);

            // 实例 A：整数
            group.AddControl(new Label(_font)
            {
                Text = "实例 A（整数 0~10，步进 1）",
                Location = new Point(16, 52),
            });

            _numericA = new NumericUpDown(_font)
            {
                Name = "NumericA",
                Location = new Point(16, 90),
                Size = new Point(240, 40),
                Minimum = 0,
                Maximum = 1000,
                Increment = 1,
                DecimalPlaces = 0,
                Value = 3,
            };
            _numericA.ValueChanged += (s, e) =>
                SetStatus($"实例A Value：{e.OldValue} → {e.NewValue}");
            group.AddControl(_numericA);

            // 实例 B：两位小数（允许负数）
            group.AddControl(new Label(_font)
            {
                Text = "实例 B（小数 -5~10，步进 0.25）",
                Location = new Point(16, 154),
            });

            _numericB = new NumericUpDown(_font)
            {
                Name = "NumericB",
                Location = new Point(16, 192),
                Size = new Point(240, 40),
                Minimum = -5,
                Maximum = 10,
                Increment = 0.25m,
                DecimalPlaces = 2,
                Value = 1.5m,
            };
            _numericB.ValueChanged += (s, e) =>
                SetStatus($"实例B Value：{e.OldValue} → {e.NewValue}");
            group.AddControl(_numericB);

            // 右侧操作说明（固定列，不与左侧控件重叠）
            group.AddControl(new Label(_font) { Text = "输入框可直接键入数值", Location = new Point(300, 52) });
            group.AddControl(new Label(_font) { Text = "回车提交 / ESC 还原", Location = new Point(300, 88) });
            group.AddControl(new Label(_font) { Text = "失焦自动提交", Location = new Point(300, 124) });
            group.AddControl(new Label(_font) { Text = "上下方向键微调", Location = new Point(300, 160) });
            
        }

        private void BuildCardGroup(Desktop desktop)
        {
            var group = new GroupBox(_font)
            {
                Name = "CardGroup",
                Text = "PlayerStatusCard 角色状态卡（FitToContent 自适应 + 单元级联）",
                Location = new Point(16, 328),
                Size = new Point(560, 392),
            };
            desktop.AddControl(group);

            // 整体单元开关（只作用于 实例A + 卡A；实例B / 卡B 保持独立 → 互不影响）
            var disableCb = new CheckBox(_font)
            {
                Text = "整体禁用 实例A + 卡A",
                Location = new Point(16, 52),
            };
            disableCb.CheckChanged += (s, e) =>
            {
                _numericA.Enabled = !e.CheckResult;
                _cardA.Enabled = !e.CheckResult;
                SetStatus(e.CheckResult
                    ? "已级联禁用 实例A+卡A（子控件 Enabled 全部为 false，无法交互）"
                    : "已恢复启用 实例A+卡A");
            };
            group.AddControl(disableCb);

            var hideCb = new CheckBox(_font)
            {
                Text = "整体隐藏 实例A + 卡A",
                Location = new Point(16, 88),
            };
            hideCb.CheckChanged += (s, e) =>
            {
                _numericA.Visible = !e.CheckResult;
                _cardA.Visible = !e.CheckResult;
                SetStatus(e.CheckResult
                    ? "已级联隐藏 实例A+卡A（子控件 Visible 全部为 false）"
                    : "已恢复显示 实例A+卡A");
            };
            group.AddControl(hideCb);

            // 卡A 逻辑 API 演示：外部代码无需触碰内部 Label/进度条，只改属性（血条/文本自动同步）
            var hpDown = new Button(_font)
            {
                Text = "HP -20",
                Location = new Point(16, 136),
                Size = new Point(96, 36),
            };
            hpDown.Click += (s, e) => { _cardA.Hp -= 20; SetStatus($"卡A 受击：HP = {_cardA.Hp:0}/{_cardA.MaxHp:0}"); };
            group.AddControl(hpDown);

            var hpUp = new Button(_font)
            {
                Text = "HP +20",
                Location = new Point(122, 136),
                Size = new Point(96, 36),
            };
            hpUp.Click += (s, e) => { _cardA.Hp += 20; SetStatus($"卡A 治疗：HP = {_cardA.Hp:0}/{_cardA.MaxHp:0}"); };
            group.AddControl(hpUp);

            // 右列：状态卡（x=280 避开左侧复选框/按钮文本区，两组互不重叠）
            _cardA = new PlayerStatusCard(_font)
            {
                Name = "CardA",
                Location = new Point(280, 52),
                CharacterName = "战士",
                MaxHp = 100,
                Hp = 100,
            };
            group.AddControl(_cardA);

            _cardB = new PlayerStatusCard(_font)
            {
                Name = "CardB",
                Location = new Point(280, 196),
                CharacterName = "法师",
                MaxHp = 80,
                Hp = 50,
            };
            group.AddControl(_cardB);
        }

        // ==================== 自检 ====================

        private void RunSelfCheck()
        {
            int passed = 0, total = 0;

            // 1) NumericUpDown 子控件结构：- 按钮 + 输入框 + + 按钮
            var buttons = _numericA.FindControls<Button>().ToList();
            var input = _numericA.FindControl<InputBox>();
            Check(
                _numericA.Controls.Count == 3 && buttons.Count == 2 && input != null,
                "NumericUpDown 子控件结构（- 按钮 + InputBox + + 按钮）", ref passed, ref total);

            // 2) 锚定布局：构造后 Size 生效 → 按钮贴边等高、输入框充满中段
            var down = buttons.FirstOrDefault(b => b.Text == "-");
            var up = buttons.FirstOrDefault(b => b.Text == "+");
            bool layoutOk = down != null && up != null
                && down.Location == Point.Zero && down.Height == _numericA.Height
                && up.Location.X + up.Width == _numericA.Width && up.Height == _numericA.Height
                && input.Location.X == NumericUpDown.ButtonWidth + NumericUpDown.Spacing
                && input.Width == _numericA.Width - (NumericUpDown.ButtonWidth + NumericUpDown.Spacing) * 2
                && input.Height == _numericA.Height;
            Check(layoutOk, "锚定布局（按钮贴边等高、输入框充满中段）", ref passed, ref total);

            // 3) 数值钳制
            _numericA.Value = 999m;
            bool clampOk = _numericA.Value == _numericA.Maximum;
            _numericA.Value = -5m;
            clampOk &= _numericA.Value == _numericA.Minimum;
            Check(clampOk, "Value 钳制到 [Minimum, Maximum]", ref passed, ref total);

            // 4) 步进 / 提交解析 / 非法文本还原 / 事件触发
            int fired = 0;
            EventHandler<ValueChangedEventArgs> handler = (s, e) => fired++;
            _numericA.ValueChanged += handler;
            _numericA.Value = 3m;                      // 0 → 3（自检 3 重置后的事件）
            _numericA.UpButton();                      // 3 → 4
            _numericA.UpButton();                      // 4 → 5
            _numericA.DownButton();                    // 5 → 4
            _numericA.Value = 10m;                     // 4 → 10（到顶）
            _numericA.UpButton();                      // 10+1 钳制回 10，不触发事件
            input.Text = "9";                          // 模拟键入
            _numericA.CommitInput();                   // 提交 → 9
            input.Text = "abc";                        // 非法文本（绕过字符过滤模拟粘贴漏网）
            _numericA.CommitInput();                   // 无效 → 还原
            _numericA.ValueChanged -= handler;
            bool stepOk = fired == 6 && _numericA.Value == 9m && input.Text == "9";
            Check(stepOk, "步进 / 提交解析 / 非法文本还原 / 事件计数", ref passed, ref total);

            // 5) 字符过滤：数字放行；负号/小数点按范围与位数放行；小数点仅一次
            var inputB = _numericB.FindControl<InputBox>();
            string savedB = inputB.Text;
            inputB.Text = "1";                       // 构造无小数点文本
            bool filterOk = _numericA.IsInputCharAllowed('7') && _numericA.IsInputCharAllowed('0');
            filterOk &= !_numericA.IsInputCharAllowed('a') && !_numericA.IsInputCharAllowed('-')
                     && !_numericA.IsInputCharAllowed('.');         // A：整数、非负范围 → 字母/负号/小数点全拦
            filterOk &= _numericB.IsInputCharAllowed('.') && _numericB.IsInputCharAllowed('-');
            filterOk &= !_numericB.IsInputCharAllowed('x');         // B：两位小数、允许负数
            inputB.Text = "1.5";
            filterOk &= !_numericB.IsInputCharAllowed('.');         // 已含小数点 → 二次小数点拦截
            inputB.Text = savedB;                                   // 还原
            Check(filterOk, "字符过滤（数字放行；负号/小数点按范围与位数；小数点仅一次）", ref passed, ref total);

            // 6) PlayerStatusCard 结构 + FitToContent（含四周留白）
            var expect = Point.Zero;
            foreach (var c in _cardA.Controls)
            {
                if (!c.Visible) continue;
                expect = new Point(
                    Math.Max(expect.X, c.Location.X + c.Width),
                    Math.Max(expect.Y, c.Location.Y + c.Height));
            }
            Check(
                _cardA.Controls.Count == 3
                    && _cardA.FindControl<HorizontalProgressBar>() != null
                    && _cardA.Size == expect + new Point(12, 12),
                "PlayerStatusCard 结构 + FitToContent 自适应（含留白）", ref passed, ref total);

            // 恢复演示初始值，自检操作不留痕
            _numericA.Value = 3m;

            string result = passed == total ? $"PASS ({passed}/{total})" : $"FAIL ({passed}/{total})";
            Console.WriteLine($"[CompositeControlDemo] self-check {result}");
            SetStatus($"组合控件自检：{result}（结构 / 锚定布局 / 钳制 / 步进提交 / 字符过滤 / FitToContent）");
        }

        private static void Check(bool condition, string name, ref int passed, ref int total)
        {
            total++;
            if (condition)
            {
                passed++;
                Console.WriteLine($"[CompositeControlDemo] self-check 通过：{name}");
            }
            else
            {
                Console.WriteLine($"[CompositeControlDemo] self-check FAIL：{name}");
            }
        }
    }

    /// <summary>
    /// 角色状态卡组合控件：内部由 Label(名字) + Label(HP 数值) + HorizontalProgressBar(血条) 组合，
    /// 构造后 <see cref="CompositeControl.FitToContent"/> 自适应尺寸并补四周留白；
    /// 对外只暴露 <see cref="CharacterName"/> / <see cref="Hp"/> / <see cref="MaxHp"/>，
    /// 赋值自动同步内部子控件（血条填充 + HP 文本）。
    /// 内部布局采用固定行坐标（不用 LayoutsFlags 一次性排布），文本宽度变化不影响布局。
    /// </summary>
    public class PlayerStatusCard : CompositeControl
    {
        private Label _nameLabel;
        private Label _hpLabel;
        private HorizontalProgressBar _hpBar;
        private decimal _maxHp = 100;
        private decimal _hp;

        /// <summary>角色名（同步到内部名字标签）。</summary>
        public string CharacterName
        {
            get => _nameLabel?.Text;
            set { if (_nameLabel != null) _nameLabel.Text = value; }
        }

        /// <summary>当前生命值（同步到血条填充与 HP 文本，自动钳制到 [0, MaxHp]）。</summary>
        public decimal Hp
        {
            get => _hp;
            set { _hp = value; SyncChildren(); }
        }

        /// <summary>最大生命值（同步到血条最大值，自动钳制 ≥1）。</summary>
        public decimal MaxHp
        {
            get => _maxHp;
            set { _maxHp = Math.Max(1, value); SyncChildren(); }
        }

        public PlayerStatusCard(IFont font = null) : base(font)
        {
            BorderStyle = BorderStyle.Normal;   // 卡片视觉：边框让自适应尺寸可见
            FitToContent();
            Size += new Point(12, 12);          // FitToContent 只算到内容边缘，补右/下留白
        }

        protected override void BuildLayout()
        {
            // 固定行坐标：名字 / HP 文本 / 血条三行，左侧统一 12px 内边距
            _nameLabel = new Label(Font)
            {
                Name = "NameLabel",
                Text = "角色",
                Location = new Point(12, 10),
            };
            AddControl(_nameLabel);

            _hpLabel = new Label(Font)
            {
                Name = "HpLabel",
                Text = "HP",
                Location = new Point(12, 48),
            };
            AddControl(_hpLabel);

            _hpBar = new HorizontalProgressBar
            {
                Name = "HpBar",
                Location = new Point(12, 88),
                Size = new Point(206, 16),
                MaxValue = (float)_maxHp,
                Value = (float)_hp,
            };
            AddControl(_hpBar);
        }

        private void SyncChildren()
        {
            if (_hpBar == null) return;
            _hp = Math.Clamp(_hp, 0, _maxHp);
            _hpBar.MaxValue = (float)_maxHp;
            _hpBar.Value = (float)_hp;
            if (_hpLabel != null) _hpLabel.Text = $"HP {_hp:0}/{_maxHp:0}";
        }
    }
}