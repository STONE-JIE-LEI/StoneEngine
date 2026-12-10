using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Core;
using StoneEngine.Core.Pooling;
using StoneEngine.Nodes;
using StoneEngine.Rendering.Sprites;
using StoneEngine.Rendering.Text;


namespace StoneEngine.Nodes
{
    /// <summary>
    /// 推荐所有"高频生成/销毁 + 参与对象池 + 需要加载纹理/字体/动画"的节点继承此基类。
    /// 相比直接继承 <see cref="Node"/>，PooledNode2D 提供三类开箱即用的防护：
    ///
    /// <list type="number">
    /// <item>
    /// <term>结构只构建一次的守卫</term>
    /// <description>
    /// 对象池 Rent 会复位 Initialize 标记 → 引擎重新跑 InitializeSubtree。
    /// 若子类在 Initialize 里每次都 <c>AddComponent&lt;Sprite/Animator/RigidBody2D/Text&gt;()</c>，
    /// 多次 Rent/Return 后就会**组件叠加爆炸 → 内存泄漏 → 假人 120 个崩坏 / 200 个 OOM**。
    /// PooledNode2D 用 <see cref="IsStructureBuilt"/> 统一接管：首次跑
    /// <see cref="BuildStructure"/>，之后 Rent 仅跑 <see cref="ResetRuntimeState"/>。
    /// 子类只要把"结构构建"和"状态复位"正确分开实现，就再也不会踩这个坑。
    /// </description>
    /// </item>
    /// <item>
    /// <term>类型级共享资源缓存（防每实例 new 同一份 GPU 资源）</term>
    /// <description>
    /// <list type="bullet">
    /// <item>字体：<see cref="LoadSharedBuiltinFont"/> — 同 (size, factor) 只 Load 一次。
    ///   防 200 Dummy × 24px font 每实例 new 一份 FontStashSharpFont（原 FontLoader.LoadBuiltinFont
    ///   每个调用都会解包 ~16MB TTF + 新建 2~4 张 2048×2048 RGBA 字形图集 → 轻松 GB 级崩溃）。</item>
    /// <item>纹理：<see cref="LoadSharedTexture"/> — 同磁盘路径只 FromStream/rm.Load 一次。</item>
    /// <item>任意其他资产：<see cref="GetOrCreateSharedAsset{TCache,TValue}"/> — 供 AnimationClip /
    ///   SpriteFont / 音效描述 / 配置对象等复用同一缓存机制。</item>
    /// </list>
    /// 所有缓存都使用"类型参数作命名空间 + 双检锁"：<c>Enemy : PooledNode2D</c> 和
    /// <c>Bullet : PooledNode2D</c> 的缓存互不干扰，但同一个 Enemy 的所有实例共享。
    /// </description>
    /// </item>
    /// <item>
    /// <term>对象池生命周期钩子默认正确实现</term>
    /// <description>
    /// <see cref="IPoolable.IsInUse"/> / <see cref="OnRentedFromPool"/> / <see cref="OnReturnedToPool"/>
    /// 默认调用 <see cref="ResetRuntimeState"/>（和 Node 基类的归还逻辑不冲突 — 归还顺序已由 Node 保证）。
    /// 此外提供推荐的池化元数据：<see cref="DefaultMaxIdle"/> / <see cref="DefaultPreallocate"/>，
    /// 便于在 Controller 里用一行 API 注册池，避免"maxIdle=∞ 导致池永久囤积到生成过的最大数量"。
    /// </description>
    /// </item>
    /// </list>
    ///
    /// 如果因架构原因必须直接继承 Node，请阅读本基类代码并参照 <b>Node 直接子类规范写法</b>（参见
    /// <see cref="IPoolable"/>、<see cref="ObjectPoolManager"/>、<see cref="Node.Initialize"/> 的注释文档）：
    /// <list type="bullet">
    /// <item>结构构建（AddComponent / AddChild）永远加守卫：<c>if (_sprite != null) return;</c></item>
    /// <item>共享纹理/字体必须写 static 字典 + 双检锁（进程同 key 只加载一次）</item>
    /// <item>RegisterPool 永远填 maxIdle（别用 int.MaxValue）、填 preallocate</item>
    /// </list>
    /// </summary>
    public abstract class PooledNode2D : Node, IPoolable
    {
        // ============================================================
        //  推荐池化参数（子类可重写）
        // ============================================================

        /// <summary>
        /// 推荐给 <see cref="ObjectPoolManager.RegisterPool{T}(int,int,System.Func{T},System.Action{T},System.Action{T},string)"/>
        /// 的 <c>maxIdle</c> 默认值：超过阈值的归还会走 Dispose 真正释放，避免池永久囤积到历史峰值。
        /// 子类可按需重写（比如子弹设 256、Boss 设 4）。
        /// </summary>
        public virtual int DefaultMaxIdle => 128;

        /// <summary>推荐 preallocate：预热实例数量（避免首波生成卡顿/GC）。</summary>
        public virtual int DefaultPreallocate => 8;

        // ============================================================
        //  IPoolable 接口（显式实现 + override 基类同名虚方法，子类重写 OnResetState 即可）
        // ============================================================

        bool IPoolable.IsInUse { get; set; }

        /// <inheritdoc />
        /// <remarks>
        /// ⚠️ 必须写 <c>override</c> 而非 <c>new virtual</c>：
        /// 若用同名隐藏（new virtual），Node 基类的 OnRentedFromPool 将永不执行 →
        /// 不会重设 _parent、不会重置组件 Init/Load 标记、不会把组件 Visible/Enabled 还原回
        /// 激活态 → 假人第二次 Rent 后仍然显示为"已归还的黑/不可见 / 未加载组件"，且
        /// IPoolable 接口调用因隐式实现会优先命中本类 new virtual 方法。
        /// </remarks>
        public override void OnRentedFromPool()
        {
            // ① 先跑 Node 基类：
            //   - 挂 _isPooledReentry
            //   - 重设 _parent = null / Enabled=true / TimeScale=1
            //   - ResetComponentsForPoolingRecursive(initializing:false)：
            //       • 所有带 Visible 的组件反射恢复 Visible=true
            //       • 所有 Component / IHasEnabled Enabled=true → RigidBody2D 再次挂回物理世界
            //   - ResetInitializationMarkersForPooling → 组件的 HasLoad/Init 标记清除（允许
            //     NodeTree.InitializeSubtree 重跑 LoadContent + Initialize 而不重复挂载事件）
            base.OnRentedFromPool();

            // ② 再补业务层"运行时状态复位"，保证用户改 HP / FlashPhase / 速度等 100% 清。
            ResetRuntimeState(reason: PooledResetReason.Rented);
        }

        /// <inheritdoc />
        /// <remarks>
        /// ⚠️ 必须写 <c>override</c> 而非 <c>new virtual</c>：
        /// 否则 Node 基类的 OnReturnedToPool 将永不执行 →
        ///   - 不会把节点 Enabled 置 false（当前帧仍会被 Update 走到）
        ///   - 不会把 IRenderable.Visible 置 false（画面持续残留，"归还后还看得见"）
        ///   - 不会把 RigidBody2D.Enabled 置 false（Body 永远留在物理世界 → 碰撞方块仍在）
        ///   - 不会调用 parent.RemoveChild → 节点仍挂在父链上 → 即"点归还仍在场景"的核心根因。
        /// </remarks>
        public override void OnReturnedToPool()
        {
            // ① 先跑 Node 基类（顺序已严格保证，**必须先**）：
            //   1) Enabled=false
            //   2) ResetComponentsForPoolingRecursive(initializing:true)
            //       → IRenderable.Visible=false；Component.Enabled=false；RigidBody2D.Enabled=false
            //         （OwnerScene 此时仍可查到，物理系统的 World.Remove(Body) 才能命中）
            //   3) parent.RemoveChild(this) → NodeTree 非遍历期同步摘除 / 遍历期排队 Drain
            //      → UnloadContent / UnsubscribeNode → RenderManager 不再收集
            base.OnReturnedToPool();

            // ② 再补业务侧复位：比如把自定义组件的运行时状态清零、清定时器等。
            ResetRuntimeState(reason: PooledResetReason.Returned);
        }

        // ============================================================
        //  Initialize 守卫（防组件叠加爆炸）
        // ============================================================

        /// <summary>
        /// 是否已经构建过组件/子节点结构。由 <see cref="Initialize"/> 管理：首次 false→true，
        /// 之后对象池复用（再跑 Initialize）时走 <see cref="ResetRuntimeState(PooledResetReason)"/> 跳过构建。
        /// </summary>
        protected bool IsStructureBuilt { get; private set; }

        protected override void InitializeCore()
        {
            base.InitializeCore();

            if (!IsStructureBuilt)
            {
                BuildStructure();
                IsStructureBuilt = true;
                // 首次构建完后，顺便把运行时状态复位一遍（保证与池复用路径一致，避免遗漏）
                ResetRuntimeState(reason: PooledResetReason.FirstBuild);
            }
            else
            {
                // 对象池复用路径：Node 基类已经触发完组件重 Enable 与 OnEnable；
                // 这里只做"运行时字段/子组件状态"复位。
                ResetRuntimeState(reason: PooledResetReason.Rented);
            }
        }

        /// <summary>
        /// 子类重写：只在这里构建**结构**（AddComponent / AddChild）。
        /// 警告：本方法在节点生命周期内**只执行 1 次**，之后对象池复用永远不会再进，
        /// 所以绝对不要在这里写"重置 HP / 重置位置 / 切动画到 idle"等状态类代码——
        /// 这些放在 <see cref="ResetRuntimeState(PooledResetReason)"/> 里。
        /// </summary>
        protected abstract void BuildStructure();

        /// <summary>
        /// 子类重写：在"首次构建完成 / 从池借出 / 归还入池"时机复位运行时状态。
        /// 典型：HP=MaxHP、Invincible=false、动画切 idle、闪红相位归零、
        /// 伤害值 label 重渲染、RigidBody2D 位置/速度清零。
        /// 注意：不要在这里 AddComponent/AddChild（那些应该在 <see cref="BuildStructure"/> 里只做一次）。
        /// </summary>
        protected abstract void ResetRuntimeState(PooledResetReason reason);

        // ============================================================
        //  类型级共享资源助手（"每个子类一个独立的静态字典"）
        // ============================================================
        //
        //  使用 open-generic static + 双检锁：
        //    class Enemy : PooledNode2D   →  _AssetCache<Enemy>.ByKey<string,Texture2D>   单独一份
        //    class Bullet : PooledNode2D  →  _AssetCache<Bullet>.ByKey<string,Texture2D>  单独一份
        //  避免不同类纹理 key 相同导致互串，也避免在每个子类里重复写 static Dictionary。

        private static class _AssetCache<TOf> where TOf : PooledNode2D
        {
            public static readonly object Gate = new object();
            // 二级字典：key = (typeof(TKey).AssemblyQualifiedName + ":" + typeof(TValue).AssemblyQualifiedName)
            // → 避免同一个 TOf 下 Texture2D/Font/AnimationClip 等不同 TValue 使用相同字符串 key 发生碰撞。
            public static readonly Dictionary<(Type KeyType, Type ValueType), object> TypedStores = new();
        }

        /// <summary>
        /// 通用共享资产查找：对当前子类 <typeparamref name="TOf"/> 的所有实例共享一份缓存。
        /// 命中即返回；未命中走 <paramref name="factory"/> 创建并写入缓存（内部双检锁，线程安全）。
        /// 可用于缓存 AnimationClip / SpriteFont / 自定义配置表 / 音效描述等。
        ///
        /// <example>
        /// 在 Enemy.LoadContent 里：<code>
        ///   _idleClip = GetOrCreateSharedAsset&lt;Enemy, string, AnimationClip&gt;(
        ///       "clip.idle", _ => AnimationClip.CreateFromTextures(...));
        /// </code>
        /// </example>
        /// </summary>
        protected static TValue GetOrCreateSharedAsset<TOf, TKey, TValue>(TKey key, Func<TKey, TValue> factory)
            where TOf : PooledNode2D
            where TValue : class
        {
            if (key == null) throw new ArgumentNullException(nameof(key));
            if (factory == null) throw new ArgumentNullException(nameof(factory));

            Dictionary<TKey, TValue>? store;
            var gate = _AssetCache<TOf>.Gate;
            lock (gate)
            {
                var typedKey = (typeof(TKey), typeof(TValue));
                if (!_AssetCache<TOf>.TypedStores.TryGetValue(typedKey, out var box) || box == null)
                {
                    store = new Dictionary<TKey, TValue>();
                    _AssetCache<TOf>.TypedStores[typedKey] = store;
                }
                else
                {
                    store = (Dictionary<TKey, TValue>)box;
                }

                if (store.TryGetValue(key, out var existing) && existing != null)
                    return existing;

                // Texture2D / Font 等常常需要从磁盘读，factory 可能耗时，仍放在同一个 lock 里：
                // - 通常只在首个实例加载时阻塞一次，后面全命中
                // - 保持双检锁语义：factory 只跑一次，防止重复 new 多份 GPU 资源
                var created = factory(key) ?? throw new InvalidOperationException(
                    $"[PooledNode2D] 共享资产 factory 返回 null：TOf={typeof(TOf).Name} key={key}");
                store[key] = created;
                return created;
            }
        }

        /// <summary>加载共享 2D 纹理：对当前子类按磁盘唯一路径缓存（只 FromStream/rm.Load 一次）。</summary>
        /// <typeparam name="TOf">子类自身（用于切分缓存命名空间）</typeparam>
        /// <param name="diskPath">磁盘绝对路径（作为缓存 key）</param>
        /// <param name="resKey">资源管理器 key（可选，不使用传 null）</param>
        /// <param name="resPath">资源管理器 path（可选，不使用传 null）</param>
        /// <param name="ownerScene">所在 Scene，用于拿 GraphicsDevice / IResourceManager</param>
        protected static Texture2D LoadSharedTexture<TOf>(string diskPath, string? resKey, string? resPath, Scene ownerScene)
            where TOf : PooledNode2D
        {
            return GetOrCreateSharedAsset<TOf, string, Texture2D>(diskPath, _ =>
            {
                GraphicsDevice? gd = ownerScene?.Game?.GraphicsDevice;
                IResourceManager? rm = ownerScene?.Game?.GetService<IResourceManager>();

                Texture2D? tex = null;
                if (rm != null && !string.IsNullOrEmpty(resKey) && !string.IsNullOrEmpty(resPath) && File.Exists(diskPath))
                {
                    try
                    {
                        rm.Register<Texture2D>(resKey!, resPath!);
                        tex = rm.Load<Texture2D>(resKey!);
                    }
                    catch { tex = null; }
                }
                if (tex == null && gd != null && File.Exists(diskPath))
                {
                    using var s = File.OpenRead(diskPath);
                    tex = Texture2D.FromStream(gd, s);
                }
                if (tex == null)
                {
                    // 兜底：单像素白纹理（Sprite.GetPixel 返回静态共享 Texture2D，不产生新分配）
                    tex = Sprite.GetPixel();
                }
                return tex;
            });
        }

        /// <summary>
        /// 加载共享内置（SourceHanSans）字体：对当前子类按 (sizePx, factor) 缓存一份，
        /// 避免每实例 new FontStashSharpFont（每实例 ~20-80MB 原生+托管+GPU，是 OOM 头号元凶）。
        /// </summary>
        protected static FontStashSharpFont LoadSharedBuiltinFont<TOf>(float sizePx, float fontResolutionFactor = 1f)
            where TOf : PooledNode2D
        {
            // key 用可翻译为字符串的稳定形式（浮点拼 "R" 格式保证往返一致）。
            string key = sizePx.ToString("R") + ";" + fontResolutionFactor.ToString("R");
            return GetOrCreateSharedAsset<TOf, string, FontStashSharpFont>(key, _ =>
            {
                var f = FontLoader.LoadBuiltinFont(sizePx, fontResolutionFactor);
                return f;
            });
        }
    }

    /// <summary>
    /// 描述 <see cref="PooledNode2D.ResetRuntimeState(PooledResetReason)"/> 被调用的原因，
    /// 便于子类在"首次构建 vs 池借出 vs 池归还"之间做差异化复位（比如归还时可以不清 HP、只清临时相位）。
    /// </summary>
    public enum PooledResetReason
    {
        /// <summary>第一次实例被 new 出（对象池预热也会走这个）。</summary>
        FirstBuild,
        /// <summary>对象池调用 <c>Rent()</c>，节点即将被挂进 Scene。</summary>
        Rented,
        /// <summary>节点被归还入池（结构仍保留以复用，只是运行时状态需要归零）。</summary>
        Returned,
    }
}
