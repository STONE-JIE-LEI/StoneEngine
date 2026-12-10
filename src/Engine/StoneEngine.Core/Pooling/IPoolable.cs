using System;

namespace StoneEngine.Core.Pooling
{
    /// <summary>
    /// 对象池元素契约。实现此接口的类可以被 ObjectPool 复用：
    /// - Rent 后会调用 <see cref="OnRentedFromPool"/>，用于恢复「激活」状态；
    /// - Return 后会调用 <see cref="OnReturnedToPool"/>，用于清空引用、重置运行时状态，避免内存泄漏。
    ///
    /// ⚠️ <b>节点（Node 子类）首选：继承 <c>PooledNode2D</c> 而不是手动实现本接口。</b>
    /// 请在项目中查找 <seealso href="T:StoneEngine.Nodes.PooledNode2D">PooledNode2D</seealso>，它已经把所有
    /// 「高频池化踩坑点」封装成"两个虚方法 + 共享资源 helper"：
    /// <c>BuildStructure()</c> 结构构建（只跑 1 次，防 AddComponent 爆炸）+
    /// <c>ResetRuntimeState(reason)</c> 状态复位（Rented/Returned/FirstBuild 分别处理），
    /// 以及字体/纹理/任意资产的类型级共享缓存（<c>LoadSharedBuiltinFont / LoadSharedTexture / GetOrCreateSharedAsset</c>），
    /// 自动避免"200 假人 × 每假人 new 1 份 16MB TTF + 多张贴图字形图集 → OOM"这类典型泄漏。
    ///
    /// <b>如果你一定要直接继承 Node 并手动实现 IPoolable，必须严格遵守以下规范，否则极容易 120 个对象就崩坏、200 个对象 OOM：</b>
    /// <list type="number">
    /// <item>
    /// <term>结构只构建 1 次：<c>Initialize()</c> 永远加守卫</term>
    /// <description>
    /// 对象池 Rent 会复位 Node.Initialize 的已初始化标记 → 引擎会再跑一次 InitializeSubtree，
    /// 于是如果你在 Initialize 里每次都 <c>AddComponent&lt;Sprite&gt;() / AddChild() / RigidBody2D / Animator / Text</c>，
    /// 多次 Rent/Return 后同一节点会叠加 N 套组件 → 渲染管线 Drawable 爆炸、
    /// 物理 World.BodyList 只增不减、GPU 纹理引用堆积、假人 120 不可见、200 OutOfMemory。
    /// <code>
    /// public override void Initialize()
    /// {
    ///     base.Initialize();
    ///     if (_sprite != null) { /* 只复位 HP/位置/动画，return! */ return; }
    ///     // ↓ 结构构建 ↓
    ///     _sprite = AddComponent&lt;Sprite&gt;();
    ///     AddComponent&lt;RigidBody2D&gt;().WithBox(100,100).AsDynamic();
    ///     AddChild(_hpBar); /* 子节点 */
    /// }
    /// </code>
    /// </description>
    /// </item>
    /// <item>
    /// <term>共享纹理/字体/动画 Clips：写 static 字典 + 双检锁</term>
    /// <description>
    /// 以下 API **默认不是进程级缓存**：<c>FontLoader.LoadBuiltinFont(size, factor)</c>（每次解包 16MB TTF +
    /// 新建 2~4 张 2048×2048 RGBA 字形图集 → 单实例 ≈ 20-80MB）、
    /// <c>Texture2D.FromStream(gd, stream)</c>（每次 new 一份 GPU 纹理）、
    /// <c>AnimationClip.CreateFromTextures</c>（每次 new Frame[]）。
    /// 必须在你的类里写 static Dictionary 双检锁，同一资源只加载一次。
    /// 200 个假人如果每只 new 一份 24px/×3 内置字体，光字体就要吃 4-16GB，是 OutOfMemoryException 头号元凶。
    /// </description>
    /// </item>
    /// <item>
    /// <term>RegisterPool 永远填 maxIdle，禁止用默认的 int.MaxValue</term>
    /// <description>
    /// maxIdle = ∞ 意味着"生成过多少，池就永久持有多少"——Node 子树、Sprite、RigidBody2D、
    /// 子节点、文本全部都留在 ConcurrentStack 上永不回收。短期 200 Dummy 正常、
    /// 长期跑几轮 Rent/Return 后工作集会悄悄膨胀到几 GB，最后在任意一次大分配时 OOM。
    /// 推荐值：单体敌人 64~128、子弹 256~512、Boss/精英 4~8。
    /// </description>
    /// </item>
    /// <item>
    /// <term>归还顺序：先注销组件（Enabled=false），再从父节点 RemoveChild</term>
    /// <description>
    /// 顺序反了 → Node 脱离父链后 <c>MountNode.OwnerScene</c> 向上递归找不到 <c>_ownerScene</c> →
    /// RigidBody2D.OnDisable → PhysicsController.Unregister 拿不到 ScenePhysicsBinding →
    /// <c>World.Remove(Body)</c> 静默跳过 → Body 永远留在 World.BodyList 被 Step 求解 →
    /// 碰撞体残留 / 空节点抖动 / 假人越堆越慢。
    /// Node 基类的 <c>OnReturnedToPool()</c> 已按"先复位组件、再 RemoveChild"顺序实现，
    /// 子类重写时必须先 <c>base.OnReturnedToPool()</c>，不要自行调换。
    /// </description>
    /// </item>
    /// <item>
    /// <term>热循环不要写 async void + Task.Delay（闪红、冷却等）</term>
    /// <description>
    /// 200 个实例同时闪红 = 200 个 async 状态机 + 200 个 Timer Queue 条目。GC 压力 + 线程池抖动让
    /// 本就接近阈值的内存更早崩溃。请改成"在 IUpdateable.Update(GameTime) 里用 float timer + int phase 同步推进"的零分配写法。
    /// </description>
    /// </item>
    /// </list>
    /// </summary>
    public interface IPoolable
    {
        /// <summary>当前实例是否正处于「出租中 / 正在使用」状态；由对象池内部维护，外部实现只负责可读回传。</summary>
        bool IsInUse { get; set; }

        /// <summary>从对象池取出时由池调用。实现者可在此恢复启用状态、重放初始化延迟逻辑、清空销毁标记等。</summary>
        void OnRentedFromPool();

        /// <summary>归还对象池时由池调用。实现者必须在此清空运行时引用（订阅、缓存、委托链），以避免 GC 压力与泄漏。</summary>
        void OnReturnedToPool();
    }
}
