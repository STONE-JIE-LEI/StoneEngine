using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine;
using StoneEngine.Core;
using StoneEngine.GUI;
using StoneEngine.GUI.Controls;
using StoneEngine.Nodes;
using StoneEngine.Rendering;
using StoneEngine.Rendering.Sprites;
using StoneEngine.Rendering.Text;
using System;
using System.Linq;

namespace GameDemo
{
    /// <summary>
    /// TabControl 专项稳定性测试场景，覆盖以下验证点：
    ///
    /// [水平 TabControl]
    /// 1. 点击切换选中页（OnClicked 命中测试用裁剪后区域）
    /// 2. 按住拖动滚动页条（clamp：首页左缘/末页右缘不越过区域边界；未溢出时不可拖）
    /// 3. 拖动产生位移后释放不触发页切换；原地点击仍切换
    /// 4. 页被拖出区域后，超出部分不可点击/不可抓取（命中与 Scissor 裁剪一致）
    /// 5. 选中页内容区渲染与子控件交互；未选中页不渲染、不更新
    ///
    /// [垂直 TabControl]
    /// 6. 长标题按 MaximumPageWidth 自动换行（多行页尺寸正确）
    /// 7. 悬停时滚轮滚动页条（clamp 语义同水平拖动）
    ///
    /// [动态操作（运行时结构变更）]
    /// 8. 运行时 AddTabPage（含子控件，验证 UpdatePageLocation 重排与溢出变化）
    /// 9. RemoveTabPage：末页 / 当前页 / 首页，验证 selectedIndex 修正与选中态迁移
    /// 10. 仅剩一页时移除抛 InvalidOperationException（场景捕获并显示）
    /// 11. SelectedIndex 越界赋值（999 / -1）被忽略
    /// 12. Text 属性改写当前页标题（改名后页宽变化并重排）
    /// 13. 字符串索引器 this[name] 按名取页；不存在时抛异常（场景捕获并显示）
    /// 14. PageBorder 边框开关即时生效
    /// 15. 运行时切换 Orientation：页条重排/回卷、折行↔单行互转、旧滚动偏移复位、拖动状态不残留
    ///
    /// [滚动条 Panel 基类自动滚动]
    /// 16. 内容超出工作区自动出现滚动条（占用容器边缘，不扩大边界；双轴同显时角部互让）
    /// 17. 三种滚动方式：拖动滑块（锚点模式）/ 点击轨道翻页 / 悬停滚轮（Shift+滚轮水平）
    /// 18. 滚动后内容裁剪正确、子控件命中随滚动跟随（滚出区域不可点击）
    /// 19. 运行时增删内容 → 滚动范围即时变化并回卷；AutoScroll 开关 / ScrollTo 复位
    /// 20. GameForm 内容区（扣除标题栏）自动滚动：弹滚动窗体验证；TabPage 内容溢出同样自动滚动
    ///
    /// 顶部状态栏实时显示最近一次操作与当前选中状态。
    /// </summary>
    public partial class UIScene : Scene
    {
        Camera2D _camera;
        Node _uiNode;
        UIDesktop _uiDesktop;
        Desktop _desktop;
        FontStashSharpFont _font;

        Label _statusLabel;
        ToolTip _toolTip;   // 悬停提示服务控件（全局一个实例）
        TabControl _hTab;       // 水平：点击切换 / 拖动滚动 / 命中裁剪
        TabControl _vTab;       // 垂直：滚轮滚动 / 多行标题换行
        Panel _scrollPanel;     // 滚动条测试面板（右下，Panel 基类自动滚动）
        int _dynamicCounter = 0;
        int _nextScrollRowY = 0;        // 滚动面板下一个动态行的布局 Y
        int _dynamicScrollRows = 0;     // 已添加的动态行数

        RichTextBox _rtEditTest;        // 富文本专项测试：主编辑框
        Label _rtStatus;                // 富文本专项测试：状态条（每帧刷新）

        public UIScene(EngineGame game) : base(game)
        {
            Game.Window.AllowUserResizing = true;
            Game.Window.ClientSizeChanged += Window_ClientSizeChanged;
            this.Initialized += (s,e) => WriteSizeDebug();   //第初始化完成后打印初始值
        }

        private void Window_ClientSizeChanged(object? sender, EventArgs e)
        {
            WriteSizeDebug();
        }

        private void WriteSizeDebug()
        {
            //记录Desktop
            Console.WriteLine($"Desktop Size: {{Width: {_desktop.Width}, Height: {_desktop.Height}}}");
            //窗口工作区
            Console.WriteLine($"Window ClientBounds Size: {{Width: {Game.Window.ClientBounds.Width}, Height: {Game.Window.ClientBounds.Height}}}");
            //缓冲区
            Console.WriteLine($"Buffer Size: {{Width: {Game.GraphicsDevice.PresentationParameters.BackBufferWidth}, Height: {Game.GraphicsDevice.PresentationParameters.BackBufferHeight}}}");
            //TabControl控件
            Console.WriteLine($"TabControl Size: {{Width: {_hTab.Width}, Height: {_hTab.Height}}}");
        }

        protected override void InitializeCore()
        {
            base.InitializeCore();

            Game.IsMouseVisible = true;
            ScreenClearColor = UITheme.SurfaceInput;
            _camera = (Camera2D)GetMainCamera();

            int sw = Game.Viewport.Bounds.Width;
            int sh = Game.Viewport.Bounds.Height;

            // 棋盘背景：观察 TabControl Scissor 裁剪与 LetterBox 对齐
            var bgNode = new Node("CheckerboardBg");
            this.AddNode(bgNode);
            var bgSprite = Sprite.CreateCheckerboard(sw * 2, sh * 2, tileSize: 64,
                lightColor: new Color(110, 115, 135), darkColor: new Color(95, 100, 120));
            bgSprite.Layer = RenderLayer.Background;
            bgNode.AddComponent(bgSprite);

            // UI 桌面：一个节点 + UIDesktop 桥接组件（渲染进 RenderLayer.UI）
            _font = FontLoader.LoadBuiltinFont(36);
            _font.FontResolutionFactor = 3;
            _uiNode = new Node("UIDesktop");
            AddNode(_uiNode);
            _uiDesktop = _uiNode.AddComponent<UIDesktop>();
            _desktop = _uiDesktop.Desktop;
            BuildUI();
        }

        private void BuildUI()
        {
            var desktop = _uiDesktop.Desktop;

            // 顶部状态栏：显示最近操作 / 当前选中页 / 异常信息
            _statusLabel = new Label(_font)
            {
                Name = "StatusLabel",
                Text = "TabControl 稳定性测试就绪",
                Location = new Point(20, 8),
            };
            desktop.AddControl(_statusLabel);

            // 悬停提示服务：全局一个实例，加入桌面后自动跟踪所有控件的 ToolTipText
            _toolTip = new ToolTip(_font) { Name = "MainToolTip" };
            desktop.AddControl(_toolTip);

            BuildThemeBar(desktop);
            BuildHorizontalTab(desktop);
            //BuildVerticalTab(desktop);
            //BuildScrollTest(desktop);
            //BuildOperationButtons(desktop);
            //BuildPictureBoxPage(desktop);
            //BuildDataBindingPage(desktop);
            //BuildListBoxPage(desktop);
            //BuildGroupBoxPage(desktop);
            //BuildToolTipDemoPage(desktop);
            BuildRichTextPage(desktop);
            // 锚点系统分场景测试（每个场景独立 TabPage，直观准确）
            BuildAnchor_CornersPage();
            BuildAnchor_SingleEdgePage();
            BuildAnchor_HStretchPage();
            BuildAnchor_VStretchPage();
            BuildAnchor_FillAndNestPage();
            // 控件自定义背景图/纹理测试（5 种 BackgroundImageLayout 布局）
            BuildBackgroundTexturePage();


        }

        // ── 主题切换演示（UITheme 预设 + XML 自定义主题）──

        /// <summary>
        /// 顶部主题栏：前 4 个按钮应用引擎预设主题，第 5 个从输出目录
        /// Themes/Ocean.xml 加载自定义主题（最小化覆盖示例）。
        /// 阶段 6 后控件颜色在绘制时解析：切换主题即时生效，无需重建 UI。
        /// </summary>
        private void BuildThemeBar(Desktop desktop)
        {
            var entries = new (string Text, Action Apply)[]
            {
                ("Dark",      () => ApplyTheme(UITheme.Dark)),
                ("Light",     () => ApplyTheme(UITheme.Light)),
                ("午夜蓝",    () => ApplyTheme(UITheme.MidnightBlue)),
                ("暖色",      () => ApplyTheme(UITheme.WarmDark)),
                ("Ocean·XML", LoadOceanThemeFromXml),
            };

            for (int i = 0; i < entries.Length; i++)
            {
                int index = i;
                var btn = new Button(_font)
                {
                    Text = entries[index].Text,
                    TextAlign = TextAlign.Center,
                    Location = new Point(20 + index * 128, 36),
                    Size = new Point(122, 34),
                };
                btn.Click += (s, e) => entries[index].Apply();
                btn.ToolTipText = $"应用 [{entries[index].Text}] 主题（悬停 0.5s 后弹出此提示）";
                desktop.AddControl(btn);
            }
        }

        private void LoadOceanThemeFromXml()
        {
            try
            {
                string path = Path.Combine(Game.RunningDirectory, "UIThemes", "Ocean.xml");
                var theme = UITheme.LoadFromXml(path);
                ApplyTheme(theme);
                SetStatus($"已从 XML 加载并应用主题 [{theme.Name}]：{path}");
            }
            catch (Exception ex)
            {
                SetStatus($"XML 主题加载失败：{ex.Message}");
            }
        }

        private void ApplyTheme(UIThemeData theme)
        {
            UITheme.Apply(theme);
            ScreenClearColor = UITheme.SurfaceInput;
            SetStatus($"已应用主题 [{theme.Name}]：{theme.Description}");
        }

        private void BuildHorizontalTab(Desktop desktop)
        {
            int sw = Game.Viewport.Bounds.Width;
            int sh = Game.Viewport.Bounds.Height;
            // 左右各留 20px，顶部留 78px（状态栏 + 主题栏），底部留 20px
            _hTab = new TabControl(_font)
            {
                Name = "HorizontalTab",
                Location = new Point(20, 78),
                Size = new Point(sw - 40, sh - 78 - 20),
                PageBorder = true,
            };
            desktop.AddControl(_hTab);
            // 四边锚定：拖动窗口大小时 TabControl 四边保持边距、整体拉伸
            _hTab.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right | AnchorStyles.Bottom;
            
            // 页宽差异大 + 总宽溢出 → 验证拖动滚动与 clamp
            //AddPage(_hTab, "短页", PageContent.LabelAndButton);
            //AddPage(_hTab, "中等标题页", PageContent.LabelAndButton);
            //AddPage(_hTab, "长标题·溢出拖动测试", PageContent.All);       // 长标题：页宽最大
            //AddPage(_hTab, "English", PageContent.LabelAndButton);
            //AddPage(_hTab, "Mixed中英Mix", PageContent.CheckBox);          // 验证页内勾选控件
            //AddPage(_hTab, "A7", PageContent.InputBox);                    // 验证页内单行输入
            //AddPage(_hTab, "第8页·标点！？", PageContent.LabelAndButton);
            //AddPage(_hTab, "尾页", PageContent.LabelAndButton);

            SetStatus("水平页条已加载 8 页（总宽溢出），试试：点击切换 / 按住拖动 / 拖出后点击被裁剪区域");

            //额外测试，一个超长文本查看横排页面是否已经裁剪多余部分
            /*_hTab["短页"].AddControl(
                new Label(_font)
                {
                    Location = new Point(0, 200),
                    Text = "测试文本测试文本测试文本测试文本测试文本测试文本测试文本测试文本测试文本测试文本测试文本测试文本"
                }
            );*/
            var cb = new ComboBox(_font)
            {
                Location = new Point(0, 0),
            };
            cb.AddItem("请输入文本1", "请输入文本1");
            cb.AddItem("请输入文本2", "请输入文本2");
            cb.AddItem("请输入文本3", "请输入文本3");
            cb.AddItem("请输入文本4", "请输入文本4");
            cb.AddItem("请输入文本5 请输入文本5", "请输入文本5");
            cb.AddItem("请输入文本6 请输入文本6 请输入文本6 请输入文本6", "请输入文本6");
            _hTab["TabPage1"].AddControl(cb);
        }

        private void BuildVerticalTab(Desktop desktop)
        {
            _vTab = new TabControl(_font)
            {
                Name = "VerticalTab",
                Size = new Point(500, 430),
                Location = new Point(760, 78),
                Orientation = TabOrientation.Vertical,
                PageBorder = true,
                MaximumPageWidth = 200,     // 长标题在此宽度换行；内容区宽 = 500-200
            };
            desktop.AddControl(_vTab);

            AddPage(_vTab, "竖排首页", PageContent.LabelOnly);
            AddPage(_vTab, "这是一个很长的竖排选项标题需要按宽度自动换行成多行显示", PageContent.LabelOnly);
            AddPage(_vTab, "V3", PageContent.LabelOnly);
            AddPage(_vTab, "竖排第4页·中等标题", PageContent.LabelOnly);
            AddPage(_vTab, "V5", PageContent.LabelOnly);
            AddPage(_vTab, "竖排尾页·悬停滚轮滚动测试", PageContent.LabelOnly);
        }

        /// <summary>
        /// 滚动容器测试：内容（10 行标签 + 超宽行 + 内嵌按钮）同时超出工作区的宽和高，
        /// 验证双轴滚动条自动出现、边缘占用、裁剪、命中跟随与滚轮交互。
        /// </summary>
        private void BuildScrollTest(Desktop desktop)
        {
            _scrollPanel = new Panel(_font)
            {
                Name = "ScrollPanel",
                Location = new Point(760, 512),
                Size = new Point(500, 210),
                BackgroundColor = new Color(UITheme.SurfaceInput.R, UITheme.SurfaceInput.G, UITheme.SurfaceInput.B, (byte)200),
                BorderStyle = BorderStyle.Normal,
            };
            desktop.AddControl(_scrollPanel);

            // 10 行内容：48px 行距 → 内容高约 530 > 210（垂直溢出）
            for (int i = 0; i < 10; i++)
            {
                _scrollPanel.AddControl(new Label(_font)
                {
                    Name = $"ScrollRow{i}",
                    Text = $"滚动内容行 {i + 1}：滚轮 / 拖动滑块 / 点击轨道翻页",
                    Location = new Point(15, 12 + i * 48),
                });
            }

            // 超宽行：文本宽约 1400 > 486（水平溢出），验证水平滚动条与双轴并存
            _scrollPanel.AddControl(new Label(_font)
            {
                Name = "WideRow",
                Text = "超宽内容行——验证水平滚动条与垂直滚动条同时存在时的角部互让与裁剪——超宽内容行——验证水平滚动条",
                Location = new Point(15, 500),
            });
            _nextScrollRowY = 560;
            _dynamicScrollRows = 0;

            // 内嵌可交互按钮：验证滚动后命中跟随（滚出工作区不可点击，滚回来恢复）
            var innerBtn = new Button(_font)
            {
                Text = "面板内按钮",
                TextAlign = TextAlign.Center,
                Location = new Point(330, 260),
                Size = new Point(160, 42),
            };
            innerBtn.Click += (s, e) => SetStatus("滚动面板内按钮被点击（命中随滚动跟随）");
            _scrollPanel.AddControl(innerBtn);
        }

        private void BuildOperationButtons(Desktop desktop)
        {
            // 两列操作按钮，作用于水平 TabControl
            Button MakeButton(string text, int col, int row, EventHandler<ClickEventArgs> onClick)
            {
                var btn = new Button(_font)
                {
                    Text = text,
                    TextAlign = TextAlign.Center,
                    Location = new Point(20 + col * 250, 515 + row * 52),
                    Size = new Point(240, 46),
                };
                btn.Click += onClick;
                desktop.AddControl(btn);
                return btn;
            }

            // 1) 运行时添加页（含子控件）：验证 UpdatePageLocation 重排与溢出变化
            MakeButton("+ 添加页", 0, 0, (s, e) =>
            {
                _dynamicCounter++;
                AddPage(_hTab, $"动态页{_dynamicCounter}", PageContent.LabelAndButton);
                SetStatus($"已添加 [动态页{_dynamicCounter}]，当前共 {_hTab.TabPageCollection.Count()} 页");
            });

            // 2) 移除末页
            MakeButton("- 移除末页", 1, 0, (s, e) =>
            {
                try
                {
                    var last = _hTab.TabPageCollection.Last();
                    _hTab.RemoveTabPage(last);
                    SetStatus($"已移除末页 [{last.Text}]，剩余 {_hTab.TabPageCollection.Count()} 页");
                }
                catch (InvalidOperationException ex)
                {
                    SetStatus($"移除末页被拒绝：{ex.Message}");
                }
            });

            // 3) 移除当前选中页：验证选中态迁移
            MakeButton("- 移除当前页", 0, 1, (s, e) =>
            {
                try
                {
                    var current = _hTab.SelectedTabPage;
                    if (current == null) { SetStatus("无选中页可移除"); return; }
                    _hTab.RemoveTabPage(current);
                    SetStatus($"已移除 [{current.Text}]，选中迁移到索引 {_hTab.SelectedIndex} [{_hTab.SelectedTabPage?.Text}]");
                }
                catch (InvalidOperationException ex)
                {
                    SetStatus($"移除当前页被拒绝：{ex.Message}");
                }
            });

            // 4) 移除首页：验证 selectedIndex 修正（应指向同一逻辑页）
            MakeButton("- 移除首页", 1, 1, (s, e) =>
            {
                try
                {
                    var first = _hTab.TabPageCollection.First();
                    _hTab.RemoveTabPage(first);
                    SetStatus($"已移除首页 [{first.Text}]，选中索引修正为 {_hTab.SelectedIndex} [{_hTab.SelectedTabPage?.Text}]");
                }
                catch (InvalidOperationException ex)
                {
                    SetStatus($"移除首页被拒绝：{ex.Message}");
                }
            });

            // 5) 改写当前页标题：页宽随文字变化并重排
            MakeButton("改名当前页", 0, 2, (s, e) =>
            {
                _dynamicCounter++;
                string newName = $"改名{_dynamicCounter}";
                _hTab.Text = newName;   // Text setter → SelectedObject.Text + UpdatePageLocation
                SetStatus($"当前页标题已改为 [{newName}]，观察页宽变化与重排");
            });

            // 6) 字符串索引器按名取页并选中；不存在的名字应抛异常
            /*MakeButton("按名选中首页", 1, 2, (s, e) =>
            {
                try
                {
                    var first = _hTab.TabPageCollection.First();
                    var page = _hTab[first.Name];   // 索引器命中
                    int idx = IndexOfPage(_hTab, page);
                    _hTab.SelectedIndex = idx;
                    SetStatus($"索引器命中 [{page.Name}] → 选中索引 {idx}");
                }
                catch (InvalidOperationException ex)
                {
                    SetStatus($"索引器异常：{ex.Message}");
                }
            });*/

            // 7) 越界索引赋值应被忽略
            /*&MakeButton("越界索引测试", 0, 3, (s, e) =>
            {
                int before = _hTab.SelectedIndex;
                _hTab.SelectedIndex = 999;
                _hTab.SelectedIndex = -1;
                SetStatus(before == _hTab.SelectedIndex
                    ? $"越界赋值被忽略 ✓（SelectedIndex 保持 {before}）"
                    : $"越界赋值未被忽略 ✗（{before} → {_hTab.SelectedIndex}）");
            });*/

            // 8) 页边框开关
            MakeButton("边框开关", 1, 3, (s, e) =>
            {
                _hTab.PageBorder = !_hTab.PageBorder;
                _vTab.PageBorder = _hTab.PageBorder;
                SetStatus($"PageBorder = {_hTab.PageBorder}");
            });

            // 9) 运行时切换水平 TabControl 的排版方向：
            //    验证切换后页条重排/回卷、折行数据重建、旧滚动偏移复位、拖动状态不残留
            MakeButton("横Tab切换排版", 0, 3, (s, e) =>
            {
                _hTab.Orientation = _hTab.Orientation == TabOrientation.Horizontal
                    ? TabOrientation.Vertical
                    : TabOrientation.Horizontal;
                SetStatus($"水平Tab → {_hTab.Orientation}（观察页条重排与内容区偏移切换）");
            });

            // 10) 运行时切换垂直 TabControl 的排版方向（含多行标题页，验证折行↔单行互转）
            MakeButton("竖Tab切换排版", 1, 2, (s, e) =>
            {
                _vTab.Orientation = _vTab.Orientation == TabOrientation.Horizontal
                    ? TabOrientation.Vertical
                    : TabOrientation.Horizontal;
                SetStatus($"垂直Tab → {_vTab.Orientation}（长标题页应折行↔单行互转）");
            });

            // —— 第三列（col=2，x=540）：滚动容器操作 ——

            // 11) 动态添加内容行：内容范围增长 → 滚动条范围即时扩大
            MakeButton("+ 内容行", 2, 0, (s, e) =>
            {
                _dynamicScrollRows++;
                string name = $"动态行{_dynamicScrollRows}";
                _scrollPanel.AddControl(new Label(_font)
                {
                    Name = name,
                    Text = $"{name}：滚动范围应随之增长",
                    Location = new Point(15, _nextScrollRowY),
                });
                _nextScrollRowY += 48;
                SetStatus($"滚动面板已添加 [{name}]，试试滚到底部验证新行可达");
            });

            // 12) 移除最后一个动态行：内容收缩 → 滚动位置回卷、滚动条可能消失
            MakeButton("- 内容行", 2, 1, (s, e) =>
            {
                var row = _scrollPanel.Controls.LastOrDefault(c => c.Name?.StartsWith("动态行") == true);
                if (row == null) { SetStatus("没有动态行可移除"); return; }
                _scrollPanel.RemoveControl(row);
                SetStatus($"已移除 [{row.Name}]，观察滚动范围收缩与位置回卷");
            });

            // 13) AutoScroll 开关：关闭后滚动条隐藏
            MakeButton("自动滚动开关", 2, 2, (s, e) =>
            {
                _scrollPanel.AutoScroll = !_scrollPanel.AutoScroll;
                SetStatus($"Panel.AutoScroll = {_scrollPanel.AutoScroll}");
            });

            // 14) 滚回顶部：验证程序化滚动定位（与 15) 并排，各占半宽避免超出 720 设计高度）
            var topBtn = MakeButton("滚回顶部", 2, 3, (s, e) =>
            {
                _scrollPanel.ScrollTo(0, 0);
                SetStatus("已调用 ScrollTo(0,0)，滑块与内容应回到顶部/左端");
            });
            topBtn.Size = new Point(117, 46);
            topBtn.Location = new Point(540, 671);

            // 15) 弹出带溢出内容的 GameForm：验证窗体内容区（扣除标题栏）自动滚动，
            //     模态对话框不参与宿主滚动内容
            var formBtn = new Button(_font)
            {
                Text = "弹滚动窗体",
                TextAlign = TextAlign.Center,
                Location = new Point(663, 671),
                Size = new Point(117, 46),
            };
            formBtn.Click += (s, e) =>
            {
                var form = new GameForm(_font, "滚动窗体测试")
                {
                    Location = new Point(0, 0),
                    Size = new Point(420, 300),
                };
                for (int i = 0; i < 12; i++)
                {
                    form.AddControl(new Label(_font)
                    {
                        Name = $"窗体行{i}",
                        Text = $"窗体内容行 {i + 1}：内容区（不含标题栏）应出现滚动条",
                        Location = new Point(12, 10 + i * 44),
                    });
                }
                form.AddControl(new Label(_font)
                {
                    Name = "窗体超宽行",
                    Text = "窗体超宽内容行——验证水平滚动条出现在内容区底边——超出部分应被裁剪",
                    Location = new Point(12, 10 + 12 * 44),
                });
                desktop.AddControl(form);
                form.ShowDialog();
                SetStatus("GameForm 已弹出：内容区应自动出现滚动条，拖动标题栏时滚动条跟随内容区");
            };
            desktop.AddControl(formBtn);
        }

        /// <summary>页内容组合：不同页放置不同类型子控件，验证仅选中页渲染/更新/交互。</summary>
        private enum PageContent
        {
            LabelOnly,
            LabelAndButton,
            CheckBox,
            InputBox,
            All,
        }

        /// <summary>
        /// 向 TabControl 添加一页并按需填充子控件。
        /// 注意顺序：必须先 AddTabPage（此时页获得 Desktop 引用），
        /// 再向页内 AddControl——TabControl.AddTabPage 不会向页的子控件递归传播 Desktop。
        /// </summary>
        private TabPage AddPage(TabControl tab, string title, PageContent content)
        {
            var page = new TabPage(tab, title) { Name = title };
            tab.AddTabPage(page);

            // 水平页内容区从页条下方开始；垂直页内容区在页条右侧（MaximumPageWidth 偏移）
            bool horizontal = tab.Orientation == TabOrientation.Horizontal;
            Point basePos = horizontal ? new Point(20, 30) : new Point(30, 40);

            if (content == PageContent.LabelOnly || content == PageContent.LabelAndButton
                || content == PageContent.CheckBox || content == PageContent.InputBox || content == PageContent.All)
            {
                page.AddControl(new Label(_font)
                {
                    Text = $"内容区: {title}",
                    Location = basePos,
                });
            }

            if (content == PageContent.LabelAndButton || content == PageContent.All)
            {
                var btn = new Button(_font)
                {
                    Text = "页内按钮",
                    TextAlign = TextAlign.Center,
                    Location = new Point(basePos.X, basePos.Y + 70),
                    Size = new Point(200, 46),
                };
                btn.Click += (s, e) => SetStatus($"[{title}] 页内按钮被点击（仅选中页可交互）");
                page.AddControl(btn);
            }

            if (content == PageContent.CheckBox || content == PageContent.All)
            {
                page.AddControl(new CheckBox(_font)
                {
                    Text = "页内复选框",
                    Location = new Point(basePos.X, basePos.Y + 140),
                });
            }

            if (content == PageContent.InputBox || content == PageContent.All)
            {
                page.AddControl(new InputBox(_font)
                {
                    Location = new Point(basePos.X, basePos.Y + 210),
                    Width = 260,
                });
            }

            return page;
        }

        private static int IndexOfPage(TabControl tab, TabPage page)
        {
            int idx = 0;
            foreach (var p in tab.TabPageCollection)
            {
                if (ReferenceEquals(p, page)) return idx;
                idx++;
            }
            return -1;
        }

        private void SetStatus(string message)
        {
            _statusLabel.Text = message;
        }

        // ── PictureBox 演示 ──

        private Texture2D _testTexture;

        /// <summary>生成运行时测试纹理（彩色渐变 + 网格），用于 PictureBox 各 SizeMode 演示。</summary>
        private Texture2D GenerateTestTexture()
        {
            if (_testTexture != null) return _testTexture;

            int w = 128, h = 128;
            _testTexture = new Texture2D(Game.GraphicsDevice, w, h);
            var data = new Color[w * h];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    // 对角线渐变 + 棋盘网格
                    float t = (x + y) / (float)(w + h);
                    byte r = (byte)(60 + 180 * t);
                    byte g = (byte)(120 + 100 * (1 - t));
                    byte b = (byte)(200 - 120 * t);
                    var color = new Color(r, g, b);
                    // 每 32px 一条棋盘线
                    if ((x / 32 + y / 32) % 2 == 0)
                        color = new Color((byte)(color.R * 0.8f), (byte)(color.G * 0.8f), (byte)(color.B * 0.8f));
                    data[y * w + x] = color;
                }
            }
            _testTexture.SetData(data);
            return _testTexture;
        }

        /// <summary>在水平 TabControl 中添加图片演示页，展示 PictureBox 的 5 种 SizeMode + Tint 着色。</summary>
        private void BuildPictureBoxPage(Desktop desktop)
        {
            var page = new TabPage(_hTab, "图片") { Name = "PictureBoxPage" };
            _hTab.AddTabPage(page);

            var tex = GenerateTestTexture();
            int col = 0;
            int startX = 30, startY = 40;
            int cellW = 200, cellH = 180;
            int gap = 10;

            var modes = new (string Label, PictureBoxSizeMode Mode, Color Tint)[]
            {
                ("Normal (左上, 裁剪)",      PictureBoxSizeMode.Normal,       Color.White),
                ("Stretch (拉伸, 变形)",     PictureBoxSizeMode.StretchImage,  Color.White),
                ("Center (居中, 裁剪)",      PictureBoxSizeMode.CenterImage,   Color.White),
                ("Zoom (等比, contain)",    PictureBoxSizeMode.Zoom,           Color.White),
                ("AutoSize (跟图尺寸)",      PictureBoxSizeMode.AutoSize,      Color.White),
                ("Tint (Accent 着色)",      PictureBoxSizeMode.Zoom,           UITheme.Accent),
            };

            for (int i = 0; i < modes.Length; i++)
            {
                int row = i / 3, colIdx = i % 3;
                int x = startX + colIdx * (cellW + gap);
                int y = startY + row * (cellH + gap);

                // 标签
                page.AddControl(new Label(_font)
                {
                    Text = modes[i].Label,
                    Location = new Point(x, y - 2),
                });

                // PictureBox
                var pb = new PictureBox
                {
                    Image = tex,
                    SizeMode = modes[i].Mode,
                    TintColor = modes[i].Tint,
                    Location = new Point(x, y + 30),
                    Size = new Point(cellW - 20, cellH - 50),
                };
                page.AddControl(pb);
            }
        }
    }

    // ── 数据绑定演示 ViewModel ──

    /// <summary>
    /// 演示数据源：实现标准 INotifyPropertyChanged，供 Binding 监听变更。
    /// 修改属性时通过 setter 触发 PropertyChanged 通知所有绑定。
    /// </summary>
    public class PlayerData : System.ComponentModel.INotifyPropertyChanged
    {
        private string _name = "战士";
        private int _hp = 75;
        private int _maxHp = 100;

        public string Name
        {
            get => _name;
            set { _name = value; OnPropertyChanged(nameof(Name)); }
        }

        public int HP
        {
            get => _hp;
            set { _hp = value; OnPropertyChanged(nameof(HP)); }
        }

        public int MaxHP
        {
            get => _maxHp;
            set { _maxHp = value; OnPropertyChanged(nameof(MaxHP)); }
        }

        public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged;

        private void OnPropertyChanged(string propertyName)
        {
            PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(propertyName));
        }
    }

    /// <summary>UIScene 的数据绑定演示部分方法。</summary>
    public partial class UIScene
    {
        private PlayerData _player;
        private System.Collections.Generic.List<Binding> _bindings = new();

        private void BuildDataBindingPage(Desktop desktop)
        {
            var page = new TabPage(_hTab, "数据绑定") { Name = "DataBindingPage" };
            _hTab.AddTabPage(page);

            _player = new PlayerData();

            int x = 30, y = 40;

            // === Name ←→ TextBox (TwoWay) ===
            page.AddControl(new Label(_font) { Text = "名称 (TwoWay):", Location = new Point(x, y) });
            var nameBox = new TextBox(_font)
            {
                Location = new Point(x + 230, y - 8),
                Size = new Point(500, 50),
            };
            page.AddControl(nameBox);
            _bindings.Add(nameBox.Bind("Text", _player, "Name", BindingMode.TwoWay));

            // === HP ←→ TrackBar (TwoWay) ===
            y += 60;
            page.AddControl(new Label(_font) { Text = "HP (TwoWay):", Location = new Point(x, y) });
            var hpSlider = new TrackBar
            {
                Location = new Point(x + 130, y - 8),
                Size = new Point(200, 44),
                Maximum = 100,
                Value = _player.HP,
            };
            page.AddControl(hpSlider);
            _bindings.Add(hpSlider.Bind("Value", _player, "HP", BindingMode.TwoWay));

            // === HP → Label (OneWay + 格式化转换器) ===
            y += 60;
            page.AddControl(new Label(_font) { Text = "HP显示 (OneWay):", Location = new Point(x, y) });
            var hpLabel = new Label(_font) { Location = new Point(x + 130, y) };
            page.AddControl(hpLabel);
            _bindings.Add(hpLabel.Bind("Text", _player, "HP", BindingMode.OneWay,
                new StringFormatConverter("F0")));

            // === HP → ProgressBar (OneWay) ===
            y += 50;
            var hpBar = new HorizontalProgressBar
            {
                Location = new Point(x, y),
                Size = new Point(330, 30),
                MaxValue = 100,
                Value = _player.HP,
            };
            page.AddControl(hpBar);
            _bindings.Add(hpBar.Bind("Value", _player, "HP", BindingMode.OneWay));

            // === 操作按钮：从代码修改 ViewModel，验证控件自动更新 ===
            y += 50;
            var btnChange = new Button(_font)
            {
                Text = "随机改名+改HP",
                TextAlign = TextAlign.Center,
                Location = new Point(x, y),
                Size = new Point(160, 44),
            };
            btnChange.Click += (s, e) =>
            {
                string[] names = { "战士", "法师", "牧师", "盗贼", "猎人" };
                _player.Name = names[new Random().Next(names.Length)];
                _player.HP = new Random().Next(0, 101);
                SetStatus($"ViewModel 已变更: Name={_player.Name}, HP={_player.HP}（控件应自动同步）");
            };
            page.AddControl(btnChange);

            var btnReset = new Button(_font)
            {
                Text = "重置为战士/75",
                TextAlign = TextAlign.Center,
                Location = new Point(x + 170, y),
                Size = new Point(160, 44),
            };
            btnReset.Click += (s, e) =>
            {
                _player.Name = "战士";
                _player.HP = 75;
                SetStatus("ViewModel 已重置（控件应自动同步）");
            };
            page.AddControl(btnReset);

            // 说明
            y += 55;
            page.AddControl(new Label(_font)
            {
                Text = "在 TextBox 输入/拖动 TrackBar 会回写 ViewModel；\n点按钮从代码改 ViewModel 会更新控件。",
                Location = new Point(x, y),
            });
        }
        /// <summary>ListBox 演示页：数据源填充、点击选中、滚轮滚动、增删项。</summary>
        private void BuildListBoxPage(Desktop desktop)
        {
            var page = new TabPage(_hTab, "列表") { Name = "ListBoxPage" };
            _hTab.AddTabPage(page);

            int x = 30, y = 40;

            // === 主列表：SetItems 填充 + 点击选中 ===
            var listBox = new ListBox(_font)
            {
                Location = new Point(x, y),
                Size = new Point(320, 330),
            };
            string[] inventory = { "铁剑", "橡木盾", "治疗药水 x3", "魔法卷轴", "皮甲", "金币袋", "火把", "绳索", "开锁器", "地图碎片", "精灵之弓", "龙鳞" };
            listBox.SetItems(inventory);
            page.AddControl(listBox);

            // === 选中信息展示 ===
            var infoLabel = new Label(_font)
            {
                Text = "选中: -",
                Location = new Point(x + 350, y),
            };
            page.AddControl(infoLabel);
            listBox.SelectedIndexChanged += (s, e) =>
            {
                infoLabel.Text = $"选中: [{listBox.SelectedIndex}] {listBox.SelectedText}";
                SetStatus($"ListBox 选中项变更: {listBox.SelectedText}");
            };
            // 触发一次初始显示
            infoLabel.Text = $"选中: [{listBox.SelectedIndex}] {listBox.SelectedText}";

            // === 操作按钮 ===
            int bx = x + 350, by = y + 50;
            var btnAdd = new Button(_font)
            {
                Text = "添加随机物品",
                TextAlign = TextAlign.Center,
                Location = new Point(bx, by),
                Size = new Point(150, 40),
            };
            string[] extraItems = { "回城卷轴", "抗毒药剂", "巨人腰带", "幻影斗篷", "贤者之石" };
            btnAdd.Click += (s, e) =>
            {
                listBox.AddItem(extraItems[new Random().Next(extraItems.Length)]);
                SetStatus($"ListBox 添加项，当前 {listBox.Count} 项");
            };
            page.AddControl(btnAdd);

            var btnRemove = new Button(_font)
            {
                Text = "删除选中项",
                TextAlign = TextAlign.Center,
                Location = new Point(bx, by + 50),
                Size = new Point(150, 40),
            };
            btnRemove.Click += (s, e) =>
            {
                if (listBox.SelectedIndex >= 0)
                {
                    listBox.RemoveItemAt(listBox.SelectedIndex);
                    SetStatus($"ListBox 删除项，剩余 {listBox.Count} 项");
                }
            };
            page.AddControl(btnRemove);

            var btnClear = new Button(_font)
            {
                Text = "清空",
                TextAlign = TextAlign.Center,
                Location = new Point(bx, by + 100),
                Size = new Point(150, 40),
            };
            btnClear.Click += (s, e) =>
            {
                listBox.Clear();
                SetStatus("ListBox 已清空");
            };
            page.AddControl(btnClear);

            // === 代码选中（验证 EnsureSelectedVisible 滚动到选中项）===
            var btnSelectLast = new Button(_font)
            {
                Text = "选中最后一项",
                TextAlign = TextAlign.Center,
                Location = new Point(bx, by + 150),
                Size = new Point(150, 40),
            };
            btnSelectLast.Click += (s, e) =>
            {
                if (listBox.Count > 0)
                {
                    listBox.SelectedIndex = listBox.Count - 1;
                    SetStatus($"ListBox 代码选中最后一项（应自动滚动可见）: {listBox.SelectedText}");
                }
            };
            page.AddControl(btnSelectLast);

            // === 数据绑定：SelectedIndex ↔ PlayerData.WeaponIndex 演示（OneWay）===
            by += 210;
            page.AddControl(new Label(_font)
            {
                Text = "列表选中 → 进度条 (OneWay 绑定 SelectedIndex)",
                Location = new Point(bx, by),
            });
            var indexBar = new HorizontalProgressBar
            {
                Location = new Point(bx, by + 35),
                Size = new Point(150, 24),
                MaxValue = Math.Max(1, listBox.Count - 1),
            };
            page.AddControl(indexBar);
            _bindings.Add(indexBar.Bind("Value", listBox, "SelectedIndex", BindingMode.OneWay));

            // 说明
            page.AddControl(new Label(_font)
            {
                Text = "鼠标悬停高亮 / 点击选中 / 滚轮滚动；\n右侧按钮验证增删项与代码选中。",
                Location = new Point(x, y + 345),
            });
        }

        /// <summary>GroupBox 分组容器演示页：标题嵌边框、工作区裁剪、嵌套分组。</summary>
        private void BuildGroupBoxPage(Desktop desktop)
        {
            var page = new TabPage(_hTab, "分组") { Name = "GroupBoxPage" };
            _hTab.AddTabPage(page);

            // === 左：角色属性组（Label + TrackBar + CheckBox）===
            var statsGroup = new GroupBox(_font)
            {
                Text = "角色属性",
                Location = new Point(30, 40),
                Size = new Point(320, 320),
            };
            page.AddControl(statsGroup);
            int sy = statsGroup.HeaderHeight + 10;
            statsGroup.AddControl(new Label(_font) { Text = "攻击力", Location = new Point(16, sy) });
            statsGroup.AddControl(new TrackBar
            {
                Location = new Point(16, sy + 40),
                Size = new Point(270, 40),
                Maximum = 100,
                Value = 65,
            });
            statsGroup.AddControl(new Label(_font) { Text = "防御力", Location = new Point(16, sy + 92) });
            statsGroup.AddControl(new TrackBar
            {
                Location = new Point(16, sy + 132),
                Size = new Point(270, 40),
                Maximum = 100,
                Value = 30,
            });
            statsGroup.AddControl(new CheckBox(_font) { Text = "启用飞行模式", Location = new Point(16, sy + 186) });
            _toolTip.SetToolTip(statsGroup, "GroupBox：标题嵌在顶部边框上，\n内容工作区从标题下方开始（悬停子控件会冒泡显示本提示）。");

            // === 右：显示设置组（含嵌套 GroupBox 验证裁剪交集）===
            var settingsGroup = new GroupBox(_font)
            {
                Text = "显示设置",
                Location = new Point(370, 40),
                Size = new Point(330, 320),
            };
            page.AddControl(settingsGroup);
            int dy = settingsGroup.HeaderHeight + 10;
            settingsGroup.AddControl(new CheckBox(_font) { Text = "垂直同步", Location = new Point(16, dy) });
            settingsGroup.AddControl(new CheckBox(_font) { Text = "显示帧率", Location = new Point(16, dy + 50) });
            settingsGroup.AddControl(new CheckBox(_font) { Text = "全屏抗锯齿", Location = new Point(16, dy + 100) });

            // 嵌套分组：内层内容超出内层边界 → 被内层工作区裁剪；再超出外层 → 双重裁剪
            var nested = new GroupBox(_font)
            {
                Text = "嵌套分组（裁剪验证）",
                Location = new Point(16, dy + 150),
                Size = new Point(290, 130),
            };
            settingsGroup.AddControl(nested);
            nested.AddControl(new Label(_font)
            {
                Text = "内层内容——超出内层边界的部分应被裁剪——超出外层边界同样被裁剪",
                Location = new Point(8, nested.HeaderHeight + 6),
            });
            _toolTip.SetToolTip(nested, "嵌套 GroupBox：内层裁剪与外层裁剪自动取交集。");

            page.AddControl(new Label(_font)
            {
                Text = "GroupBox 继承 Panel 滚动基座：默认不滚动、溢出裁剪；\n需要滚动时开启 AutoScroll 即可。",
                Location = new Point(30, 375),
            });
        }

        /// <summary>ToolTip 悬停提示演示页：延迟弹出 / 自动换行 / 冒泡 / 动态文本。</summary>
        private void BuildToolTipDemoPage(Desktop desktop)
        {
            var page = new TabPage(_hTab, "提示") { Name = "ToolTipPage" };
            _hTab.AddTabPage(page);

            int x = 30, y = 40;
            page.AddControl(new Label(_font)
            {
                Text = "把鼠标悬停在下列控件上约 0.5 秒：",
                Location = new Point(x, y),
            });
            y += 50;

            // 1) 按钮：基础静态提示
            var btn = new Button(_font)
            {
                Text = "普通按钮",
                TextAlign = TextAlign.Center,
                Location = new Point(x, y),
                Size = new Point(180, 44),
            };
            btn.ToolTipText = "按钮提示：悬停 0.5s 弹出，\n显示 5s 后自动隐藏；\n移到另一个有提示的控件只等 0.12s。";
            page.AddControl(btn);

            // 2) 滑块：多行提示
            var track = new TrackBar
            {
                Location = new Point(x + 210, y),
                Size = new Point(200, 44),
                Maximum = 100,
                Value = 50,
            };
            track.ToolTipText = "滑块提示：支持 \\n 多行文本。";
            page.AddControl(track);

            // 3) 动态提示：ToolTipTextNeeded 事件运行时计算
            var dynBtn = new Button(_font)
            {
                Text = "动态提示",
                TextAlign = TextAlign.Center,
                Location = new Point(x, y + 60),
                Size = new Point(180, 44),
            };
            page.AddControl(dynBtn);
            _toolTip.ToolTipTextNeeded += (s, e) =>
            {
                if (e.Control == dynBtn)
                {
                    e.Text = $"动态提示：本次弹出时间 {DateTime.Now:HH:mm:ss}";
                }
            };

            // 4) 长文本自动换行
            var wrapBtn = new Button(_font)
            {
                Text = "长文本换行",
                TextAlign = TextAlign.Center,
                Location = new Point(x, y + 120),
                Size = new Point(180, 44),
            };
            wrapBtn.ToolTipText = "长文本提示：超过最大宽度（默认 420px）自动按词/字折行——" +
                "中英混排 Grumpy wizards make toxic brew for the evil Queen and Jack——" +
                "靠近屏幕右缘/下缘时提示窗口会翻转到光标左侧或上方。";
            page.AddControl(wrapBtn);

            // 5) 冒泡提示：给整个 ListBox 设置一条提示，悬停列表项同样触发
            var list = new ListBox(_font)
            {
                Location = new Point(x + 210, y + 60),
                Size = new Point(260, 150),
            };
            list.SetItems(new[] { "悬停我（整条）", "提示设置在 ListBox 上", "子项冒泡到容器提示" });
            _toolTip.SetToolTip(list, "冒泡提示：提示设置在 ListBox 容器上，悬停任意列表项（命中深度是 ListBox 自身）都会显示本提示。");
            page.AddControl(list);

            // 6) 显示层级切换：TopMost（所有控件之上）/ OwnerContainerTop（仅宿主窗口之上）
            var layerLabel = new Label(_font)
            {
                Text = "显示层级：",
                Location = new Point(x + 500, y),
            };
            page.AddControl(layerLabel);
            var layerCombo = new ComboBox(_font)
            {
                Location = new Point(x + 500, y + 30),
                Width = 230,
            };
            layerCombo.AddItem("所有控件最顶层", ToolTipDisplayMode.TopMost);
            layerCombo.AddItem("宿主窗口最顶层", ToolTipDisplayMode.OwnerContainerTop);
            layerCombo.SelectedIndex = 0;
            layerCombo.SelectedIndexChanged += (s, e) =>
            {
                _toolTip.DisplayMode = (ToolTipDisplayMode)layerCombo.SelectedItem;
            };
            page.AddControl(layerCombo);

            page.AddControl(new Label(_font)
            {
                Text = "提示窗口不参与命中测试：鼠标穿透，不遮挡底下控件的交互；顶部主题按钮也已挂上提示。\n" +
                       "两种层级下提示都不会被任何容器裁剪：「所有控件最顶层」压在一切窗口（含模态对话框）之上；\n" +
                       "「宿主窗口最顶层」只盖住提示宿主所在的窗口，会被更高层的窗口盖住——\n" +
                       "可先悬停弹出提示，再点击标题栏把别的窗口拖到提示之上对比两种模式。",
                Location = new Point(x, y + 240),
            });
        }

        /// <summary>RichTextBox 专项测试页：覆盖解析、跨 Run 换行、编辑、格式化、撤销重做、剪贴板、
        /// 滚轮滚动、只读模式、数据绑定等全部功能。顶部只读预览通过 OneWay 绑定实时联动编辑框；
        /// 底部状态条每帧刷新光标/选区/撤销重做/滚动等内部状态；中部两类工具栏 + 测试场景按钮。</summary>
        private void BuildRichTextPage(Desktop desktop)
        {
            var page = new TabPage(_hTab, "富文本测试") { Name = "RichTextPage" };
            _hTab.AddTabPage(page);

            int x = 12;
            #region 只读预览（OneWay 绑定联动）
            var preview = new RichTextBox(_font, 15)
            {
                Location = new Point(x, 8),
                Size = new Point(696, 60),
                IsReadOnly = true,
                Name = "RtPreview",
            };
            page.AddControl(preview);
            #endregion

            #region 主编辑框
            var edit = new RichTextBox(_font, 16)
            {
                Location = new Point(x, 76),
                Size = new Point(696, 168),
                Name = "RtEdit",
            };
            _rtEditTest = edit;
            edit.RtfText = "[b]可编辑富文本[/b]：选中这段文字后点工具栏 [color=#5694F7]B/I/U[/color] 或颜色按钮。\n" +
                           "方向键移动（跨行按最近 X 对齐）；Home/End 行首行尾；Ctrl+方向键按词移动；Ctrl+A 全选；\n" +
                           "Ctrl+C/X/V 复制/剪切/粘贴；Ctrl+Z/Y 撤销/重做；Backspace/Delete 删除；回车换行。";
            preview.RtfText = edit.Text;
            preview.Bind("RtfText", edit, "Text", BindingMode.OneWay);
            page.AddControl(edit);
            #endregion

            #region 工具栏：格式化命令
            int fx = x, fy = 250;
            int fw = 84, fh = 30, fg = 6;
            void FmtBtn(string text, Action act)
            {
                var b = new Button(_font) { Text = text, TextAlign = TextAlign.Center, Size = new Point(fw, fh), Location = new Point(fx, fy) };
                b.Click += (s, e) => act();
                page.AddControl(b);
                fx += fw + fg;
            }
            FmtBtn("B 加粗", edit.ToggleBold);
            FmtBtn("I 斜体", edit.ToggleItalic);
            FmtBtn("U 下划线", edit.ToggleUnderline);
            FmtBtn("红", () => edit.ApplyColor("red"));
            FmtBtn("蓝", () => edit.ApplyColor("#5694F7"));
            FmtBtn("绿", () => edit.ApplyColor("green"));
            FmtBtn("大字号", () => edit.ApplySize(24));
            FmtBtn("小字号", () => edit.ApplySize(12));
            #endregion

            #region 工具栏：段落对齐（[align=...] 演示）
            int alx = x, aly = 286;
            void AlignBtn(string text, string mode)
            {
                var b = new Button(_font) { Text = text, TextAlign = TextAlign.Center, Size = new Point(fw, fh), Location = new Point(alx, aly) };
                b.Click += (s, e) =>
                {
                    if (edit.HasSelection)
                        edit.ApplyAlign(mode);
                    else
                        edit.RtfText = $"[align={mode}]这一整段会按 {mode} 对齐显示，可跨多行验证段落对齐效果。[/align]";
                };
                page.AddControl(b);
                alx += fw + fg;
            }
            AlignBtn("左对齐", "left");
            AlignBtn("居中", "center");
            AlignBtn("右对齐", "right");
            #endregion

            #region 工具栏：选区 / 剪贴板 / 撤销
            int ex = x, ey = 322;
            void EditBtn(string text, Action act)
            {
                var b = new Button(_font) { Text = text, TextAlign = TextAlign.Center, Size = new Point(fw, fh), Location = new Point(ex, ey) };
                b.Click += (s, e) => act();
                page.AddControl(b);
                ex += fw + fg;
            }
            EditBtn("全选", edit.SelectAll);
            EditBtn("复制", edit.CopySelection);
            EditBtn("剪切", edit.CutSelection);
            EditBtn("粘贴", edit.Paste);
            EditBtn("撤销", edit.Undo);
            EditBtn("重做", edit.Redo);
            #endregion

            #region 状态条（每帧刷新）
            _rtStatus = new Label(_font)
            {
                Location = new Point(x, 358),
                Name = "RtStatus",
                ForegroundColor = UITheme.Accent,
            };
            page.AddControl(_rtStatus);
            RefreshRtStatus();
            #endregion

            #region 测试场景：加载特定内容验证各功能
            int sx = x, sy = 386;
            int sw2 = 110, sh2 = 26;
            void ScnBtn(string text, Action act)
            {
                var b = new Button(_font) { Text = text, TextAlign = TextAlign.Center, Size = new Point(sw2, sh2), Location = new Point(sx, sy) };
                b.Click += (s, e) => act();
                page.AddControl(b);
                sx += sw2 + 6;
                if (sx > x + 696 - sw2) { sx = x; sy += sh2 + 6; }
            }
            ScnBtn("基础混排", () => edit.RtfText = "[b]粗体[/b] [i]斜体[/i] [u]下划线[/u] [color=red]红[/color] [color=#33D17A]绿[/color] [size=24]24px[/size] [size=12]12px[/size]");
            ScnBtn("嵌套样式", () => edit.RtfText = "[b]粗体含[color=#5694F7]蓝[/color]与[i]粗斜[/i][/b] [u]下划线[/u]可自由组合");
            ScnBtn("超长硬拆", () => edit.RtfText = "超长英文单词硬拆：AntidisestablishmentarianismSupercalifragilisticexpialidocious 后面的也会在任意位置断开。");
            ScnBtn("中英+长URL", () => edit.RtfText = "[size=26]标题[/size]\nStoneEngine 的 [b]BBCode[/b] 支持中英文混排：https://example.com/very/long/path/that/exceeds/line/width/and/must/be/hard/split/across/lines");
            ScnBtn("对齐演示", () => edit.RtfText = "[align=left]左对齐：段落级对齐标签控制整段水平位置。[/align]\n[align=center]居中：适合标题或署名，可跨多行。[/align]\n[align=right]右对齐：常用于注释或落款。[/align]");
            ScnBtn("取消包裹测试", () => { edit.RtfText = "选中[选择我]后按B应取消包裹"; edit.Select(2, 4); });
            ScnBtn("预设选区", () => { edit.RtfText = "这是一段用于验证选区高亮与跨行光标对齐的较长中文测试文本。"; edit.Select(4, 6); });
            ScnBtn("多行滚动", () => edit.RtfText = string.Join("\n", Enumerable.Range(1, 30).Select(i => $"第{i}行：用于验证滚轮滚动与光标滚动跟随的多行文本内容。")));
            ScnBtn("只读切换", () => { edit.IsReadOnly = !edit.IsReadOnly; SetStatus($"富文本只读模式：{(edit.IsReadOnly ? "已开启（不接收键盘/格式化/删除）" : "已关闭")}"); });
            ScnBtn("清空", () => edit.RtfText = "");
            #endregion

            page.AddControl(new Label(_font)
            {
                Text = "键盘：单击定位 / 拖拽或Shift+单击选 / 方向键移 / Home·End / Ctrl+方向键按词 / Ctrl+A 全选 / Ctrl+C·X·V / Ctrl+Z·Y / Backspace·Delete / 回车换行",
                Location = new Point(x, sy + sh2 + 4),
                ForegroundColor = UITheme.TextMuted,
            });
        }

        /// <summary>每帧刷新富文本测试状态条（光标/选区/撤销重做/滚动/行数）。</summary>
        private void RefreshRtStatus()
        {
            if (_rtEditTest == null || _rtStatus == null) return;
            var e = _rtEditTest;
            _rtStatus.Text = $"光标={e.CaretIndex} 选区[{e.SelectionStart},{e.SelectionEnd}]长{e.SelectionLength} " +
                             $"撤销{e.UndoDepth}/重做{e.RedoDepth} 滚动{e.ScrollOffset:F0}/{e.ContentHeight:F0} 行{e.LineCount} " +
                             $"{(e.IsReadOnly ? "只读" : "可编辑")}";
        }

        protected override void Update(GameTime gameTime)
        {
            base.Update(gameTime);
            // 富文本专项测试：每帧刷新内部状态（光标/选区/撤销重做/滚动随编辑实时变化）
            RefreshRtStatus();
            // 锚点系统专项测试：选中锚点页时刷新右下角状态面板
            UpdateAnchorStatus();
        }

        private static string SampleRtf(int index)
        {
            switch (index)
            {
                case 1:
                    return "嵌套样式演示：[b]粗体里包含 [color=#5694F7]蓝色文本[/color] 与 [i]粗斜体[/i][/b]，\n" +
                           "所有样式在解析时由样式栈合并，渲染时逐 run 独立绘制。\n\n" +
                           "[u]下划线[/u] 可与 [b][color=green]粗体绿色[/color][/b] 自由组合——" +
                           "这是一段故意写得很长很长很长很长很长很长很长很长很长很长很长的文本，用来验证富文本布局引擎能够在任意 run 边界或 run 内部正确地贪心折行。";
                case 2:
                    return "[size=28]富文本标题[/size]\n" +
                           "[color=#5694F7]StoneEngine[/color] 的 UI 系统现已支持 [b]BBCode[/b] 富文本。\n" +
                           "You can mix [i]English[/i] words and 中文混排 without breaking line layout.\n" +
                           "超长URL示例：https://example.com/very/long/path/that/exceeds/the/line/width/and/must/be/hard/split";
                default:
                    return "普通文本与 [b]粗体[/b]、[i]斜体[/i]、[u]下划线[/u] 混排，\n" +
                           "还能用 [color=red]红色[/color]、[color=#33D17A]绿色[/color] 与 [size=22]22px 大字[/size]。\n\n" +
                           "这是一段较长的中文段落，用于验证富文本布局引擎的跨 Run 换行：当光标所在行宽度超出控件时，会按词与 CJK 单字贪心折行，折行点可落在任意 run 内部或 run 边界，且每个 run 仍保持其独立的颜色、字号与字形样式。";
            }
        }

        // ============================================================
        // 锚点系统专项测试（分场景，每场景独立 TabPage，直观准确）
        // ============================================================

        // ---------- 通用辅助 ----------
        /// <summary>在指定页顶部加一个说明性标题（Anchor=TopLeft）。</summary>
        private static void AddPageHeader(TabPage page, string text)
        {
            var lbl = new Label(page.Font)
            {
                Text = text,
                Location = new Point(16, 10),
                ForegroundColor = UITheme.Text,
                Name = page.Name + "_Header",
            };
            lbl.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            page.AddControl(lbl);
        }

        /// <summary>创建单个演示块：带标题+描述的彩色Panel。返回已配置但尚未设置Anchor的Panel。</summary>
        private Panel MakeDemoPanel(string name, string title, string desc, Color bg)
        {
            var panel = new Panel(_font)
            {
                Name = name,
                BackgroundColor = new Color(bg.R, bg.G, bg.B, (byte)230),
            };
            panel.AddControl(new Label(_font)
            {
                Text = title,
                Location = new Point(14, 14),
                ForegroundColor = Color.White,
            });
            panel.AddControl(new Label(_font)
            {
                Text = desc,
                Location = new Point(14, 14 + 52),
                ForegroundColor = Color.White,
            });
            return panel;
        }

        /// <summary>添加右下角 3 行状态面板。返回 Label 数组以便后续赋值。</summary>
        private Label[] AddStatusPanel(TabPage page, int bottomY, int rightX, int panelW, params string[] initTexts)
        {
            var labels = new Label[initTexts.Length];
            for (int i = 0; i < initTexts.Length; i++)
            {
                labels[i] = new Label(_font)
                {
                    Text = initTexts[i],
                    ForegroundColor = Color.Black,
                    Location = new Point(rightX + 8, bottomY + 14 + i * 38),
                    Size = new Point(panelW - 16, 36),
                    Name = $"{page.Name}_StatusL{i + 1}",
                };
                labels[i].Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
                page.AddControl(labels[i]);
            }
            return labels;
        }

        static string Fmt(Control c) => $"({c.Location.X,4},{c.Location.Y,4}) {c.Width,4}×{c.Height,4}";

        // ---------- 场景 1：四角定位 ----------
        TabPage     _pgCorners;
        Panel       _cTL, _cTR, _cBL, _cBR;
        Label[]     _cStatus;
        private void BuildAnchor_CornersPage()
        {
            _pgCorners = new TabPage(_hTab, "锚-四角定位") { Name = "AC_Corners" };
            _hTab.AddTabPage(_pgCorners);
            int pw = _pgCorners.Width, ph = _pgCorners.Height;
            AddPageHeader(_pgCorners, "四角定位：TopLeft / TopRight / BottomLeft / BottomRight");
            const int W = 360, H = 220, PAD = 24;

            _cTL = MakeDemoPanel("Corner_TL", "A 左上角", "Anchor = Top, Left\n位置与尺寸均不变", new Color(228, 100, 98));
            _cTL.Location = new Point(PAD, 60);
            _cTL.Size = new Point(W, H);
            _cTL.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            _pgCorners.AddControl(_cTL);

            _cTR = MakeDemoPanel("Corner_TR", "B 右上角", "Anchor = Top, Right\n右边缘距离保持不变", new Color(99, 134, 235));
            _cTR.Location = new Point(pw - W - PAD, 60);
            _cTR.Size = new Point(W, H);
            _cTR.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _pgCorners.AddControl(_cTR);

            _cBL = MakeDemoPanel("Corner_BL", "C 左下角", "Anchor = Bottom, Left\n下边缘距离保持不变", new Color(86, 186, 223));
            _cBL.Location = new Point(PAD, ph - H - PAD);
            _cBL.Size = new Point(W, H);
            _cBL.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            _pgCorners.AddControl(_cBL);

            _cBR = MakeDemoPanel("Corner_BR", "D 右下角", "Anchor = Bottom, Right\n右下角两点距离保持", new Color(128, 210, 180));
            _cBR.Location = new Point(pw - W - PAD, ph - H - PAD);
            _cBR.Size = new Point(W, H);
            _cBR.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            _pgCorners.AddControl(_cBR);

            // 状态面板放在右下角 D 块之上（覆盖其上半部分）
            _cStatus = AddStatusPanel(_pgCorners, ph - H - PAD, pw - W - PAD, W,
                "Page: ...", "A(TL): ...", "B(TR): ... | C(BL): ...", "D(BR): ...");
            SetStatus("已加载 [锚-四角定位] 页：拖动窗口，观察四个角块分别贴紧各自角落");
        }

        // ---------- 场景 2：单边平移 ----------
        TabPage     _pgSingle;
        Panel       _sLeft, _sRight, _sTop, _sBottom;
        Label[]     _sStatus;
        private void BuildAnchor_SingleEdgePage()
        {
            _pgSingle = new TabPage(_hTab, "锚-单边平移") { Name = "AC_Single" };
            _hTab.AddTabPage(_pgSingle);
            int pw = _pgSingle.Width, ph = _pgSingle.Height;
            AddPageHeader(_pgSingle, "单边锚定：单独 Left / Right / Top / Bottom 观察平移行为");
            const int W = 300, H = 200, PAD = 24;
            int cx = pw / 2 - W / 2, cy = ph / 2 - H / 2; // 初始都放在中心位置

            _sLeft = MakeDemoPanel("Single_Left", "A 仅锚 Left", "Anchor = Left\n等价 TopLeft：X 不变",
                new Color(228, 100, 98));
            _sLeft.Location = new Point(cx, cy);
            _sLeft.Size = new Point(W, H);
            _sLeft.Anchor = AnchorStyles.Left;
            _pgSingle.AddControl(_sLeft);

            _sRight = MakeDemoPanel("Single_Right", "B 仅锚 Right", "Anchor = Right\n跟随右边缘平移，W 不变",
                new Color(99, 134, 235));
            _sRight.Location = new Point(cx, cy - H / 2 - 30 - H);  // 放在上方，避免重叠
            _sRight.Size = new Point(W, H);
            _sRight.Anchor = AnchorStyles.Right;
            _pgSingle.AddControl(_sRight);

            _sTop = MakeDemoPanel("Single_Top", "C 仅锚 Top", "Anchor = Top\n等价 TopLeft：Y 不变",
                new Color(105, 179, 128));
            _sTop.Location = new Point(cx - W / 2 - 20 - W, cy); // 放在左侧
            _sTop.Size = new Point(W, H);
            _sTop.Anchor = AnchorStyles.Top;
            _pgSingle.AddControl(_sTop);

            _sBottom = MakeDemoPanel("Single_Bottom", "D 仅锚 Bottom", "Anchor = Bottom\n跟随下边缘平移，H 不变",
                new Color(255, 163, 114));
            _sBottom.Location = new Point(cx - W / 2 - 20 - W, cy - H / 2 - 30 - H); // 左上
            _sBottom.Size = new Point(W, H);
            _sBottom.Anchor = AnchorStyles.Bottom;
            _pgSingle.AddControl(_sBottom);

            // 状态面板（右下角独立区，不与演示块重叠）
            int sx = pw - 500, sy = ph - 180;
            _sStatus = AddStatusPanel(_pgSingle, sy, sx, 480,
                "Page: ...", "A(仅Left): " + Fmt(_sLeft), "B(仅Right): " + Fmt(_sRight),
                "C(仅Top): " + Fmt(_sTop) + " | D(仅Bottom): " + Fmt(_sBottom));
        }

        // ---------- 场景 3：横向拉伸 ----------
        TabPage     _pgHStretch;
        Panel       _hTop, _hBottom;
        Label[]     _hStatus;
        private void BuildAnchor_HStretchPage()
        {
            _pgHStretch = new TabPage(_hTab, "锚-横向拉伸") { Name = "AC_HStretch" };
            _hTab.AddTabPage(_pgHStretch);
            int pw = _pgHStretch.Width, ph = _pgHStretch.Height;
            AddPageHeader(_pgHStretch, "横向拉伸：Anchor = Left, Right（高度固定，宽度跟随）");
            const int H = 180, PAD = 24, TOP = 60;

            // 参考块：左右各放一个固定宽度的 Anchor=TopLeft/TopRight 彩色小块，用来参照"左右距离 PAD 不变"
            var refL = MakeDemoPanel("H_RefL", "◀ 参照左", "Anchor=TopLeft\n宽高不变（距离左 PAD）",
                new Color(200, 140, 160));
            refL.Location = new Point(PAD, TOP);
            refL.Size = new Point(200, 120);
            refL.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            _pgHStretch.AddControl(refL);

            var refR = MakeDemoPanel("H_RefR", "参照右 ▶", "Anchor=TopRight\n宽高不变（距离右 PAD）",
                new Color(160, 140, 200));
            refR.Location = new Point(pw - 200 - PAD, TOP);
            refR.Size = new Point(200, 120);
            refR.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _pgHStretch.AddControl(refR);

            // 顶部横条：距离上边缘 PAD+120+GAP，在左右参照块之间
            int y1 = TOP + 120 + 20;
            _hTop = MakeDemoPanel("H_TopBar", "A 顶部横条",
                "Anchor = Top, Left, Right\n高度不变，宽度随页面在左右参照块间拉伸",
                new Color(105, 179, 128));
            _hTop.Location = new Point(PAD + 200 + 20, y1);
            _hTop.Size = new Point(pw - (PAD + 200 + 20) - (200 + 20 + PAD), H);
            _hTop.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _pgHStretch.AddControl(_hTop);

            // 底部横条：距离下边缘 PAD
            int y2 = ph - PAD - H;
            _hBottom = MakeDemoPanel("H_BottomBar", "B 底部横条",
                "Anchor = Bottom, Left, Right\n高度不变，宽度随页面拉伸",
                new Color(255, 163, 114));
            _hBottom.Location = new Point(PAD, y2);
            _hBottom.Size = new Point(pw - PAD * 2, H);
            _hBottom.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            _pgHStretch.AddControl(_hBottom);

            int sx = pw - 520, sy = ph - 160;
            _hStatus = AddStatusPanel(_pgHStretch, sy, sx, 500,
                "Page: ...", "A(顶横): " + Fmt(_hTop), "B(底横): " + Fmt(_hBottom));
        }

        // ---------- 场景 4：纵向拉伸 ----------
        TabPage     _pgVStretch;
        Panel       _vLeft, _vRight;
        Label[]     _vStatus;
        private void BuildAnchor_VStretchPage()
        {
            _pgVStretch = new TabPage(_hTab, "锚-纵向拉伸") { Name = "AC_VStretch" };
            _hTab.AddTabPage(_pgVStretch);
            int pw = _pgVStretch.Width, ph = _pgVStretch.Height;
            AddPageHeader(_pgVStretch, "纵向拉伸：Anchor = Top, Bottom（宽度固定，高度跟随）");
            const int W = 300, PAD = 24, LX = 60;

            // 上下参照块（固定高度）
            var refT = MakeDemoPanel("V_RefT", "▲ 参照上", "Anchor=TopLeft\n尺寸不变（距上 PAD）",
                new Color(180, 150, 120));
            refT.Location = new Point(LX, PAD + 40);
            refT.Size = new Point(180, 80);
            refT.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            _pgVStretch.AddControl(refT);

            var refB = MakeDemoPanel("V_RefB", "参照下 ▼", "Anchor=BottomLeft\n尺寸不变（距下 PAD）",
                new Color(120, 150, 180));
            refB.Location = new Point(LX, ph - PAD - 80);
            refB.Size = new Point(180, 80);
            refB.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            _pgVStretch.AddControl(refB);

            // 左列纵向拉伸：LX 下方列，夹在上下参照块之间
            int x1 = LX + 180 + 24;
            int y1 = PAD + 40 + 80 + 20;
            int h1 = ph - y1 - (PAD + 80 + 20);
            _vLeft = MakeDemoPanel("V_LeftCol", "A 左列拉伸",
                "Anchor = Left, Top, Bottom\n宽度不变，高度在上下参照块间拉伸",
                new Color(242, 182, 74));
            _vLeft.Location = new Point(x1, y1);
            _vLeft.Size = new Point(W, h1);
            _vLeft.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Bottom;
            _pgVStretch.AddControl(_vLeft);

            // 右列纵向拉伸
            int x2 = pw - PAD - W;
            _vRight = MakeDemoPanel("V_RightCol", "B 右列拉伸",
                "Anchor = Right, Top, Bottom\n宽度不变，高度全程拉伸",
                new Color(210, 128, 170));
            _vRight.Location = new Point(x2, PAD + 40);
            _vRight.Size = new Point(W, ph - (PAD + 40) - PAD);
            _vRight.Anchor = AnchorStyles.Right | AnchorStyles.Top | AnchorStyles.Bottom;
            _pgVStretch.AddControl(_vRight);

            int sx = pw - 520, sy = ph - 160;
            _vStatus = AddStatusPanel(_pgVStretch, sy, sx, 500,
                "Page: ...", "A(左列): " + Fmt(_vLeft), "B(右列): " + Fmt(_vRight));
        }

        // ---------- 场景 5：All 填充 + 嵌套锚定 ----------
        TabPage     _pgFill;
        Panel       _fOuter;
        Panel       _fInTL, _fInTR, _fInBL, _fInBR, _fInCenter;
        Label[]     _fStatus;
        private void BuildAnchor_FillAndNestPage()
        {
            _pgFill = new TabPage(_hTab, "锚-填充+嵌套") { Name = "AC_FillNest" };
            _hTab.AddTabPage(_pgFill);
            int pw = _pgFill.Width, ph = _pgFill.Height;
            AddPageHeader(_pgFill, "Anchor=All 填充 + 二级嵌套锚定（容器锚定后，子控件再锚到容器）");
            const int PAD = 36, HEAD = 56;

            // 外层容器：Anchor=All，距离四边 PAD
            _fOuter = MakeDemoPanel("F_Outer", "外层容器 Anchor=All",
                "距离页四边 PAD=36，宽高同时随页面拉伸", new Color(170, 128, 220));
            _fOuter.Location = new Point(PAD, PAD + HEAD);
            _fOuter.Size = new Point(pw - PAD * 2, ph - (PAD + HEAD) - PAD);
            _fOuter.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right | AnchorStyles.Bottom;
            _pgFill.AddControl(_fOuter);

            // 注意：子控件需要先 Add 到外层（此时 Parent 被设置、捕获锚定基准），
            // 再设置 Anchor（Anchor setter 会再次以当前布局位置捕获距离并应用）。
            // 但更稳妥的是：先 Add 到父容器，父容器已知 Width/Height → 设置 Location/Size → 设置 Anchor。
            // 此处 _fOuter 已挂载，Width/Height 即上述初始尺寸，正确。

            const int IW = 260, IH = 140, IPAD = 24;
            int ow = _fOuter.Width, oh = _fOuter.Height;

            // 内层 A：TL
            _fInTL = MakeDemoPanel("F_InTL", "内层A TL", "Anchor=Top,Left", new Color(228, 100, 98));
            _fInTL.Location = new Point(IPAD, IPAD + 50);
            _fInTL.Size = new Point(IW, IH);
            _fOuter.AddControl(_fInTL);
            _fInTL.Anchor = AnchorStyles.Top | AnchorStyles.Left;

            // 内层 B：TR
            _fInTR = MakeDemoPanel("F_InTR", "内层B TR", "Anchor=Top,Right", new Color(99, 134, 235));
            _fInTR.Location = new Point(ow - IW - IPAD, IPAD + 50);
            _fInTR.Size = new Point(IW, IH);
            _fOuter.AddControl(_fInTR);
            _fInTR.Anchor = AnchorStyles.Top | AnchorStyles.Right;

            // 内层 C：BL
            _fInBL = MakeDemoPanel("F_InBL", "内层C BL", "Anchor=Bottom,Left", new Color(86, 186, 223));
            _fInBL.Location = new Point(IPAD, oh - IH - IPAD);
            _fInBL.Size = new Point(IW, IH);
            _fOuter.AddControl(_fInBL);
            _fInBL.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;

            // 内层 D：BR
            _fInBR = MakeDemoPanel("F_InBR", "内层D BR", "Anchor=Bottom,Right", new Color(128, 210, 180));
            _fInBR.Location = new Point(ow - IW - IPAD, oh - IH - IPAD);
            _fInBR.Size = new Point(IW, IH);
            _fOuter.AddControl(_fInBR);
            _fInBR.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;

            // 内层 E：中央填充（All）
            int cx0 = IPAD + IW + IPAD;
            int cy0 = IPAD + 50 + IH + IPAD;
            int cw0 = ow - cx0 - (IPAD + IW + IPAD);
            int ch0 = oh - cy0 - (IPAD + IH + IPAD);
            _fInCenter = MakeDemoPanel("F_InCenter", "内层E 中央 All",
                "Anchor=All：四向拉伸，始终填满中央", new Color(105, 179, 128));
            _fInCenter.Location = new Point(cx0, cy0);
            _fInCenter.Size = new Point(cw0, ch0);
            _fOuter.AddControl(_fInCenter);
            _fInCenter.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right | AnchorStyles.Bottom;

            // 页面右下角状态面板（相对于 TabPage 的 Bottom|Right，不与外层容器重叠）
            int sx = pw - 520, sy = ph - 180;
            _fStatus = AddStatusPanel(_pgFill, sy, sx, 500,
                "Page: ... | Outer: " + Fmt(_fOuter),
                "A(TL): " + Fmt(_fInTL) + " | B(TR): " + Fmt(_fInTR),
                "C(BL): " + Fmt(_fInBL) + " | D(BR): " + Fmt(_fInBR),
                "E(中央All): " + Fmt(_fInCenter));
        }

        // ---------- 背景纹理测试 ----------
        TabPage     _pgBackground;
        Texture2D   _bgTexStripe, _bgTexRadial, _bgTexLogo;
        Panel       _bgTL, _bgTR, _bgBL, _bgBR, _bgNestOuter, _bgNestInner;
        Label[]     _bgStatus;

        /// <summary>程序化生成 64×64 斜纹条纹图（适合 Tile 平铺）。</summary>
        private static Texture2D MakeStripeTile(GraphicsDevice gd)
        {
            const int W = 64, H = 64;
            var px = new Color[W * H];
            var cA = new Color(98, 160, 234, 230);   // 蓝
            var cB = new Color(35, 55, 95, 230);     // 深蓝底
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                    px[y * W + x] = ((x + y) % 16) < 8 ? cA : cB;
            var tex = new Texture2D(gd, W, H, false, SurfaceFormat.Color);
            tex.SetData(px);
            return tex;
        }

        /// <summary>程序化生成 256×256 径向渐变圆（带 Alpha，适合 Zoom 等比居中）。</summary>
        private static Texture2D MakeRadialGradient(GraphicsDevice gd)
        {
            const int W = 256, H = 256;
            var px = new Color[W * H];
            float cx = W * 0.5f, cy = H * 0.5f;
            float maxR = MathF.Min(cx, cy);
            for (int y = 0; y < H; y++)
            {
                for (int x = 0; x < W; x++)
                {
                    float dx = x + 0.5f - cx, dy = y + 0.5f - cy;
                    float d = MathF.Sqrt(dx * dx + dy * dy);
                    float t = Math.Clamp(d / maxR, 0f, 1f);
                    // 中心(红→橙)向外(紫)，半径外透明
                    byte a = (byte)(d <= maxR ? 255 : 0);
                    byte r = (byte)Math.Clamp(255 - 60 * t, 0, 255);
                    byte g = (byte)Math.Clamp(180 - 140 * t, 0, 255);
                    byte b = (byte)Math.Clamp(80 + 170 * t, 0, 255);
                    px[y * W + x] = new Color(r, g, b, a);
                }
            }
            var tex = new Texture2D(gd, W, H, false, SurfaceFormat.Color);
            tex.SetData(px);
            return tex;
        }

        /// <summary>程序化生成 480×180 Logo/色块（带圆角内阴影描边，适合 Stretch/Center 比较）。</summary>
        private static Texture2D MakeLogoBlock(GraphicsDevice gd)
        {
            const int W = 480, H = 180;
            var px = new Color[W * H];
            var bgTop = new Color(60, 179, 113);
            var bgBot = new Color(32, 118, 74);
            var edge = new Color(255, 255, 255, 200);
            var shadow = new Color(0, 0, 0, 60);
            int radius = 28;
            for (int y = 0; y < H; y++)
            {
                for (int x = 0; x < W; x++)
                {
                    // 渐变底色
                    float ty = y / (float)(H - 1);
                    byte r = (byte)Math.Clamp(bgTop.R + (bgBot.R - bgTop.R) * ty, 0, 255);
                    byte g = (byte)Math.Clamp(bgTop.G + (bgBot.G - bgTop.G) * ty, 0, 255);
                    byte b = (byte)Math.Clamp(bgTop.B + (bgBot.B - bgTop.B) * ty, 0, 255);
                    Color c = new Color(r, g, b, byte.MaxValue);

                    // 圆角矩形 SDF
                    int rx = Math.Min(x, W - 1 - x);
                    int ry = Math.Min(y, H - 1 - y);
                    int m = Math.Min(rx, ry);
                    bool insideRect = x >= 0 && x < W && y >= 0 && y < H;
                    bool inCorner = rx < radius && ry < radius;
                    float signedDist = insideRect ? -m : m;
                    if (inCorner)
                    {
                        int cx = x < radius ? radius : W - 1 - radius;
                        int cy = y < radius ? radius : H - 1 - radius;
                        float d = MathF.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
                        signedDist = d - radius;
                    }
                    // 圆角外透明
                    if (signedDist > 0)
                    {
                        c = Color.Transparent;
                    }
                    else
                    {
                        // 2px 白色描边
                        if (signedDist >= -2.5f) c = edge;
                        // 顶部 10px 阴影
                        if (y < 10 && y >= 0)
                        {
                            byte sa = (byte)(shadow.A * (1 - y / 10f));
                            c = Color.Lerp(c, shadow, sa / 255f);
                        }
                    }
                    px[y * W + x] = c;
                }
            }
            var tex = new Texture2D(gd, W, H, false, SurfaceFormat.Color);
            tex.SetData(px);
            return tex;
        }

        private void BuildBackgroundTexturePage()
        {
            // 通过 Scene.Game 取 GraphicsDevice（UIScene 继承自 Scene，Initialize 已执行 Game 非空）
            var graphicsDevice = Game.GraphicsDevice;
            // 一次性生成 3 张程序化纹理，场景生命周期内复用（避免 GC/重建）
            _bgTexStripe ??= MakeStripeTile(graphicsDevice);
            _bgTexRadial ??= MakeRadialGradient(graphicsDevice);
            _bgTexLogo   ??= MakeLogoBlock(graphicsDevice);

            _pgBackground = new TabPage(_hTab, "背景-自定义纹理") { Name = "BG_Texture" };
            _hTab.AddTabPage(_pgBackground);
            int pw = _pgBackground.Width, ph = _pgBackground.Height;
            AddPageHeader(_pgBackground, "BackgroundImage + 5 种 BackgroundImageLayout + 纹理+底色透明叠加");

            // 页面装饰层：整页 Tile 斜纹，放在最底层，Anchor=All 随页缩放
            var pageBack = new Panel(_font)
            {
                Name = "BG_PageBack",
                Location = new Point(0, 56),
                Size = new Point(pw, ph - 56),
                Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right | AnchorStyles.Bottom,
                BackgroundColor = new Color(44, 48, 56),
                BackgroundImage = _bgTexStripe,
                BackgroundImageLayout = BackgroundImageLayout.Tile,
            };
            _pgBackground.AddControl(pageBack);

            // 四个演示块拼成 2×2（以 TabPage 坐标系布局，Anchor 分别贴到四角）
            const int PAD = 40, GAP = 24, HEAD = 56;
            int cellW = (pw - PAD * 2 - GAP) / 2;
            int cellH = (ph - PAD - HEAD - PAD - GAP) / 2;

            // TL: Stretch（拉伸填满，可验证不等比变形）
            _bgTL = MakeDemoPanel("BG_TL_Stretch",
                "Stretch：拉伸填满（不等比变形）",
                "Logo 480×180 被拉伸至演示块大小，不等比明显",
                new Color(235, 230, 216)); // 米色底（MakeDemoPanel 会自动降 Alpha 到 230）
            _bgTL.Location = new Point(PAD, PAD + HEAD);
            _bgTL.Size = new Point(cellW, cellH);
            _bgTL.Anchor = AnchorStyles.Left | AnchorStyles.Top;
            _bgTL.BackgroundImage = _bgTexLogo;
            _bgTL.BackgroundImageLayout = BackgroundImageLayout.Stretch;
            pageBack.AddControl(_bgTL);

            // TR: Tile（1:1 平铺，用径向渐变圆作纹理，验证图案重复）
            _bgTR = MakeDemoPanel("BG_TR_Tile",
                "Tile：平铺（径向渐变圆 256×256 重复）",
                "多个圆图案填满整个演示块，每圆完整不截",
                new Color(245, 225, 235)); // 粉色底
            _bgTR.Location = new Point(PAD + cellW + GAP, PAD + HEAD);
            _bgTR.Size = new Point(cellW, cellH);
            _bgTR.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _bgTR.BackgroundImage = _bgTexRadial;
            _bgTR.BackgroundImageLayout = BackgroundImageLayout.Tile;
            pageBack.AddControl(_bgTR);

            // BL: Center（原始大小居中，用 Logo 块验证居中 + 超裁）
            _bgBL = MakeDemoPanel("BG_BL_Center",
                "Center：原始大小居中",
                "Logo 480×180 按 1:1 贴中心，超出裁剪，边缘描边可见",
                new Color(224, 240, 255)); // 天蓝底
            _bgBL.Location = new Point(PAD, PAD + HEAD + cellH + GAP);
            _bgBL.Size = new Point(cellW, cellH);
            _bgBL.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            _bgBL.BackgroundImage = _bgTexLogo;
            _bgBL.BackgroundImageLayout = BackgroundImageLayout.Center;
            pageBack.AddControl(_bgBL);

            // BR: Zoom（等比缩放完整可见，用径向渐变圆验证不变形）
            _bgBR = MakeDemoPanel("BG_BR_Zoom",
                "Zoom：等比缩放完整可见",
                "圆按较小方向等比贴边，另一方向居中留空，不变形",
                new Color(232, 248, 232)); // 浅绿底
            _bgBR.Location = new Point(PAD + cellW + GAP, PAD + HEAD + cellH + GAP);
            _bgBR.Size = new Point(cellW, cellH);
            _bgBR.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            _bgBR.BackgroundImage = _bgTexRadial;
            _bgBR.BackgroundImageLayout = BackgroundImageLayout.Zoom;
            pageBack.AddControl(_bgBR);

            // 右下角嵌套：演示 "底色+纹理" 透明叠加 + None 对齐
            _bgNestOuter = MakeDemoPanel("BG_NestOuter",
                "None：纹理原始大小从左上(0,0)贴",
                "奶油底色透过 Logo 透明 Alpha 可见（底色 + 纹理 + 描边 三层）",
                new Color(255, 244, 214)); // 奶油色
            _bgNestOuter.Location = new Point(pw - 520, ph - 210);
            _bgNestOuter.Size = new Point(500, 190);
            _bgNestOuter.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            _bgNestOuter.BackgroundImage = _bgTexLogo;
            _bgNestOuter.BackgroundImageLayout = BackgroundImageLayout.None;
            _bgNestOuter.BorderStyle = BorderStyle.Normal;
            pageBack.AddControl(_bgNestOuter);

            // 内层小方块（Anchor=All 贴紧 outer，手动构造以保留半透明叠加色（Alpha=70）不被 MakeDemoPanel 改成 230）
            _bgNestInner = new Panel(_font)
            {
                Name = "BG_NestInner",
                Location = new Point(24, 60),
                Size = new Point(_bgNestOuter.Width - 48, _bgNestOuter.Height - 80),
                Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right | AnchorStyles.Bottom,
                BackgroundColor = new Color(200, 20, 60, 70),   // 半透红叠加层
                BorderStyle = BorderStyle.Normal,
            };
            _bgNestInner.AddControl(new Label(_font)
            {
                Text = "叠加层：半透红底色(Alpha=70) + 外层奶油色通过透明 Logo 透出 → 三层 Alpha 叠加正常",
                Location = new Point(16, 16),
                Size = new Point(_bgNestInner.Width - 32, _bgNestInner.Height - 32),
                ForegroundColor = Color.White,
            });
            _bgNestOuter.AddControl(_bgNestInner);

            // 状态面板（按 AddStatusPanel 签名，必须挂在 TabPage 上；放右下角，与其他锚点页风格一致）
            int sx = pw - 520, sy = ph - 180;
            _bgStatus = AddStatusPanel(_pgBackground, sy, sx, 500,
                "Page: ...",
                "TL(Stretch)..." + Fmt(_bgTL) + " | TR(Tile)..." + Fmt(_bgTR),
                "BL(Center)..." + Fmt(_bgBL) + " | BR(Zoom)..." + Fmt(_bgBR),
                "NestO " + Fmt(_bgNestOuter) + "  NestI " + Fmt(_bgNestInner));
            SetStatus("已加载 [背景-自定义纹理] 页：切换窗口大小，观察 5 种 Layout + 透明叠加表现");
        }

        // ---------- 状态刷新：按当前选中页分发 ----------
        /// <summary>每帧调用：刷新当前锚点测试页的状态面板（未进入锚点页时静默退出）。</summary>
        private void UpdateAnchorStatus()
        {
            var sel = _hTab.SelectedTabPage;
            if (sel == null) return;

            if (ReferenceEquals(sel, _pgCorners) && _cStatus != null)
            {
                _cStatus[0].Text = $"Page: {_pgCorners.Width} × {_pgCorners.Height}";
                _cStatus[1].Text = $"A(TL): {Fmt(_cTL)}";
                _cStatus[2].Text = $"B(TR): {Fmt(_cTR)}  |  C(BL): {Fmt(_cBL)}";
                _cStatus[3].Text = $"D(BR): {Fmt(_cBR)}";
            }
            else if (ReferenceEquals(sel, _pgSingle) && _sStatus != null)
            {
                _sStatus[0].Text = $"Page: {_pgSingle.Width} × {_pgSingle.Height}";
                _sStatus[1].Text = $"A(仅Left): {Fmt(_sLeft)}";
                _sStatus[2].Text = $"B(仅Right): {Fmt(_sRight)}";
                _sStatus[3].Text = $"C(仅Top): {Fmt(_sTop)}  |  D(仅Bottom): {Fmt(_sBottom)}";
            }
            else if (ReferenceEquals(sel, _pgHStretch) && _hStatus != null)
            {
                _hStatus[0].Text = $"Page: {_pgHStretch.Width} × {_pgHStretch.Height}";
                _hStatus[1].Text = $"A(顶横条): {Fmt(_hTop)}";
                _hStatus[2].Text = $"B(底横条): {Fmt(_hBottom)}";
            }
            else if (ReferenceEquals(sel, _pgVStretch) && _vStatus != null)
            {
                _vStatus[0].Text = $"Page: {_pgVStretch.Width} × {_pgVStretch.Height}";
                _vStatus[1].Text = $"A(左列): {Fmt(_vLeft)}";
                _vStatus[2].Text = $"B(右列): {Fmt(_vRight)}";
            }
            else if (ReferenceEquals(sel, _pgFill) && _fStatus != null)
            {
                _fStatus[0].Text = $"Page: {_pgFill.Width}×{_pgFill.Height}  Outer{Fmt(_fOuter)}";
                _fStatus[1].Text = $"A(TL){Fmt(_fInTL)}  B(TR){Fmt(_fInTR)}";
                _fStatus[2].Text = $"C(BL){Fmt(_fInBL)}  D(BR){Fmt(_fInBR)}";
                _fStatus[3].Text = $"E(Center All){Fmt(_fInCenter)}";
            }
            else if (ReferenceEquals(sel, _pgBackground) && _bgStatus != null)
            {
                // 说明：pageBack 为 Anchor=All 铺满页，尺寸即页内容区
                _bgStatus[0].Text = $"Page: {_pgBackground.Width}×{_pgBackground.Height}";
                _bgStatus[1].Text = $"TL(Stretch){Fmt(_bgTL)}  |  TR(Tile){Fmt(_bgTR)}";
                _bgStatus[2].Text = $"BL(Center){Fmt(_bgBL)}   |  BR(Zoom){Fmt(_bgBR)}";
                _bgStatus[3].Text = $"NestO{Fmt(_bgNestOuter)}  NestI{Fmt(_bgNestInner)}";
            }
        }
    }
}
