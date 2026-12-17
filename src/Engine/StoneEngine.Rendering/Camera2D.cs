using Microsoft.Xna.Framework;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Utils;

namespace StoneEngine.Rendering
{
    [UniqueComponent]
    public class Camera2D : Component, IUpdatableSettings, IUpdatableDriver, ICamera2D
    {
        Matrix _viewMatrix = Matrix.Identity;
        Matrix _projectionMatrix = Matrix.Identity;
        Matrix _inverseMatrix = Matrix.Identity;
        private bool _dirty = true;

        // 设计空间→窗口 的呈现变换（由 RenderManager 每帧按信箱子视口设置）：
        // window = design * (ScaleX, ScaleY) + (OffsetX, OffsetY)。
        // 引擎相机坐标系固定为虚拟分辨率（设计空间），窗口缩放只改变最后的 blit 缩放；
        // 此变换用于把窗口鼠标坐标逆推回设计空间，保证 ScreenToWorld(鼠标) 正确。
        private float _presentScaleX = 1f;
        private float _presentScaleY = 1f;
        private float _presentOffsetX = 0f;
        private float _presentOffsetY = 0f;

        /// <summary>相对挂载节点的位置偏移（对外 <see cref="Position"/> 属性是世界语义 = 节点世界 + 本偏移；未挂载节点时即世界位置）。</summary>
        private Vector2 _position = new Vector2(0, 0);
        private Vector2 _origin = new Vector2(0, 0);
        private float _rotation;
        private float _zoom;
        private float _minimumZoom = 0.01f;

        private float _targetZoom = 1.0f;
        private float _zoomDuration = 0f;
        private float _zoomElapsed = 0f;
        private bool _isZooming = false;

        private Vector2 _targetPosition;
        private float _moveDuration;
        private float _moveElapsed;
        private bool _isMoving = false;
        private int _updateOrder = 999;

        public event EventHandler<EventArgs> UpdateOrderChanged;

        /// <summary>
        /// 相机视点的世界位置（视点中心对应的世界坐标；<see cref="ICamera2D"/> 契约保持世界语义）。
        /// <para>
        /// ★ 相机<b>跟随挂载节点的 Transform 平移</b>（2026-09-29 修复：原先 Position 是孤立字段，
        /// 移动节点相机纹丝不动——与 Sprite/Text 等渲染组件「节点世界 + 本地偏移」的语义不一致）。
        /// 内部实现：有效世界位置 = 节点世界位置 + <see cref="_position"/>（本地偏移）；
        /// 本属性对外始终读写<b>世界值</b>（getter 合成、setter 反解），因此：
        /// 运行时 <c>LookAt/Move/跟随脚本</c> 按
        /// 世界坐标控制的行为不变。<b>旋转与缩放不跟随节点</b>（取景旋转/变焦是相机自身语义，
        /// 节点缩放改变取景范围会造成意外变焦）。
        /// <para>★ <b>不进场景文档</b>：世界值是「节点位置 + 偏移」的合成量，随节点位置变化——
        /// 场景持久化的是 <see cref="Offset"/>（偏移，与回填顺序无关）。旧档的世界值 Position 键
        /// 由 <c>SceneBuilder.MigrateLegacyCameraPosition</c> 精确迁移。</para>
        /// </para>
        /// </summary>
        public Vector2 Position
        {
            get => NodeWorld + _position;
            set
            {
                _position = value - NodeWorld;   // 世界语义 → 反解为本地偏移
                _dirty = true;
                if (_isMoving)
                {
                    _isMoving = false;
                }
            }
        }

        /// <summary>
        /// 相机相对挂载节点的位置偏移（<b>场景持久化属性</b>）。
        /// <para>
        /// ★ 文档只存偏移：定位真相 = 节点 Transform（跟随语义），偏移的回填与
        /// 「Transform 先于组件」的构建顺序无关（世界值 setter 是时序敏感的反解，曾致
        /// Play 后相机跑回 (0,0)）。旧档的世界值 Position 键由 SceneBuilder 迁移：
        /// Offset = Position(世界) − 文档节点位置。
        /// </para>
        /// </summary>
        [SceneProperty(Category = "Camera", Label = "偏移")]
        public Vector2 Offset
        {
            get => _position;
            set
            {
                _position = value;
                _dirty = true;
            }
        }

        /// <summary>挂载节点的世界位置（相机随节点 Transform 平移）。未挂载时为原点——独立使用的相机（如编辑器自由相机）行为与旧版一致。</summary>
        private Vector2 NodeWorld => MountNode?.Transform.GetWorldPosition2D() ?? Vector2.Zero;

        /// <summary>
        /// 像素对齐：把视图平移项取整到整数屏幕像素后反解等效相机位置（仅 Rotation≈0 时生效）。
        /// <para>
        /// 消除点采样（<c>SamplerState.PointClamp</c>）下相机亚像素移动导致的瓦片纹理
        /// 游移/抖动（shimmering）：相机 Position 浮点值进视图矩阵后，每个瓦片的采样
        /// 位置随小数偏移在相邻像素间跳动。像素风 / 瓦片地图类游戏建议开启；
        /// 默认关闭以保持既有场景的渲染行为完全不变。
        /// </para>
        /// <para>
        /// 实现于 <see cref="RebuildMatrices"/>：对 <c>zoom×origin − position</c>（视图平移项）
        /// 取整，视图矩阵与逆矩阵同源构建，ScreenToWorld/WorldToScreen 等换算自动保持互逆一致。
        /// </para>
        /// </summary>
        [SceneProperty(Category = "Camera", Label = "像素对齐")]
        public bool PixelSnap { get; set; } = false;

        /// <summary>
        /// 平滑插值总开关：控制 <see cref="LookAt"/> 与 <see cref="ZoomTo"/>
        /// （含 <see cref="ZoomIn"/> / <see cref="ZoomOut"/>）的内部缓动。
        /// <para>
        /// 默认 <c>true</c> 保持既有平滑行为；设为 <c>false</c> 时这些方法立即直达目标
        /// （LookAt 直接落位、ZoomTo 直接设定缩放值），配合 <see cref="PixelSnap"/>
        /// 可实现完全像素级稳定的相机控制（手动控制/像素风游戏）。
        /// 注意：<see cref="Move"/> 本身就是即时位移（无插值），不受此项影响。
        /// </para>
        /// </summary>
        [SceneProperty(Category = "Camera", Label = "平滑插值")]
        public bool SmoothMotion { get; set; } = true;

        public Vector2 Origin
        {
            get => _origin;
            set
            {
                _origin = value;
                _dirty = true;
            }
        }

        /// <summary>
        /// 屏幕中心像素对应的世界坐标。
        /// <para>
        /// 按 <see cref="RebuildMatrices"/> 构建的 ViewMatrix / inverseMatrix 推导
        /// （T(-origin) * S^-1 * R^-1 * T(Position)），屏幕中心 = (Bounds.Width/2, Bounds.Height/2)
        /// 对应的世界坐标正是 Position 本身。</para>
        /// <para>
        /// <b>历史遗留说明</b>：旧实现曾错误地写为
        /// <c>Position + Bounds/2</c>，导致"让玩家居中"时相机还要额外减半个屏幕、
        /// 任何依赖此属性做相机跟随都会出现玩家跑到屏幕右下边缘的偏移。
        /// 2026-08 已按 ViewMatrix 实际公式修正。</para>
        /// </summary>
        public Vector2 Center
        {
            get { return Position; }
        }

        [SceneProperty(Category = "Camera", Label = "缩放", Step = 0.1, Min = 0.1f, Max = 32f)]
        public float Zoom
        {
            get => _zoom;
            set
            {
                _zoom = MathHelper.Clamp(value, MinimumZoom, MaximumZoom);
                _dirty = true;
                if (_isZooming)
                {
                    _isMoving = false;
                }
            }
        }

        [SceneProperty(Category = "Camera", Label = "旋转（弧度制）", Step = MathUtil.DegToRad * 1f)]
        public float Rotation
        {
            get => _rotation;
            set { _rotation = value; _dirty = true; }
        }

        /// <summary>
        /// 相机坐标系当前尺寸：正常情况下 = 设计分辨率（<see cref="DesignBounds"/>）；
        /// 编辑器编辑视口设置 <see cref="EngineGame.CameraBoundsOverride"/> 时 = 视口 RT 像素空间
        /// （1 世界单位 = 1 像素 @zoom1，自由比例铺满视口；不改 <see cref="DesignBounds"/> 的运行时取景口径）。
        /// </summary>
        public Rectangle Bounds
        {
            get
            {
                var game = MountNode?.OwnerScene?.Game ?? EngineGame.Instance;
                if (game?.CameraBoundsOverride is Size2 ov && ov.Width > 0 && ov.Height > 0)
                    return new Rectangle(Point.Zero, new Point(ov.Width, ov.Height));
                return DesignBounds;
            }
        }

        /// <summary>
        /// 设计空间坐标系尺寸（恒 = 虚拟分辨率；无宿主时按窗口/1600×900 兜底）。
        /// 运行时取景框、相机 Gizmo 与"设计分辨率"口径都以它为准（不受编辑器自由比例视口覆盖影响）。
        /// </summary>
        public Rectangle DesignBounds
        {
            get
            {
                // 以虚拟分辨率（设计分辨率）作为相机坐标系尺寸：世界始终按固定设计分辨率渲染，
                // 窗口缩放的“适配”由 RenderManager 把设计分辨率 RT 缩放进窗口完成（而非相机坐标系随窗口变）。
                // 这样世界内容（物体大小）随窗口比例统一缩放，是“真正意义上的适配窗口缩放”。
                // 相机坐标系尺寸恒定 = 设计分辨率，与 SpriteBatch 投影 / 视锥剔除（均基于 RT 视口=VR）天然一致，
                // 不会因窗口尺寸/RT 重建而错配（此前相机 Bounds 跟随 BackBuffer 导致坐标错配、世界偏移或消失）。
                // ★ MountNode 可能为 null（未挂载的相机：自检/独立使用的取景计算），必须空安全。
                var game = MountNode?.OwnerScene?.Game;
                if (game != null)
                {
                    var vr = game.VirtualResolution;
                    // ★ 0 尺寸会让视图矩阵的中心平移变成 0 ⇒ 世界内容被画到视口左上角（与网格/gizmo 整体错位）。
                    //   虚拟分辨率在编辑器里跟随视口 RT，初始化/切换布局的瞬间可能短暂为 0，这里逐级兜底。
                    if (vr.Width > 0 && vr.Height > 0)
                        return new Rectangle(Point.Zero, new Point(vr.Width, vr.Height));
                }
                // ★ 无宿主兜底（ConsoleVerify / 独立计算的取景）：EngineGame.Graphics 在进程内没有
                //   EngineGame 时是 null，直接解引用会 NRE —— 本属性的注释承诺了空安全，这里必须兑现。
                EngineGame? host = EngineGame.Instance;
                var graphics = host != null ? EngineGame.Graphics : null;
                if (graphics != null)
                {
                    int backW = graphics.PreferredBackBufferWidth;
                    int backH = graphics.PreferredBackBufferHeight;
                    if (backW > 0 && backH > 0)
                        return new Rectangle(Point.Zero, new Point(backW, backH));
                }
                return new Rectangle(Point.Zero, new Point(1600, 900));
            }
        }

        /// <summary>
        /// 运行时设计取景框在<b>当前相机坐标系</b>中的矩形（设计分辨率尺寸、以当前视口中心居中）。
        /// 无覆盖时恒等于 (0,0,设计宽,设计高)；编辑器自由比例视口下用于 CameraGizmo 仍画出运行时 1280×720 取景框。
        /// </summary>
        public Rectangle GetDesignFrameBounds()
        {
            var b = Bounds;
            var game = MountNode?.OwnerScene?.Game ?? EngineGame.Instance;
            if (game != null)
            {
                var vr = game.VirtualResolution;
                if (vr.Width > 0 && vr.Height > 0)
                {
                    if (b.Width == vr.Width && b.Height == vr.Height)
                        return new Rectangle(Point.Zero, new Point(vr.Width, vr.Height));
                    return new Rectangle(b.Width / 2 - vr.Width / 2, b.Height / 2 - vr.Height / 2, vr.Width, vr.Height);
                }
            }
            return b;
        }

        public float MaximumZoom { get; set; } = 32f;

        public float MinimumZoom
        {
            get { return _minimumZoom; }
            set
            {
                if (value >= 0)
                {
                    _minimumZoom = value;
                }
                else
                {
                    throw new ArgumentOutOfRangeException(nameof(value), "The minimum zoom of the camera should be at least 0.");
                }
            }
        }

        [SceneProperty(Category = "Camera", Label = "优先级")]
        public int Priority { get; set; }

        // ============ 阶段 3：相机栈 + 层遮罩 ============

        /// <summary>层遮罩：按位与 RenderLayer.MaskBit 决定本相机绘制哪些层（全部位默认开启）。</summary>
        [SceneProperty(Category = "Camera 栈", Label = "层遮罩")]
        public ulong CullingMask { get; set; } = ulong.MaxValue;

        /// <summary>是否参与相机栈：勾选后由 RenderManager 逐台渲染；默认 false 保持单相机行为。</summary>
        [SceneProperty(Category = "Camera 栈", Label = "参与相机栈")]
        public bool ParticipatesInStack { get; set; }

        /// <summary>多相机叠加方式（Override=覆盖 / Additive=加法）。</summary>
        [SceneProperty(Category = "Camera 栈", Label = "叠加方式")]
        public CameraStackBlendMode StackBlend { get; set; } = CameraStackBlendMode.Override;

        /// <summary>
        /// 主相机标签值（引擎主相机选举的唯一判据，见 <c>SceneManager.RegisterCamera</c> /
        /// <c>Scene.GetMainCamera</c> / <c>SceneManager.FindHighestPriorityMainCamera</c>）。
        /// </summary>
        public const string MainCameraTag = "MainCamera";

        /// <summary>
        /// <b>是否主相机</b>：直接把 <see cref="Tag"/> 写成 <see cref="MainCameraTag"/>（或清空）。
        /// <para>
        /// 为什么要有这个属性：引擎的主相机选举只认 <c>Tag == "MainCamera"</c>，
        /// 而在此之前**只有名字叫 <c>MainCameraNode</c> 的节点**会被场景构建器打上这个 Tag
        /// （<c>SceneBuilder</c>）—— 于是"把 Camera2D 挂到玩家节点上"这种最常见的做法
        /// 在 Play 里<b>永远选不上主相机</b>（编辑器用独立的自由相机，所以编辑期看不出问题）。
        /// </para>
        /// <para>
        /// 与 <see cref="StoneEngine.Component.UserTag"/> 无关（那是用户备注）。多个主相机按
        /// <see cref="Priority"/> 抢占；场景文档里一旦有节点声明了主相机，宿主场景就<b>不再</b>自动创建默认主相机
        /// （否则同一个场景里会同时存在两个 Priority=999 的主相机，选举结果取决于遍历顺序）。
        /// </para>
        /// </summary>
        [SceneProperty(Category = "Camera", Label = "主相机", Order = -10)]
        public bool IsMainCamera
        {
            get => Tag is string s && s == MainCameraTag;
            // 关掉时写空串而不是 null：SceneManager.RegisterCamera / Scene.GetMainCamera 会直接读
            // cam.Tag.Equals(...)，null 会 NRE（引擎里已有这条教训）。
            set => Tag = value ? MainCameraTag : string.Empty;
        }

        public int UpdateOrder
        {
            get { return _updateOrder; }
            set
            {
                _updateOrder = value;
                OnUpdateOrderChanged(this, EventArgs.Empty);
            }
        }

        public Camera2D() : base()
        {
            Zoom = 1.0f;
        }

        void IUpdatableDriver.Update(GameTime gameTime)
        {
            float deltaTime = (float)gameTime.ElapsedGameTime.TotalSeconds;
            if (_isZooming)
            {
                _zoomElapsed += deltaTime;
                float t = MathHelper.Clamp(_zoomElapsed / _zoomDuration, 0.0f, 1.0f);
                _zoom = MathHelper.Lerp(_zoom, _targetZoom, t);
                _dirty = true;
                if (t >= 1.0f)
                {
                    _isZooming = false;
                    _dirty = false;
                }

            }
            if (_isMoving)
            {
                _moveElapsed += deltaTime;
                float t = MathHelper.Clamp(_moveElapsed / _moveDuration, 0.0f, 1.0f);
                _position = Vector2.Lerp(_position, _targetPosition, t);
                _dirty = true;
                if (t >= 1.0f)
                {
                    _isMoving = false;
                    _dirty = false;
                }

            }
            RebuildMatrices();
        }

        private void RebuildMatrices()
        {
            // ★ 不可加 "if (!_dirty) return"：RebuildMatricesIfNeeded 检测到【节点 Transform 平移】时
            //   会在 _dirty=false 的情况下调进来（脏检查由 IfNeeded 的 nodeWorld 缓存比对承担），
            //   这里再拦一道会导致"检测到变化却空转返回、缓存又已更新"——矩阵永远停在旧位置
            //   （相机跟随节点 Transform 的首次验证就被它坑了，取景框纹丝不动）。

            // 平移原点 = 视口中心 + 用户 Origin 偏移：视口尺寸随窗口变化时相机自动保持居中，
            // 避免窗口缩放后画面偏移（Origin 解释为相对视口中心的偏移，默认 (0,0) 即居中）。
            var center = new Vector3(Bounds.Width / 2, Bounds.Height / 2, 0.0f);
            var origin = new Vector3(center.X + Origin.X, center.Y + Origin.Y, 0.0f);

            // 像素对齐（PixelSnap 且 Rotation≈0）：视图平移项 T = zoom×origin − position
            // 取整到整数屏幕像素，再反解等效相机位置 pos' = zoom×origin − round(T)。
            // zoom=1 且 origin 为整数时等价于 round(Position)。
            float px = Position.X, py = Position.Y;
            if (PixelSnap && MathF.Abs(Rotation) < 1e-4f)
            {
                px = Zoom * origin.X - MathF.Round(Zoom * origin.X - Position.X);
                py = Zoom * origin.Y - MathF.Round(Zoom * origin.Y - Position.Y);
            }
            var pos3 = new Vector3(-px, -py, 0.0f);

            //进行变换
            _viewMatrix = Matrix.CreateTranslation(pos3) * Matrix.CreateRotationZ(Rotation) *  Matrix.CreateScale(Zoom, Zoom, 1.0f) * Matrix.CreateTranslation(origin);

            // 正交投影
            _projectionMatrix = Matrix.CreateOrthographicOffCenter(0, Bounds.Width, Bounds.Height, 0, 0, -1);

            Matrix.Invert(ref _viewMatrix, out _inverseMatrix);
            _dirty = false;
        }

        public void ZoomTo(float targetZoom)
        {
            _targetZoom = MathHelper.Clamp(targetZoom, MinimumZoom, MaximumZoom);
            if (!SmoothMotion)
            {
                _isZooming = false;
                Zoom = _targetZoom;   // 立即直达（Zoom setter 置 _dirty 并应用夹取）
                return;
            }
            _zoomDuration = 1.0f;
            _zoomElapsed = 0f;
            _isZooming = true;
        }

        public void ZoomIn(float targetZoom)
        {
            ZoomTo(_zoom + targetZoom);
        }

        public void ZoomOut(float targetZoom)
        {
            ZoomTo(_zoom - targetZoom);
        }

        public void LookAt(Vector2 targetPosition)
        {
            if (!SmoothMotion)
            {
                Position = targetPosition;   // 立即落位（Position setter 置 _dirty 并清 _isMoving）
                return;
            }
            _targetPosition = targetPosition - NodeWorld;   // 插值作用于本地偏移（Update 对 _position 做 Lerp）；终点世界位置不受节点平移影响
            _moveDuration = 1.0f;
            _moveElapsed = 0.0f;
            _isMoving = true;
        }

        public void Move(Vector2 direction)
        {
            Position += Vector2.Transform(direction, Matrix.CreateRotationZ(-Rotation));
        }

        public void Reset()
        {
            _isZooming = false;
            _isMoving = false;
            Zoom = 1.0f;
            MaximumZoom = float.PositiveInfinity;
            MinimumZoom = 0.0f;
        }

        /// <summary>
        /// <b>设计空间 → 世界</b>（只经相机视图矩阵逆变换，<b>不含</b>呈现变换）。
        /// <para>
        /// ★ 与 <see cref="ScreenToWorld(Vector2)"/> 的区别是关键：后者收的是<b>窗口像素</b>，
        /// 会先除以呈现缩放；而 <see cref="Bounds"/> 给出的矩形本身就是<b>设计空间</b>坐标。
        /// 想要"这台相机在运行时会拍到的世界区域"，必须把 Bounds 喂给本方法 ——
        /// 喂给 <see cref="ScreenToWorld(Vector2)"/> 会被呈现变换二次缩放
        /// （实测编辑器里 1280×720 的取景框被算成 1138×633，取景框整体偏移且偏小）。
        /// </para>
        /// </summary>
        public Vector2 DesignToWorld(Vector2 design)
        {
            RebuildMatricesIfNeeded();
            return Vector2.Transform(design, _inverseMatrix);
        }

        /// <summary>世界 → 设计空间（相机视图矩阵，不含呈现变换）。</summary>
        public Vector2 WorldToDesign(Vector2 world)
        {
            RebuildMatricesIfNeeded();
            return Vector2.Transform(world, _viewMatrix);
        }

        /// <summary>
        /// 窗口屏幕坐标（像素）→ 世界坐标：先按呈现变换逆推回设计空间，再经相机逆矩阵转世界。
        /// 与 <see cref="WorldToScreen(Vector2)"/> 互为逆变换。直接喂鼠标窗口像素即可正确拾取，
        /// 配合"虚拟分辨率适配窗口缩放"使用（窗口尺寸 ≠ 虚拟分辨率时依然准确）。
        /// </summary>
        /// <param name="screen">窗口像素坐标。</param>
        /// <returns>对应世界坐标。</returns>
        public Vector2 ScreenToWorld(Vector2 screen)
        {
            RebuildMatricesIfNeeded();
            float dx = (screen.X - _presentOffsetX) / _presentScaleX;
            float dy = (screen.Y - _presentOffsetY) / _presentScaleY;
            return Vector2.Transform(new Vector2(dx, dy), _inverseMatrix);
        }

        /// <summary>
        /// 世界坐标 → 窗口屏幕坐标（像素）：先经相机矩阵转设计空间，再经呈现变换缩放到窗口。
        /// 与 <see cref="ScreenToWorld(Vector2)"/> 互为逆变换，用于把世界几何绘制到窗口屏幕
        /// （如调试 HUD、拾取框、中心线）。
        /// </summary>
        /// <param name="world">世界坐标。</param>
        /// <returns>窗口像素坐标。</returns>
        public Vector2 WorldToScreen(Vector2 world)
        {
            RebuildMatricesIfNeeded();
            Vector2 design = Vector2.Transform(world, _viewMatrix);
            return new Vector2(
                design.X * _presentScaleX + _presentOffsetX,
                design.Y * _presentScaleY + _presentOffsetY);
        }

        /// <summary>窗口屏幕坐标（分量）转换为世界坐标。语义同 <see cref="ScreenToWorld(Vector2)"/>。</summary>
        public Vector2 ScreenToWorld(float screenX, float screenY) => ScreenToWorld(new Vector2(screenX, screenY));

        /// <summary>世界坐标（分量）转换为窗口屏幕坐标。语义同 <see cref="WorldToScreen(Vector2)"/>。</summary>
        public Vector2 WorldToScreen(float worldX, float worldY) => WorldToScreen(new Vector2(worldX, worldY));

        /// <summary>设置设计空间→窗口的呈现变换（信箱缩放 + 居中偏移），由 <see cref="RenderManager"/> 每帧按 <c>CalculateViewport</c> 结果写入。</summary>
        /// <param name="scaleX">design→window 的 X 缩放（= 信箱子视口宽 / 虚拟分辨率宽）。</param>
        /// <param name="scaleY">design→window 的 Y 缩放。</param>
        /// <param name="offsetX">design 原点(0,0) 在窗口中的 X 偏移（信箱子视口左边界）。</param>
        /// <param name="offsetY">design 原点在窗口中的 Y 偏移（信箱子视口上边界）。</param>
        public void SetPresentTransform(float scaleX, float scaleY, float offsetX, float offsetY)
        {
            _presentScaleX = scaleX > 0f ? scaleX : 1f;
            _presentScaleY = scaleY > 0f ? scaleY : 1f;
            _presentOffsetX = offsetX;
            _presentOffsetY = offsetY;
        }

        /// <summary>
        /// 获取游戏画面在窗口工作区中的实际矩形（present rect）。
        /// 设计分辨率经信箱/拉伸后映射到窗口的像素范围，等于
        /// <c>(OffsetX, OffsetY, Bounds.Width * ScaleX, Bounds.Height * ScaleY)</c>。
        /// </summary>
        /// <returns>窗口像素矩形。</returns>
        public Rectangle PresentBounds
        {
            get
            {
                return new Rectangle(
                (int)_presentOffsetX,
                (int)_presentOffsetY,
                (int)(Bounds.Width * _presentScaleX),
                (int)(Bounds.Height * _presentScaleY));
            }
        }

        public Matrix GetViewMatrix()
        {
            RebuildMatricesIfNeeded();
            return _viewMatrix;
        }

        /// <summary>
        /// 世界→窗口组合矩阵：先经相机视图矩阵（世界→设计空间），再经呈现变换（设计空间→窗口，信箱缩放 + 居中偏移）。
        /// 供 <see cref="DebugDraw.World(SpriteBatch, ICamera2D, BlendState?, SpriteSortMode)"/> 等"在
        /// <c>RenderManager.Rendered</c> 之后绘制于后备缓冲"的调试叠加层使用——因彼时批已结束于窗口像素空间，
        /// 仅应用 <see cref="GetViewMatrix()"/>（世界→设计）会让世界几何落在后备缓冲左上角、与 blit 进 presentRect
        /// 的场景画面错位（窗口 ≠ 虚拟分辨率时尤为明显）。叠加上呈现变换后世界坐标即可正确落到窗口画面之上。
        /// </summary>
        /// <summary>
        /// present 缩放（呈现目标尺寸 / 设计分辨率）。视口化后呈现目标是编辑器视口 RT，
        /// 该值常不等于 1 —— 一切"屏幕像素↔世界"换算都必须把它算进去。
        /// </summary>
        public float PresentScaleX => _presentScaleX;

        /// <inheritdoc cref="PresentScaleX"/>
        public float PresentScaleY => _presentScaleY;

        /// <summary>
        /// 世界 → 呈现目标像素的<b>等效缩放</b> = <c>zoom × presentScale</c>。
        /// <para>注意：编辑器里若只除以 <see cref="Zoom"/> 就漏了这一层（Gizmo 尺寸会差 presentScale 倍）。</para>
        /// </summary>
        public float ScreenScale
        {
            get
            {
                float s = Math.Abs(_zoom * _presentScaleX);
                return s < 0.0001f ? 0.0001f : s;
            }
        }

        /// <summary>
        /// 屏幕像素长度 → 世界长度（= <c>pixels / ScreenScale</c>）。
        /// <para>★ 编辑器所有"固定屏幕尺寸"的几何（Gizmo 轴线/手柄/旋转环、碰撞体手柄、
        /// 选中框线宽、拖拽增量、拾取容差）都必须用本方法，不能用 <c>/Zoom</c>。</para>
        /// </summary>
        public float ScreenLengthToWorld(float screenPixels) => screenPixels / ScreenScale;

        /// <summary>世界长度 → 屏幕像素长度（= <c>worldLength × ScreenScale</c>）。</summary>
        public float WorldLengthToScreen(float worldLength) => worldLength * ScreenScale;

        public Matrix GetViewToScreenMatrix()
        {
            RebuildMatricesIfNeeded();
            // MonoGame 行向量约定：Vector2.Transform(v, M) = v * M，矩阵连乘 A*B*C 按「左→右」依次作用（C 最后）。
            // 因此世界→窗口的正确顺序是：先视图矩阵（世界→设计空间），再缩放（设计→按信箱比例缩放的设计空间），
            // 最后平移（加上信箱居中偏移→窗口像素空间）。
            return _viewMatrix
                * Matrix.CreateScale(_presentScaleX, _presentScaleY, 1f)
                * Matrix.CreateTranslation(_presentOffsetX, _presentOffsetY, 0f);
        }

        public Matrix GetInverseMatrix()
        {
            RebuildMatricesIfNeeded();
            return _inverseMatrix;
        }

        public Matrix GetProjectionMatrix()
        {
            RebuildMatricesIfNeeded();
            return _projectionMatrix;
        }

        public Matrix GetViewProjectionMatrix()
        {
            RebuildMatricesIfNeeded();
            return _viewMatrix * _projectionMatrix;
        }

        /// <summary>节点世界位置缓存：节点移动不会置 <see cref="_dirty"/>（那只在 Position/Zoom/Rotation setter 发生），靠此处检测触发矩阵重建。</summary>
        private Vector2 _lastNodeWorld;

        /// <summary>上次重建矩阵时的视口尺寸（<see cref="Bounds"/>）：尺寸变了必须重算中心平移。</summary>
        private Microsoft.Xna.Framework.Point _lastBoundsSize;

        /// <summary>供外部代码读取矩阵前确保最新（避免手动 Update 没到、脏标记挂着读到过时矩阵）。
        /// ★ 除 <see cref="_dirty"/> 外还检测<b>节点世界位置变化</b>——相机跟随节点 Transform 后，
        /// 节点平移必须触发重建，否则 ScreenToWorld/GetViewMatrix 仍用旧矩阵（可视化与取景脱节）。</summary>
        /// <summary>
        /// 按需重建矩阵：脏标记 / 节点世界变换 / <b>视口尺寸</b>任一变化都要重算。
        /// <para>
        /// ★ 第三项是新加的：<see cref="Bounds"/>（= 虚拟分辨率/视口尺寸）决定视图矩阵里的<b>中心平移</b>
        /// （<c>T(-pos)·R·S(zoom)·T(bounds/2)</c>）。只靠 <c>_dirty</c> 时，编辑器把视口从 A 尺寸改成 B 尺寸
        /// （停靠/拉伸/切布局）<b>不会</b>让矩阵重算 —— 世界内容继续按旧中心（甚至 0 中心）绘制，
        /// 表现为"内容挤在视口左上角/与网格和 gizmo 错位"，而 UI 叠加层看起来是对的。
        /// </para>
        /// </summary>
        private void RebuildMatricesIfNeeded()
        {
            var nodeWorld = NodeWorld;
            Microsoft.Xna.Framework.Point boundsSize = Bounds.Size;
            if (!_dirty && nodeWorld == _lastNodeWorld && boundsSize == _lastBoundsSize) return;
            _lastNodeWorld = nodeWorld;
            _lastBoundsSize = boundsSize;
            RebuildMatrices();
        }

        protected internal override void OnEnable()
        {
            base.OnEnable();
        }

        protected internal override void OnDisable()
        {
            base.OnDisable();
        }

        protected internal virtual void OnUpdateOrderChanged(object sender, EventArgs e)
        {
            UpdateOrderChanged?.Invoke(sender, e);
        } 
    }
}
