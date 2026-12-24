using System;
using Microsoft.Xna.Framework;

namespace StoneEngine.Skeletal
{
    /// <summary>
    /// 骨骼运行时实例（每 Skeleton 一份）：局部姿态字段（弧度）+ 世界仿射矩阵。
    /// 局部矩阵 L = Scale·Shear·Rotate·Translate；5 种 inherit 由 <see cref="BoneInheritance"/> 合成。
    /// </summary>
    public sealed class Bone
    {
        public BoneData Data { get; }
        public int Index => Data.Index;
        public Bone? Parent { get; internal set; }

        /// <summary>局部平移 X（px）。</summary>
        public float X { get; set; }
        /// <summary>局部平移 Y（px）。</summary>
        public float Y { get; set; }
        /// <summary>局部旋转（弧度）。</summary>
        public float Rotation { get; set; }
        public float ScaleX { get; set; }
        public float ScaleY { get; set; }
        /// <summary>局部斜切 X（弧度）。</summary>
        public float ShearX { get; set; }
        /// <summary>局部斜切 Y（弧度）。</summary>
        public float ShearY { get; set; }

        /// <summary>当前 inherit 模式（P2-C1；初始=Data.Inherit，可被 inherit 时间轴覆盖；SetToSetupPose 复位）。</summary>
        public InheritMode Inherit { get; set; }

        /// <summary>世界仿射矩阵（行向量；由 Skeleton.UpdateWorldTransform 写入）。</summary>
        public Affine2D World { get; internal set; }
        /// <summary>同 World（渲染侧别名）。</summary>
        public Affine2D WorldMatrix => World;
        public float WorldX => World.M31;
        public float WorldY => World.M32;
        public Vector2 WorldPosition => new Vector2(World.M31, World.M32);
        /// <summary>世界旋转 = X 轴方向角（带 shear 时 = r+shearX）。</summary>
        public float WorldRotation => MathF.Atan2(World.M12, World.M11);

        internal Bone(BoneData data)
        {
            Data = data;
            SetToSetupPose();
        }

        /// <summary>回到 setup 局部姿态。</summary>
        public void SetToSetupPose()
        {
            X = Data.X; Y = Data.Y; Rotation = Data.Rotation;
            ScaleX = Data.ScaleX; ScaleY = Data.ScaleY;
            ShearX = Data.ShearX; ShearY = Data.ShearY;
            Inherit = Data.Inherit;
        }

        /// <summary>当前局部矩阵 L（行向量）。</summary>
        public Affine2D GetLocalMatrix()
            => Affine2D.FromLocal(X, Y, Rotation, ScaleX, ScaleY, ShearX, ShearY);

        internal void UpdateWorldTransform(in Affine2D parentWorld, bool hasParent, float skeletonX, float skeletonY)
        {
            Affine2D local = GetLocalMatrix();
            if (!hasParent)
            {
                Affine2D rootWorld = local;
                rootWorld.M31 += skeletonX;
                rootWorld.M32 += skeletonY;
                World = rootWorld;
            }
            else
            {
                World = BoneInheritance.Compose(local, parentWorld, Inherit, Rotation);
            }
        }

        /// <summary>本地点 → 世界点（矩阵变换）。</summary>
        public Vector2 LocalToWorld(Vector2 localPoint) => World.TransformPoint(localPoint);

        /// <summary>世界点 → 本地点（矩阵求逆；不可逆返回 false）。</summary>
        public bool TryWorldToLocal(Vector2 worldPoint, out Vector2 localPoint)
        {
            if (World.TryInvert(out Affine2D inv))
            {
                localPoint = inv.TransformPoint(worldPoint);
                return true;
            }
            localPoint = default;
            return false;
        }

        public override string ToString() => Data.Name;
    }
}
