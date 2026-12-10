using System;
using System.Collections.Generic;
using System.Text;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using StoneEngine;
using StoneEngine.Audio;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Core.Pooling;
using StoneEngine.GUI;
using StoneEngine.GUI.Controls;
using StoneEngine.Nodes;
using StoneEngine.Physics;
using StoneEngine.Pooling;
using StoneEngine.Rendering;
using StoneEngine.Rendering.Sprites;
using StoneEngine.Rendering.Text;

namespace GameDemo
{
    [UniqueComponent]
    public sealed class UINodeController : UpdateableComponent
    {
        // —— ESC 菜单：一个 GameForm，含“返回游戏 / 退出游戏” ——
        GameForm _escForm;
        Button   _escBtnResume;
        Button   _escBtnExit;

        Desktop _desktop;
        FontStashSharpFont _smFont;
        ToolTip _toolTip;   // 悬停提示服务控件（全局一个实例，须加在承载菜单按钮的同一桌面）

        /// <summary>关闭菜单后，忽略“打开”判定直到 Esc 松开，避免同一次 Esc 关闭后又被识别为打开而重开。</summary>
        bool _ignoreOpenUntilRelease;

        public UIDesktop UIDesktop { get; }

        public UINodeController(UIDesktop uIDesktop)
        {
            UIDesktop = uIDesktop;
        }

        protected override void InitializeCore()
        {
            base.InitializeCore();
            _smFont = FontLoader.LoadBuiltinFont(20);
            _smFont.FontResolutionFactor = 2;
            _desktop = UIDesktop.Desktop;
            // 全局默认字体：未显式传入字体的控件（如 new GameForm() / new Button()）
            // 在挂载到桌面时会自动回退到此处；可替换为任意自定义 IFont（如 FontLoader.LoadBuiltinFont(36)）。
            _desktop.DefaultFont = _smFont;

            // 悬停提示服务：必须为“承载菜单按钮的同一桌面”创建一个实例并 AddControl，
            // 否则按钮的 ToolTipText 没有任何 ToolTip 控件去读取 HoveredControl 弹出提示。
            // （注意：ToolTip 服务此前只写在未被加载的 UIScene.BuildUI 中，运行态走的是 MainScene→UINode 的独立桌面。）
            _toolTip = new ToolTip(_smFont) { Name = "MainToolTip", FollowCursor = false };
            _desktop.AddControl(_toolTip);

            BuildEscapeMenuForm(_desktop);

            // 菜单打开时冻结整个游戏场景（游戏逻辑/物理停止更新），关闭时解冻恢复；
            // 同时暂停所有音频，关闭时恢复，使暂停菜单彻底“静默”。
            _escForm.DialogShowing += (s, e) =>
            {
                MountNode.OwnerScene?.Freeze();
                Audio.PauseAll();
            };
            _escForm.DialogHiding  += (s, e) =>
            {
                MountNode.OwnerScene?.Unfreeze();
                Audio.ResumeAll();
                _ignoreOpenUntilRelease = true;
            };
        }

        protected override void UpdateCore(GameTime gameTime)
        {
            if(UIDesktop == null) return;
            var scene = MountNode.OwnerScene;
            if (scene == null) return;

            // 关闭后等待 Esc 松开：忽略本次按键的“打开”判定
            if (_ignoreOpenUntilRelease)
            {
                if (!scene.InputPipelineImpl.GetKey<UIInputLayer>(Keys.Escape))
                    _ignoreOpenUntilRelease = false;
                // 不 return：继续处理其它快捷键（诊断面板按钮点击后 Esc 仍要松开后才算可再打开）
            }
            else if (scene.InputPipelineImpl.GetKeyDown<UIInputLayer>(Keys.Escape))
            {
                if (!_escForm.Visible)
                {
                    int dw = _desktop.Width, dh = _desktop.Height;
                    int x = (dw - _escForm.Width) / 2;
                    int y = (dh - _escForm.Height) / 2;
                    _escForm.ShowDialog(new Point(x, y));
                    return;
                }
            }
        }

        // ── ESC 菜单：GameForm + 返回游戏 / 退出游戏 两按钮 ──
        private void BuildEscapeMenuForm(Desktop desktop)
        {
            // 省略字体参数：窗体标题字体回退到 _desktop.DefaultFont（_smFont）
            _escForm = new GameForm()
            {
                Text = "菜单",
                Name = "EscMenuForm",
                Size = new Point(420, 240),
                IsDraggable = false,
                AutoScroll = false,
                Anchor = AnchorStyles.Center
            };
            // 字体自带默认 Factory，直接改字号即就地重载生效；36px 作为菜单标题区字号
            _escForm.FontSize = 36;
            desktop.AddControl(_escForm);

            int fw = _escForm.Width, fh = _escForm.Height;
            int bw = 300, bh = 44, gap = 20;
            int startY = fh - 2 * (bh + gap);
            startY = (fh - startY) / 2 + 24;

            // 省略字体参数：按钮字体回退到父容器（GameForm）的字体，再回退到桌面默认字体
            _escBtnResume = new Button()
            {
                Text = "返回游戏 (ESC)",
                Size = new Point(bw, bh),
                Location = new Point((fw - bw) / 2, startY - bh),
                ToolTipText = "关闭菜单，继续游戏（再次按 ESC 也可）",
            };
            _escBtnResume.Click += (s, e) => CloseEscapeMenu();
            _escForm.AddControl(_escBtnResume);   

            // 仍可显式传入字体覆盖回退（例如 _escBtnExit = new Button(_smFont) ）；
            // 字体已在构造时自动附带默认 FontFactory，故直接改 FontSize 即可按新字号就地重载并立即重排，
            // 无需注册工厂、也无需再写 Font = FontLoader.LoadBuiltinFont(size)。
            _escBtnExit = new Button()
            {
                Text = "退出游戏",
                Size = new Point(bw, bh),
                Location = new Point((fw - bw) / 2, startY + bh + gap),
                ToolTipText = "退出整个游戏进程",
            };
            
            _escBtnExit.Click += (s, e) => MountNode?.OwnerScene?.Game.Exit();
            _escForm.AddControl(_escBtnExit);
        }

        private void CloseEscapeMenu()
        {
            if (_escForm != null && _escForm.Visible)
            {
                _escForm.Hide(FormCloseReason.ProgrammaticHide);
            }
        }
    }
}
