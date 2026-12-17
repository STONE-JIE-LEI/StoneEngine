using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StoneEngine;
using StoneEngine.Core;
using StoneEngine.Nodes;
using StoneEngine.Physics;
using StoneEngine.Rendering;
using StoneEngine.Rendering.Lighting;
using StoneEngine.Rendering.Lighting.Shadows;
using StoneEngine.Rendering.PostProcessing;
using StoneEngine.Rendering.Sprites;
using StoneEngine.Rendering.Text;
using StoneEngine.Tilemap;
using StoneEngine.Tilemap.Functional;
using StoneEngine.Tilemap.Setmx;
using System;

namespace GameDemo
{
    /// <summary>
    /// 瓦片地图 + 动态阴影 + 玩家手电筒演示（模拟 2D 恐怖探索游戏氛围）：
    /// <list type="bullet">
    /// <item>载入 new_map.setmx 瓦片地图 + 瓦片阴影遮挡（<c>TileMapRenderer.CastsShadow=true</c>，
    ///       默认只挡 Collision 层实体块，墙/石头/树会切断手电筒光锥传播路径）；</item>
    /// <item>玩家节点：圆形 Sprite + RigidBody2D(Dynamic + Circle + FixedRotation) 与瓦片碰撞体碰撞；
    ///       WASD 直接驱动速度（非力），响应式瞬时位移；</item>
    /// <item>玩家头顶装 SpotLight：跟随玩家位置移动 + "窗口鼠标像素→世界坐标"相对玩家方向瞄准，
    ///       模拟手电筒；F 键开关；CastShadow=true 保证墙后漆黑一片。</item>
    /// <item>环境光压低 + 默认 ClearColor 深蓝夜色 → 只能靠手电筒探索地图。</item>
    /// </list>
    /// 热键：
    /// <b>WASD</b>＝移动；
    /// <b>鼠标</b>＝手电筒瞄准方向；
    /// <b>F</b>＝手电筒开关；
    /// <b>Q/E</b>＝相机缩放；
    /// <b>F8</b>＝打印诊断（玩家坐标/光锥角度/当前阴影占用槽数/Collision 图层数等）；
    /// <b>F11/F12</b>＝切换窗口/全屏；
    /// <b>G</b>＝切 Stretch；
    /// <b>Esc</b>＝返回主场景。
    /// <para>从 MainScene 按 <b>F10</b> 通过 Scenes.Push 叠加进入本场景。</para>
    /// </summary>
    public class TileMapDemoScene : Scene
    {
        private TileMap? _tileMap;
        private Camera2D? _camera;

        // —— 玩家与手电筒 ——
        private Node? _playerNode;
        private Sprite? _playerSprite;
        private RigidBody2D? _playerRb;
        private Node? _flashlightNode;       // 子节点 = 手电筒原点（相对玩家，以后可以加"手电筒贴图"）
        private Node? _pointlightNode;       // 子节点 = 点光源原点（相对玩家）
        private SpotLight? _flashlightLight;
        private PointLight? _pointLight;

        // —— 辅助：缓存上帧状态做边沿触发 & 相机平滑跟随 ——
        private KeyboardState _prevKb;
        private MouseState _prevMouse;
        private bool _prevFlashlightOn = true;

        // —— HUD + 光照状态保存（Pop 返回主场景时还原）——
        private Text? _hudText;
        private bool _prevAmbientEnabled;
        private Color _prevAmbientColor;
        private ShadowQuality _prevShadowQuality;
        private Light2DRenderer? _lightRenderer;

        // —— 后处理（PostProcessing）引用 + 状态保存（Pop 返回主场景时还原本场景改动的字段）——
        // Bloom / Color Grading 是集合上的静态内置效果（PostProcessingEffectCollection.Bloom / .ColorGrading），
        // 直接引用快捷属性即可；AO 配置由 Light2DRenderer 自持（AO 在光照阶段注入 light.fx，非后处理 Pass）。
        private BloomEffect? _bloom;
        private ColorGradingEffect? _grade;
        private bool _prevBloomEnabled;
        private PostProcessingQuality _prevBloomQuality;
        private float _prevBloomIntensity;
        private bool _prevColorGradeEnabled;
        private float _prevExposure, _prevContrast, _prevSaturation, _prevVignette;
        private bool _prevAOEnabled;
        private float _prevAORadius, _prevAOStrength;

        // —— 全局状态保存（Pop 返回主场景时还原；相机/清屏色是 EngineGame 级全局，
        //    不恢复会把主场景污染成"黑底 + 相机看向瓦片地图玩家最后位置"）——
        private Vector2 _prevCameraPosition;
        private float _prevCameraZoom;

        // —— 可调参数 ——
        private const float PlayerSpeed = 240f;                 // 像素/秒
        private const float CameraFollowSmooth = 8.5f;          // 越大越快跟上玩家
        private const float PlayerRadius = 15f;                 // 略小于通常 32 瓦片，便于从 1 格宽的门挤过去

        public TileMapDemoScene(EngineGame game) : base(game)
        {
            Name = "瓦片地图演示场景";
            // ★ 声明"进入本场景后期望的鼠标状态"——Scene 基类会自动：
            //   ① OnEntering 时对 Game.IsMouseVisible + Cursor 做快照；
            //   ② OnEntered 回调前把这里的 Desired 应用到系统；
            //   ③ Exit(任何 policy) 时严格还原到 ① 的快照。
            //   （子类不再需要手工「保存 → 设置 → 还原」三行样板。）
            DesiredMouseVisible = false;
            DesiredMouseCursor  = MouseCursor.Arrow;
        }

        protected override void InitializeCore()
        {
            base.InitializeCore();
            // ★ 全局配置（清屏色 / 光照 / 相机快照 / 手电筒复位 / 瓦片遮挡重挂）全部
            //   移到 OnActive → ApplyEntryConfig：场景被 Pop(KeepInMemory) 缓存后再次
            //   Push 时 SceneManager.SwitchTo 只对"未初始化"场景调 DoInitialize——
            //   Initialize 不会重跑，配置若只放在这里，第二次进入就会出现
            //   「清屏色没换成黑(透出主场景绿底) / 环境光没重开 / 瓦片遮挡回调没挂回
            //   → 阴影全部失效」的叠加错乱。

            // ——————————————————————————————————————————————
            //  [1] 加载地图
            // ——————————————————————————————————————————————
            var loader = new SetmxMapLoader();
            var setmxDir = TilemapDemoAssets.FindSetmxDirectory("new_map.setmx");
            if (setmxDir == null)
            {
                Console.WriteLine("[TileMapDemoScene] SKIP：未找到 new_map.setmx；请设置 STONE_SETMX_DIR 指向演示地图目录。");
                return;
            }
            var rscx = new ResourceContext()
            {
                BaseDirectory   = setmxDir,
                Uri             = "new_map.setmx",
                GraphicsDevice  = Game.GraphicsDevice
            };
            var raw = loader.LoadBytes(rscx);
            var data = loader.Construct(raw, rscx);

            _tileMap = new TileMap();
            AddNode(_tileMap);
            _tileMap.SetData(data);

            // 瓦片阴影遮挡（渲染器只负责开/关，哪些层挡光由图层自身的 Shadow 掩码决定）
            var tmRenderer = _tileMap.Renderer;
            if (tmRenderer != null)
            {
                // 碰撞层动态补上 Shadow 掩码：能碰撞的墙/石头才挡光，地面渲染层不受影响
                foreach (var layer in _tileMap.GetLayers())
                {
                    if (!layer.IsMaskEnabled(TileLayerMask.Collision)) continue;
                    layer.EnableMask(TileLayerMask.Shadow);
                    Console.WriteLine($"[TileMapDemoScene] 图层 '{layer.Data.Name}' 启用阴影遮挡（生效掩码={layer.Mask}）");
                }
                tmRenderer.CastsShadow = true;
            }

            // 瓦片物理碰撞
            _tileMap.AddComponent(new TileMapCollision2D { BodyMode = CollisionBodyMode.Merged });

            _camera = GetMainCamera() as Camera2D;
            if (_camera != null) _camera.PixelSnap = true;   // 像素对齐：消除点采样下相机亚像素移动的瓦片抖动
            _prevKb = Keyboard.GetState();
            _prevMouse = Mouse.GetState();

            foreach (var item in _tileMap.GetLayers())
                Console.WriteLine($"[TileMapDemoScene] 图层：{item.Data.Name}，掩码：{item.Data.Mask}，用户标签：{item.Data.UserTag}");

            // ——————————————————————————————————————————————
            //  [2] 玩家：圆形 Sprite + RigidBody2D（Dynamic + Circle + FixedRotation）
            // ——————————————————————————————————————————————
            _playerNode = new Node("Player");
            AddNode(_playerNode);
            Vector2 spawn = FindSafeSpawn(data);
            _playerNode.Transform.SetPosition2D(spawn);

            _playerSprite = Sprite.CreateCircle(PlayerRadius, new Color(255, 220, 160));   // 暖色玩家：与探照灯暖色同色系，易识别
            _playerSprite.Layer  = RenderLayer.Foreground;   // 前景：位于瓦片 Background 层之上，光照层之下（光照层会把光+阴影再叠回来）
            _playerSprite.Order  = 100;
            _playerNode.AddComponent(_playerSprite);

            _playerRb = _playerNode.AddComponent<RigidBody2D>();
            _playerRb.WithCircle(PlayerRadius)
                       .AsDynamic()
                       .ModifyFixedRotation(true)     // 防止被撞时"滚来滚去"（我们不旋转玩家）
                       .SetCollisionLayers(CollisionCategory.Player, CollisionCategory.All);
            // 一点阻尼：让松开 WASD 立即停下来（更像操作角色而不是冰面滑）
            _playerRb.LinearDamping = 18f;

            // ——————————————————————————————————————————————
            //  [3] 手电筒：SpotLight 子节点（默认附着在玩家正中心；
            //       以后若要做"手/手电筒贴图"可在 _flashlightNode 上再加 Sprite，
            //       Rotation 由 Update 瞄准每帧覆盖）
            // ——————————————————————————————————————————————
            _flashlightNode = new Node("Flashlight");
            _playerNode.AddChild(_flashlightNode);   // 自动随玩家走
            _flashlightLight = _flashlightNode.AddComponent<SpotLight>();
            // 恐怖游戏手电筒：窄外角（28°）、适中半径（640 视距外几乎不亮）、
            // 暖色 LED（3200K 近似）、稍硬的影子强度 1.0、半影略宽 Softness=0.18
            _flashlightLight.Scale           = new Vector2(640f, 180f);
            _flashlightLight.InnerAngle      = MathHelper.ToRadians(6f);
            _flashlightLight.OuterAngle      = MathHelper.ToRadians(28f);
            _flashlightLight.Color           = new Color(255, 235, 195);
            _flashlightLight.SetIllumination(490f);
            _flashlightLight.SetColorTemperature(3100f);
            _flashlightLight.AttenuationType = LightAttenuationType.SmoothStep;


            ///玩家周围的点光源
            _pointlightNode = new Node("Pointlight");
            _playerNode.AddChild(_pointlightNode);
            _pointLight = _pointlightNode.AddComponent<PointLight>();
            _pointLight.Scale = new Vector2(100f);
            _pointLight.Color = new Color(255, 235, 195);
            _pointLight.SetIllumination(490f);
            _pointLight.SetColorTemperature(3100f);
            _pointLight.AttenuationType = LightAttenuationType.SmoothStep;
            _pointLight.CastsShadow = true;
            _pointLight.ShadowStrength = 0.99f;   // 最终阴影强度混合（=1 时深层遮挡体仍完全变黑）
            _pointLight.ShadowSoftness = 0.7f;
            // 阴影密度/吸收率：<1 让每层遮挡体只吸收部分光 → 离光源最近的遮挡体前面较亮、
            // 越深的遮挡体越暗，多层累积后末尾仍趋于全黑（Beer-Lambert 体积阴影）。
            //   1.0 = 旧行为（命中即全黑）；0.3~0.5 = 推荐"前亮后暗"；越接近 0 越通透。
            _pointLight.ShadowDensity = 0.45f;
            // ——————————————————————————————————————————————
            //  [4] HUD：左上角帮助面板
            // ——————————————————————————————————————————————
            BuildHud();

            // 相机立即对齐玩家（避免首帧玩家在原点相机在 0,0 再慢慢飘过去的视觉跳）。
            // 按 Camera2D.ViewMatrix 推导：屏幕中心像素对应的世界坐标 = Position 本身
            // （Center 属性等于 Position + Bounds/2 与 ViewMatrix 语义脱节，不要用）。
            if (_camera != null) _camera.Position = spawn;

            //Game.RenderManager.Rendered += RenderManager_Rendered;
            Console.WriteLine($"[TileMapDemoScene] 就绪。玩家出生点:({spawn.X:F0},{spawn.Y:F0}) 手电筒默认开。F=开关，鼠标=瞄准，WASD=移动，T=遮挡体免自阴影，Esc=Pop返回。");
        }

        /// <summary>
        /// 在整张地图的 Collision 层里找一个"空瓦片 + 尽量靠近图层中心"的格子作为出生点，
        /// 避免把玩家塞到墙里（塞墙里会产生物理引擎初始解算抖动）。找不到则回退到 (0,0)。
        /// </summary>
        private Vector2 FindSafeSpawn(TileMapData data)
        {
            int tw = Math.Max(1, data.TileWidth), th = Math.Max(1, data.TileHeight);
            int cx = data.Width / 2, cy = data.Height / 2;

            // 探测层：优先 Collision 层，否则任意渲染层兜底。
            // 分块化改造后运行时读取必须走 TileLayer（分块模式下 TileLayerData.Data 已释放，
            // 权威数据在 ChunkedTileGrid；稠密模式下两者等价）。
            TileLayer? probeLayer = _tileMap?.GetCollisionLayer();
            if (probeLayer == null && _tileMap != null)
            {
                foreach (var l in _tileMap.GetLayersByMask(TileLayerMask.Render))
                {
                    probeLayer = l;
                    break;
                }
            }

            bool IsBlocked(int tx, int ty)
            {
                if (probeLayer == null) return false;
                if (tx < 0 || ty < 0 || tx >= data.Width || ty >= data.Height) return true;
                return probeLayer.GetTile(tx, ty) != 0;
            }

            // 从中心向外螺旋（半径从小到大）找第一个空瓦片
            int maxR = Math.Max(data.Width, data.Height);
            for (int r = 0; r <= maxR; r++)
            {
                for (int dy = -r; dy <= r; dy++)
                    for (int dx = -r; dx <= r; dx++)
                    {
                        if (Math.Abs(dx) != r && Math.Abs(dy) != r) continue;   // 只搜周长
                        int tx = cx + dx, ty = cy + dy;
                        if (IsBlocked(tx, ty)) continue;
                        // 还需要玩家圆能完整放进去：四周再扩 1 格的范围也要空
                        int padTiles = (int)MathF.Ceiling(PlayerRadius * 2 / Math.Min(tw, th));
                        bool ok = true;
                        for (int yy = ty - padTiles; yy <= ty + padTiles && ok; yy++)
                            for (int xx = tx - padTiles; xx <= tx + padTiles && ok; xx++)
                                if (IsBlocked(xx, yy)) ok = false;
                        if (!ok) continue;
                        // 把"瓦片格中心"映射到世界坐标：与 TileMapRenderer 中 refCenter/layerOrigin 公式对齐
                        Vector2 worldCenter = TileToWorld(data, tx, ty, tw, th);
                        return worldCenter;
                    }
            }
            return Vector2.Zero;
        }

        /// <summary>把 (tx,ty) 网格坐标 → 世界坐标（直接参考 TileMapRenderer 的正交计算）。</summary>
        private Vector2 TileToWorld(TileMapData data, int tx, int ty, int tw, int th)
        {
            // TileMapRenderer 每块瓦片位置：layerOrigin + x*tw, layerOrigin + y*th
            // layerOrigin = origin + layerOff - refCenter，这里我们取 WholeMapCenter 作为默认参考（与 TileMap 默认 CenterReference 一致）
            Vector2 origin = _tileMap?.Transform.GetWorldPosition2D() ?? Vector2.Zero;
            Vector2 refCenter = (data.CenterScope == TileMapCenterScope.WholeMap)
                ? (_tileMap?.WholeMapCenter ?? Vector2.Zero)
                : Vector2.Zero;
            float px = origin.X - refCenter.X + tx * tw + tw * 0.5f;
            float py = origin.Y - refCenter.Y + ty * th + th * 0.5f;
            return new Vector2(px, py);
        }

        // =====================================================================
        //  场景进入生命周期（首次进入 + KeepInMemory 后重 Push/Pop 恢复都触发）：
        //  —— 与 Exit/OnExited 完全对称的新基类生命周期，解决"Initialize 不重跑导致配置过期"。
        // =====================================================================
        protected override void OnEntered(object sender, SceneEnterEventArgs e)
        {
            base.OnEntered(sender, e);
            ApplyEntryConfig();
        }

        /// <summary>每次进入：全新保存全局状态 → 切换为演示配置（幂等，重复进入安全）。
        /// 注意：Game.IsMouseVisible / MouseCursor 的「保存→设置→还原」已由基类
        /// 通过 DesiredMouseVisible / DesiredMouseCursor 属性统一管理，无需在此处理。</summary>
        private void ApplyEntryConfig()
        {
            // [0a] 清屏色：本场景所有（Scene.ScreenClearColor），不再"保存→还原"全局值。
            //     退出后由主/下层场景自己的颜色生效，不会透出别处的底色。
            ScreenClearColor = Color.Black;

            // [0b] 光照配置：保存 → 恐怖氛围（环境光开 + 纯黑环境色 + Soft 阴影）。
            //     注意：不再保存/回填 BakeOccluders——本场景自己不挂回调，之前的
            //     「快照完整回填」会把 TileMapRenderer 自动挂上的瓦片遮挡回调一并抹掉，
            //     退出后再进 = 瓦片遮挡丢失 → 阴影全部失效。回调由 TileMapRenderer 自管。
            _lightRenderer = (Game.RenderManager as RenderManager)?.GetRenderer<Light2DRenderer>();
            if (_lightRenderer != null)
            {
                _prevAmbientEnabled = _lightRenderer.AmbientLightEnabled;
                _prevAmbientColor   = _lightRenderer.AmbientLightColor;
                _prevShadowQuality  = _lightRenderer.ShadowQuality;

                _lightRenderer.AmbientLightEnabled = true;
                // 注意：环境光颜色必须【非纯黑】才能让 AO 可见——AO 只乘进环境光基项
                // （ambient*ao），纯黑环境光 × 任何遮挡系数都仍是黑，AO 接触阴影会变得不可见。
                // 这里用极暗的夜蓝作为"几乎全黑但仍有微弱地光"的基底，既保留恐怖探索氛围，
                // 又让墙根/瓦片缝隙的 AO 接触阴影有可被压暗的素材。
                _lightRenderer.AmbientLightColor   = new Color(8, 10, 17);
                _lightRenderer.ShadowQuality       = ShadowQuality.Hard;
            }

            // [0b'] 后处理（PostProcessing）恐怖预设：保存 → 应用。
            // 内置效果通过集合的静态快捷属性直接访问；AO 通过 Light2DRenderer.AOSettings 配置
            // （AO 需配合上面 AmbientLightEnabled=true 且环境光非纯黑才可见）。
            _bloom = PostProcessingEffectCollection.Bloom;
            _grade = PostProcessingEffectCollection.ColorGrading;

            _prevBloomEnabled   = _bloom.Enabled;
            _prevBloomQuality   = _bloom.Quality;
            _prevBloomIntensity = _bloom.Intensity;
            _prevColorGradeEnabled = _grade.Enabled;
            _prevExposure       = _grade.Exposure;
            _prevContrast       = _grade.Contrast;
            _prevSaturation     = _grade.Saturation;
            _prevVignette       = _grade.Vignette;
            _prevAOEnabled      = _lightRenderer?.AOSettings.Enabled ?? false;
            _prevAORadius       = _lightRenderer?.AOSettings.Radius ?? 0f;
            _prevAOStrength     = _lightRenderer?.AOSettings.Strength ?? 0f;

            // 恐怖游戏预设：弱 Bloom 勾边、暗角压氛围、轻微降饱和、AO 接触阴影。
            _bloom.Enabled   = true;
            _bloom.Quality   = PostProcessingQuality.Medium;
            _bloom.Intensity = 0.35f;
            _grade.Enabled   = true;
            _grade.Exposure  = 0.95f;
            _grade.Contrast  = 1.15f;
            _grade.Saturation = 0.9f;
            _grade.Vignette  = 0.5f;
            if (_lightRenderer != null)
            {
                _lightRenderer.AOSettings.Enabled  = true;
                _lightRenderer.AOSettings.Radius   = 28f;
                _lightRenderer.AOSettings.Strength = 0.8f;
            }

            // [0c] 共享相机：保存当前状态（MainCamera 是全局选举的同一实例），
            //     本场景的"跟随玩家 + Q/E 缩放"会挪走它；不恢复的话 Pop 回主场景时
            //     相机还停在瓦片地图的玩家位置，主场景内容全部跑到屏幕外（黑屏）。
            if (_camera != null)
            {
                _prevCameraPosition = _camera.Position;
                _prevCameraZoom     = _camera.Zoom;
            }

            // [0d] 瓦片遮挡回调重挂：Pop(KeepInMemory) 的 UnloadContent 会摘下 TileMapRenderer
            //     的 BakeOccluders 回调，重新 Push 又不重跑 Initialize——必须在这里显式恢复。
            _tileMap?.Renderer?.RefreshShadowOccluderAttachment();

            // [0e] 手电筒强制点亮：上次退出时可能被 F 关掉，重新进入应恢复默认演示状态
            //     （否则进入即全黑且无光，像"坏了一样"）。
            if (_flashlightLight != null)
            {
                _flashlightLight.Enabled     = true;
                _flashlightLight.Visible     = true;
                _flashlightLight.CastsShadow = true;
            }
        }

        // =====================================================================
        //  Update：玩家 WASD 物理移动 + 鼠标瞄准 + F 开关手电筒 + 相机平滑跟随 + Esc Pop
        // =====================================================================
        protected override void Update(GameTime gameTime)
        {
            base.Update(gameTime);
            var kb = Keyboard.GetState();
            var ms = Mouse.GetState();
            float dt = gameTime.GetDeltaTime();

            // ---- 全局功能键（F11/F12/G 保留原功能）----
            if (kb.IsKeyDown(Keys.F11) && _prevKb.IsKeyUp(Keys.F11)) Game.ToggleWindow();
            if (kb.IsKeyDown(Keys.F12) && _prevKb.IsKeyUp(Keys.F12)) Game.ToggleFullScreen();
            if (kb.IsKeyDown(Keys.G)   && _prevKb.IsKeyUp(Keys.G))   Game.AdapterMode = ViewportAdapterMode.Stretch;
            // 相机缩放（Q/E）
            if (_camera != null)
            {
                if (kb.IsKeyDown(Keys.Q) && _prevKb.IsKeyUp(Keys.Q)) _camera.Zoom += 0.25f;
                if (kb.IsKeyDown(Keys.E) && _prevKb.IsKeyUp(Keys.E)) _camera.Zoom -= 0.25f;
            }
            // F8 诊断
            if (kb.IsKeyDown(Keys.F8) && _prevKb.IsKeyUp(Keys.F8)) PrintDiagnostics();
            // T 循环切换"遮挡体接影模式"（只投影不接影 → 仅免自阴影 → 完全接影）
            if (kb.IsKeyDown(Keys.T) && _prevKb.IsKeyUp(Keys.T) && _lightRenderer != null)
            {
                _lightRenderer.OccluderShadowMode = _lightRenderer.OccluderShadowMode switch
                {
                    OccluderShadowMode.CastOnly => OccluderShadowMode.ExcludeSelf,
                    OccluderShadowMode.ExcludeSelf => OccluderShadowMode.ReceiveAll,
                    _ => OccluderShadowMode.CastOnly,
                };
                string desc = _lightRenderer.OccluderShadowMode switch
                {
                    OccluderShadowMode.CastOnly => "只投影不接影（墙体全亮，影子在墙沿被截断）",
                    OccluderShadowMode.ExcludeSelf => "仅免自阴影（墙体仍会被前方其他墙投影）",
                    _ => "完全接影（旧版：墙体自身也被阴影覆盖）",
                };
                Console.WriteLine($"[TileMapDemoScene] 遮挡体接影模式：{desc}");
            }

            // ---- 玩家 WASD 速度驱动（直接赋速度：瞬时响应 + LinearDamping 18 会立刻停下）----
            if (_playerRb != null)
            {
                Vector2 dir = Vector2.Zero;
                if (kb.IsKeyDown(Keys.W) || kb.IsKeyDown(Keys.Up))    dir.Y -= 1f;
                if (kb.IsKeyDown(Keys.S) || kb.IsKeyDown(Keys.Down))  dir.Y += 1f;
                if (kb.IsKeyDown(Keys.A) || kb.IsKeyDown(Keys.Left))  dir.X -= 1f;
                if (kb.IsKeyDown(Keys.D) || kb.IsKeyDown(Keys.Right)) dir.X += 1f;
                if (dir != Vector2.Zero) dir.Normalize();
                // Shift 按住加速（奔跑）
                float speedScale = kb.IsKeyDown(Keys.LeftShift) || kb.IsKeyDown(Keys.RightShift) ? 1.6f : 1f;
                _playerRb.LinearVelocity = dir * PlayerSpeed * speedScale;
            }

            // ---- 手电筒：按鼠标世界方向瞄准 + F 开关 ----
            if (_camera != null && _flashlightLight != null && _playerNode != null)
            {
                Vector2 playerWorld = _playerNode.Transform.GetWorldPosition2D();
                Vector2 mouseWorld  = _camera.ScreenToWorld(new Vector2(ms.X, ms.Y));
                Vector2 diff = mouseWorld - playerWorld;
                if (diff != Vector2.Zero)
                {
                    // atan2(y, x) 即屏幕/世界坐标下"指向鼠标"的角度（弧度）
                    // SpotLight.Rotation 的 0 角度 = +X 方向，与 atan2 坐标系一致
                    float ang = MathF.Atan2(diff.Y, diff.X);
                    _flashlightLight.Rotation = ang;
                }

                if (Input.GetKeyDown(KeyCode.F))
                {
                    _flashlightLight.Enabled = !_flashlightLight.Enabled;
                    _flashlightLight.CastsShadow = !_flashlightLight.CastsShadow;
                    _flashlightLight.Visible = !_flashlightLight.Visible;
                }
            }

            // ---- 相机平滑跟随玩家 ----
            // 注意：Camera2D.Center = Position + Bounds/2 的语义与 ViewMatrix 实际行为脱节，
            // 经 ViewMatrix 逆推（T(-origin) * S^-1 * R^-1 * T(Position) * (Bounds/2,Bounds/2)）
            // 屏幕中心像素对应的世界坐标 = Position 本身。
            // 所以"让玩家出现在屏幕正中"的公式 = Position = playerWorld，不要写 - Bounds/2。
            if (_camera != null && _playerNode != null)
            {
                Vector2 playerWorld = _playerNode.Transform.GetWorldPosition2D();
                Vector2 target = playerWorld;
                float t = MathHelper.Clamp(CameraFollowSmooth * dt, 0f, 1f);
                _camera.Position = Vector2.Lerp(_camera.Position, target, t);
            }

            // Esc Pop 返回主场景
            if (kb.IsKeyDown(Keys.Escape) && _prevKb.IsKeyUp(Keys.Escape))
            {
                Game.Scenes.Pop();
                Console.WriteLine("[TileMapDemoScene] Pop 返回主场景。");
            }

            _prevKb = kb;
            _prevMouse = ms;
        }

        // =====================================================================
        //  退出路径：还原 Light2DRenderer 环境（与 ShadowDemoScene 同样的保护机制）
        // =====================================================================
        public override void Exit(UnloadPolicy policy)
        {
            RestoreLightingState();
            Game.RenderManager.Rendered -= RenderManager_Rendered;
            base.Exit(policy);
        }

        protected override void OnExited(object sender, SceneUnloadEventArgs e)
        {
            RestoreLightingState();
            Game.RenderManager.Rendered -= RenderManager_Rendered;
            base.OnExited(sender, e);
        }

        private void RestoreLightingState()
        {
            // ① 清屏色已随场景持有，无需还原（下层场景用自己的颜色）
            // ② 恢复共享相机的位置/缩放（不恢复 → 主场景内容跑到屏幕外 → 黑屏）
            if (_camera != null)
            {
                _camera.Position = _prevCameraPosition;
                _camera.Zoom     = _prevCameraZoom;
            }
            // ③ 恢复光照配置（不置空 _lightRenderer：重新进入时 ApplyEntryConfig 会重新保存，
            //    之后的退出还原还要用它；幂等，Exit/OnExited 双通道重复执行安全）
            if (_lightRenderer == null) return;
            _lightRenderer.AmbientLightEnabled  = _prevAmbientEnabled;
            _lightRenderer.AmbientLightColor    = _prevAmbientColor;
            _lightRenderer.ShadowQuality        = _prevShadowQuality;

            // ④ 恢复后处理（PostProcessing）配置：仅还原本场景改动的字段，避免污染全局状态。
            //    （Bloom / Color Grading 是全局静态效果；AO 配置属 Light2DRenderer，随光照一起还原。）
            if (_bloom != null)
            {
                _bloom.Enabled   = _prevBloomEnabled;
                _bloom.Quality   = _prevBloomQuality;
                _bloom.Intensity = _prevBloomIntensity;
            }
            if (_grade != null)
            {
                _grade.Enabled   = _prevColorGradeEnabled;
                _grade.Exposure  = _prevExposure;
                _grade.Contrast  = _prevContrast;
                _grade.Saturation = _prevSaturation;
                _grade.Vignette  = _prevVignette;
            }
            _lightRenderer.AOSettings.Enabled  = _prevAOEnabled;
            _lightRenderer.AOSettings.Radius   = _prevAORadius;
            _lightRenderer.AOSettings.Strength = _prevAOStrength;
        }

        // =====================================================================
        //  HUD（左上帮助面板）
        // =====================================================================
        private void BuildHud()
        {
            int sw = Game.Viewport.Bounds.Width;
            int sh = Game.Viewport.Bounds.Height;

            const float panelW = 360f, panelH = 170f;
            var hudNode = new Node("TileMapHud");
            AddNode(hudNode);
            // 左上角面板：屏幕中心参考 → 左上 = (-sw/2+pad, -sh/2+pad)
            hudNode.Transform.SetPosition2D(new Vector2(-sw * 0.5f + panelW * 0.5f + 16f,
                                                         -sh * 0.5f + panelH * 0.5f + 16f));

            var bg = Sprite.CreateSolid((int)panelW, (int)panelH, new Color(0, 0, 0, 180));
            bg.Layer  = RenderLayer.UI;
            bg.Order  = 900;
            bg.Anchor = PivotPreset.Center;
            hudNode.AddComponent(bg);

            var font = FontLoader.LoadBuiltinFont(18f);
            font.FontResolutionFactor = 2f;

            _hudText = hudNode.AddComponent<Text>();
            _hudText.Layer    = RenderLayer.UI;
            _hudText.Order    = 910;
            _hudText.Font     = font;
            _hudText.Color    = new Color(255, 240, 210);
            _hudText.HorizontalAlignment = TextHorizontalAlignment.Left;
            _hudText.VerticalAlignment   = TextVerticalAlignment.Top;
            _hudText.Scale    = Vector2.One;
            _hudText.Position = new Vector2(-panelW * 0.5f + 14f, -panelH * 0.5f + 14f);
            _hudText.Effects  = new TextEffects { ShadowEnabled = true, ShadowOffset = new Vector2(2f, 2f) };
            _hudText.Value =
                "【恐怖探索 · 玩家+手电筒 Demo】\n" +
                "---------------------------------\n" +
                "WASD / 方向键  →  移动(Shift 奔跑)\n" +
                "鼠标移动      →  手电筒瞄准方向\n" +
                "F             →  手电筒开关\n" +
                "Q / E         →  相机缩放\n" +
                "F8            →  诊断(Esc 返回)";
        }

        // =====================================================================
        //  调试绘制：在 Post-Rendered 事件里画相机视口矩形 + 十字线（原有代码保留）
        // =====================================================================
        private void RenderManager_Rendered(object? sender, RenderManagerEventArgs e)
        {
            if (_camera == null) return;
            var cameraBounds = _camera.PresentBounds;
            int cx = cameraBounds.X + cameraBounds.Width / 2;
            int cy = cameraBounds.Y + cameraBounds.Height / 2;
            Point[] line1 = { new Point(cameraBounds.X, cy), new Point(cameraBounds.X + cameraBounds.Width, cy) };
            Point[] line2 = { new Point(cx, cameraBounds.Y), new Point(cx, cameraBounds.Y + cameraBounds.Height) };
            e.SpriteBatch.Begin();
            e.SpriteBatch.DrawLine(line1[0], line1[1], Color.Purple);
            e.SpriteBatch.DrawLine(line2[0], line2[1], Color.Purple);
            e.SpriteBatch.DrawRectangle(cameraBounds, Color.Cyan);
            e.SpriteBatch.End();
        }

        // =====================================================================
        //  F8 诊断
        // =====================================================================
        private void PrintDiagnostics()
        {
            Vector2 pw = _playerNode?.Transform.GetWorldPosition2D() ?? Vector2.Zero;
            float rotDeg = MathHelper.ToDegrees(_flashlightLight?.Rotation ?? 0f);
            int steps = _lightRenderer?.ShadowQuality switch
            {
                ShadowQuality.Soft => Light2DRenderer.SoftShadowSteps,
                ShadowQuality.Hard => Light2DRenderer.HardShadowSteps,
                _ => 0
            };
            float stepPx = _lightRenderer?.ShadowQuality switch
            {
                ShadowQuality.Soft => Light2DRenderer.SoftShadowStepPixels,
                ShadowQuality.Hard => Light2DRenderer.HardShadowStepPixels,
                _ => 0f
            };
            int shadowCasters = ShadowCasterRegistry.Entries.Count();

            Console.WriteLine("[TileMapDemoScene] ── 诊断 ──");
            Console.WriteLine($"  玩家世界坐标=({pw.X:F0},{pw.Y:F0})   刚体速度={_playerRb?.LinearVelocity ?? Vector2.Zero}");
            Console.WriteLine($"  手电筒角度={rotDeg:F1}°   开/关={(_prevFlashlightOn ? "开" : "关")}   CastsShadow={_flashlightLight?.CastsShadow}   强度/柔度/密度={_flashlightLight?.ShadowStrength:F2}/{_flashlightLight?.ShadowSoftness:F2}/{_flashlightLight?.ShadowDensity:F2}");
            Console.WriteLine($"  阴影档位={_lightRenderer?.ShadowQuality}  (采样间距={stepPx:F1}px / 最大步数={steps} → 厚度≥间距的遮挡体必被命中)   ShadowCasterRegistry条目数={shadowCasters}（瓦片通过BakeOccluders追加，不计入Registry）");

            // —— 后处理（PostProcessing）状态 ——
            if (_bloom != null || _grade != null)
            {
                Console.WriteLine("  [PostProcessing]");
                if (_bloom != null)
                    Console.WriteLine($"    Bloom       = {(_bloom.Enabled ? "开" : "关")}  质量档={_bloom.Quality}  阈值={_bloom.Threshold:F2}  强度={_bloom.Intensity:F2}  半径={_bloom.Radius:F2}");
                if (_grade != null)
                    Console.WriteLine($"    ColorGrade  = {(_grade.Enabled ? "开" : "关")}  曝光={_grade.Exposure:F2}  对比={_grade.Contrast:F2}  饱和={_grade.Saturation:F2}  暗角={_grade.Vignette:F2}");
                if (_lightRenderer != null)
                {
                    var ao = _lightRenderer.AOSettings;
                    Console.WriteLine($"    AO(光照阶段) = {(ao.Enabled ? "开" : "关")}  半径={ao.Radius:F0}px  强度={ao.Strength:F2}  tap数={ao.TapCount}  (需 AmbientLightEnabled=true 且环境光非纯黑才可见)");
                }
            }
            if (_tileMap?.Data != null)
            {
                int collLayers = 0, collTiles = 0;
                foreach (var l in _tileMap.GetLayers())
                {
                    if ((l.Mask & TileLayerMask.Collision) == 0) continue;
                    collLayers++;
                    // 分块模式下 TileLayerData.Data 已释放，改走运行时网格枚举
                    int count = 0;
                    foreach (var _ in l.EnumerateNonEmptyTiles()) count++;
                    collTiles += count;
                }
                Console.WriteLine($"  地图尺寸={_tileMap.Data.Width}×{_tileMap.Data.Height} tile   Tile={_tileMap.Data.TileWidth}×{_tileMap.Data.TileHeight}px   Collision层={collLayers} 实块瓦片={collTiles}");
            }
            Console.WriteLine($"  相机: Pos=({_camera?.Position.X:F0},{_camera?.Position.Y:F0}) Zoom={_camera?.Zoom:F2} Bounds=({_camera?.Bounds.Width},{_camera?.Bounds.Height})");
            Console.WriteLine($"  窗口: {Game.Window.ClientBounds.Width}×{Game.Window.ClientBounds.Height}   PresentBounds=({_camera?.PresentBounds.X},{_camera?.PresentBounds.Y},{_camera?.PresentBounds.Width},{_camera?.PresentBounds.Height})");
        }
    }
}
