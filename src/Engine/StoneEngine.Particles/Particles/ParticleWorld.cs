using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StoneEngine.Core;

namespace StoneEngine.Particles
{
    /// <summary>
    /// 全局粒子总系统：统一控制粒子更新开关、全局发射倍率、全局粒子上限与切场景清空。
    /// <para>
    /// 由 <see cref="ParticleSystemInitializer"/> 创建并加入 <c>EngineGame.Components</c>；
    /// 没有注册该初始化器的宿主保持原行为（<see cref="Instance"/> 为 null）。
    /// </para>
    /// </summary>
    public sealed class ParticleWorld : GameComponent
    {
        private readonly EngineGame _game;
        private readonly HashSet<ParticleSystem> _systems = new();

        /// <summary>进程内唯一实例（由初始化器创建；Dispose 时清空）。</summary>
        public static ParticleWorld? Instance { get; private set; }

        /// <summary>是否启用粒子更新（false 时所有 <see cref="ParticleSystem"/> 冻结）。</summary>
        [SceneProperty(Category = "Particles", Label = "启用粒子更新", Order = 0)]
        public bool ParticlesEnabled { get; set; } = true;

        /// <summary>全局发射倍率（0–4；0 停止新粒子发射，已有粒子继续生命周期）。</summary>
        [SceneProperty(Category = "Particles", Label = "全局发射倍率", Order = 1, Min = 0, Max = 4, Step = 0.05)]
        public float EmissionScale { get; set; } = 1f;

        /// <summary>全局存活粒子上限；0 表示不限。</summary>
        [SceneProperty(Category = "Particles", Label = "全局粒子上限（0=不限）", Order = 2, Min = 0, Max = 1000000)]
        public int MaxTotalParticles { get; set; }

        /// <summary>切换场景时是否清空已注册系统的存活粒子。</summary>
        [SceneProperty(Category = "Particles", Label = "切换场景时清空", Order = 3)]
        public bool ClearOnSceneChange { get; set; }

        /// <summary>当前所有已注册系统的存活粒子总数（只读）。</summary>
        [SceneProperty(Category = "Particles", Label = "存活粒子", Order = 10)]
        public int ActiveParticleCount
        {
            get
            {
                int total = 0;
                foreach (var system in _systems) total += system.ActiveCount;
                return total;
            }
        }

        /// <summary>已注册的粒子系统数量（只读）。</summary>
        [SceneProperty(Category = "Particles", Label = "注册系统数", Order = 11)]
        public int RegisteredSystemCount => _systems.Count;

        /// <summary>创建全局粒子组件并订阅场景切换。</summary>
        public ParticleWorld(EngineGame game) : base(game)
        {
            _game = game ?? throw new ArgumentNullException(nameof(game));
            Instance = this;
            _game.SceneStackChanged += OnSceneChanged;
        }

        internal void Register(ParticleSystem system)
        {
            if (system != null) _systems.Add(system);
        }

        internal void Unregister(ParticleSystem system)
        {
            if (system != null) _systems.Remove(system);
        }

        private void OnSceneChanged(object? sender, EventArgs e)
        {
            if (!ClearOnSceneChange) return;
            foreach (var system in new List<ParticleSystem>(_systems))
            {
                try { system.Clear(); } catch { /* 场景销毁中的系统忽略 */ }
            }
        }

        /// <inheritdoc />
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _game.SceneStackChanged -= OnSceneChanged;
                _systems.Clear();
                if (ReferenceEquals(Instance, this)) Instance = null;
            }
            base.Dispose(disposing);
        }
    }
}

