using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine;
using StoneEngine.Audio;
using StoneEngine.Physics;
using StoneEngine.Rendering.Sprites;
using StoneEngine.Core;
using Node = StoneEngine.Nodes.Node;
using StoneEngine.GUI;

namespace GameDemo
{
    /// <summary>
    /// Player玩家节点
    /// </summary>
    public class UINode : Node
    {
        private UIDesktop _uiDesktop;
        private Desktop _desktop;
        private UINodeController _controller;

        public UINode() : base()
        {
            
        }

        public UINode(string name) : base(name)
        {
            
        }

        protected override void InitializeCore()
        {
            base.InitializeCore();
            _uiDesktop = AddComponent<UIDesktop>();
            _desktop = _uiDesktop.Desktop;
            var uidc = new UINodeController(_uiDesktop);
            this.AddComponent(uidc);
        }
    }
}