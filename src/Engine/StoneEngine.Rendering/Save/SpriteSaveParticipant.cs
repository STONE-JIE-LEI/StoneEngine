using StoneEngine.Core;
using StoneEngine.Rendering.Sprites;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace StoneEngine.Rendering.Save
{
    /// <summary>
    /// <see cref="Sprite"/> 存档参与者（无状态单例）。
    /// <para>
    /// 持久化「描述性」视觉状态：颜色与不透明度、源矩形、翻转、尺寸模式与目标尺寸、
    /// 局部变换（位置/旋转/缩放/轴心）。
    /// </para>
    /// <para>
    /// <b>不</b>持久化 <see cref="Sprite.Texture"/>——纹理是资源，按 name+URI 寻址；
    /// 加载时沿用场景骨架已加载的纹理（骨架未加载则保持 null，由用户后续补救）。
    /// </para>
    /// <para>顺序 100：位于 Transform（0）之后。</para>
    /// </summary>
    public sealed class SpriteSaveParticipant : RenderableSaveParticipantBase<Sprite>
    {
        /// <summary>类型键。</summary>
        public const string Key = "Rendering.Sprite";

        /// <inheritdoc />
        public override string SaveTypeKey => Key;

        /// <inheritdoc />
        public override int SaveOrder => 100;

        /// <inheritdoc />
        protected override void WriteSpecific(Sprite s, ISaveWriter writer, SaveContext context)
        {
            writer.WriteColor(s.Color);
            writer.Write(s.Opacity);

            // 源矩形（可空）
            writer.Write(s.SourceRectangle.HasValue);
            if (s.SourceRectangle.HasValue)
                writer.WriteRectangle(s.SourceRectangle.Value);

            writer.Write((int)s.SpriteEffects);
            writer.Write((int)s.SizeMode);

            // 目标尺寸（可空）
            writer.Write(s.Size.HasValue);
            if (s.Size.HasValue)
            {
                writer.Write(s.Size.Value.Width);
                writer.Write(s.Size.Value.Height);
            }

            writer.WriteVector2(s.Position);
            writer.Write(s.Rotation);
            writer.WriteVector2(s.Scale);
            writer.WriteVector2(s.Pivot);
        }

        /// <inheritdoc />
        protected override void ReadSpecific(Sprite s, ISaveReader reader, SaveContext context)
        {
            s.Color = reader.ReadColor();
            s.Opacity = reader.ReadFloat();

            s.SourceRectangle = reader.ReadBool() ? reader.ReadRectangle() : null;

            s.SpriteEffects = (SpriteEffects)reader.ReadInt32();
            s.SizeMode = (SpriteSizeMode)reader.ReadInt32();

            s.Size = reader.ReadBool()
                ? new Size2(reader.ReadInt32(), reader.ReadInt32())
                : null;

            s.Position = reader.ReadVector2();
            s.Rotation = reader.ReadFloat();
            s.Scale = reader.ReadVector2();
            s.Pivot = reader.ReadVector2();
        }
    }
}
