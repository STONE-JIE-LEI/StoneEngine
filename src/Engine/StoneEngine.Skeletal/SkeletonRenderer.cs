using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Animation;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Nodes;
using StoneEngine.Rendering;
using StoneEngine.Rendering.Sprites;

namespace StoneEngine.Skeletal
{
    /// <summary>
    /// 骨骼动画组件：把共享 <see cref="SkeletonData"/> 实例化为每实体 <see cref="SkeletalAnimationState"/> + <see cref="Skeleton"/>，
    /// 由节点更新链推进时间/姿态；渲染由 <see cref="SkeletalMeshRenderer"/> 只读 <see cref="Skeleton"/> 完成。
    /// <para>
    /// P1：单轨播放、Region 渲染、事件队列派发；多轨混合/约束/蒙皮等在后续阶段。P1 不接入任何 Spine/第三方运行时。
    /// </para>
    /// </summary>
    [UniqueComponent]
    public sealed class SkeletonRenderer
        : RenderableComponent<SkeletalMeshRenderer>, IRenderable<IRenderer>, IUpdatableSettings, IUpdatableDriver, ITimeScaleAware, IAnimationClipHost
    {
        private int _updateOrder;
        private float _timeScale = 1f;
        private float _opacity = 1f;
        private Color _tint = Color.White;
        private float _effectiveTimeScale = 1f;
        // P3b：IAnimationClipHost 的播放速率（Animator.PlaybackSpeed 对齐：Play/CrossFade 后仍保持；实际写入 track0 条目的 TimeScale）。
        private float _hostPlaybackSpeed = 1f;

        private readonly SkeletonEventDispatcher _eventDispatcher = new SkeletonEventDispatcher();
        private Texture2D?[] _pageTextures = Array.Empty<Texture2D?>();
        private readonly List<string> _ownedResources = new List<string>();
        private IResourceManager? _boundRm;
        private string? _boundAssetName;
        private ComponentCollection? _hookedComponents;

        /// <summary>构造：设定默认图层与可见性（否则 RenderManager 会丢弃未设 Layer 的对象）。</summary>
        public SkeletonRenderer()
        {
            Layer = RenderLayer.Default;
            Visible = true;
        }

        // ==================== 场景/检查器配置（[SceneProperty]）====================

        /// <summary>骨骼资产名（<c>.skel</c>，Content 相对路径去扩展名）。修改后由 Binder / 编辑器重绑。</summary>
        [SceneProperty(Category = "Skeleton", Label = "骨骼资产", Order = 0, AssetType = ScenePropertyAssetType.Skeleton)]
        public string SkeletonAsset { get; set; } = string.Empty;

        /// <summary>皮肤名；P1 仅支持 default（其他值告警并忽略）。</summary>
        [SceneProperty(Category = "Skeleton", Label = "皮肤", Order = 10)]
        public string SkinName { get; set; } = "default";

        /// <summary>初始动画名（AutoPlay 时使用；空 = 不自动播放）。</summary>
        [SceneProperty(Category = "Skeleton", Label = "初始动画", Order = 11)]
        public string InitialAnimation { get; set; } = string.Empty;

        /// <summary>初始动画/显式 Play 默认是否循环。</summary>
        [SceneProperty(Category = "Skeleton", Label = "循环", Order = 12)]
        public bool Loop { get; set; } = true;

        /// <summary>是否自动播放初始动画（<see cref="InitialAnimation"/> 非空时）。</summary>
        [SceneProperty(Category = "Skeleton", Label = "自动播放", Order = 13)]
        public bool AutoPlay { get; set; } = true;

        private bool _physicsInterpolation;
        /// <summary>P4 可选 Physics 渲染插值（默认 false）：开启后 Advance 以累加器占比 alpha 在上一/当前固定步间插值写回。</summary>
        [SceneProperty(Category = "Skeleton", Label = "物理插值", Order = 15)]
        public bool PhysicsInterpolation
        {
            get => _physicsInterpolation;
            set
            {
                _physicsInterpolation = value;
                if (Skeleton != null) Skeleton.PhysicsInterpolationEnabled = value;
            }
        }

        /// <summary>组件级播放速率倍率（乘到 effective dt；节点 TimeScale 已由引擎乘入 GameTime，不再二次相乘）。</summary>
        [SceneProperty(Category = "Skeleton", Label = "速度", Order = 14, Min = 0.0, Max = 8.0, Step = 0.1)]
        public float TimeScale
        {
            get => _timeScale;
            set => _timeScale = float.IsFinite(value) ? MathF.Max(0f, value) : 0f;
        }

        /// <summary>整体着色（乘到顶点颜色）。</summary>
        [SceneProperty(Category = "Skeleton", Label = "着色", Order = 15)]
        public Color Tint
        {
            get => _tint;
            set => _tint = value;
        }

        /// <summary>整体不透明度（0..1；只乘最终 alpha）。</summary>
        [SceneProperty(Category = "Skeleton", Label = "不透明度", Order = 16, Min = 0.0, Max = 1.0, Step = 0.05)]
        public float Opacity
        {
            get => _opacity;
            set => _opacity = float.IsFinite(value) ? Math.Clamp(value, 0f, 1f) : 0f;
        }

        // 2026-12-22：默认就是 Center（0.5,0.5）；旧实现 _pivot=null 时先按空 bounds 退回 (0.5,0.5)（检查器显示 Center），
        // 等 setup bounds 捕获后 getter 又变成“原点在包围盒中的位置”（通常 BottomCenter/Bottom）→ 显示与实际不一致。
        private Vector2? _pivot = new Vector2(0.5f, 0.5f);
        private RectangleF _setupLocalBounds;
        private bool _hasSetupLocalBounds;

        /// <summary>
        /// 锚点预设（复用 Sprite 的 <see cref="PivotPreset"/> 枚举与 0..1 归一化交互；**按锚点在内容上的位置**映射：TopRight=内容右上角）。
        /// 与 <see cref="Pivot"/> 互相同步；选预设写入对应归一化轴心，选 Custom 保留当前轴心。
        /// </summary>
        [SceneProperty(Category = "Skeleton", Label = "锚点", Order = 8, SyncProperties = new[] { nameof(Pivot) })]
        public PivotPreset Anchor
        {
            get => PivotPresetFromPivot(Pivot);
            set { if (value != PivotPreset.Custom) _pivot = PivotFromPreset(value); }
        }

        /// <summary>
        /// 轴心（0..1 归一化；复用 Sprite 的 Anchor/Pivot 双属性与 0..1 交互）。按 skeleton **setup 内容的本地包围盒**归一化：
        /// X 0=左→1=右，Y 0=上→1=下（Y 向下）。默认 Center=(0.5,0.5)（与检查器显示一致；2026-12-22 之前默认实际落在 skeleton 根/底部）。
        /// 仅在 Anchor == Custom 时可编辑；0..1 之外会在 setter 里夹紧。
        /// </summary>
        [SceneProperty(Category = "Skeleton", Label = "轴心", Order = 9, EnabledWhen = "Anchor == Custom",
            SyncProperties = new[] { nameof(Anchor) })]
        public Vector2 Pivot
        {
            get
            {
                if (_pivot.HasValue) return _pivot.Value;
                if (!_hasSetupLocalBounds) CaptureSetupLocalBounds();
                if (_hasSetupLocalBounds && _setupLocalBounds.Width > 0f && _setupLocalBounds.Height > 0f)
                    return new Vector2(
                        Math.Clamp((0f - _setupLocalBounds.X) / _setupLocalBounds.Width, 0f, 1f),
                        Math.Clamp((0f - _setupLocalBounds.Y) / _setupLocalBounds.Height, 0f, 1f));
                return new Vector2(0.5f, 0.5f);
            }
            set => _pivot = new Vector2(
                float.IsFinite(value.X) ? Math.Clamp(value.X, 0f, 1f) : 0.5f,
                float.IsFinite(value.Y) ? Math.Clamp(value.Y, 0f, 1f) : 0.5f);
        }

        /// <summary>解析后的锚点（skeleton 局部坐标）：setup 内容包围盒上的 Pivot 归一化点；默认（未设 Pivot）为 skeleton 根 (0,0)。</summary>
        public Vector2 AnchorPoint
        {
            get
            {
                if (!_hasSetupLocalBounds) CaptureSetupLocalBounds();
                if (!_hasSetupLocalBounds || _setupLocalBounds.Width <= 0f || _setupLocalBounds.Height <= 0f) return Vector2.Zero;
                Vector2 p = Pivot;
                return new Vector2(
                    _setupLocalBounds.X + p.X * _setupLocalBounds.Width,
                    _setupLocalBounds.Y + p.Y * _setupLocalBounds.Height);
            }
        }

        /// <summary>把 Pivot 归一化点换算为 skeleton setup 内容包围盒上的本地锚点并返回。</summary>
        private void CaptureSetupLocalBounds()
        {
            _hasSetupLocalBounds = TryComputeCurrentLocalBounds(out _setupLocalBounds);
        }

        /// <summary>当前姿态下可绘制内容（region/mesh，不含 clipping）的 skeleton 本地空间 AABB；供编辑期按包围盒拾取。</summary>
        public bool TryGetLocalPickBounds(out RectangleF bounds) => TryComputeCurrentLocalBounds(out bounds);

        /// <summary>当前姿态下可绘制内容的本地 AABB（与 <see cref="TryGetLocalPickBounds"/> 同源；供选中框/边界使用）。</summary>
        public bool TryGetLocalContentBounds(out RectangleF bounds) => TryComputeCurrentLocalBounds(out bounds);

        /// <summary>
        /// 当前姿态、当前节点变换/翻转/锚点下的**世界空间 AABB**（供编辑器 ScenePicker 按包围盒选中）；
        /// 已乘 <c>T(−AnchorPoint) × Flip × NodeWorld</c>，与渲染同一 root。未绑定/无附件返回 false。
        /// </summary>
        public bool TryGetWorldPickBounds(out Vector2 min, out Vector2 max)
        {
            min = max = default;
            if (!TryComputeCurrentLocalBounds(out RectangleF bounds)) return false;
            Vector2 anchor = AnchorPoint;
            float fx = FlipX ? -1f : 1f;
            float fy = FlipY ? -1f : 1f;
            Matrix world = Matrix.CreateTranslation(-anchor.X, -anchor.Y, 0f) * Matrix.CreateScale(fx, fy, 1f);
            Transform? tf = MountNode?.Transform;
            if (tf != null) world *= tf.GetWorldMatrix();

            Vector2 p0 = Vector2.Transform(new Vector2(bounds.X, bounds.Y), world);
            Vector2 p1 = Vector2.Transform(new Vector2(bounds.X + bounds.Width, bounds.Y), world);
            Vector2 p2 = Vector2.Transform(new Vector2(bounds.X + bounds.Width, bounds.Y + bounds.Height), world);
            Vector2 p3 = Vector2.Transform(new Vector2(bounds.X, bounds.Y + bounds.Height), world);
            min = new Vector2(Math.Min(Math.Min(p0.X, p1.X), Math.Min(p2.X, p3.X)), Math.Min(Math.Min(p0.Y, p1.Y), Math.Min(p2.Y, p3.Y)));
            max = new Vector2(Math.Max(Math.Max(p0.X, p1.X), Math.Max(p2.X, p3.X)), Math.Max(Math.Max(p0.Y, p1.Y), Math.Max(p2.Y, p3.Y)));
            return true;
        }

        private bool TryComputeCurrentLocalBounds(out RectangleF bounds)
        {
            bounds = RectangleF.Empty;
            Skeleton? skeleton = Skeleton;
            if (skeleton == null) return false;
            float minX = float.PositiveInfinity, minY = float.PositiveInfinity;
            float maxX = float.NegativeInfinity, maxY = float.NegativeInfinity;
            bool any = false;
            Span<Vector2> quad = stackalloc Vector2[4];
            IReadOnlyList<Slot> order = skeleton.DrawOrder;
            for (int s = 0; s < order.Count; s++)
            {
                Slot slot = order[s];
                Attachment? attachment = slot.CurrentAttachment;
                if (attachment is RegionAttachment region)
                {
                    region.ComputeWorldVertices(slot.Bone, quad);
                    for (int k = 0; k < 4; k++)
                    {
                        Vector2 v = quad[k];
                        if (v.X < minX) minX = v.X; if (v.X > maxX) maxX = v.X;
                        if (v.Y < minY) minY = v.Y; if (v.Y > maxY) maxY = v.Y;
                    }
                    any = true;
                }
                else if (attachment is MeshAttachment mesh)
                {
                    int vc = mesh.VertexCount;
                    if (vc <= 0) continue;
                    var verts = new Vector2[vc];
                    mesh.ComputeWorldVertices(slot, verts);
                    for (int k = 0; k < vc; k++)
                    {
                        Vector2 v = verts[k];
                        if (v.X < minX) minX = v.X; if (v.X > maxX) maxX = v.X;
                        if (v.Y < minY) minY = v.Y; if (v.Y > maxY) maxY = v.Y;
                    }
                    any = true;
                }
            }
            if (!any) return false;
            bounds = new RectangleF(minX, minY, maxX - minX, maxY - minY);
            return true;
        }

        // ---- 复用 Sprite 的 PivotPreset 枚举 + 0..1 归一化/双属性交互；映射按“锚点在内容上的位置” ----
        // TopRight = 内容右上角；Pivot (0,0)=左上，(1,1)=右下（Y 向下）。与 Sprite 的“内容方向”反向映射区分。
        private static Vector2 PivotFromPreset(PivotPreset preset) => preset switch
        {
            PivotPreset.TopLeft => new Vector2(0f, 0f),
            PivotPreset.TopCenter => new Vector2(0.5f, 0f),
            PivotPreset.TopRight => new Vector2(1f, 0f),
            PivotPreset.MiddleLeft => new Vector2(0f, 0.5f),
            PivotPreset.Center => new Vector2(0.5f, 0.5f),
            PivotPreset.MiddleRight => new Vector2(1f, 0.5f),
            PivotPreset.BottomLeft => new Vector2(0f, 1f),
            PivotPreset.BottomCenter => new Vector2(0.5f, 1f),
            PivotPreset.BottomRight => new Vector2(1f, 1f),
            _ => new Vector2(0.5f, 0.5f),
        };

        private static PivotPreset PivotPresetFromPivot(Vector2 p)
        {
            float x = p.X, y = p.Y;
            if (Math.Abs(x) < 0.001f && Math.Abs(y) < 0.001f) return PivotPreset.TopLeft;
            if (Math.Abs(x - 0.5f) < 0.001f && Math.Abs(y) < 0.001f) return PivotPreset.TopCenter;
            if (Math.Abs(x - 1f) < 0.001f && Math.Abs(y) < 0.001f) return PivotPreset.TopRight;
            if (Math.Abs(x) < 0.001f && Math.Abs(y - 0.5f) < 0.001f) return PivotPreset.MiddleLeft;
            if (Math.Abs(x - 0.5f) < 0.001f && Math.Abs(y - 0.5f) < 0.001f) return PivotPreset.Center;
            if (Math.Abs(x - 1f) < 0.001f && Math.Abs(y - 0.5f) < 0.001f) return PivotPreset.MiddleRight;
            if (Math.Abs(x) < 0.001f && Math.Abs(y - 1f) < 0.001f) return PivotPreset.BottomLeft;
            if (Math.Abs(x - 0.5f) < 0.001f && Math.Abs(y - 1f) < 0.001f) return PivotPreset.BottomCenter;
            if (Math.Abs(x - 1f) < 0.001f && Math.Abs(y - 1f) < 0.001f) return PivotPreset.BottomRight;
            return PivotPreset.Custom;
        }
        /// <summary>水平翻转（绕节点原点镜像，组合顺序见 SkeletalVertexAssembler）。</summary>
        [SceneProperty(Category = "Skeleton", Label = "水平翻转", Order = 17)]
        public bool FlipX { get; set; }

        /// <summary>垂直翻转（绕节点原点镜像）。</summary>
        [SceneProperty(Category = "Skeleton", Label = "垂直翻转", Order = 18)]
        public bool FlipY { get; set; }

        /// <summary>纹理采样过滤（继承图集 / Point / Linear）。</summary>
        [SceneProperty(Category = "Skeleton", Label = "纹理过滤", Order = 19)]
        public SkeletalFilter Filter { get; set; } = SkeletalFilter.Inherit;

        /// <summary>可选自定义着色器资源名（空 = 模块内置；P3 接线）。</summary>
        [SceneProperty(Category = "Skeleton", Label = "自定义着色器", Order = 20,
            AssetType = ScenePropertyAssetType.Shader)]
        public string MaterialShader { get; set; } = string.Empty;

        /// <summary>组件逐帧更新顺序（数值越小越先执行；与动画时间轴/约束 updateOrder 不同义）。</summary>
        [SceneProperty(Category = "Skeleton", Label = "更新顺序", Order = 30)]
        public int UpdateOrder
        {
            get => _updateOrder;
            set
            {
                if (_updateOrder == value) return;
                _updateOrder = value;
                UpdateOrderChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        /// <summary><see cref="UpdateOrder"/> 变化时触发（与引擎可更新组件约定一致）。</summary>
        public event EventHandler<EventArgs>? UpdateOrderChanged;

        /// <summary>由组件在 Update 末尾派发完骨骼事件后触发（供脚本/调试监听；事件帧不纳入 0 分配断言）。</summary>
        public event Action<SkeletonEvent>? EventTriggered;

        // ==================== IAnimationClipHost（P3b：状态机宿主契约，仅 track 0）====================

        /// <summary>宿主视图：track 0 当前剪辑名（空条目/无 current → null）。</summary>
        public string? CurrentClipName
        {
            get
            {
                SkeletonTrackEntry? e = AnimationState?.GetCurrent(0);
                return e == null || e.IsEmpty ? null : e.AnimationName;
            }
        }

        /// <summary>宿主视图：track 0 是否在播（有非空 current 且 once 未播完）。</summary>
        public bool IsPlaying
        {
            get
            {
                SkeletonTrackEntry? e = AnimationState?.GetCurrent(0);
                return e != null && !e.IsEmpty && !e.IsComplete;
            }
        }

        /// <summary>宿主视图：track 0 当前剪辑归一化进度 [0,1]（loop 取当前圈 LocalTime；once 可到 1）。无剪辑/时长 0 → 0。</summary>
        public float NormalizedTime
        {
            get
            {
                SkeletonTrackEntry? e = AnimationState?.GetCurrent(0);
                if (e == null || e.IsEmpty) return 0f;
                double d = e.Duration;
                if (d <= 0d) return 0f;
                float n = (float)(e.LocalTime / d);
                return n < 0f ? 0f : (n > 1f ? 1f : n);
            }
        }

        /// <summary>宿主视图：track 0 是否正处于交叉淡化入场（MixingFrom 仍有效）。</summary>
        public bool IsFading => AnimationState?.GetCurrent(0)?.IsMixing == true;

        /// <summary>宿主视图：已绑定 SkeletonData / Skeleton / AnimationState（未绑定 → 状态机把应用挂起，稍后重试）。</summary>
        public bool IsReady => Data != null && Skeleton != null && AnimationState != null;

        /// <summary>宿主视图：骨骼数据里是否存在指定动画。</summary>
        public bool HasClip(string clipName) => Data != null && !string.IsNullOrEmpty(clipName) && Data.TryGetAnimation(clipName, out _);

        /// <summary>宿主视图：写/读 track 0 当前条目的 TimeScale（无 current 时保留最近写入值，在下次 Play/CrossFade 后生效于新条目）。</summary>
        public float PlaybackSpeed
        {
            get
            {
                SkeletonTrackEntry? e = AnimationState?.GetCurrent(0);
                return e != null ? e.TimeScale : _hostPlaybackSpeed;
            }
            set
            {
                _hostPlaybackSpeed = value;
                SkeletonTrackEntry? e = AnimationState?.GetCurrent(0);
                if (e != null) e.TimeScale = value;
            }
        }

        /// <summary>剪辑开始（首次播放/重播/交叉淡化入场/队列接替，含同名重播）；参数 = 剪辑名。</summary>
        public event Action<string>? ClipStarted;
        /// <summary>非循环剪辑播放到末尾（once）；参数 = 剪辑名。</summary>
        public event Action<string>? ClipCompleted;
        /// <summary>循环剪辑完成一圈（TrackTime 跨过 duration 的整数倍）；参数 = 剪辑名。</summary>
        public event Action<string>? ClipLoopCompleted;
        /// <summary>命名动画事件被派发（与 <see cref="EventTriggered"/> 同点；参数 = track0 当前剪辑名, 事件）。</summary>
        public event Action<string, AnimationEvent>? ClipEventTriggered;

        /// <summary>状态机宿主 Play：循环策略取 <see cref="Loop"/>（默认 true）；立即切换 track 0。</summary>
        void IAnimationClipHost.Play(string clipName) => HostPlay(clipName, Loop, 0f);

        /// <summary>状态机宿主 CrossFade：循环策略取 <see cref="Loop"/>；duration 秒内交叉淡化到新动画。</summary>
        void IAnimationClipHost.CrossFade(string clipName, float fadeDuration) => HostPlay(clipName, Loop, fadeDuration);

        /// <summary>状态机宿主 Seek：定位 track 0 时间（不触发事件；等价 <see cref="Seek(double)"/>）。</summary>
        void IAnimationClipHost.Seek(float seconds) => Seek(0, seconds);

        private void HostPlay(string animationName, bool loop, float mixDuration)
        {
            if (AnimationState == null || Data == null || string.IsNullOrWhiteSpace(animationName) || !Data.TryGetAnimation(animationName, out _))
            {
                DebugLog.Warn($"[Skeletal] 状态机宿主播放失败：动画《{animationName}》不存在（资产 {Data?.Name ?? "<未绑定>"}）。");
                return;
            }
            float mix = float.IsNaN(mixDuration) || float.IsInfinity(mixDuration) || mixDuration <= 0f ? 0f : mixDuration;
            AnimationState.SetAnimation(0, animationName, loop, mix);
            Skeleton?.ResetPhysicsState();
            ApplyPose();
            ClipStarted?.Invoke(animationName);
        }

        // ==================== 运行时只读状态 ====================


        /// <summary>已绑定的不可变骨骼数据；未绑定为 null。</summary>
        public SkeletonData? Data { get; private set; }

        /// <summary>已绑定的图集数据；未绑定为 null。</summary>
        public SkeletonAtlas? Atlas { get; private set; }

        /// <summary>每实体姿态实例（渲染器只读）；未绑定为 null。</summary>
        public Skeleton? Skeleton { get; private set; }

        /// <summary>每实体单轨动画状态；未绑定为 null。</summary>
        public SkeletalAnimationState? AnimationState { get; private set; }

        /// <summary>按 <see cref="Atlas"/> 页顺序持有的纹理页引用（缺页为 null；释放在 UnloadContentCore/换绑）。</summary>
        public IReadOnlyList<Texture2D?> PageTextures => _pageTextures;

        /// <summary>为 true 时 <see cref="IUpdatableDriver.Update"/> 不自动推进；由调用方手动 <see cref="Update(float)"/>（编辑器预览）。</summary>
        public bool ManualTick { get; set; }

        /// <summary>是否已绑定骨骼数据。</summary>
        public bool IsBound => Data != null && Skeleton != null;

        /// <summary>节点更新链最近一次通知的累计有效时间缩放（仅诊断；GameTime 已按它缩放，不得二次相乘）。</summary>
        public float EffectiveTimeScale => _effectiveTimeScale;

        // ==================== 绑定 ====================

        /// <summary>
        /// 直接写入已装载的数据（编辑期/测试用；不通过资源管理器，故不持有引用计数）。
        /// 传入 null 清空；非空时创建新的 <see cref="Skeleton"/> 与状态机，并按 AutoPlay 启动。
        /// </summary>
        public bool BindData(SkeletonData? data, SkeletonAtlas? atlas = null)
        {
            ReleaseBoundResources();
            ClearBoundState();
            if (data == null) return false;

            _boundAssetName = null;
            _boundRm = null;
            Data = data;
            Atlas = atlas;
            _pageTextures = Array.Empty<Texture2D?>();
            Skeleton = new Skeleton(data, atlas);
            Skeleton.PhysicsInterpolationEnabled = _physicsInterpolation;
            AnimationState = new SkeletalAnimationState(data);
            ApplyConfiguredSkin();
            CaptureSetupLocalBounds();
            AutoPlayIfConfigured();
            return true;
        }

        /// <summary>
        /// 按 <see cref="SkeletonAsset"/> 装载：SkeletonData → SkeletonAtlas → 逐页 Texture2D；
        /// 成功后创建 Skeleton/状态机并按 AutoPlay 启动。同一资产重复绑定幂等；失败保留旧绑定并告警。
        /// </summary>
        public bool BindFromResource(IResourceManager? rm, List<string>? warnings = null)
        {
            if (rm == null) return false;
            string assetName = (SkeletonAsset ?? string.Empty).Trim();
            if (assetName.Length == 0)
            {
                ReleaseBoundResources();
                ClearBoundState();
                return false;
            }
            if (Data != null && Skeleton != null && string.Equals(_boundAssetName, assetName, StringComparison.Ordinal))
                return true;

            var newNames = new List<string>();
            SkeletonData? newData = null;
            SkeletonAtlas? newAtlas = null;
            var newPages = new List<Texture2D?>();
            try
            {
                newData = rm.Load<SkeletonData>(assetName);
                newNames.Add(assetName);
                if (newData == null)
                {
                    warnings?.Add($"[Skeletal] 骨骼资产《{assetName}》装载结果为空。");
                    return false;
                }
                string atlasName = newData.AtlasName;
                if (string.IsNullOrWhiteSpace(atlasName))
                    throw new InvalidOperationException("SkeletonData.AtlasName 为空（v1 需要图集资源名）。");
                newAtlas = rm.Load<SkeletonAtlas>(atlasName);
                newNames.Add(atlasName);
                if (newAtlas == null)
                    throw new InvalidOperationException($"图集资产《{atlasName}》装载结果为空。");
                {
                        for (int i = 0; i < newAtlas.Pages.Count; i++)
                        {
                            string pageName = newAtlas.Pages[i].Name;
                            try
                            {
                                Texture2D? tex = rm.Load<Texture2D>(pageName);
                                SkeletalTexturePma.UnpremultiplyIfPma(tex, newAtlas.Pages[i].Pma);
                                if (tex != null) newNames.Add(pageName);
                                newPages.Add(tex);
                                if (tex == null) warnings?.Add($"[Skeletal] 图集页纹理《{pageName}》装载结果为空。");
                            }
                            catch (Exception exPage)
                            {
                                newPages.Add(null);
                                string msg = $"[Skeletal] 图集页纹理《{pageName}》装载失败（{exPage.GetType().Name}: {exPage.Message}）";
                                warnings?.Add(msg);
                                DebugLog.Warn(msg);
                            }
                        }
                    }

                // 校验所有皮肤用到的 region/mesh path 都在图集中（缺区域不能半加载）。
                if (newData.RequiredAtlasRegions.Count > 0)
                {
                    var missing = new List<string>();
                    foreach (string path in newData.RequiredAtlasRegions)
                        if (!newAtlas.HasRegion(path)) missing.Add(path);
                    if (missing.Count > 0)
                        throw new InvalidOperationException("图集缺少 region：" + string.Join(", ", missing));
                }

                var newSkeleton = new Skeleton(newData, newAtlas);
                newSkeleton.PhysicsInterpolationEnabled = _physicsInterpolation;
                var newState = new SkeletalAnimationState(newData);

                // 成功后才释放旧绑定，避免加载失败把现有显示清空。
                ReleaseBoundResources();
                ClearBoundState();
                _boundRm = rm;
                _boundAssetName = assetName;
                Data = newData;
                Atlas = newAtlas;
                Skeleton = newSkeleton;
                AnimationState = newState;
                _pageTextures = newPages.ToArray();
                _ownedResources.AddRange(newNames);
                ApplyConfiguredSkin();
                CaptureSetupLocalBounds();
                AutoPlayIfConfigured();
                return true;
            }
            catch (Exception ex)
            {
                // 释放这次已加载但未交付的引用。
                for (int i = 0; i < newNames.Count; i++)
                {
                    try { rm.Release(newNames[i]); } catch { }
                }
                string message = $"[Skeletal] 骨骼资产《{assetName}》装载失败（{ex.GetType().Name}: {ex.Message}）";
                warnings?.Add(message);
                DebugLog.Warn(message);
                return false;
            }
        }

        /// <summary>换绑到新的骨骼资产（等价于更新 <see cref="SkeletonAsset"/> 后重新按资源管理器绑定）。</summary>
        public bool Rebind(IResourceManager? rm, string assetName, List<string>? warnings = null)
        {
            SkeletonAsset = (assetName ?? string.Empty).Trim();
            return BindFromResource(rm, warnings);
        }

        private void ApplyConfiguredSkin()
        {
            if (Skeleton == null) return;
            string requested = string.IsNullOrWhiteSpace(SkinName) ? "default" : SkinName.Trim();
            if (string.Equals(requested, "default", StringComparison.Ordinal))
            {
                // 新 Skeleton 默认即 default，无需额外切换。
                SkinName = "default";
                return;
            }
            if (!Skeleton.SetSkin(requested))
            {
                DebugLog.Warn($"[Skeletal] 皮肤《{requested}》不存在，回退 default。");
                SkinName = "default";
                Skeleton.SetSkin("default");
            }
            else
            {
                SkinName = Skeleton.ActiveSkinName ?? requested;
            }
        }

        private void AutoPlayIfConfigured()
        {
            if (!AutoPlay || string.IsNullOrWhiteSpace(InitialAnimation)) return;
            if (Data == null || AnimationState == null) return;
            if (!Data.TryGetAnimation(InitialAnimation, out _))
            {
                DebugLog.Warn($"[Skeletal] InitialAnimation《{InitialAnimation}》不存在（资产 {Data.Name}）。");
                return;
            }
            AnimationState.SetAnimation(InitialAnimation, Loop);
            ApplyPose();
            ClipStarted?.Invoke(InitialAnimation);
        }

        // ==================== 播放 / 姿态 API（P2-C2：多轨/交叉淡化；0 轨旧签名保持）====================

        /// <summary>立即播放指定动画（0 号轨；清空该轨队列）。动画不存在返回 null 并告警。</summary>
        public SkeletonTrackEntry? Play(string animationName, bool loop = true) => Play(0, animationName, loop, 0f);

        /// <summary>在指定轨立即播放（可选交叉淡化时长；P2-C2）。</summary>
        public SkeletonTrackEntry? Play(int trackIndex, string animationName, bool loop = true, float mixDuration = 0f)
        {
            if (AnimationState == null) return null;
            if (string.IsNullOrWhiteSpace(animationName) || Data == null || !Data.TryGetAnimation(animationName, out _))
            {
                DebugLog.Warn($"[Skeletal] 播放失败：动画《{animationName}》不存在。");
                return null;
            }
            SkeletonTrackEntry entry = AnimationState.SetAnimation(trackIndex, animationName, loop, mixDuration);
            Skeleton?.ResetPhysicsState(); // 切换动画：物理瞬态从 0 开始
            ApplyPose();
            if (trackIndex == 0) ClipStarted?.Invoke(animationName);
            return entry;
        }

        /// <summary><see cref="Play(string,bool)"/> 的别名（0 号轨）。</summary>
        public SkeletonTrackEntry? SetAnimation(string animationName, bool loop = true) => Play(animationName, loop);

        /// <summary>0 号轨在当前条目后追加动画（delay 秒、是否循环、可选交叉淡化时长）。</summary>
        public SkeletonTrackEntry? AddAnimation(string animationName, float delay = 0f, bool loop = true, float mixDuration = 0f)
            => AddAnimation(0, animationName, delay, loop, mixDuration);

        /// <summary>指定轨在当前条目后追加动画（P2-C2；delay 秒、是否循环、可选交叉淡化时长）。</summary>
        public SkeletonTrackEntry? AddAnimation(int trackIndex, string animationName, float delay = 0f, bool loop = true, float mixDuration = 0f)
        {
            if (AnimationState == null) return null;
            if (string.IsNullOrWhiteSpace(animationName) || Data == null || !Data.TryGetAnimation(animationName, out _))
            {
                DebugLog.Warn($"[Skeletal] AddAnimation 失败：动画《{animationName}》不存在。");
                return null;
            }
            SkeletonTrackEntry? before = trackIndex == 0 ? AnimationState.GetCurrent(0) : null;
            SkeletonTrackEntry entry = AnimationState.AddAnimation(trackIndex, animationName, delay, loop, mixDuration);
            // 队列无 current / 前条已完成时 AddAnimation 会立即成为 current → 视为剪辑开始（与 Play 一致）。
            if (trackIndex == 0 && ReferenceEquals(AnimationState.GetCurrent(0), entry) && !ReferenceEquals(before, entry))
                ClipStarted?.Invoke(entry.AnimationName);
            return entry;
        }

        /// <summary>0 号轨交叉淡化到指定动画；duration 秒内从当前姿态混合到新动画（P2-C2）。</summary>
        public SkeletonTrackEntry? CrossFade(string animationName, float duration = 0f)
        {
            if (AnimationState == null) return null;
            if (string.IsNullOrWhiteSpace(animationName) || Data == null || !Data.TryGetAnimation(animationName, out _))
            {
                DebugLog.Warn($"[Skeletal] CrossFade 失败：动画《{animationName}》不存在。");
                return null;
            }
            SkeletonTrackEntry entry = AnimationState.SetAnimation(animationName, loop: true, mixDuration: duration);
            Skeleton?.ResetPhysicsState();
            ApplyPose();
            ClipStarted?.Invoke(animationName);
            return entry;
        }

        /// <summary>清空 0 号轨并回到 setup 姿态。</summary>
        public void ClearTrack() => ClearTrack(0);

        /// <summary>清空指定轨道并应用姿态（P2-C2）。</summary>
        public void ClearTrack(int trackIndex)
        {
            AnimationState?.ClearTrack(trackIndex);
            Skeleton?.ResetPhysicsState();
            ApplyPose();
        }

        /// <summary>清空全部轨道。</summary>
        public void ClearTracks()
        {
            AnimationState?.ClearTracks();
            Skeleton?.ResetPhysicsState();
            ApplyPose();
        }

        /// <summary>不触发事件地定位 0 号轨当前动画时间并应用姿态。</summary>
        public void Seek(double time) => Seek(0, time);

        /// <summary>不触发事件地定位指定轨当前动画时间并应用姿态（P2-C2）。</summary>
        public void Seek(int trackIndex, double time)
        {
            AnimationState?.Seek(trackIndex, time);
            Skeleton?.ResetPhysicsState();
            ApplyPose();
        }

        /// <summary>只应用当前状态到骨架并计算世界矩阵（不推进时间、不发事件）。</summary>
        public void ApplyPose()
        {
            if (Skeleton == null) return;
            if (AnimationState != null) AnimationState.Apply(Skeleton);
            else Skeleton.SetToSetupPose();
            Skeleton.UpdateWorldTransform();
        }

        /// <summary>手动步进（ManualTick 或脚本）；dt 秒按组件 TimeScale 缩放。</summary>
        public void Update(float dt)
        {
            Advance(dt);
        }

        /// <summary>切换皮肤（活动 skin 优先、default 回退）；未知皮肤返回 false 且不改当前皮肤。</summary>
        public bool SetSkin(string skinName)
        {
            if (Skeleton == null) return false;
            string normalized = string.IsNullOrWhiteSpace(skinName) ? "default" : skinName.Trim();
            if (!Skeleton.SetSkin(normalized)) return false;
            SkinName = Skeleton.ActiveSkinName ?? normalized;
            CaptureSetupLocalBounds(); // 皮肤决定可见附件集合；重算 setup 内容包围盒（锚点归一化基准）
            // 不调用 ApplyPose：Skeleton.SetSkin 已按当前 AttachmentName 重解析；
            // ApplyPose 会把槽位重置到 setup，丢失 SetAttachment/动画附件覆盖与当前姿态。
            return true;
        }

        /// <summary>设置指定插槽的附件（null/空清空）；插槽不存在返回 false。</summary>
        public bool SetAttachment(string slotName, string? attachmentName)
        {
            Slot? slot = Skeleton?.FindSlot(slotName);
            if (slot == null) return false;
            slot.SetAttachment(attachmentName);
            return true;
        }

        /// <summary>设置指定插槽的 RGBA tint；插槽不存在返回 false。</summary>
        public bool SetSlotColor(string slotName, Color color)
        {
            Slot? slot = Skeleton?.FindSlot(slotName);
            if (slot == null) return false;
            slot.Color = color;
            return true;
        }

        /// <summary>按名查骨骼；未绑定或不存在返回 null。</summary>
        public Bone? FindBone(string name) => Skeleton?.FindBone(name);

        /// <summary>把指定骨骼局部坐标点变换到骨架世界坐标；骨骼不存在返回 false。</summary>
        public bool TryBoneToWorld(string boneName, Vector2 localPoint, out Vector2 worldPoint)
        {
            Bone? bone = Skeleton?.FindBone(boneName);
            if (bone == null) { worldPoint = default; return false; }
            worldPoint = bone.World.TransformPoint(localPoint);
            return true;
        }

        /// <summary>把指定骨骼局部坐标点变换到骨架世界坐标（找不到骨骼时原样返回）。</summary>
        public Vector2 BoneToWorld(string boneName, Vector2 localPoint)
            => TryBoneToWorld(boneName, localPoint, out Vector2 w) ? w : localPoint;

        // ==================== 生命周期 / 驱动 ====================

        /// <summary>挂载时订阅所属节点组件集合的 Removed 事件（Node.RemoveComponent 不保证调用 UnloadContentCore/Disposing）。</summary>
        public override void Mount(Node node)
        {
            UnhookOwnerComponents();
            base.Mount(node);
            if (MountNode != null)
            {
                _hookedComponents = MountNode.Components;
                _hookedComponents.Removed += OnOwnerComponentsRemoved;
            }
        }

        private void UnhookOwnerComponents()
        {
            if (_hookedComponents == null) return;
            _hookedComponents.Removed -= OnOwnerComponentsRemoved;
            _hookedComponents = null;
        }

        private void OnOwnerComponentsRemoved(object? sender, ComponentCollectionEventArgs e)
        {
            if (!ReferenceEquals(e.Component, this)) return;
            UnhookOwnerComponents();
            ReleaseBoundResources();
            ClearBoundState();
        }

        /// <inheritdoc />
        protected override void InitializeCore()
        {
            base.InitializeCore();
            if (Layer == null) Layer = RenderLayer.Default;
            Visible = true;
            TryEnsureRendererInstalled();
            TrySelfBindOnInitialize();
        }

        /// <inheritdoc />
        protected internal override void OnEnteredSceneOwner()
        {
            base.OnEnteredSceneOwner();
            TryEnsureRendererInstalled();
            TrySelfBindOnInitialize();
        }

        private void TrySelfBindOnInitialize()
        {
            if (Data != null || Skeleton != null) return;
            if (string.IsNullOrWhiteSpace(SkeletonAsset)) return;
            IResourceManager? rm = MountNode?.OwnerScene?.Game?.GetService<IResourceManager>();
            if (rm == null) return;
            try { BindFromResource(rm); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[SkeletonRenderer] 初始化自绑失败：{ex.Message}"); }
        }

        private void TryEnsureRendererInstalled()
        {
            var game = MountNode?.OwnerScene?.Game;
            if (game == null) return;
            try { SkeletalRendererInstaller.EnsureInstalled(game); }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[SkeletonRenderer] 渲染器注册失败：{ex.Message}");
            }
        }

        /// <summary>节点更新链内部驱动入口：推进状态机、求解姿态、重算世界矩阵，并在末尾派发事件。</summary>
        void IUpdatableDriver.Update(GameTime gameTime)
        {
            if (!Enabled || ManualTick) return;
            float dt = (float)gameTime.ElapsedGameTime.TotalSeconds;
            Advance(dt);
        }

        private void Advance(float dt)
        {
            if (AnimationState == null || Skeleton == null) return;
            if (!float.IsFinite(dt) || dt <= 0f) return;
            float scaled = dt * (float.IsFinite(_timeScale) ? MathF.Max(0f, _timeScale) : 0f);
            if (scaled <= 0f) return;

            // P3b：track0 生命周期事件（供 AnimationStateMachine / 外部监听）。先快照 before，推进后再判定。
            SkeletalAnimationState state = AnimationState;
            SkeletonTrackEntry? before = state.GetCurrent(0);
            double beforeTime = before?.TrackTime ?? 0d;
            bool beforeComplete = before?.IsComplete ?? false;
            string beforeName = before != null && !before.IsEmpty ? before.AnimationName : string.Empty;

            state.Update(scaled);
            state.Apply(Skeleton);
            Skeleton.AdvancePhysics(scaled); // P3a-2：固定子步 1/120s；state.Apply 之后、UpdateWorldTransform 之前
            if (Skeleton.PhysicsInterpolationEnabled) Skeleton.PhysicsInterpolationAlpha = Skeleton.PhysicsAccumulatorFraction;
            Skeleton.UpdateWorldTransform();

            if (before != null && !before.IsEmpty)
            {
                double dur = before.Duration;
                if (before.Loop)
                {
                    if (dur > 0d)
                    {
                        long loopsBefore = (long)Math.Floor(beforeTime / dur);
                        long loopsAfter = (long)Math.Floor(before.TrackTime / dur);
                        if (loopsAfter > loopsBefore)
                        {
                            long n = loopsAfter - loopsBefore;
                            if (n > 64) n = 64; // 防御：超大 dt 不做无界事件风暴
                            for (long k = 0; k < n; k++) ClipLoopCompleted?.Invoke(beforeName);
                        }
                    }
                }
                else if (!beforeComplete && before.IsComplete)
                {
                    ClipCompleted?.Invoke(beforeName);
                }
            }
            SkeletonTrackEntry? after = state.GetCurrent(0);
            if (after != null && !after.IsEmpty && !ReferenceEquals(after, before))
                ClipStarted?.Invoke(after.AnimationName);

            DrainEvents();
        }

        private void DrainEvents()
        {
            SkeletonEventQueue? queue = AnimationState?.Events;
            if (queue == null || queue.Count == 0) return;
            int count = queue.Count;
            for (int i = 0; i < count; i++)
            {
                SkeletonEvent evt = queue[i];
                _eventDispatcher.Dispatch(MountNode, in evt);
                EventTriggered?.Invoke(evt);
                // P3b：带剪辑名的宿主事件（track0 当前剪辑；状态机据此把命名事件记入锁存表）。
                ClipEventTriggered?.Invoke(CurrentClipName ?? string.Empty, evt.ToAnimationEvent());
            }
            queue.Clear();
        }

        /// <summary>节点更新链在驱动前通知累计有效时间缩放（含场景/祖先节点 TimeScale；0=冻结）。仅记录，不二次乘到 GameTime。</summary>
        void ITimeScaleAware.OnEffectiveTimeScale(float effectiveTimeScale)
        {
            if (float.IsNaN(effectiveTimeScale) || effectiveTimeScale < 0f) effectiveTimeScale = 0f;
            _effectiveTimeScale = effectiveTimeScale;
        }

        /// <summary>组件被移除/卸载时释放资源引用（框架在 UnloadContent 阶段调用；不能只依赖 Disposing）。</summary>
        protected override void UnloadContentCore()
        {
            UnhookOwnerComponents();
            ReleaseBoundResources();
            ClearBoundState();
            base.UnloadContentCore();
        }

        /// <inheritdoc />
        protected override void Disposing(bool disposing)
        {
            if (disposing)
            {
                UnhookOwnerComponents();
                ReleaseBoundResources();
                ClearBoundState();
            }
            base.Disposing(disposing);
        }

        private void ClearBoundState()
        {
            Data = null;
            Atlas = null;
            Skeleton = null;
            AnimationState = null;
            _pageTextures = Array.Empty<Texture2D?>();
            _ownedResources.Clear();
            _boundAssetName = null;
            _hasSetupLocalBounds = false;
            _setupLocalBounds = RectangleF.Empty;
            if (_boundRm == null) _boundRm = null;
        }

        private void ReleaseBoundResources()
        {
            IResourceManager? rm = _boundRm;
            if (rm != null)
            {
                for (int i = 0; i < _ownedResources.Count; i++)
                {
                    try { rm.Release(_ownedResources[i]); } catch { }
                }
            }
            _ownedResources.Clear();
            _boundRm = null;
            _boundAssetName = null;
        }
    }
}
