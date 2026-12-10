using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine;
using StoneEngine.Animation;
using StoneEngine.Core;
using StoneEngine.Rendering.Canvas;
using StoneEngine.Tilemap;
using StoneEngine.Tilemap.Functional;
using StoneEngine.Tilemap.Tiled;

namespace GameDemo
{
    public class _2DSideScrollingDemoScene : Scene
    {
        private TileMap _map;

        public _2DSideScrollingDemoScene(EngineGame game) : base(game)
        {
            Name = "2DSideScrollingDemoScene";
        }

        protected override void InitializeCore()
        {
            base.InitializeCore();
            ResourceContext rcx = new ResourceContext()
            {
                BaseDirectory = "D:\\StoneEngine\\StoneEngine.TilemapEditor\\bin\\Debug\\net8.0-windows\\setmxs",
                Uri = "new_map2.setmx",
                GraphicsDevice = Game.GraphicsDevice
            };
            TiledMapLoader loader = new TiledMapLoader();
            byte[] raw = loader.LoadBytes(rcx);
            TileMapData data = loader.Construct(raw, rcx);
            _map = new TileMap();
            _map.SetData(data);
            AddNode(_map);
            var collision = _map.AddComponent<TileMapCollision2D>();
            collision.BodyMode = CollisionBodyMode.Merged;
        }

        protected override void Update(GameTime gameTime)
        {
            base.Update(gameTime);
        }

        protected override void OnEntering(object sender, SceneEnterEventArgs e)
        {
            base.OnEntering(sender, e);
        }
    }
}
