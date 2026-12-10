using Microsoft.Xna.Framework;
using StoneEngine;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Rendering;
using System;
using System.Collections.Generic;

namespace StoneEngine.Particles
{
    /// <summary>
    /// 2D 粒子系统组件：聚合若干 <see cref="ParticleEmitter"/>，每帧按连续发射速率产出并积分粒子，
    /// 通过 <see cref="ParticleRenderer"/> 与引擎渲染管线合批绘制。挂到任意节点上即可用；
    /// 世界基准点默认跟随节点的世界位置（可 <see cref="Position"/> 覆盖）。
    /// </summary>
    public sealed partial class ParticleSystem : RenderableComponent<ParticleRenderer>, IRenderable<IRenderer>, IUpdatableSettings, IUpdatableDriver
    {
        private readonly ParticleEmitterCollection _emitters = new();
        private readonly Random _rng = new Random();

        /// <summary>
        /// 本系统持有的全部发射器。
        /// <para>★ 2026-12-02（P0）起为 <c>internal</c>：外部读用
        /// <c>GetEmitters() / EmitterCount / GetEmitterAt(i)</c>，
        /// 增删走 <c>AddEmitter / AddEmitterData / RemoveEmitter / ClearEmitters</c>。</para>
        /// </summary>
        internal ParticleEmitterCollection Emitters => _emitters;

        /// <summary>
        /// 发射器配置的<b>可序列化投影</b>（场景资产 <c>.scene.json</c> 的 <c>EmitterData</c> 字段）。
        /// <para>
        /// 读：返回每个运行时发射器 <see cref="ParticleEmitter.Data"/> 的<b>深拷贝</b>（调用方随意改）。
        /// 写：按索引 <see cref="ParticleEmitter.SetData"/> 拷入已有发射器 —— 数量不变时<b>保留运行时粒子缓冲</b>
        /// （改重力/颜色等参数不会把正在飞的粒子清空）；数量变化时尾部增删。
        /// </para>
        /// <para>旧场景没有该字段 ⇒ setter 不会被调用 ⇒ 发射器保持为空（不凭空产生粒子）。</para>
        /// </summary>
        [SceneProperty(Category = "粒子", Label = "发射器", Order = 0)]
        public List<ParticleEmitterData> EmitterData
        {
            get
            {
                var list = new List<ParticleEmitterData>(_emitters.Count);
                foreach (var em in _emitters) list.Add(em.Data.Clone());
                return list;
            }
            set => ApplyEmitterData(value);
        }

        /// <summary>把一份发射器配置列表应用到运行时发射器（见 <see cref="EmitterData"/> 的写语义）。</summary>
        /// <param name="data">配置列表；null / 空 = 清空所有发射器。</param>
        public void ApplyEmitterData(IReadOnlyList<ParticleEmitterData>? data)
        {
            if (data == null)
            {
                _emitters.Clear();
                return;
            }

            int count = data.Count;
            while (_emitters.Count > count) _emitters.RemoveAt(_emitters.Count - 1);
            for (int i = 0; i < count; i++)
            {
                ParticleEmitterData source = data[i] ?? new ParticleEmitterData();
                if (i < _emitters.Count)
                {
                    _emitters[i].SetData(source);
                }
                else
                {
                    _emitters.Add(new ParticleEmitter(source.Clone()));
                }
            }
        }

        /// <summary>追加一个发射器配置并返回其运行时实例（供代码构造；编辑器走 <see cref="EmitterData"/> 提交）。</summary>
        /// <param name="data">配置（会被深拷贝）；null 时使用默认配置。</param>
        /// <returns>新发射器。</returns>
        public ParticleEmitter AddEmitterData(ParticleEmitterData? data)
        {
            var emitter = new ParticleEmitter((data ?? new ParticleEmitterData()).Clone());
            _emitters.Add(emitter);
            return emitter;
        }


        /// <summary>
        /// 粒子世界基准点（可选）。null = 跟随 <see cref="Component.MountNode"/> 的世界位置；
        /// 设置后使用固定世界坐标，便于光标拖尾等跟随目标。
        /// </summary>
        [SceneProperty]
        public Vector2? Position { get; set; }

        /// <summary>
        /// 挂载节点的世界缩放（未挂载 = 1）。粒子的<b>尺寸</b>按它缩放；
        /// 粒子位置保持世界模拟坐标，不随节点/Position 重定位。
        /// </summary>
        public Vector2 NodeWorldScale
            => MountNode?.Transform?.GetWorldScale2D() ?? Vector2.One;

        /// <summary>
        /// 挂载节点的世界旋转（弧度；未挂载 = 0）。粒子的<b>朝向</b>按它旋转；
        /// 粒子位置保持世界模拟坐标，不随节点/Position 重定位。
        /// </summary>
        public float NodeWorldRotation
            => MountNode?.Transform?.GetWorldRotation2D() ?? 0f;

        private int _updateOrder;
        /// <summary>Update 顺序（数值小者先执行；与 Node 组件排序一致）。</summary>
        public int UpdateOrder
        {
            get => _updateOrder;
            set
            {
                if (_updateOrder == value) return;
                _updateOrder = value;
                OnUpdateOrderChanged(this, EventArgs.Empty);
            }
        }

        /// <inheritdoc cref="IUpdatableSettings, IUpdatableDriver.UpdateOrderChanged"/>
        public event EventHandler<EventArgs>? UpdateOrderChanged;

        private void OnUpdateOrderChanged(object sender, EventArgs e) => UpdateOrderChanged?.Invoke(sender, e);

        /// <summary>当前全部存活粒子数（含所有发射器）。</summary>
        [SceneProperty(Category = "粒子", Label = "存活粒子（只读）", Order = 10)]
        public int ActiveCount
        {
            get
            {
                int n = 0;
                foreach (var e in _emitters) n += e.ActiveCount;
                return n;
            }
        }

        /// <summary>发射器数量（只读）。</summary>
        [SceneProperty(Category = "粒子", Label = "发射器数量（只读）", Order = 11)]
        public int EmitterCount => _emitters.Count;

        /// <summary>
        /// 编辑器「粒子预览暂停」开关：<b>仅编辑态</b>由粒子编辑面板设置，不进场景文档。
        /// 为 true 时本组件停止逐帧积分（已发射粒子冻结在原位），但 <see cref="Burst"/> / <see cref="Clear"/> 仍可用；
        /// F6/F5 进入播放前由编辑器统一复位为 false，因此不影响运行期。
        /// </summary>
        public bool PreviewPaused { get; set; }


        /// <param name="emitter">要添加的发射器。</param>
        /// <returns>本系统（链式）。</returns>
        public ParticleSystem AddEmitter(ParticleEmitter emitter)
        {
            if (emitter != null) _emitters.Add(emitter);
            return this;
        }

        /// <summary>生命周期初始化：默认渲染在 <see cref="RenderLayer.Foreground"/>，并确保粒子渲染器已注册。</summary>
        protected override void InitializeCore()
        {
            base.InitializeCore(); // Component.Initialize()：Enabled = true
            Visible = true;
            if (Layer == null) Layer = RenderLayer.Foreground;
            TryEnsureRendererInstalled();
        }

        /// <summary>场景可用时再次尝试注册渲染器（双时机兜底，幂等）。</summary>
        protected internal override void OnEnteredSceneOwner()
        {
            base.OnEnteredSceneOwner();
            ParticleWorld.Instance?.Register(this);
            TryEnsureRendererInstalled();
        }

        /// <inheritdoc />
        protected override void Disposing(bool isDisposing)
        {
            ParticleWorld.Instance?.Unregister(this);
            base.Disposing(isDisposing);
        }

        private void TryEnsureRendererInstalled()
        {
            var game = MountNode?.OwnerScene?.Game;
            if (game == null) return;
            try { ParticleRendererInstaller.EnsureInstalled(game); }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[ParticleSystem] 渲染器注册失败：{ex.Message}");
            }
        }

        /// <summary>每帧：连续发射 + 积分所有发射器。dt 为引擎已时间缩放的帧间隔。</summary>
        void IUpdatableDriver.Update(GameTime gameTime)
        {
            if (!Enabled || PreviewPaused) return;

            ParticleWorld? world = ParticleWorld.Instance;
            if (world != null && !world.ParticlesEnabled) return;

            float dt = Math.Max(0f, gameTime.GetDeltaTime());
            float emissionScale = world?.EmissionScale ?? 1f;
            int budget = world == null
                ? int.MaxValue
                : ResolveEmissionBudget(world.MaxTotalParticles, world.ActiveParticleCount);

            Vector2 origin = ResolveOrigin();
            foreach (var em in _emitters)
            {
                em.EmitContinuously(dt, origin, _rng, emissionScale, ref budget);
                em.Update(dt);
            }
        }

        /// <summary>触发每个发射器一次爆发（使用各自 <see cref="ParticleEmitter.BurstCount"/>）。</summary>
        [SceneMethod(Label = "爆发粒子", Order = 10,
            Description = "立即让全部发射器爆发一次（每个发射器使用自己的 BurstCount）")]
        public void Burst()
        {
            if (!Enabled) return;
            ParticleWorld? world = ParticleWorld.Instance;
            if (world != null && !world.ParticlesEnabled) return;

            float scale = world?.EmissionScale ?? 1f;
            int budget = world == null
                ? int.MaxValue
                : ResolveEmissionBudget(world.MaxTotalParticles, world.ActiveParticleCount);
            Vector2 origin = ResolveOrigin();
            foreach (var em in _emitters)
            {
                int count = (int)Math.Round(em.BurstCount * Math.Max(0f, scale));
                if (count > budget) count = budget;
                if (count > 0)
                {
                    em.Emit(count, origin, _rng);
                    budget -= count;
                }
            }
        }

        /// <summary>
        /// 全局粒子上限下的本帧发射预算（纯函数，供 Update/Burst 与 ConsoleVerify 共用）。
        /// <paramref name="maxTotalParticles"/> ≤ 0 表示不限 ⇒ <see cref="int.MaxValue"/>；
        /// 已达上限时返回 0（停止新增，已有粒子继续生命周期）。
        /// </summary>
        /// <param name="maxTotalParticles">全局上限配置（0/负数 = 不限）。</param>
        /// <param name="activeParticleCount">当前全局存活粒子数。</param>
        /// <returns>本帧最多还能发射的粒子数。</returns>
        public static int ResolveEmissionBudget(int maxTotalParticles, int activeParticleCount)
        {
            if (maxTotalParticles <= 0) return int.MaxValue;
            return Math.Max(0, maxTotalParticles - activeParticleCount);
        }

        /// <summary>
        /// <b>编辑器预览专用</b>的逐帧推进：忽略全局 <see cref="ParticleWorld"/> 的倍率/总量上限，
        /// 但保留发射器自身的发射率、寿命、曲线与重力逻辑。
        /// <para>场景内组件仍走 <see cref="Update"/>（受全局预算约束）；本方法只给粒子编辑面板的
        /// 独立预览用，避免预览被场景里的全局粒子上限/暂停状态掐掉。</para>
        /// </summary>
        /// <param name="dt">帧间隔（秒）。</param>
        public void UpdatePreview(float dt)
        {
            if (!Enabled || dt <= 0f) return;
            Vector2 origin = ResolveOrigin();
            int budget = int.MaxValue;
            foreach (var em in _emitters)
            {
                em.EmitContinuously(dt, origin, _rng, 1f, ref budget);
                em.Update(dt);
            }
        }

        /// <summary>预览专用的一次爆发（不受全局倍率/上限影响）。</summary>
        public void BurstPreview()
        {
            if (!Enabled) return;
            Vector2 origin = ResolveOrigin();
            foreach (var em in _emitters)
            {
                int count = Math.Max(0, em.BurstCount);
                if (count > 0) em.Emit(count, origin, _rng);
            }
        }

        /// <summary>清空所有发射器的存活粒子。</summary>
        [SceneMethod(Label = "清除粒子", Order = 11,
            Description = "清空全部存活粒子（保留发射器配置与持续发射）")]
        public void Clear()
        {
            foreach (var em in _emitters) em.Clear();
        }

        /// <summary>停止持续发射（不清历史粒子；已发射粒子继续生命周期到消亡）。</summary>
        public void StopEmission()
        {
            foreach (var em in _emitters) em.EmissionRate = 0f;
        }

        private Vector2 ResolveOrigin()
        {
            if (Position.HasValue) return Position.Value;
            if (MountNode != null && MountNode.Transform != null)
            {
                return MountNode.Transform.GetWorldPosition2D();
            }
            return Vector2.Zero;
        }
    }
}
