using System;
using XnaQuaternion = Microsoft.Xna.Framework.Quaternion;
using XnaVector3 = Microsoft.Xna.Framework.Vector3;
using MathHelper = Microsoft.Xna.Framework.MathHelper;

namespace StoneEngine.Editor.UI.PropertyEditors
{
    /// <summary>
    /// 四元数字段（custom.quaternion）：复刻 Inspector 旧 Quaternion 分支的 2D 旋转编辑。
    /// 四元数 → 绕 Z 的角度（度）后 DragFloat；改值后按同一角度重建四元数。
    /// 连续控件松手帧通常返回 false，手势结束由 FieldGestureState 独立判断；纯控件，不写模型。
    /// </summary>
    public sealed class QuaternionField : IPropertyFieldDrawer
    {
        private const string GestureSlot = "quaternion.active";

        public QuaternionField()
        {
            Key = "custom.quaternion";
        }

        public string Key { get; }

        public bool CanDraw(PropertyFieldDescriptor descriptor)
            => descriptor != null && descriptor.ValueType == typeof(XnaQuaternion);

        public PropertyFieldResult Draw(in PropertyFieldContext context)
        {
            PropertyFieldDescriptor descriptor = context.Descriptor;

            // 只读由 Host/RowChrome 按文本呈现；直接调用本 Drawer 时防御性返回，不改只读值。
            if (descriptor.IsReadOnly) return PropertyFieldResult.Unchanged;

            XnaQuaternion q = context.Value is XnaQuaternion current ? current : XnaQuaternion.Identity;

            // 2D 旋转：四元数 → 角度（度）；公式与旧 Inspector 完全一致。
            float rad = (float)Math.Atan2(2f * (q.W * q.Z + q.X * q.Y), 1f - 2f * (q.Y * q.Y + q.Z * q.Z));
            float deg = MathHelper.ToDegrees(rad);

            bool changed = ImGuiNET.ImGui.DragFloat("##v", ref deg, 1f, -180f, 180f, "%.1f°");
            bool active = ImGuiNET.ImGui.IsItemActive();

            IFieldTransientState state = context.State ?? new FieldTransientState();
            bool gestureEnded = FieldGestureState.Update(state, GestureSlot, active);

            if (changed)
            {
                float newRad = MathHelper.ToRadians(deg);
                XnaQuaternion newQ = XnaQuaternion.CreateFromAxisAngle(XnaVector3.UnitZ, newRad);
                // 松手帧可能同时带回最后一次改值，手势结束标志不能丢。
                return new PropertyFieldResult(newQ, true, FieldEditPhase.Preview, gestureEnded);
            }

            return gestureEnded ? PropertyFieldResult.EndGesture() : PropertyFieldResult.Unchanged;
        }
    }
}
