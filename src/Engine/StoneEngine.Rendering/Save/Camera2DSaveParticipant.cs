using StoneEngine.Core;
using Microsoft.Xna.Framework;

namespace StoneEngine.Rendering.Save
{
    /// <summary>
    /// <see cref="Camera2D"/> 存档参与者（无状态单例）。
    /// <para>
    /// 持久化相机状态：位置、缩放、旋转、缩放范围、像素对齐/平滑开关与优先级。
    /// 相机是"视图状态"而非世界状态，但读档后需要还原玩家视角，故一并入档。
    /// </para>
    /// <para>顺序 300：在所有世界实体（0/100/200）之后写入，确保变换已应用完毕。</para>
    /// </summary>
    public sealed class Camera2DSaveParticipant : SaveParticipantBase
    {
        /// <summary>类型键。</summary>
        public const string Key = "Rendering.Camera2D";

        private const byte LocalVersion = 1;

        /// <inheritdoc />
        public override string SaveTypeKey => Key;

        /// <inheritdoc />
        public override int SaveOrder => 300;

        /// <summary>目标类型。</summary>
        public override System.Type TargetType => typeof(Camera2D);

        /// <inheritdoc />
        public override void OnSave(object target, ISaveWriter writer, SaveContext context)
        {
            var c = (Camera2D)target;
            writer.Write(LocalVersion);
            writer.WriteVector2(c.Position);
            writer.Write(c.Zoom);
            writer.Write(c.Rotation);
            writer.Write(c.MinimumZoom);
            writer.Write(c.MaximumZoom);
            writer.Write(c.PixelSnap);
            writer.Write(c.SmoothMotion);
            writer.Write(c.Priority);
        }

        /// <inheritdoc />
        public override void OnLoad(object target, ISaveReader reader, SaveContext context)
        {
            var c = (Camera2D)target;
            reader.ReadByte();   // LocalVersion

            // 先设缩放范围，再设 Zoom（Zoom setter 会按范围夹取）
            Vector2 pos = reader.ReadVector2();
            float zoom = reader.ReadFloat();
            float rotation = reader.ReadFloat();
            float minZoom = reader.ReadFloat();
            float maxZoom = reader.ReadFloat();
            bool pixelSnap = reader.ReadBool();
            bool smoothMotion = reader.ReadBool();
            int priority = reader.ReadInt32();

            c.MinimumZoom = minZoom;
            c.MaximumZoom = maxZoom;
            c.Position = pos;
            c.Zoom = zoom;
            c.Rotation = rotation;
            c.PixelSnap = pixelSnap;
            c.SmoothMotion = smoothMotion;
            c.Priority = priority;
        }
    }
}
