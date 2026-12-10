using System;
using StoneEngine.Core;

namespace StoneEngine.Particles
{
    /// <summary>
    /// 粒子发射器集合：管理 <see cref="ParticleSystem"/> 持有的全部 <see cref="ParticleEmitter"/>。
    /// <para>
    /// ★ 2026-12-02（P0）：继承 <see cref="EngineCollection{T}"/>，获得
    /// <c>Added / Removed / Replaced / Cleared</c> 四个变更事件 —— 发射器增删会改变粒子输出，
    /// 变更从此可观测；<c>ValidateInsert</c> 拒绝空发射器。
    /// </para>
    /// <para>
    /// <b>为什么需要专用集合</b>：旧实现是 <c>public List&lt;ParticleEmitter&gt;</c>，
    /// 外部拿到即可 <c>Clear()</c> / <c>RemoveAt()</c> —— 绕过发射器与渲染器/存档的关联维护，
    /// 且发射器被移除后其正在飞的粒子没有回收路径。
    /// 属性已改 <c>internal</c>，外部读走 <c>GetEmitters() / EmitterCount / GetEmitterAt()</c>，
    /// 增删走 <c>AddEmitter / AddEmitterData / RemoveEmitter</c>。
    /// </para>
    /// </summary>
    public class ParticleEmitterCollection : EngineCollection<ParticleEmitter>
    {
        /// <summary>插入前校验：拒绝空发射器。</summary>
        /// <param name="item">待加入的发射器。</param>
        protected override void ValidateInsert(ParticleEmitter item)
        {
            if (item == null) throw new ArgumentNullException(nameof(item));
        }
    }
}
