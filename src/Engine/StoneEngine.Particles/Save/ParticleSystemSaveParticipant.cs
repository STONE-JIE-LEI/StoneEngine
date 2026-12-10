using StoneEngine.Core;
using Microsoft.Xna.Framework;
using System;
using System.Collections.Generic;

namespace StoneEngine.Particles.Save
{
    /// <summary>
    /// <see cref="ParticleSystem"/> 存档参与者（无状态单例）。
    /// <para>
    /// <b>持久化策略</b>：粒子系统由「配置（<see cref="ParticleEmitterData"/>）」+「运行期粒子池」组成。
    /// 存档只承载<b>发射器配置</b>（形状/速度/寿命/颜色/生命周期曲线等纯数据），
    /// 因为 <c>ParticleEmitterData</c> 的注释已明确声明其为「可二进制落盘」的纯配置对象。
    /// </para>
    /// <para>
    /// <b>不</b>持久化：存活粒子（<c>AliveCount</c> 与粒子缓冲）。读档后粒子池为空，
    /// 由各发射器按 <c>EmissionRate</c> 自然重新填充 —— 视觉上是"粒子效果重启"，
    /// 与 Terraria 等游戏读档表现一致。
    /// </para>
    /// <para>
    /// <b>不</b>持久化 <see cref="ParticleEmitterData.TextureUri"/> 之外的一切资源引用
    /// （纹理由内容系统按 URI 解析）。
    /// </para>
    /// <para>顺序 180：在渲染(100)/物理(150)/动画(16x)/触发(17x) 之后。</para>
    /// </summary>
    public sealed class ParticleSystemSaveParticipant : SaveParticipantBase
    {
        /// <summary>类型键。</summary>
        public const string Key = "Particles.ParticleSystem";

        private const byte LocalVersion = 1;

        /// <inheritdoc />
        public override string SaveTypeKey => Key;

        /// <inheritdoc />
        public override int SaveOrder => 180;

        /// <inheritdoc />
        public override Type TargetType => typeof(ParticleSystem);

        /// <inheritdoc />
        public override void OnSave(object target, ISaveWriter writer, SaveContext context)
        {
            var ps = (ParticleSystem)target;
            writer.Write(LocalVersion);

            // 世界基准点（可空）
            writer.Write(ps.Position.HasValue);
            if (ps.Position.HasValue) writer.WriteVector2(ps.Position.Value);

            writer.Write(ps.Emitters.Count);
            foreach (ParticleEmitter em in ps.Emitters)
                WriteEmitter(em.Data, writer);
        }

        /// <inheritdoc />
        public override void OnLoad(object target, ISaveReader reader, SaveContext context)
        {
            var ps = (ParticleSystem)target;
            reader.ReadByte();   // LocalVersion

            ps.Position = reader.ReadBool() ? reader.ReadVector2() : null;

            int count = reader.ReadInt32();
            if (count != ps.Emitters.Count)
            {
                context.Warn($"[Save] ParticleSystem 发射器数量不一致（存档 {count} / 骨架 {ps.Emitters.Count}），"
                    + "按索引覆盖前 min(两者) 个，其余沿用骨架。");
            }

            int n = Math.Min(count, ps.Emitters.Count);
            for (int i = 0; i < n; i++)
            {
                // 覆盖写入已有发射器的配置（保留其运行时粒子缓冲实例）
                ReadEmitterInto(ps.Emitters[i].Data, reader);
            }

            // 忽略存档中多余的发射器配置（保持骨架为准）
            for (int i = n; i < count; i++) SkipEmitter(reader);
        }

        private static void WriteEmitter(ParticleEmitterData d, ISaveWriter writer)
        {
            writer.Write(d.MaxParticles);
            writer.Write(d.BurstCount);
            writer.Write(d.TextureUri ?? string.Empty);

            writer.Write(d.SourceRect.HasValue);
            if (d.SourceRect.HasValue) writer.WriteRectangle(d.SourceRect.Value);

            writer.Write(d.EmissionRate);
            writer.Write((int)d.Shape);
            writer.WriteVector2(d.Offset);
            writer.Write(d.Radius);
            writer.Write(d.RingInnerRatio);
            writer.WriteVector2(d.Direction);
            writer.Write(d.SpreadDeg);
            writer.Write(d.SpeedMin);
            writer.Write(d.SpeedMax);
            writer.Write(d.GravityScale);
            writer.Write(d.Damping);
            writer.Write(d.StartSizeMin);
            writer.Write(d.StartSizeMax);
            writer.Write(d.EndSizeMin);
            writer.Write(d.EndSizeMax);
            writer.Write(d.LifeMin);
            writer.Write(d.LifeMax);
            writer.WriteColor(d.StartColorMin);
            writer.WriteColor(d.StartColorMax);
            writer.WriteColor(d.EndColorMin);
            writer.WriteColor(d.EndColorMax);
            writer.Write(d.Additive);
            writer.Write(d.RandomRotation);
            writer.Write(d.AngularVelocityMin);
            writer.Write(d.AngularVelocityMax);

            WriteLifecycle(d.Lifecycle, writer);
        }

        private static void ReadEmitterInto(ParticleEmitterData d, ISaveReader reader)
        {
            d.MaxParticles = reader.ReadInt32();
            d.BurstCount = reader.ReadInt32();
            string uri = reader.ReadString();
            d.TextureUri = string.IsNullOrEmpty(uri) ? null : uri;

            d.SourceRect = reader.ReadBool() ? reader.ReadRectangle() : null;

            d.EmissionRate = reader.ReadFloat();
            d.Shape = (EmissionShape)reader.ReadInt32();
            d.Offset = reader.ReadVector2();
            d.Radius = reader.ReadFloat();
            d.RingInnerRatio = reader.ReadFloat();
            d.Direction = reader.ReadVector2();
            d.SpreadDeg = reader.ReadFloat();
            d.SpeedMin = reader.ReadFloat();
            d.SpeedMax = reader.ReadFloat();
            d.GravityScale = reader.ReadFloat();
            d.Damping = reader.ReadFloat();
            d.StartSizeMin = reader.ReadFloat();
            d.StartSizeMax = reader.ReadFloat();
            d.EndSizeMin = reader.ReadFloat();
            d.EndSizeMax = reader.ReadFloat();
            d.LifeMin = reader.ReadFloat();
            d.LifeMax = reader.ReadFloat();
            d.StartColorMin = reader.ReadColor();
            d.StartColorMax = reader.ReadColor();
            d.EndColorMin = reader.ReadColor();
            d.EndColorMax = reader.ReadColor();
            d.Additive = reader.ReadBool();
            d.RandomRotation = reader.ReadFloat();
            d.AngularVelocityMin = reader.ReadFloat();
            d.AngularVelocityMax = reader.ReadFloat();

            ReadLifecycle(d.Lifecycle, reader);
        }

        /// <summary>跳过一份发射器配置（存档含骨架没有的多余发射器时使用）。</summary>
        private static void SkipEmitter(ISaveReader reader)
        {
            var scratch = new ParticleEmitterData();
            ReadEmitterInto(scratch, reader);
        }

        // ==================== 生命周期曲线 ====================

        private static void WriteLifecycle(ParticleLifecycle lc, ISaveWriter writer)
        {
            WriteCurve(lc.SizeMultiplier, writer);
            WriteCurve(lc.SpeedMultiplier, writer);
            WriteCurve(lc.RotationOffset, writer);
            WriteGradient(lc.ColorOverLife, writer);
        }

        private static void ReadLifecycle(ParticleLifecycle lc, ISaveReader reader)
        {
            lc.SizeMultiplier = ReadCurve(reader);
            lc.SpeedMultiplier = ReadCurve(reader);
            lc.RotationOffset = ReadCurve(reader);
            lc.ColorOverLife = ReadGradient(reader);
        }

        private static void WriteCurve(ParticleCurve c, ISaveWriter writer)
        {
            writer.Write((int)c.Interpolation);
            writer.Write(c.Keys.Count);
            foreach (ParticleCurveKey k in c.Keys)
            {
                writer.Write(k.Time);
                writer.Write(k.Value);
            }
        }

        private static ParticleCurve ReadCurve(ISaveReader reader)
        {
            var curve = new ParticleCurve { Interpolation = (ParticleCurveInterpolation)reader.ReadInt32() };
            int count = reader.ReadInt32();
            for (int i = 0; i < count; i++)
            {
                float t = reader.ReadFloat();
                float v = reader.ReadFloat();
                curve.AddKey(t, v);
            }
            return curve;
        }

        private static void WriteGradient(ParticleGradient g, ISaveWriter writer)
        {
            writer.Write(g.Keys.Count);
            foreach (ParticleGradientKey k in g.Keys)
            {
                writer.Write(k.Time);
                writer.WriteColor(k.Color);
            }
        }

        private static ParticleGradient ReadGradient(ISaveReader reader)
        {
            var grad = new ParticleGradient();
            int count = reader.ReadInt32();
            for (int i = 0; i < count; i++)
            {
                float t = reader.ReadFloat();
                Color c = reader.ReadColor();
                grad.AddKey(t, c);
            }
            return grad;
        }
    }
}
