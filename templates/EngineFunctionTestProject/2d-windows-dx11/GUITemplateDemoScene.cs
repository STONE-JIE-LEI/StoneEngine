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

namespace GameDemo
{
    /// <summary>
    /// GUI 控件模板图库场景：一屏覆盖全部内置控件，并重点验证阶段 6 样式系统的"运行时换肤不重建"。
    ///
    /// [主题热切换（阶段 6 核心验证）]
    /// 1. [T] 键循环切换桌面主题（Dark → Light → 午夜蓝 → 暖色）：只改 Desktop.Theme，
    ///    全部控件下一帧即时换新配色——全程不重建任何控件（状态、滚动位置、文本内容保持不变）。
    /// 2. [G] 键切换右下卡片的控件级 ThemeOverride：该卡片可独立于桌面主题（如桌面 Dark + 卡片 Light）。
    /// 3. 卡片内"本地覆盖色"按钮显式设置了 ForegroundColor（橙色）——主题切换不影响已显式赋值的控件（WinForms 语义）。
    /// 4. [O] 键走全局门面 UITheme.Apply（等价 XML 一键换肤入口），验证全局/桌面双层入口行为一致。
    ///
    /// [控件覆盖清单]
    /// Label / Button / CheckBox / PictureBox（程序化渐变纹理 + StretchImage）/ HorizontalProgressBar /
    /// TrackBar（联动进度条）/ ScrollBar（独立实例）/ InputBox / TextBox（多行）/ TextArea /
    /// ComboBox / ListBox / TabControl+TabPage / GroupBox（含嵌套）/ GameForm（非模态 + 模态对话框）/
    /// RichTextBox（BBCode）/ ToolTip（悬停提示 + 冒泡）。
    /// </summary>
    public class GUITemplateDemoScene : Scene
    {
        private Node _uiNode;
        private UIDesktop _uiDesktop;
        private Desktop _desktop;
        private FontStashSharpFont _font;
        private Label _statusLabel;
        private GroupBox _overrideCard;         // 控件级 ThemeOverride 演示卡片
        private ToolTip _toolTip;
        private static readonly UIThemeData[] ThemeCycle = 
        { 
            UITheme.Dark,
            UITheme.Light,
            UITheme.MidnightBlue,
            UITheme.WarmDark 
        };
        private int _themeIndex;
        private KeyboardState _prevKb;
        private int _formCounter;

        public GUITemplateDemoScene(EngineGame game) : base(game)
        {

        }

        protected override void InitializeCore()
        {
            base.InitializeCore();

            Game.IsMouseVisible = true;
            _font = FontLoader.LoadBuiltinFont(24);
            _font.FontResolutionFactor = 2;

            // UI 桌面：节点 + UIDesktop 桥接组件（渲染进 RenderLayer.UI）
            _uiNode = new Node("GUITemplateUIDesktop");
            AddNode(_uiNode);
            _uiDesktop = _uiNode.AddComponent<UIDesktop>();
            _desktop = _uiDesktop.Desktop;
            // 桌面级主题：显式设为 Dark（区别于依赖全局门面的默认态，[T] 切换的正是这一层）
            _desktop.Theme = ThemeCycle[_themeIndex];
            ScreenClearColor = _desktop.Theme.SurfaceWindow;

            BuildUI();
            _prevKb = Keyboard.GetState();
        }

        protected override void Update(GameTime gameTime)
        {
            base.Update(gameTime);

            var kb = Keyboard.GetState();
            bool tPressed = kb.IsKeyDown(Keys.T) && _prevKb.IsKeyUp(Keys.T);
            bool gPressed = kb.IsKeyDown(Keys.G) && _prevKb.IsKeyUp(Keys.G);
            bool oPressed = kb.IsKeyDown(Keys.O) && _prevKb.IsKeyUp(Keys.O);
            bool escPressed = kb.IsKeyDown(Keys.Escape) && _prevKb.IsKeyUp(Keys.Escape);

            if (tPressed)
            {
                // 桌面级换肤：只改 Desktop.Theme，控件树原封不动
                _themeIndex = (_themeIndex + 1) % ThemeCycle.Length;
                _desktop.Theme = ThemeCycle[_themeIndex];
                ScreenClearColor = _desktop.Theme.SurfaceWindow;
                SetStatus($"[T] 桌面主题 → {_desktop.Theme.Name}（控件未重建：输入内容/滚动位置/勾选状态均保留）");
            }
            if (gPressed)
            {
                // 控件级换肤：ThemeOverride null ↔ Light（卡片独立于桌面主题）
                bool enabling = _overrideCard.ThemeOverride == null;
                _overrideCard.ThemeOverride = enabling ? UITheme.Light : null;
                SetStatus(enabling
                    ? "[G] 右下卡片 ThemeOverride → Light（桌面主题保持不变，子树级换肤）"
                    : "[G] 右下卡片 ThemeOverride → null（回归跟随桌面主题）");
            }
            if (oPressed)
            {
                // 全局门面换肤：等价 XML 一键换肤入口（不影响本桌面显式设置的 Theme）
                var next = ThemeCycle[(_themeIndex + 1) % ThemeCycle.Length];
                UITheme.Apply(next.Clone());
                ScreenClearColor = UITheme.Current.SurfaceWindow;
                SetStatus($"[O] UITheme.Apply → {next.Name}（全局门面已切换；本桌面显式指定了 Theme，故不受影响——显式优先于全局）");
            }
            if (escPressed)
            {
                Game.Scenes.Pop();
                return;
            }

            _prevKb = kb;
        }

        private void SetStatus(string text)
        {
            if (_statusLabel != null) _statusLabel.Text = text;
            Console.WriteLine($"[GUITemplate] {text}");
        }

        // ==================== UI 构建 ====================

        private void BuildUI()
        {
            var desktop = _desktop;

            // 顶部状态栏
            _statusLabel = new Label(_font)
            {
                Name = "StatusLabel",
                Text = "GUI 控件模板图库就绪 —— [T] 切换桌面主题   [G] 切换右下卡片主题覆盖   [O] 全局门面换肤   [ESC] 返回",
                Location = new Point(16, 8),
            };
            desktop.AddControl(_statusLabel);

            // 悬停提示服务
            _toolTip = new ToolTip(_font) { Name = "TemplateToolTip" };
            desktop.AddControl(_toolTip);

            BuildBasicsGroup(desktop);          // 左上：Button/CheckBox/进度条/滑块/滚动条
            BuildTextInputGroup(desktop);       // 中上：InputBox/TextBox/TextArea
            BuildSelectionGroup(desktop);       // 右上：ComboBox/ListBox
            BuildImageRichTextGroup(desktop);   // 左下：PictureBox/RichTextBox
            BuildFormAndTabGroup(desktop);      // 中下：GameForm 非模态/模态 + TabControl
            BuildOverrideCard(desktop);         // 右下：ThemeOverride 卡片
        }

        private void BuildBasicsGroup(Desktop desktop)
        {
            var group = new GroupBox(_font)
            {
                Name = "BasicsGroup",
                Text = "基础控件",
                Location = new Point(16, 48),
                Size = new Point(400, 380),
            };
            group.ToolTipText = "GroupBox：标题嵌在顶部边框线上；\n内容工作区从标题下方开始。";
            desktop.AddControl(group);

            var clickBtn = new Button(_font)
            {
                Text = "点我",
                Location = new Point(16, 36),
                Size = new Point(120, 40),
            };
            clickBtn.Click += (s, e) => SetStatus("按钮被点击（阶段 2 命中驱动鼠标：悬停即可交互，无需先点一下）");
            group.AddControl(clickBtn);

            var checkA = new CheckBox(_font)
            {
                Text = "复选框 A",
                Location = new Point(150, 44),
            };
            group.AddControl(checkA);

            var checkB = new CheckBox(_font)
            {
                Text = "复选框 B",
                Location = new Point(150, 80),
            };
            group.AddControl(checkB);

            group.AddControl(new Label(_font)
            {
                Text = "进度条（与滑块联动）：",
                Location = new Point(16, 116),
            });

            var progress = new HorizontalProgressBar
            {
                Location = new Point(16, 144),
                Size = new Point(360, 22),
                MaxValue = 100,
                Value = 70,
            };
            group.AddControl(progress);

            var slider = new TrackBar
            {
                Location = new Point(16, 180),
                Size = new Point(360, 44),
                Maximum = 100,
                Value = 70,
            };
            slider.ValueChanged += (s, e) => progress.Value = slider.Value;
            group.AddControl(slider);

            group.AddControl(new Label(_font)
            {
                Text = "独立滚动条（拖动/翻页）：",
                Location = new Point(16, 240),
            });

            var scrollBar = new ScrollBar(ScrollBarDirection.Horizontal)
            {
                Location = new Point(16, 268),
                Size = new Point(360, 14),
                Maximum = 200,
                Viewport = 80,
                Value = 40,
            };
            scrollBar.ValueChanged += (s, e) => SetStatus($"滚动条位置：{scrollBar.Value}/{scrollBar.ScrollableRange}");
            group.AddControl(scrollBar);

            group.AddControl(new Label(_font)
            {
                Text = "悬停各控件试试提示与悬停高亮。",
                Location = new Point(16, 300),
            });
        }

        private void BuildTextInputGroup(Desktop desktop)
        {
            var group = new GroupBox(_font)
            {
                Name = "TextInputGroup",
                Text = "文本输入",
                Location = new Point(432, 48),
                Size = new Point(480, 380),
            };
            desktop.AddControl(group);

            group.AddControl(new Label(_font)
            {
                Text = "InputBox（单行，聚焦换边框色）：",
                Location = new Point(14, 34),
            });

            var input = new InputBox(_font)
            {
                Location = new Point(14, 62),
                Size = new Point(440, 42),
            };
            group.AddControl(input);

            group.AddControl(new Label(_font)
            {
                Text = "TextBox（多行，自动折行）：",
                Location = new Point(14, 118),
            });

            var textBox = new TextBox(_font)
            {
                Location = new Point(14, 146),
                Size = new Point(440, 80),
            };
            textBox.Text = "TextBox 第一行（主题切换后颜色应跟随）\r\n第二行：[T] 换肤时本控件不会被重建";
            group.AddControl(textBox);

            group.AddControl(new Label(_font)
            {
                Text = "TextArea（对齐 + 折行）：",
                Location = new Point(14, 240),
            });

            var textArea = new TextArea(_font)
            {
                Location = new Point(14, 268),
                Size = new Point(440, 90),
            };
            textArea.Text = "TextArea 支持 Center/Left/Right 对齐与自动折行——收缩窗口宽度时文本自动重排。";
            group.AddControl(textArea);
        }

        private void BuildSelectionGroup(Desktop desktop)
        {
            var group = new GroupBox(_font)
            {
                Name = "SelectionGroup",
                Text = "选择与列表",
                Location = new Point(928, 48),
                Size = new Point(400, 380),
            };
            desktop.AddControl(group);

            group.AddControl(new Label(_font)
            {
                Text = "ComboBox（下拉列表可溢出控件边界）：",
                Location = new Point(14, 34),
            });

            var combo = new ComboBox(_font)
            {
                Location = new Point(14, 62),
                Size = new Point(360, 42),
            };
            combo.AddItem("深渊六层（Item A）", "A");
            combo.AddItem("尖塔顶层（Item B）", "B");
            combo.AddItem("回声洞窟（Item C）", "C");
            combo.SelectedIndex = 0;
            combo.SelectedIndexChanged += (s, e) => SetStatus($"ComboBox 选中：{combo.SelectedItem}");
            group.AddControl(combo);

            group.AddControl(new Label(_font)
            {
                Text = "ListBox（选中条 + 悬停高亮 + 滚动）：",
                Location = new Point(14, 122),
            });

            var list = new ListBox(_font)
            {
                Location = new Point(14, 150),
                Size = new Point(360, 150),
            };
            list.SetItems(new[] { "铁剑", "皮甲", "生命药水 ×3", "火把", "回城卷轴", "金币 ×128", "地图碎片" });
            list.SelectedIndex = 0;
            list.SelectedIndexChanged += (s, e) => SetStatus($"ListBox 选中索引：{list.SelectedIndex}（{list.SelectedItem}）");
            group.AddControl(list);

            group.AddControl(new Label(_font)
            {
                Text = "提示：列表项超出可视高度时自动出现滚动条。",
                Location = new Point(14, 312),
            });
        }

        private void BuildImageRichTextGroup(Desktop desktop)
        {
            var group = new GroupBox(_font)
            {
                Name = "ImageRichTextGroup",
                Text = "图片与富文本",
                Location = new Point(16, 444),
                Size = new Point(400, 260),
            };
            desktop.AddControl(group);

            var pictureBox = new PictureBox
            {
                Image = CreateGradientTexture(128, 128),
                SizeMode = PictureBoxSizeMode.StretchImage,
                Location = new Point(14, 34),
                Size = new Point(170, 170),
            };
            _toolTip.SetToolTip(pictureBox, "PictureBox：128×128 程序化渐变纹理，\nStretchImage 拉伸填满 + 边框。");
            group.AddControl(pictureBox);

            var richText = new RichTextBox(_font, 15)
            {
                Location = new Point(196, 34),
                Size = new Point(190, 170),
            };
            richText.RtfText = "[b]RichTextBox[/b] 支持 [i]BBCode[/i]：\n[color=#E85D51]红色文字[/color]、[u]下划线[/u]、[size=20]放大[/size]。\n聚焦试试选区与光标。";
            group.AddControl(richText);
        }

        private void BuildFormAndTabGroup(Desktop desktop)
        {
            var group = new GroupBox(_font)
            {
                Name = "FormAndTabGroup",
                Text = "窗体与页签",
                Location = new Point(432, 444),
                Size = new Point(480, 260),
            };
            desktop.AddControl(group);

            var modelessBtn = new Button(_font)
            {
                Text = "非模态窗体",
                Location = new Point(14, 34),
                Size = new Point(140, 40),
            };
            modelessBtn.Click += (s, e) =>
            {
                _formCounter++;
                var form = new GameForm(_font, $"非模态窗体 {_formCounter}")
                {
                    Location = new Point(140 + _formCounter * 26, 120 + _formCounter * 20),
                    Size = new Point(360, 220),
                };
                form.AddControl(new Label(_font)
                {
                    Text = "非模态：可与主界面并存交互；\n[T] 换肤时窗体颜色同步变化。",
                    Location = new Point(14, 48),
                });
                desktop.AddControl(form);
                form.Show();
                SetStatus("GameForm.Show()：非模态窗体已弹出");
            };
            group.AddControl(modelessBtn);

            var modalBtn = new Button(_font)
            {
                Text = "模态对话框",
                Location = new Point(168, 34),
                Size = new Point(140, 40),
            };
            modalBtn.Click += (s, e) =>
            {
                var form = new GameForm(_font, "模态对话框")
                {
                    Location = new Point(300, 250),
                    Size = new Point(420, 260),
                };
                form.AddControl(new Label(_font)
                {
                    Text = "模态期间：对话框覆盖区域外点击不夺焦点，\n其余控件不响应输入。",
                    Location = new Point(14, 48),
                });
                var closeBtn = new Button(_font)
                {
                    Text = "关闭对话框",
                    Location = new Point(136, 150),
                    Size = new Point(140, 44),
                };
                closeBtn.Click += (s2, e2) => form.Hide();
                form.AddControl(closeBtn);
                desktop.AddControl(form);
                form.ShowDialog();
                SetStatus("GameForm.ShowDialog()：模态对话框已弹出");
            };
            group.AddControl(modalBtn);

            // TabControl：先 AddTabPage（页获得 Desktop 引用），再向页内 AddControl
            var tab = new TabControl(_font)
            {
                Location = new Point(14, 92),
                Size = new Point(440, 150),
                PageBorder = true,
            };
            var page1 = new TabPage(tab, "页签一");
            tab.AddTabPage(page1);
            page1.AddControl(new Label(_font)
            {
                Text = "页签一：未选中页不渲染、不更新、不交互。",
                Location = new Point(12, 40),
            });
            var page2 = new TabPage(tab, "页签二");
            tab.AddTabPage(page2);
            page2.AddControl(new CheckBox(_font)
            {
                Text = "页签二：复选框",
                Location = new Point(12, 40),
            });
            group.AddControl(tab);
        }

        private void BuildOverrideCard(Desktop desktop)
        {
            _overrideCard = new GroupBox(_font)
            {
                Name = "OverrideCard",
                Text = "主题覆盖卡片（[G] 切换）",
                Location = new Point(928, 444),
                Size = new Point(400, 260),
            };
            _overrideCard.ToolTipText = "本卡片演示控件级 ThemeOverride：\n[G] 可让它独立于桌面主题（如桌面 Dark + 卡片 Light）。";
            desktop.AddControl(_overrideCard);

            _overrideCard.AddControl(new Label(_font)
            {
                Text = "本卡片用 ThemeOverride 独立于桌面主题：",
                Location = new Point(14, 38),
            });

            // 本地覆盖：显式 ForegroundColor = 橙色，任何主题切换都不影响它
            var pinnedBtn = new Button(_font)
            {
                Text = "本地覆盖色（橙字）",
                ForegroundColor = new Color(255, 160, 40),
                Location = new Point(14, 72),
                Size = new Point(220, 40),
            };
            pinnedBtn.Click += (s, e) => SetStatus("本地覆盖按钮：ForegroundColor 已显式指定，主题切换不影响（逐控件定制语义）");
            _overrideCard.AddControl(pinnedBtn);

            var themedBtn = new Button(_font)
            {
                Text = "跟随主题",
                Location = new Point(14, 122),
                Size = new Point(220, 40),
            };
            themedBtn.Click += (s, e) => SetStatus("跟随主题按钮：未显式赋色，颜色实时解析自当前生效主题");
            _overrideCard.AddControl(themedBtn);

            _overrideCard.AddControl(new Label(_font)
            {
                Text = "[T] 桌面级  [G] 控件级  [O] 全局门面——\n三种入口的优先级：控件 > 桌面 > 全局。",
                Location = new Point(14, 176),
            });
        }

        /// <summary>生成 HSV 风格渐变纹理（PictureBox 演示用）。</summary>
        private Texture2D CreateGradientTexture(int width, int height)
        {
            var texture = new Texture2D(Game.GraphicsDevice, width, height);
            var pixels = new Color[width * height];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    pixels[y * width + x] = new Color(
                        (byte)(x * 255 / Math.Max(1, width - 1)),
                        (byte)(y * 255 / Math.Max(1, height - 1)),
                        (byte)((x + y) % 256),
                        (byte)255);
                }
            }
            texture.SetData(pixels);
            return texture;
        }
    }
}
