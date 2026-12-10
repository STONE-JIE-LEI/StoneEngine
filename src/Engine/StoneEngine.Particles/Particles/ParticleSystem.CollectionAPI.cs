using System;
using System.Collections.Generic;
using System.Linq;

namespace StoneEngine.Particles
{
    /// <summary>
    /// <b>ParticleSystem 的集合访问分类</b>（partial）：发射器的读取与移除。
    /// <para>
    /// 2026-12-02 起 <c>ParticleSystem.Emitters</c> 为 <c>internal</c>：
    /// 直接暴露 <c>List&lt;ParticleEmitter&gt;</c> 会让外部 <c>Clear()</c> 掉全部发射器，
    /// 绕过渲染器关联与存档写入；发射器被移除后，正在飞的粒子失去回收路径。
    /// </para>
    /// <para>
    /// 增加发射器仍走 <c>AddEmitter</c> / <c>AddEmitterData</c>（它们已带配置深拷贝语义）。
    /// 本类只补读取与移除，返回值一律是快照。
    /// </para>
    /// </summary>
    public sealed partial class ParticleSystem
    {
        /// <summary>全部发射器（<b>快照</b>，添加序）。</summary>
        public IReadOnlyList<ParticleEmitter> GetEmitters() => Emitters.ToArray();

        /// <summary>按下标取发射器；越界返回 null。</summary>
        public ParticleEmitter? GetEmitterAt(int index)
        {
            if (index < 0 || index >= Emitters.Count) return null;
            return Emitters[index];
        }

        /// <summary>移除指定发射器（按实例）；成功返回 true。</summary>
        /// <param name="emitter">要移除的发射器。</param>
        public bool RemoveEmitter(ParticleEmitter emitter)
        {
            if (emitter == null) return false;
            return Emitters.Remove(emitter);
        }

        /// <summary>移除全部发射器（<b>结构重建专用</b>：已发射粒子不会保留）。</summary>
        public void ClearEmitters() => Emitters.Clear();
    }
}
