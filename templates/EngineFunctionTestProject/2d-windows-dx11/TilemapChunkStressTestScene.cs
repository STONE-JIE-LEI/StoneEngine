using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StoneEngine;
using StoneEngine.Core;
using StoneEngine.Nodes;
using StoneEngine.Physics;
using StoneEngine.Rendering;
using StoneEngine.Rendering.Sprites;
using StoneEngine.Rendering.Text;
using StoneEngine.Save;
using StoneEngine.Tilemap;
using StoneEngine.Tilemap.Chunking;
using StoneEngine.Tilemap.Functional;
using StoneEngine.Tilemap.Setmx;
using System;
using System.Diagnostics;

namespace GameDemo
{
    /// <summary>
    /// 瓦片地图分块流式压力测试场景（千万级瓦片）：
    /// <list type="bullet">
    /// <item>程序化生成 8400×2400 瓦片 × 4 层 ≈ 8060 万格的世界，写为 Setmx v6 分块文件
    ///       （首次进入生成并缓存到 cache/，之后直接读文件）；</item>
    /// <item>Streaming 模式 + 相机半径装载/卸载（Load=2 / Unload=3 / 每帧 16 次操作），
    ///       任意时刻仅相机附近 ~25 块/层常驻内存；</item>
    /// <item>TileMapCollision2D（Merged）+ TileMapEventZone 随块增量构建/销毁，
    ///       验证 ChunkLoaded/ChunkUnloaded 事件链；</item>
    /// <item>玩家 RigidBody2D + WASD 物理移动，跑到地图任意区域验证流式装载；</item>
    /// <item>形状测试区（出生点东侧）：碰撞剖面实测——半砖台阶 / 45° 斜坡 / 单边平台桥 /
    ///       自定义梯形台座（材质覆盖）/ 自定义单边三角（Custom+OneWay）；
    ///       画笔 1-9 可选取全部形状瓦片进行放置/破坏（剖面即时重建碰撞）；</item>
    /// <item><b>F7</b> 分块往返自检（原自检）：记录玩家处瓦片 → 改标记 → 传送到远处（卸载+脏块落盘）
    ///       → 传回（从存档覆盖重载）→ 校验还原 → 恢复原值，控制台打印 PASS/FAIL；
    ///       验证「流式卸载 → 覆盖块落盘 → 重载」链路，不走整档 Save/Load；</item>
    /// <item><b>F8</b> 整档往返自检（阶段 8 扩展）：写标记 → 整存档 <c>Save(0)</c> → 传送远离
    ///       → 整档 <c>Load(0)</c> → 校验「标记存在 + 玩家位置恢复 + 覆盖块数一致」→ 恢复原值；
    ///       验证整条保存/加载管线（含 Tilemap 覆盖块随 world.sav 自包含往返）；</item>
    /// <item><b>存档系统集成</b>：Tilemap 覆盖块目录直接指向槽位 <c>&lt;Slot0&gt;/chunks/</c>
    ///       （进入场景即设置，保证游玩期间的脏块卸载落盘到本存档槽）。</item>
    /// <item><b>F6</b> 整体存档（玩家位置 / 全部节点与组件 / 元数据）→ <b>F9</b> 打乱运行时状态
    ///       → <b>F5</b> 读档并自动逐项校验（PASS/FAIL）；</item>
    /// <item>HUD 实时显示 FPS / 已装载块 / 脏块 / 碰撞体数 / 托管内存 / 存档状态。</item>
    /// </list>
    /// 热键：<b>WASD</b>=移动，<b>Shift</b>=奔跑，<b>Q/E</b>=缩放，<b>1-9</b>=画笔瓦片，
    /// <b>左/右键</b>=放置/破坏，<b>F6</b>=整体存档，<b>F9</b>=打乱运行时状态，
    /// <b>F5</b>=读档校验，<b>F7</b>=分块往返自检，<b>F8</b>=整档往返自检，<b>Esc</b>=返回主场景。
    /// <para>从 MainScene 按 <b>F3</b> 通过 Scenes.Push 叠加进入本场景。</para>
    /// </summary>
    public class TilemapChunkStressTestScene : Scene
    {
        // —— 世界规格 ——
        private const int WorldW = 8400;          // 瓦片列数
        private const int WorldH = 2400;          // 瓦片行数
        private const int TileW = 16, TileH = 16;
        private const int TerrainLayerIndex = 1;  // 地形层索引（含 Collision 掩码）
        private const int MarkerGid = 4242;       // F7/F8 自检标记

        /// <summary>整体存档使用的槽位号（Tilemap 覆盖块也落在该槽位目录下）。</summary>
        private const int SaveSlot = 0;

        private TileMap? _tileMap;
        private Camera2D? _camera;
        private Node? _playerNode;
        private RigidBody2D? _playerRb;
        private Text? _hudText;
        private Texture2D? _runtimeAtlas;   // 程序化图集（无磁盘图片，运行时生成纯色伪浮雕瓦片）

        // —— 全局状态保存（Pop 返回主场景时还原）——
        private KeyboardState _prevKb;
        private Vector2 _prevCameraPosition;
        private float _prevCameraZoom;

        // —— 碰撞体计数（随块事件增减，避免每帧遍历子节点）——
        private int _collisionBodyCount;

        // —— 地形画笔（1-9 切换，左键放置 / 右键破坏）——
        private int _selectedGid = 1;           // 当前画笔 GID：1 草 / 2 泥 / 3 石 / 4 平台 / 5-6 坡 / 7 半砖 / 8 梯形 / 9 三角
        private Node? _cursorNode;              // 鼠标对准瓦片的高亮框
        private MouseState _prevMouse;
        private int _editCount;                 // 本次会话累计编辑次数

        private static readonly string[] BrushNames = { "", "草", "泥", "石", "平台", "坡→", "坡←", "半砖", "梯形", "△单边" };

        // —— FPS 平滑 ——
        private float _fps = 60f;

        // —— 世界就绪门闩：首周边块装载完成前钉住玩家 ——
        private bool _worldReady;
        private Vector2? _spawnPos;

        // —— F7 分块往返自检（原自检）状态机 ——
        private int _rtPhase;                       // 0=空闲 1=已改标记远离 2=已返回待校验 3=已恢复
        private int _rtFrames;
        private Point _rtTile;
        private int _rtOriginal;
        private string _rtStatus = "按 F7 启动分块流式往返自检";

        // —— F8 整档往返自检状态机（写标记 → Save(0) → Load(0) → 校验标记/玩家位置/块数）——
        private int _whPhase;                       // 0=空闲 1=已写标记+已提交Save等待完成 2=已传送远离等待卸载
        private int _whFrames;                      //                 3=已Load待校验 4=已恢复 5=失败复位
        private Point _whTile;
        private int _whOriginal;
        private int _whChunkCountAtSave;            // Save 时刻已装载块数（Load 后应一致）
        private Vector2 _whSavePos;                 // Save 时刻玩家位置（Load 后应恢复）
        private string _whStatus = "按 F8 启动整档往返自检";

        // —— 存档系统集成（F6 存 / F9 打乱 / F5 读档校验）——
        private ISaveSystem? _save;
        private string _saveStatus = "存档系统：未安装";
        private string _saveStateText = "-";    // 缓存的作业状态（避免每帧 QueryStatus 分配，压测场景关注 malloc）
        private string _wholeStatus = "F6 整体存档 → F9 打乱 → F5 读档校验（F5 也可直接读已存在的存档）";
        private float _elapsedSeconds;
        private bool _svValid;                  // 是否已有可用的 F6 基线
        private Vector2 _svPlayerPos;
        private Vector2 _svCameraPos;
        private Point _svTile;
        private int _svGid;

        private const float PlayerSpeed = 260f;
        private const float CameraFollowSmooth = 8.5f;

        public TilemapChunkStressTestScene(EngineGame game) : base(game)
        {
            Name = "分块流式压力测试场景";
            DesiredMouseVisible = true;
        }

        protected override void InitializeCore()
        {
            base.InitializeCore();

            // 清屏色归本场景所有（见 Scene.ScreenClearColor / EffectiveScreenClearColor），
            // 无需再"保存→还原"全局值：退出后由下层场景自己的颜色生效。
            ScreenClearColor = new Color(38, 46, 60);   // 深青灰底

            _camera = GetMainCamera() as Camera2D;
            if (_camera != null)
            {
                _camera.PixelSnap = true;   // 像素对齐：消除点采样下相机亚像素移动的瓦片抖动
                _prevCameraPosition = _camera.Position;
                _prevCameraZoom = _camera.Zoom;
            }

            // ———— [1] 世界数据：读缓存文件，没有则生成 ————
            // 缓存文件名带版本：地形生成逻辑变化（如新增形状测试区）时 bump 版本自动重建
            string cacheDir = System.IO.Path.Combine(AppContext.BaseDirectory, "cache");
            string worldPath = System.IO.Path.Combine(cacheDir, "stress_world_v2.setmx");
            if (!System.IO.File.Exists(worldPath))
            {
                Console.WriteLine($"[StressTest] 首次进入：生成 {WorldW}×{WorldH}×4 层世界并写 v6 分块文件（一次性，数秒）…");
                var sw = Stopwatch.StartNew();
                System.IO.Directory.CreateDirectory(cacheDir);
                WriteWorldFile(worldPath);
                Console.WriteLine($"[StressTest] 生成完成：{worldPath}，耗时 {sw.ElapsedMilliseconds} ms");
            }

            var loader = new SetmxMapLoader();
            var rscx = new ResourceContext { BaseDirectory = "", Uri = worldPath, GraphicsDevice = Game.GraphicsDevice };
            var data = loader.Construct(loader.LoadBytes(rscx), rscx);

            // 程序化地图没有随盘瓦片集 → 运行时配一个：程序化图集先落盘 PNG，
            // TilesetData.ImageUri 指向它（与 Demo 场景相同的已验证加载路径）；
            // TextureResolver 同时保留作双保险（渲染器优先用 resolver 返回的纹理）。
            string atlasPath = System.IO.Path.Combine(cacheDir, "stress_atlas.png");
            _runtimeAtlas = BuildAtlasTexture();
            using (var png = System.IO.File.Create(atlasPath))
                _runtimeAtlas.SaveAsPng(png, _runtimeAtlas.Width, _runtimeAtlas.Height);

            data.Tilesets.Add(new TilesetData
            {
                Name = "StressRuntime",
                FirstGid = 1,
                TileWidth = TileW,
                TileHeight = TileH,
                TileCount = 32,
                Columns = 8,
                ImageUri = atlasPath,
                ImageWidth = 8 * TileW,
                ImageHeight = 4 * TileH,
            });

            // —— 瓦片碰撞剖面（运行时附加，与缓存文件无关）——
            // GID = localId + FirstGid：4 单边平台 / 5,6 45° 斜坡 / 7 半砖 / 8 自定义梯形 / 9 自定义单边三角
            data.Tilesets[0].TileCollisionProfiles = new Dictionary<int, TileCollisionProfile>
            {
                [3] = new TileCollisionProfile { Shape = TileCollisionShape.Platform },     // GID 4：从下可跳穿、上方可站
                [4] = new TileCollisionProfile { Shape = TileCollisionShape.Slope45UpR },   // GID 5：向右上升
                [5] = new TileCollisionProfile { Shape = TileCollisionShape.Slope45UpL },   // GID 6：向左上升
                [6] = new TileCollisionProfile { Shape = TileCollisionShape.HalfSlab },     // GID 7：下半砖
                [7] = new TileCollisionProfile                                              // GID 8：自定义梯形（上窄下宽）
                {
                    Shape = TileCollisionShape.Custom,
                    Vertices = new[]
                    {
                        new Vector2(0.25f, 0f), new Vector2(0.75f, 0f),
                        new Vector2(1f, 1f),    new Vector2(0f, 1f),
                    },
                    Friction = 0.6f,    // 演示材质覆盖
                },
                [8] = new TileCollisionProfile                                              // GID 9：自定义三角 + 单边
                {
                    Shape = TileCollisionShape.Custom,
                    Vertices = new[] { new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f) },
                    OneWay = true,      // 演示 Custom 也能叠加单边
                },
            };

            // ———— [2] TileMap：流式分块 + 存档目录 ————
            // 存档系统集成：覆盖块目录直接指向槽位 <Slot0>/chunks/。
            // 必须在**进入场景时**就设好——否则游玩期间脏块卸载不会落盘（这是最容易踩的时序坑）。
            // 未安装存档系统时退回独立临时目录（自检用，每次进入清空）。
            _save = Game.GetSaveSystem();
            string saveDir;
            if (_save != null)
            {
                saveDir = _save.GetSlotChunksDirectory(SaveSlot);
                _saveStatus = $"存档系统：已安装　根目录 {_save.SaveRoot}";
            }
            else
            {
                saveDir = System.IO.Path.Combine(cacheDir, "stress_save");
                if (System.IO.Directory.Exists(saveDir)) System.IO.Directory.Delete(saveDir, true);
                _saveStatus = "存档系统：未安装（F5/F6/F8 不可用）";
            }
            Console.WriteLine($"[StressTest] 覆盖块目录 = {saveDir}");

            _tileMap = new TileMap(SkeletonGuid("TileMap"));
            _tileMap.Chunking = new TileChunkingOptions
            {
                Enabled = true,
                ChunkSize = 64,
                Mode = ChunkingMode.Streaming,
                LoadRadiusChunks = 2,
                UnloadRadiusChunks = 3,
                MaxOperationsPerFrame = 16,
            };
            _tileMap.SetSaveDirectory(saveDir);
            AddNode(_tileMap);
            _tileMap.SetData(data);
            _tileMap.TextureResolver = _ => _runtimeAtlas;

            // —— 渲染链路诊断（Console + HUD 双输出，定位"有数据不渲染"类问题）——
            Console.WriteLine($"[StressTest][诊断] SetData 后：Tilesets(data)={data.Tilesets.Count}, " +
                $"Renderer={(_tileMap.Renderer != null)}, TextureResolver已设={(_tileMap.Renderer?.TextureResolver != null)}");
            for (int i = 0; i < _tileMap.LayerCount; i++)
            {
                var l = _tileMap.GetLayer(i);
                Console.WriteLine($"[StressTest][诊断] L{i} '{l.Data.Name}' Visible={l.Data.Visible} Opacity={l.Data.Opacity} " +
                    $"Mask={l.Mask} IsChunked={l.IsChunked} ChunkedGrid块={l.ChunkedGrid?.ChunkCountX}x{l.ChunkedGrid?.ChunkCountY}");
            }

            Console.WriteLine($"[StressTest][诊断] 碰撞剖面 {data.Tilesets[0].TileCollisionProfiles?.Count ?? 0} 条 " +
                $"（4 平台 / 5,6 坡 / 7 半砖 / 8 梯形 / 9 三角单边）");

            // ———— [3] 功能组件：碰撞 + 事件区（随块增量构建/销毁）————
            _tileMap.AddComponent(new TileMapCollision2D { BodyMode = CollisionBodyMode.Merged });
            _tileMap.AddComponent(new TileMapEventZone());
            _tileMap.ChunkLoaded += (_, e) => { if (e.LayerIndex == TerrainLayerIndex) _collisionBodyCount++; };
            _tileMap.ChunkUnloaded += (_, e) => { if (e.LayerIndex == TerrainLayerIndex) _collisionBodyCount--; };

            // ———— [4] 玩家 ————
            // 骨架稳定身份：重启进程后读档要能对齐到"这个"玩家节点（否则会另建游离副本，
            // 表现为玩家/相机位置不恢复）。同理见上方 TileMap 与下方光标/HUD。
            _playerNode = new Node(SkeletonGuid("Player")) { Name = "Player" };
            AddNode(_playerNode);
            Vector2 spawn = _tileMap.TileToWorld(100, WorldH - 140, 0);   // 地形最高 120 行，出生在其上方
            _playerNode.Transform.SetPosition2D(spawn);

            var sprite = Sprite.CreateCircle(14f, new Color(255, 220, 160));
            sprite.Layer = RenderLayer.Foreground;
            sprite.Order = 100;
            _playerNode.AddComponent(sprite);

            _playerRb = _playerNode.AddComponent<RigidBody2D>();
            _playerRb.WithCircle(14f)
                       .AsDynamic()
                       .ModifyFixedRotation(true)
                       .SetCollisionLayers(CollisionCategory.Player, CollisionCategory.All);
            _playerRb.LinearDamping = 18f;

            if (_camera != null) _camera.Position = spawn;
            _spawnPos = spawn;

            // —— 地形画笔光标：16×16 半透明高亮框，随鼠标对准的瓦片移动 ——
            _cursorNode = new Node(SkeletonGuid("BrushCursor")) { Name = "BrushCursor" };
            _tileMap.AddChild(_cursorNode);
            var cursorSprite = Sprite.CreateSolid(TileW, TileH, new Color(255, 230, 80, 90));
            cursorSprite.Layer = RenderLayer.Foreground;
            cursorSprite.Order = 90;
            cursorSprite.Anchor = PivotPreset.Center;
            _cursorNode.AddComponent(cursorSprite);
            _cursorNode.Transform.SetPosition2D(new Vector2(float.MaxValue));   // 首帧鼠标更新前藏到界外

            _prevMouse = Mouse.GetState();

            BuildHud();
            _prevKb = Keyboard.GetState();
            Camera2D camera2D;
            Console.WriteLine("[StressTest] 就绪。世界 8400×2400×4 ≈ 8060 万瓦片（v6 分块流式）。WASD 移动，F7/F8 自检，Esc 返回。");
        Console.WriteLine("[StressTest] 形状测试区在出生点东侧：半砖台阶→45°坡→单边平台桥→梯形台座→自定义单边三角。画笔 1-9（4 平台 5/6 坡 7 半砖 8 梯形 9 三角）。");
        }

        // =====================================================================
        //        Update：移动 / 相机跟随 / F7/F8 自检状态机 / HUD 刷新 / Esc Pop
        // =====================================================================
        protected override void Update(GameTime gameTime)
        {
            base.Update(gameTime);
            var kb = Keyboard.GetState();
            float dt = gameTime.GetDeltaTime();
            if (dt > 0.0001f) _fps = _fps * 0.9f + (1f / dt) * 0.1f;
            _elapsedSeconds += dt;

            // 显式驱动 chunk 流式调度（渲染器 SubmitRenderCall 也会调，双保险：
            // 队列去重 + 已装载检查保证重复调用无副作用）
            _tileMap?.NotifyFrame(_camera, Game.Viewport.Bounds.Width, Game.Viewport.Bounds.Height);

            // 世界就绪前钉住玩家：等首周边块装载 + 碰撞体构建，防止掉穿未装载区
            if (!_worldReady && _tileMap != null && _tileMap.Chunks != null
                && _tileMap.Chunks.LoadedChunkCount > 0 && _collisionBodyCount > 0)
            {
                _worldReady = true;
                if (_playerRb != null) _playerRb.LinearVelocity = Vector2.Zero;
                Console.WriteLine("[StressTest] 世界就绪（首周边块已装载），玩家物理放行。");
            }
            if (!_worldReady && _playerRb != null)
            {
                _playerRb.LinearVelocity = Vector2.Zero;
                if (_playerNode != null && _spawnPos.HasValue)
                    _playerNode.Transform.SetPosition2D(_spawnPos.Value);
            }

            // ---- 移动 ----
            if (_playerRb != null)
            {
                Vector2 dir = Vector2.Zero;
                if (kb.IsKeyDown(Keys.W) || kb.IsKeyDown(Keys.Up))    dir.Y -= 1f;
                if (kb.IsKeyDown(Keys.S) || kb.IsKeyDown(Keys.Down))  dir.Y += 1f;
                if (kb.IsKeyDown(Keys.A) || kb.IsKeyDown(Keys.Left))  dir.X -= 1f;
                if (kb.IsKeyDown(Keys.D) || kb.IsKeyDown(Keys.Right)) dir.X += 1f;
                if (dir != Vector2.Zero) dir.Normalize();
                float speedScale = kb.IsKeyDown(Keys.LeftShift) || kb.IsKeyDown(Keys.RightShift) ? 2.5f : 1f;
                _playerRb.LinearVelocity = dir * PlayerSpeed * speedScale;
            }

            // ---- 相机平滑跟随 ----
            if (_camera != null && _playerNode != null)
            {
                Vector2 target = _playerNode.Transform.GetWorldPosition2D();
                float t = MathHelper.Clamp(CameraFollowSmooth * dt, 0f, 1f);
                _camera.Position = Vector2.Lerp(_camera.Position, target, t);
                if (kb.IsKeyDown(Keys.Q) && _prevKb.IsKeyUp(Keys.Q)) _camera.Zoom += 0.25f;
                if (kb.IsKeyDown(Keys.E) && _prevKb.IsKeyUp(Keys.E)) _camera.Zoom -= 0.25f;
            }

            // ---- 地形画笔：1-9 选瓦片，左键放置 / 右键破坏 ----
            var ms = Mouse.GetState();
            for (int k = 1; k <= 9; k++)   // Keys.D1..D9 枚举连续
            {
                var key = Keys.D1 + (k - 1);
                if (kb.IsKeyDown(key) && !_prevKb.IsKeyDown(key)) _selectedGid = k;
            }

            if (_tileMap != null && _camera != null && _cursorNode != null && _worldReady)
            {
                var (ctx_, cty_) = _tileMap.ScreenToTile(new Vector2(ms.X, ms.Y), _camera, 0);
                bool inBounds = ctx_ >= 0 && ctx_ < WorldW && cty_ >= 0 && cty_ < WorldH;

                // 高亮框跟随对准的瓦片（左上角 + 半格 = 瓦片中心）
                if (inBounds)
                    _cursorNode.Transform.SetPosition2D(
                        _tileMap.TileToWorld(ctx_, cty_, 0) + new Vector2(TileW / 2f, TileH / 2f));
                else
                    _cursorNode.Transform.SetPosition2D(new Vector2(float.MaxValue));

                // 左键放置 / 右键破坏（边沿触发，一次一格）
                if (inBounds)
                {
                    bool lmb = ms.LeftButton == ButtonState.Pressed;
                    bool rmb = ms.RightButton == ButtonState.Pressed;
                    if (lmb && _prevMouse.LeftButton != ButtonState.Pressed)
                    {
                        _tileMap.SetTile(TerrainLayerIndex, ctx_, cty_, _selectedGid);
                        _editCount++;
                        Console.WriteLine($"[StressTest] 放置 {BrushNames[_selectedGid]}(gid={_selectedGid}) @ ({ctx_},{cty_})");
                    }
                    else if (rmb && _prevMouse.RightButton != ButtonState.Pressed)
                    {
                        int old = _tileMap.GetTile(TerrainLayerIndex, ctx_, cty_);
                        _tileMap.SetTile(TerrainLayerIndex, ctx_, cty_, 0);
                        _editCount++;
                        Console.WriteLine($"[StressTest] 破坏 (gid={old}) @ ({ctx_},{cty_})");
                        
                    }
                }
            }
            _prevMouse = ms;

            // ---- F8 整档往返自检状态机 ----
            if (kb.IsKeyDown(Keys.F8) && _prevKb.IsKeyUp(Keys.F8) && _whPhase == 0)
                StartWholeRoundtrip();

            // ---- 分块往返自检（原自检，阶段 7 起在 F8，阶段 8 归位 F7）----
            if (kb.IsKeyDown(Keys.F7) && _prevKb.IsKeyUp(Keys.F7) && _rtPhase == 0)
                StartRoundtrip();

            // ---- 存档系统集成：F6 存 / F9 打乱 / F5 读档校验 ----
            if (kb.IsKeyDown(Keys.F6) && _prevKb.IsKeyUp(Keys.F6)) DoWholeSave();
            if (kb.IsKeyDown(Keys.F9) && _prevKb.IsKeyUp(Keys.F9)) ScrambleRuntimeState();
            if (kb.IsKeyDown(Keys.F5) && _prevKb.IsKeyUp(Keys.F5)) DoWholeLoadAndVerify();

            switch (_rtPhase)
            {
                case 1:
                    if (++_rtFrames >= 180)
                    {
                        // 已远离：块应已卸载（读取为 0），脏块已写存档
                        bool unloaded = _tileMap!.GetTile(TerrainLayerIndex, _rtTile.X, _rtTile.Y) == 0;
                        Console.WriteLine($"[StressTest] 远离后标记瓦片读取 = {(unloaded ? "0（已卸载 ✓）" : "非 0（✗ 未卸载）")}");
                        TeleportPlayer(_rtReturnPos);
                        _rtPhase = 2; _rtFrames = 0;
                    }
                    break;
                case 2:
                    if (++_rtFrames >= 180)
                    {
                        // 已返回：块应从存档覆盖重载出标记值
                        bool restored = _tileMap!.GetTile(TerrainLayerIndex, _rtTile.X, _rtTile.Y) == MarkerGid;
                        _rtStatus = restored ? "F7 自检 PASS（改→卸载落盘→返回→覆盖重载 ✓）"
                                             : "F7 自检 FAIL（返回后未读到标记值 ✗）";
                        Console.WriteLine($"[StressTest] {_rtStatus}");
                        _tileMap.SetTile(TerrainLayerIndex, _rtTile.X, _rtTile.Y, _rtOriginal);   // 恢复原值
                        _rtPhase = 3; _rtFrames = 0;
                    }
                    break;
                case 3:
                    if (++_rtFrames >= 60) { _rtPhase = 0; _rtStatus = "自检完成，可再次按 F7"; }
                    break;
            }

            // ---- F8 整档往返自检状态机（写标记 → Save(0) → Load(0) → 校验标记/玩家位置/块数）----
            switch (_whPhase)
            {
                case 1:
                    // 等待异步保存完成（Snapshotting → Writing → Finalizing）
                    if (_save?.IsBusy ?? false) break;
                    if (++_whFrames > 60 * 30)
                    {
                        _whStatus = "F8 整档自检 FAIL：保存超时（30s）";
                        _whPhase = 5; _whFrames = 0;
                        break;
                    }
                    // 保存完成 → 把玩家传送到远处：验证「卸载 + Load 后位置恢复」真正的往返链路
                    if (!string.IsNullOrEmpty(_save?.QueryStatus().ErrorMessage))
                    {
                        _whStatus = $"F8 整档自检 FAIL：保存失败 {_save!.QueryStatus().ErrorMessage}";
                        _whPhase = 5; _whFrames = 0;
                        break;
                    }
                    _whStatus = "F8 整档自检中…（Saved，传送到远处等待卸载）";
                    Console.WriteLine("[StressTest] " + _whStatus);
                    TeleportPlayer(_whSavePos + new Vector2(64000f, 0));
                    _whPhase = 2; _whFrames = 0;
                    break;

                case 2:
                    // 已远离：块应卸载（读取 0），覆盖块已随档保存 → Load(0) 整档回来
                    if (++_whFrames >= 180)
                    {
                        bool unloaded = _tileMap!.GetTile(TerrainLayerIndex, _whTile.X, _whTile.Y) == 0;
                        Console.WriteLine($"[StressTest] F8 整档自检：远离后标记瓦片读取 = {(unloaded ? "0（已卸载 ✓）" : "非 0（✗ 未卸载）")}");
                        _save!.Load(SaveSlot);
                        if (!string.IsNullOrEmpty(_save.LastError))
                        {
                            _whStatus = $"F8 整档自检 FAIL：读档失败 {_save.LastError}";
                            _whPhase = 5; _whFrames = 0;
                            break;
                        }
                        _whPhase = 3; _whFrames = 0;
                    }
                    break;

                case 3:
                    // 已 Load：等待块回流（相机平滑跟随 + 流式装载有延迟）
                    if (++_whFrames >= 180)
                    {
                        bool markerOk = _tileMap!.GetTile(TerrainLayerIndex, _whTile.X, _whTile.Y) == MarkerGid;
                        Vector2 pw = _playerNode!.Transform.GetWorldPosition2D();
                        float d = Vector2.Distance(pw, _whSavePos);
                        int chunks = _tileMap.Chunks?.LoadedChunkCount ?? -1;
                        bool posOk = d < 1f;
                        bool chunksOk = chunks == _whChunkCountAtSave;

                        _whStatus = (markerOk && posOk && chunksOk)
                            ? "F8 整档自检 PASS（标记存在 ✓ 玩家位置恢复 ✓ 块数一致 ✓）"
                            : $"F8 整档自检 FAIL（标记={(markerOk ? "✓" : "✗")} 位置Δ{d:F1}px={(posOk ? "✓" : "✗")} " +
                              $"块数 {chunks}≠{_whChunkCountAtSave}{(chunksOk ? "" : " ✗")}）";
                        Console.WriteLine($"[StressTest] {_whStatus}");
                        _tileMap.SetTile(TerrainLayerIndex, _whTile.X, _whTile.Y, _whOriginal);   // 恢复原值
                        _whPhase = 4; _whFrames = 0;
                    }
                    break;

                case 4:
                    if (++_whFrames >= 60) { _whPhase = 0; _whStatus = "整档自检完成，可再次按 F8"; }
                    break;

                case 5:
                    if (++_whFrames >= 30) { _whPhase = 0; _whStatus = "整档自检失败，可再次按 F8 重试"; }
                    break;
            }

            // 存档作业进行中：把状态与进度刷到 HUD（仅在忙碌时查询，避免空闲时的每帧分配）
            if (_save != null && _save.IsBusy)
            {
                var job = _save.QueryStatus();
                _saveStateText = $"{job.State} {job.Progress:P0}";
            }

            // ---- HUD ----
            if (_hudText != null) RefreshHud();

            // ---- Esc Pop ----
            if (kb.IsKeyDown(Keys.Escape) && _prevKb.IsKeyUp(Keys.Escape))
            {
                Game.Scenes.Pop();
                Console.WriteLine("[StressTest] Pop 返回主场景。");
            }

            _prevKb = kb;
        }

        private Vector2 _rtReturnPos;

        // =====================================================================
        //  存档系统集成：F6 整体存档 / F9 打乱 / F5 读档并校验
        //  —— 覆盖「场景节点树 + 玩家（Transform/RigidBody2D/Sprite）+ Tilemap 节点」
        //     的整体往返；Tilemap 的瓦片改动由 .chunk 覆盖块承载（落在槽位 chunks 目录）
        // =====================================================================

        /// <summary>把 <c>WorldToTile</c> 的元组结果转成 <see cref="Point"/>。</summary>
        private static Point ToPoint((int x, int y) tile) => new(tile.x, tile.y);

        /// <summary>F6：把当前场景整体存入槽位 <see cref="SaveSlot"/>，并记录用于 F5 比对的基线。</summary>
        private void DoWholeSave()
        {
            if (_tileMap == null || _playerNode == null) return;
            if (_save == null)
            {
                _wholeStatus = "F6 失败：存档系统未安装（Demo 构造函数需注册 ISaveSystemInitializer）";
                Console.WriteLine("[StressTest] " + _wholeStatus);
                return;
            }

            // —— 记录基线（F5 逐项比对用）——
            _svPlayerPos = _playerNode.Transform.GetWorldPosition2D();
            _svCameraPos = _camera?.Position ?? Vector2.Zero;
            var (tx, ty) = _tileMap.WorldToTile(_svPlayerPos, 0);
            _svTile = new Point(tx, ty);
            _svGid = _tileMap.GetTile(TerrainLayerIndex, tx, ty);
            _svValid = true;

            // Tilemap 的地图改动增量（覆盖块）由 TilemapSaveBridge 在存档时一并收进 world.sav
            // （内存脏块 + 磁盘覆盖块并集），读档时再写回本槽位 chunks 目录 —— 存档自包含，
            // 因此这里**不再需要**手动 flush 脏块到目录。
            int dirtyAtSave = _tileMap.Chunks?.DirtyChunkCount ?? 0;

            var meta = new SaveMetadata
            {
                SceneName = Name,
                PlayerName = "StressRunner",
                PlayTime = TimeSpan.FromSeconds(_elapsedSeconds),
                PlayerPosition = _svPlayerPos,
            };
            // 异步提交：存档在后台推进（分帧采集 → 后台写出 → 主线程收尾），这里立即返回。
            // 进度与状态由下方 Update 每帧刷新到 HUD。
            _save.Save(SaveSlot, meta);

            var st = _save.QueryStatus();
            _saveStateText = st.State == "Faulted" ? $"Faulted：{st.ErrorMessage}" : st.State;
            _wholeStatus = st.State == "Faulted"
                ? $"F6 存档失败：{st.ErrorMessage}"
                : $"F6 已提交存档 → 槽位 {SaveSlot}（异步进行中：分帧采集 → 后台写出，格式 v{SaveFormat.Version}）\n"
                  + $"   玩家 {_svPlayerPos.X:F0},{_svPlayerPos.Y:F0}；瓦片 ({tx},{ty}) gid={_svGid}；"
                  + $"已编辑 {_editCount} 次；脏块 {dirtyAtSave} 已随档保存";
            Console.WriteLine("[StressTest] " + _wholeStatus);
        }

        /// <summary>F9：打乱运行时状态（传送玩家 + 改玩家处瓦片 + 清速度），使 F5 的校验有意义。</summary>
        private void ScrambleRuntimeState()
        {
            if (_tileMap == null || _playerNode == null) return;
            Vector2 before = _playerNode.Transform.GetWorldPosition2D();
            Point target = _svValid ? _svTile : ToPoint(_tileMap.WorldToTile(before, 0));
            TeleportPlayer(before + new Vector2(9000f, -1500f));
            if (_camera != null) _camera.Position = _playerNode.Transform.GetWorldPosition2D();
            _tileMap.SetTile(TerrainLayerIndex, target.X, target.Y, MarkerGid);
            _wholeStatus = $"F9 已打乱（玩家远移 + 瓦片 ({target.X},{target.Y}) 改为 {MarkerGid}）。按 F5 读档校验。";
            Console.WriteLine("[StressTest] " + _wholeStatus);
        }

        /// <summary>
        /// F5：读取槽位存档并自动逐项校验（玩家位置 / 瓦片 / 组件实例 / Tilemap 存档目录归属）。
        /// <para>
        /// <b>总会执行读档</b>。期望值来源分两种：
        /// <list type="bullet">
        /// <item>本次会话先按过 F6 → 用 F6 记录的内存基线；</item>
        /// <item>没有基线（典型：<b>重启进程</b>后直接进场景按 F5）→ 用存档元数据里的
        ///       <see cref="SaveMetadata.PlayerPosition"/> 作为期望值，跨进程同样可校验。</item>
        /// </list>
        /// </para>
        /// </summary>
        private void DoWholeLoadAndVerify()
        {
            if (_tileMap == null || _playerNode == null) return;
            if (_save == null)
            {
                _wholeStatus = "F5 失败：存档系统未安装";
                Console.WriteLine("[StressTest] " + _wholeStatus);
                return;
            }

            var slot = _save.GetSlot(SaveSlot);
            if (slot == null)
            {
                _wholeStatus = $"F5 失败：槽位 {SaveSlot} 没有存档文件（先按 F6 存一次）";
                Console.WriteLine("[StressTest] " + _wholeStatus);
                return;
            }
            if (_save.IsBusy)
            {
                _wholeStatus = "F5 失败：上一次保存尚未完成，请稍候";
                Console.WriteLine("[StressTest] " + _wholeStatus);
                return;
            }

            // 期望值：优先用 F6 的内存基线；没有则（重启进程场景）用存档元数据
            bool hasBaseline = _svValid;
            Vector2 expectPlayer = hasBaseline
                ? _svPlayerPos
                : (slot.Metadata?.PlayerPosition ?? Vector2.Zero);
            string expectFrom = hasBaseline ? "F6 基线" : "存档元数据";

            _save.Load(SaveSlot);
            _saveStateText = _save.QueryStatus().State;

            // 阶段 8：Load 内部失败（含版本迁移失败）会被 SaveSystem 捕获为 LastError，
            // 必须显式检查——否则 F5 会在"什么都没加载"的情况下误报 PASS。
            if (!string.IsNullOrEmpty(_save.LastError))
            {
                _wholeStatus = $"F5 读档失败：{_save.LastError}";
                Console.WriteLine("[StressTest] " + _wholeStatus);
                return;
            }

            if (_save is SaveSystem saveImpl)
            {
                foreach (string w in saveImpl.LastLoadWarnings)
                    Console.WriteLine($"[StressTest][Save WARN] {w}");
            }

            var lines = new System.Text.StringBuilder();
            lines.Append($"\n   期望值来源：{expectFrom}");
            bool ok = true;

            void Item(string label, bool pass, string detail)
            {
                ok &= pass;
                lines.Append("\n   ").Append(pass ? "✓" : "✗").Append(' ').Append(label).Append("：").Append(detail);
            }

            // 1) 玩家位置（Transform 往返）
            Vector2 pw = _playerNode.Transform.GetWorldPosition2D();
            float dp = Vector2.Distance(pw, expectPlayer);
            Item("玩家位置", dp < 1f,
                $"{pw.X:F0},{pw.Y:F0}（期望 {expectPlayer.X:F0},{expectPlayer.Y:F0}，Δ{dp:F2}px）");

            // 2) 瓦片值（信息项，不计入 PASS/FAIL）
            //    「存档时刻的瓦片状态」需要存档把脏块一并纳入（阶段 5 的 CollectChunks）；
            //    当前覆盖块由 Tilemap 自行落盘、按块加载时自动应用，因此这里只报告观测值。
            // 2) 瓦片值：存档已把地图增量（覆盖块）收进 world.sav，故有基线时可作**真断言**
            Point infoTile = _svValid ? _svTile : ToPoint(_tileMap.WorldToTile(pw, 0));
            int gid = _tileMap.GetTile(TerrainLayerIndex, infoTile.X, infoTile.Y);
            if (hasBaseline)
                Item($"瓦片 ({infoTile.X},{infoTile.Y}) 回到存档时状态", gid == _svGid, $"读={gid} 期望={_svGid}");
            else
                lines.Append($"\n   · 瓦片 ({infoTile.X},{infoTile.Y})：读={gid}（无 F6 基线，仅报告）");

            // 3) 组件实例复用（「骨架复用 + 状态覆盖」语义）
            bool rbReused = _playerRb != null && ReferenceEquals(_playerRb, _playerNode.GetComponent<RigidBody2D>());
            Item("RigidBody2D 复用", rbReused, rbReused ? "骨架实例被复用（未重建）" : "实例不一致");

            // 4) Tilemap 节点仍在场，且覆盖块目录归属本槽位
            string? dir = _tileMap.Chunks?.SaveDirectory;
            bool dirOk = dir != null
                && dir.Replace('\\', '/').Contains($"/Slot{SaveSlot}/", StringComparison.OrdinalIgnoreCase);
            Item("覆盖块目录归属", dirOk, dir ?? "(null)");

            // 5) 相机（无基线时只报告，不比对该会话不可知的值）
            if (_camera != null)
            {
                if (hasBaseline)
                {
                    float dc = Vector2.Distance(_camera.Position, _svCameraPos);
                    Item("相机位置", dc < 1f, $"{_camera.Position.X:F0},{_camera.Position.Y:F0}（Δ{dc:F2}px）");
                }
                else
                {
                    lines.Append($"\n   · 相机位置：{_camera.Position.X:F0},{_camera.Position.Y:F0}（无 F6 基线，仅报告）");
                }
            }

            int loaded = _tileMap.Chunks?.LoadedChunkCount ?? -1;
            lines.Append($"\n   已装载块 {loaded}　脏块 {_tileMap.Chunks?.DirtyChunkCount ?? -1}");

            // 6) 格式版本与迁移/告警汇总（阶段 8：版本迁移管道）
            int metaVer = slot.Metadata?.SaveVersion ?? -1;
            lines.Append($"\n   格式版本：存档 v{metaVer} / 引擎 v{SaveFormat.Version}"
                + (metaVer >= 0 && metaVer < SaveFormat.Version
                    ? "（旧档：已按需迁移，下次 F6 存档即升级落盘）"
                    : ""));
            if (_save is SaveSystem si && si.LastLoadWarnings.Count > 0)
                lines.Append($"\n   加载告警 {si.LastLoadWarnings.Count} 条（首条：{si.LastLoadWarnings[0]}）");

            _wholeStatus = (ok ? "F5 读档校验 PASS" : "F5 读档校验 FAIL") + lines;
            Console.WriteLine("[StressTest] " + _wholeStatus);
        }

        /// <summary>F7 自检第 1 步：在玩家所在瓦片（空气格）写标记 → 传送到 +64000px 远处。</summary>
        private void StartRoundtrip()
        {
            if (_tileMap == null || _playerNode == null) return;
            Vector2 pw = _playerNode.Transform.GetWorldPosition2D();
            var (tx, ty) = _tileMap.WorldToTile(pw, 0);
            _rtTile = new Point(tx, ty);
            _rtOriginal = _tileMap.GetTile(TerrainLayerIndex, tx, ty);

            _tileMap.SetTile(TerrainLayerIndex, tx, ty, MarkerGid);
            _rtReturnPos = pw;
            TeleportPlayer(pw + new Vector2(64000f, 0));   // +4000 瓦片 → 彻底超出卸载半径
            _rtPhase = 1; _rtFrames = 0;
            _rtStatus = "F7 自检中…（远离等待卸载）";
            Console.WriteLine($"[StressTest] F7 自检开始：标记 ({tx},{ty}) 原值 {_rtOriginal} → 传送到远处。");
        }

        /// <summary>
        /// F8 整档往返自检第 1 步：在玩家所在瓦片写标记 → 记录基线（保存玩家位置 / 已装载块数）
        /// → 提交整档 <see cref="SaveSystem.Save"/>（异步，状态机等待完成）。
        /// <para>
        /// 链路：写标记 → Save(0)（覆盖块随 world.sav 自包含）→ 传送远离（卸载）→ Load(0)
        /// → 校验「标记存在 + 玩家位置恢复 + 覆盖块数一致」（见 Update 的 _whPhase 状态机）。
        /// </para>
        /// </summary>
        private void StartWholeRoundtrip()
        {
            if (_tileMap == null || _playerNode == null) return;
            if (_save == null)
            {
                _whStatus = "F8 整档自检失败：存档系统未安装";
                Console.WriteLine("[StressTest] " + _whStatus);
                return;
            }
            if (_save.IsBusy)
            {
                _whStatus = "F8 整档自检失败：上一次保存尚未完成，请稍候";
                Console.WriteLine("[StressTest] " + _whStatus);
                return;
            }

            Vector2 pw = _playerNode.Transform.GetWorldPosition2D();
            var (tx, ty) = _tileMap.WorldToTile(pw, 0);
            _whTile = new Point(tx, ty);
            _whOriginal = _tileMap.GetTile(TerrainLayerIndex, tx, ty);
            _whSavePos = pw;
            _whChunkCountAtSave = _tileMap.Chunks?.LoadedChunkCount ?? -1;

            // 写标记（进脏块）→ 提交整档保存（覆盖块在 Snapshotting 收尾被纳入 world.sav）
            _tileMap.SetTile(TerrainLayerIndex, tx, ty, MarkerGid);
            var meta = new SaveMetadata
            {
                SceneName = Name,
                PlayerName = "StressRunner",
                PlayTime = TimeSpan.FromSeconds(_elapsedSeconds),
                PlayerPosition = pw,
            };
            _save.Save(SaveSlot, meta);
            _whPhase = 1; _whFrames = 0;
            _whStatus = "F8 整档自检中…（已写标记 + 提交 Save，等待保存完成）";
            Console.WriteLine($"[StressTest] F8 整档自检开始：标记 ({tx},{ty}) 原值 {_whOriginal} → 提交 Save({SaveSlot})。" +
                $"基线：块数 {_whChunkCountAtSave}，玩家 {pw.X:F0},{pw.Y:F0}");
        }

        /// <summary>传送玩家（清速度 + 快照相机）。</summary>
        private void TeleportPlayer(Vector2 worldPos)
        {
            if (_playerNode == null || _playerRb == null) return;
            _playerNode.Transform.SetPosition2D(worldPos);
            _playerRb.LinearVelocity = Vector2.Zero;
            if (_camera != null) _camera.Position = worldPos;
        }

        // =====================================================================
        //  退出路径：还原全局相机/清屏色
        // =====================================================================
        public override void Exit(UnloadPolicy policy)
        {
            RestoreGlobals();
            base.Exit(policy);
        }

        protected override void OnExited(object sender, SceneUnloadEventArgs e)
        {
            RestoreGlobals();
            base.OnExited(sender, e);
        }

        private void RestoreGlobals()
        {
            // 清屏色已随场景持有，退出时无需还原（下层场景用自己的颜色）。
            if (_camera != null)
            {
                _camera.Position = _prevCameraPosition;
                _camera.Zoom = _prevCameraZoom;
            }
        }

        // =====================================================================
        //  HUD
        // =====================================================================
        private void BuildHud()
        {
            int sw = Game.Viewport.Bounds.Width;
            int sh = Game.Viewport.Bounds.Height;
            const float panelW = 430f, panelH = 330f;   // 加高：新增存档状态区块

            var hudNode = new Node(SkeletonGuid("StressHud")) { Name = "StressHud" };
            AddNode(hudNode);
            hudNode.Transform.SetPosition2D(new Vector2(-sw * 0.5f + panelW * 0.5f + 16f,
                                                         -sh * 0.5f + panelH * 0.5f + 16f));

            var bg = Sprite.CreateSolid((int)panelW, (int)panelH, new Color(0, 0, 0, 180));
            bg.Layer = RenderLayer.UI;
            bg.Order = 900;
            bg.Anchor = PivotPreset.Center;
            hudNode.AddComponent(bg);

            var font = FontLoader.LoadBuiltinFont(16f);
            font.FontResolutionFactor = 2f;

            _hudText = hudNode.AddComponent<Text>();
            _hudText.Layer = RenderLayer.UI;
            _hudText.Order = 910;
            _hudText.Font = font;
            _hudText.Color = new Color(230, 240, 255);
            _hudText.HorizontalAlignment = TextHorizontalAlignment.Left;
            _hudText.VerticalAlignment = TextVerticalAlignment.Top;
            _hudText.Position = new Vector2(-panelW * 0.5f + 14f, -panelH * 0.5f + 12f);
            _hudText.Effects = new TextEffects { ShadowEnabled = true, ShadowOffset = new Vector2(2f, 2f) };
        }

        private void RefreshHud()
        {
            if (_tileMap?.Chunks == null || _playerNode == null) return;
            Vector2 pw = _playerNode.Transform.GetWorldPosition2D();
            var (tx, ty) = _tileMap.WorldToTile(pw, 0);
            long managedMb = GC.GetTotalMemory(false) / (1024 * 1024);

            _hudText!.Value =
                $"【分块流式压力测试】{WorldW}×{WorldH}×4 层 ≈ {WorldW * (long)WorldH * 4 / 10000}00 万瓦片\n" +
                "------------------------------------------\n" +
                $"FPS {_fps:F0}   托管内存 {managedMb} MB\n" +
                $"已装载块 {_tileMap.Chunks.LoadedChunkCount}   脏块 {_tileMap.Chunks.DirtyChunkCount}   本帧 装/卸 {_tileMap.Chunks.LastFrameLoads}/{_tileMap.Chunks.LastFrameUnloads}\n" +
                $"地形碰撞体（随块增减）{_collisionBodyCount}\n" +
                $"玩家瓦片 ({tx},{ty}) / 范围 0..{WorldW - 1}, 0..{WorldH - 1}\n" +
                $"WASD 移动(Shift 奔跑)  Q/E 缩放  F7 分块流式往返自检  F8 整档往返自检\n" +
                $"画笔: {BrushNames[_selectedGid]}(gid{_selectedGid}) [1-9 切换] 左键放置 右键破坏 已编辑 {_editCount}\n" +
                $"{_saveStatus}\n" +
                $"F6 整体存档　F9 打乱　F5 读档校验　作业 {_saveStateText}\n" +
                $"{_wholeStatus}\n" +
                $"{_rtStatus}\n" +
                $"{_whStatus}\n" +
                $"诊断: 瓦片集 {_tileMap.TilesetCount} | GID3→{_tileMap.FindTilesetForGid(3)?.Data.Name ?? "未命中"}" +
                $" | 剖面 {_tileMap.GetTilesetAt(0)?.Data.TileCollisionProfiles?.Count ?? 0} 条" +
                $" | 渲染器 On={_tileMap.Renderer?.Enabled} Resolver={_tileMap.Renderer?.TextureResolver != null}";
        }

        // =====================================================================
        //  程序化瓦片图集：8×4 格 × 16px，每格纯色 + 1px 伪浮雕描边（无磁盘图片）
        //  GID → localId(gid-1)：1 草 / 2 泥 / 3 石 / 4 平台 / 5,6 坡 / 7 半砖 / 8 梯形 /
        //  9 三角 / 12 背景条纹 / 20-23 装饰 / 30 事件
        // =====================================================================
        private Texture2D BuildAtlasTexture()
        {
            const int cols = 8, rows = 4, cell = 16;
            var gd = Game.GraphicsDevice;
            var tex = new Texture2D(gd, cols * cell, rows * cell);
            var pixels = new Color[cols * cell * rows * cell];

            static Color BaseColor(int localId) => localId switch
            {
                0 => new Color(62, 137, 72),     // 草地
                1 => new Color(134, 96, 67),     // 泥土
                2 => new Color(128, 128, 132),   // 石头
                3 => new Color(80, 200, 220),    // 单边平台（青）
                4 => new Color(230, 150, 60),    // 45° 坡→（橙）
                5 => new Color(200, 110, 40),    // 45° 坡←（深橙）
                6 => new Color(110, 130, 160),   // 半砖（灰蓝）
                7 => new Color(180, 100, 230),   // 梯形（紫）
                8 => new Color(230, 100, 160),   // 三角单边（粉）
                11 => new Color(44, 62, 92),     // 背景条纹
                19 => new Color(218, 165, 32),   // 装饰·金
                20 => new Color(142, 68, 173),   // 装饰·紫
                21 => new Color(26, 188, 156),   // 装饰·青
                22 => new Color(192, 57, 43),    // 装饰·红
                29 => new Color(230, 126, 34),   // 事件区
                _ => new Color(90, 105, 90),     // 其余中性
            };

            for (int y = 0; y < rows * cell; y++)
            {
                int cy = y / cell, inY = y % cell;
                for (int x = 0; x < cols * cell; x++)
                {
                    int cx = x / cell, inX = x % cell;
                    Color c = BaseColor(cy * cols + cx);
                    if (inX == 0 || inY == 0) c *= 1.25f;          // 左/上提亮
                    else if (inX == cell - 1 || inY == cell - 1) c *= 0.7f;   // 右/下压暗
                    pixels[y * (cols * cell) + x] = c;
                }
            }
            tex.SetData(pixels);
            return tex;
        }

        // =====================================================================
        //  程序化世界生成 → v6 分块文件（借助 TileMap + SetmxChunkWriter，格式零重复）
        // =====================================================================
        private void WriteWorldFile(string path)
        {
            var bg = new int[WorldW * WorldH];
            var terrain = new int[WorldW * WorldH];
            var deco = new int[WorldW * WorldH];
            var events = new int[WorldW * WorldH];

            for (int y = 0; y < WorldH; y++)
            {
                bool stripe = (y % 16) < 3;
                int rowBase = y * WorldW;
                int groundTop = WorldH - 120;            // 地形最高行下界（用于快速跳过空气区）
                for (int x = 0; x < WorldW; x++)
                {
                    int i = rowBase + x;
                    if (stripe) bg[i] = 12;

                    if (y >= groundTop)
                    {
                        int h = TerrainHeight(x);
                        int depth = y - (WorldH - h);
                        if (depth >= 0) terrain[i] = depth == 0 ? 1 : (depth <= 8 ? 2 : 3);
                    }

                    if (Hash2D(x, y) % 1000 < 8) deco[i] = 20 + Hash2D(x + 31, y + 7919) % 4;

                    if (x % 128 == 32 && y % 128 == 32) events[i] = 30;
                }
            }

            // —— 形状测试区：出生点（x=100）东侧，半砖台阶→45°坡→单边平台桥→梯形台座→自定义单边三角 ——
            BuildShapeTestArea(terrain, baseX: 100);

            var genData = new TileMapData
            {
                Width = WorldW, Height = WorldH, TileWidth = TileW, TileHeight = TileH,
            };
            genData.Layers.Add(new TileLayerData { Name = "BgStripes", Width = WorldW, Height = WorldH, Data = bg,      Mask = TileLayerMask.Render });
            genData.Layers.Add(new TileLayerData { Name = "Terrain",   Width = WorldW, Height = WorldH, Data = terrain, Mask = TileLayerMask.Render | TileLayerMask.Collision | TileLayerMask.Shadow });
            genData.Layers.Add(new TileLayerData { Name = "Deco",      Width = WorldW, Height = WorldH, Data = deco,    Mask = TileLayerMask.Render });
            genData.Layers.Add(new TileLayerData { Name = "Events",    Width = WorldW, Height = WorldH, Data = events,  Mask = TileLayerMask.Event });

            // 生成用 TileMap：分块切片（GID 均 < 65535，Validate 策略即可）→ 写 v6（块级 RLE）→ 丢弃
            var genMap = new TileMap();
            genMap.Chunking = new TileChunkingOptions { Enabled = true, ChunkSize = 64 };
            genMap.SetData(genData);
            SetmxChunkWriter.Write(genMap, path, useRle: true);
        }

        /// <summary>地形高度（瓦片行数，30..120）：三组正弦叠加，确定性无随机。</summary>
        private static int TerrainHeight(int x) =>
            Math.Clamp((int)(60 + 25 * Math.Sin(x * 0.013)
                                + 12 * Math.Sin(x * 0.037 + 1.7)
                                + 6 * Math.Sin(x * 0.11 + 4.2)), 30, 120);

        // =====================================================================
        //  形状测试区（出生点东侧 x∈[100,135]）：覆盖全部碰撞剖面形状。
        //  GID：4 单边平台 / 5 45°坡→ / 7 半砖 / 8 自定义梯形 / 9 自定义三角单边
        // =====================================================================
        private static void BuildShapeTestArea(int[] terrain, int baseX)
        {
            int groundY = WorldH - TerrainHeight(baseX);   // 出生点地表草瓦片行

            // ① 半砖台阶（GID7）：3 级递升，下方石柱垫高
            for (int i = 0; i < 3; i++)
            {
                int x = baseX + 4 + i;
                terrain[(groundY - 1 - i) * WorldW + x] = 7;
                for (int yy = groundY - i; yy < groundY; yy++)
                    terrain[yy * WorldW + x] = 3;
            }

            // ② 45° 右上斜坡（GID5）对角上升 + 下方石柱，坡顶接平顶石台
            for (int i = 0; i < 4; i++)
            {
                int x = baseX + 10 + i;
                int y = groundY - 1 - i;
                terrain[y * WorldW + x] = 5;
                for (int yy = y + 1; yy < groundY; yy++)
                    terrain[yy * WorldW + x] = 3;
            }
            for (int x = baseX + 14; x <= baseX + 16; x++)
                terrain[(groundY - 5) * WorldW + x] = 3;

            // ③ 单边平台桥（GID4）：地表上方 8 格悬空 5 块（从下方跳穿、上方站立）
            int platY = groundY - 8;
            for (int x = baseX + 20; x <= baseX + 24; x++)
                terrain[platY * WorldW + x] = 4;

            // ④ 自定义梯形台座（GID8）2×2：中间有 V 形缝，实测卡缝/滑落与摩擦覆盖(0.6)
            int tx = baseX + 28, ty = groundY - 1;
            terrain[ty * WorldW + tx] = 8;           terrain[ty * WorldW + tx + 1] = 8;
            terrain[(ty - 1) * WorldW + tx] = 8;     terrain[(ty - 1) * WorldW + tx + 1] = 8;

            // ⑤ 自定义单边三角（GID9）：石垫块上方悬空，跳穿后站斜面
            terrain[(groundY - 2) * WorldW + baseX + 32] = 3;
            terrain[(groundY - 3) * WorldW + baseX + 32] = 9;
        }

        /// <summary>确定性整数哈希（装饰点分布用，避免 Random 状态）。</summary>
        private static int Hash2D(int x, int y)
        {
            int h = x * 73856093 ^ y * 19349663;
            h ^= h >> 13;
            h *= 1274126177;
            h ^= h >> 16;
            return h < 0 ? -h : h;
        }
    }
}
