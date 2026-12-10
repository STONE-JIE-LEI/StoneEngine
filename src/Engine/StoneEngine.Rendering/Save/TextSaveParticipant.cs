using StoneEngine.Core;
using StoneEngine.Rendering.Text;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace StoneEngine.Rendering.Save
{
    /// <summary>
    /// <see cref="Text.Text"/> 存档参与者（无状态单例）。
    /// <para>
    /// 持久化：文本内容、颜色与不透明度、对齐方式、翻转、效果、局部变换（位置/旋转/缩放/轴心）。
    /// </para>
    /// <para>
    /// <b>不</b>持久化 <see cref="Text.Text.Font"/> 与 <see cref="Text.Text.Material"/>——均为资源引用，
    /// 按 name+URI 寻址，加载时沿用场景骨架已加载的实例。
    /// </para>
    /// <para>顺序 100：与 <see cref="SpriteSaveParticipant"/> 同层。</para>
    /// </summary>
    public sealed class TextSaveParticipant : RenderableSaveParticipantBase<Text.Text>
    {
        /// <summary>类型键。</summary>
        public const string Key = "Rendering.Text";

        /// <inheritdoc />
        public override string SaveTypeKey => Key;

        /// <inheritdoc />
        public override int SaveOrder => 100;

        /// <inheritdoc />
        protected override void WriteSpecific(Text.Text t, ISaveWriter writer, SaveContext context)
        {
            writer.Write(t.Value);
            writer.WriteColor(t.Color);
            writer.Write(t.Opacity);
            writer.Write((int)t.HorizontalAlignment);
            writer.Write((int)t.VerticalAlignment);
            writer.Write((int)t.SpriteEffects);
            WriteEffects(t.Effects, writer);
            writer.WriteVector2(t.Position);
            writer.Write(t.Rotation);
            writer.WriteVector2(t.Scale);
            writer.WriteVector2(t.Pivot);
        }

        /// <inheritdoc />
        protected override void ReadSpecific(Text.Text t, ISaveReader reader, SaveContext context)
        {
            t.Value = reader.ReadString();
            t.Color = reader.ReadColor();
            t.Opacity = reader.ReadFloat();
            t.HorizontalAlignment = (TextHorizontalAlignment)reader.ReadInt32();
            t.VerticalAlignment = (TextVerticalAlignment)reader.ReadInt32();
            t.SpriteEffects = (SpriteEffects)reader.ReadInt32();
            var effects = t.Effects ?? new TextEffects();
            ReadEffects(effects, reader);
            t.Effects = effects;
            t.Position = reader.ReadVector2();
            t.Rotation = reader.ReadFloat();
            t.Scale = reader.ReadVector2();
            t.Pivot = reader.ReadVector2();
        }

        /// <summary>
        /// 写出文本特效配置。<see cref="TextEffects"/> 是<b>类</b>（非枚举/结构体），
        /// 故逐字段展开；每个子效果前写一个启用标志与参数块，保持前后兼容。
        /// </summary>
        private static void WriteEffects(TextEffects e, ISaveWriter writer)
        {
            // 描边
            writer.Write(e.OutlineEnabled);
            writer.WriteColor(e.OutlineColor);
            writer.Write(e.OutlineThickness);
            // 阴影
            writer.Write(e.ShadowEnabled);
            writer.WriteColor(e.ShadowColor);
            writer.WriteVector2(e.ShadowOffset);
            // 发光
            writer.Write(e.GlowEnabled);
            writer.WriteColor(e.GlowColor);
            writer.Write(e.GlowSpread);
            writer.Write(e.GlowIntensity);
            // 渐变
            writer.Write(e.GradientEnabled);
            writer.WriteColor(e.GradientColorStart);
            writer.WriteColor(e.GradientColorEnd);
            writer.Write(e.GradientAngle);
        }

        /// <summary>读入文本特效配置（与 <see cref="WriteEffects"/> 严格对称）。</summary>
        private static void ReadEffects(TextEffects e, ISaveReader reader)
        {
            e.OutlineEnabled = reader.ReadBool();
            e.OutlineColor = reader.ReadColor();
            e.OutlineThickness = reader.ReadFloat();
            e.ShadowEnabled = reader.ReadBool();
            e.ShadowColor = reader.ReadColor();
            e.ShadowOffset = reader.ReadVector2();
            e.GlowEnabled = reader.ReadBool();
            e.GlowColor = reader.ReadColor();
            e.GlowSpread = reader.ReadFloat();
            e.GlowIntensity = reader.ReadFloat();
            e.GradientEnabled = reader.ReadBool();
            e.GradientColorStart = reader.ReadColor();
            e.GradientColorEnd = reader.ReadColor();
            e.GradientAngle = reader.ReadFloat();
        }
    }
}
