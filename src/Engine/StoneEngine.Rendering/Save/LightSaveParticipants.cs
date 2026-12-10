using StoneEngine.Core;
using StoneEngine.Rendering.Lighting;
using Microsoft.Xna.Framework;

namespace StoneEngine.Rendering.Save
{
    /// <summary>
    /// <see cref="ILight2D"/> 家族的存档参与者基类：统一处理全部光源共有的光照参数。
    /// <para>
    /// 公共字段：颜色、照度（lux）、色温、衰减方式、阴影开关与质量（强度/密度/柔和度）。
    /// 光照最终颜色由 <c>Color × 色温 → 强度</c> 推导，故只需保存这三个源字段。
    /// </para>
    /// <para>
    /// 位置相关字段（Position/Rotation/Scale）由子类 <see cref="PositionalLightSaveParticipantBase{TLight}"/>
    /// 补充——<see cref="DirectionalLight"/> 无位置概念，走非位置基类分支。
    /// </para>
    /// <para>顺序 200：位于几何组件（Transform 0 / 渲染 100）之后，保证变换已就绪。</para>
    /// </summary>
    /// <typeparam name="TLight">具体光源组件类型。</typeparam>
    public abstract class LightSaveParticipantBase<TLight> : RenderableSaveParticipantBase<TLight>
        where TLight : class, IRenderableState, ILight2D
    {
        /// <inheritdoc />
        public override int SaveOrder => 200;

        /// <inheritdoc />
        protected override void WriteSpecific(TLight l, ISaveWriter writer, SaveContext context)
        {
            writer.WriteColor(l.Color);
            writer.Write(l.Illumination);
            writer.Write(l.ColorTemperature);
            writer.Write((int)l.AttenuationType);
            writer.Write(l.CastsShadow);
            writer.Write(l.ShadowStrength);
            writer.Write(l.ShadowDensity);
            writer.Write(l.ShadowSoftness);
            WriteLightSpecific(l, writer, context);
        }

        /// <inheritdoc />
        protected override void ReadSpecific(TLight l, ISaveReader reader, SaveContext context)
        {
            l.Color = reader.ReadColor();
            l.SetIllumination(reader.ReadFloat());
            l.SetColorTemperature(reader.ReadFloat());
            l.AttenuationType = (LightAttenuationType)reader.ReadInt32();
            ReadCastsShadow(l, reader.ReadBool());
            ReadShadowQuality(l, reader.ReadFloat(), reader.ReadFloat(), reader.ReadFloat());
            ReadLightSpecific(l, reader, context);
        }

        /// <summary>回写"是否投射阴影"（子类按自身可写属性实现）。</summary>
        /// <param name="light">目标光源。</param>
        /// <param name="value">值。</param>
        protected abstract void ReadCastsShadow(TLight light, bool value);

        /// <summary>回写阴影质量三元组（强度/密度/柔和度）。</summary>
        /// <param name="light">目标光源。</param>
        /// <param name="strength">阴影不透明度。</param>
        /// <param name="density">阴影密度/吸收率。</param>
        /// <param name="softness">半影柔度。</param>
        protected abstract void ReadShadowQuality(TLight light, float strength, float density, float softness);

        /// <summary>写出具体光源类型的特有字段（无特有字段则留空）。</summary>
        protected virtual void WriteLightSpecific(TLight light, ISaveWriter writer, SaveContext context) { }

        /// <summary>读入具体光源类型的特有字段。</summary>
        protected virtual void ReadLightSpecific(TLight light, ISaveReader reader, SaveContext context) { }
    }

    /// <summary>
    /// 带位置的光源（<see cref="PointLight"/> / <see cref="SpotLight"/> / <see cref="TextureLight"/>）参与者基类：
    /// 在 <see cref="LightSaveParticipantBase{TLight}"/> 基础上补充局部变换（位置/旋转/缩放）。
    /// <para>
    /// 额外约束 <see cref="IPositionalLight2D"/>：局部变换定义在泛型基类 <c>Light2DComponent&lt;T&gt;</c> 上，
    /// 不经 <see cref="ILight2D"/> 暴露，故以该非泛型接口统一访问（同 <see cref="IRenderableState"/> 的解法）。
    /// </para>
    /// </summary>
    /// <typeparam name="TLight">具体光源组件类型。</typeparam>
    public abstract class PositionalLightSaveParticipantBase<TLight> : LightSaveParticipantBase<TLight>
        where TLight : class, IRenderableState, ILight2D, IPositionalLight2D
    {
        /// <inheritdoc />
        protected override void WriteLightSpecific(TLight l, ISaveWriter writer, SaveContext context)
        {
            writer.WriteVector2(l.Position);
            writer.Write(l.Rotation);
            writer.WriteVector2(l.Scale);
            WritePositionalSpecific(l, writer, context);
        }

        /// <inheritdoc />
        protected override void ReadLightSpecific(TLight l, ISaveReader reader, SaveContext context)
        {
            l.Position = reader.ReadVector2();
            l.Rotation = reader.ReadFloat();
            l.Scale = reader.ReadVector2();
            ReadPositionalSpecific(l, reader, context);
        }

        /// <summary>写出带位置光源的额外特有字段（如 SpotLight 的内外锥角）。</summary>
        protected virtual void WritePositionalSpecific(TLight light, ISaveWriter writer, SaveContext context) { }

        /// <summary>读入带位置光源的额外特有字段。</summary>
        protected virtual void ReadPositionalSpecific(TLight light, ISaveReader reader, SaveContext context) { }
    }

    /// <summary><see cref="PointLight"/> 存档参与者。</summary>
    public sealed class PointLightSaveParticipant : PositionalLightSaveParticipantBase<PointLight>
    {
        /// <summary>类型键。</summary>
        public const string Key = "Rendering.PointLight";

        /// <inheritdoc />
        public override string SaveTypeKey => Key;

        /// <inheritdoc />
        protected override void ReadCastsShadow(PointLight l, bool value) => l.CastsShadow = value;

        /// <inheritdoc />
        protected override void ReadShadowQuality(PointLight l, float strength, float density, float softness)
        {
            l.ShadowStrength = strength;
            l.ShadowDensity = density;
            l.ShadowSoftness = softness;
        }
    }

    /// <summary><see cref="SpotLight"/> 存档参与者（含内外锥角）。</summary>
    public sealed class SpotLightSaveParticipant : PositionalLightSaveParticipantBase<SpotLight>
    {
        /// <summary>类型键。</summary>
        public const string Key = "Rendering.SpotLight";

        /// <inheritdoc />
        public override string SaveTypeKey => Key;

        /// <inheritdoc />
        protected override void ReadCastsShadow(SpotLight l, bool value) => l.CastsShadow = value;

        /// <inheritdoc />
        protected override void ReadShadowQuality(SpotLight l, float strength, float density, float softness)
        {
            l.ShadowStrength = strength;
            l.ShadowDensity = density;
            l.ShadowSoftness = softness;
        }

        /// <inheritdoc />
        protected override void WritePositionalSpecific(SpotLight l, ISaveWriter writer, SaveContext context)
        {
            writer.Write(l.InnerAngle);
            writer.Write(l.OuterAngle);
        }

        /// <inheritdoc />
        protected override void ReadPositionalSpecific(SpotLight l, ISaveReader reader, SaveContext context)
        {
            l.InnerAngle = reader.ReadFloat();
            l.OuterAngle = reader.ReadFloat();
        }
    }

    /// <summary><see cref="TextureLight"/> 存档参与者（不含纹理资源本身，纹理按资源寻址）。</summary>
    public sealed class TextureLightSaveParticipant : PositionalLightSaveParticipantBase<TextureLight>
    {
        /// <summary>类型键。</summary>
        public const string Key = "Rendering.TextureLight";

        /// <inheritdoc />
        public override string SaveTypeKey => Key;

        /// <inheritdoc />
        protected override void ReadCastsShadow(TextureLight l, bool value) => l.CastsShadow = value;

        /// <inheritdoc />
        protected override void ReadShadowQuality(TextureLight l, float strength, float density, float softness)
        {
            l.ShadowStrength = strength;
            l.ShadowDensity = density;
            l.ShadowSoftness = softness;
        }
    }

    /// <summary>
    /// <see cref="DirectionalLight"/> 存档参与者（全局方向光，无位置概念，含方向）。
    /// </summary>
    public sealed class DirectionalLightSaveParticipant : LightSaveParticipantBase<DirectionalLight>
    {
        /// <summary>类型键。</summary>
        public const string Key = "Rendering.DirectionalLight";

        /// <inheritdoc />
        public override string SaveTypeKey => Key;

        /// <inheritdoc />
        protected override void ReadCastsShadow(DirectionalLight l, bool value) => l.CastsShadow = value;

        /// <inheritdoc />
        protected override void ReadShadowQuality(DirectionalLight l, float strength, float density, float softness)
        {
            l.ShadowStrength = strength;
            l.ShadowDensity = density;
            l.ShadowSoftness = softness;
        }

        /// <inheritdoc />
        protected override void WriteLightSpecific(DirectionalLight l, ISaveWriter writer, SaveContext context)
            => writer.WriteVector2(l.Direction);

        /// <inheritdoc />
        protected override void ReadLightSpecific(DirectionalLight l, ISaveReader reader, SaveContext context)
            => l.Direction = reader.ReadVector2();
    }
}
