using Microsoft.Xna.Framework;
using StoneEngine.Core;
using StoneEngine.Nodes;

namespace StoneEngine.Components
{
    /// <summary>
    /// 空间变换组件：表示物体在空间中的位置（<see cref="Position"/>）、旋转（<see cref="Rotation"/>）与缩放（<see cref="Scale"/>），
    /// 并维护与父级合成后的世界矩阵（<see cref="GetWorldMatrix"/>）。
    /// 由 Node 构造时自动挂载（[UniqueComponent, RequiredComponent]），所有节点必有且仅有一个 Transform。
    /// 提供丰富的 2D 便捷方法（位置/旋转/缩放的读写与增量）。
    /// </summary>
    [UniqueComponent, RequiredComponent]
    public class Transform : IComponent, IUniversalComponent
    {
        private Node _mountNode;

        private Vector3 _position;

        private Quaternion _rotation;

        private Vector3 _scale;

        private Matrix _worldMatrix;

        /// <summary>所属节点（挂载后不可变）。</summary>
        public Node MountNode { get { return _mountNode; } }   

        /// <summary>本地位置（相对父节点）。修改会使本节点及子树的世界矩阵失效并重算。</summary>
        [SceneProperty(Category = "Transform", Label = "位置")]
        public Vector3 Position
        {
            get 
            { 
                return _position; 
            }
            set
            {
                _position = value;
                MarkSubtreeDirty();
            }
        }

        /// <summary>世界位置（与父级变换合成后）。</summary>
        public Vector3 WorldPosition
        {
            get 
            { 
                return GetEffectiveWorldMatrix().Translation; 
            }
        }

        /// <summary>本地旋转（四元数）。</summary>
        [SceneProperty(Category = "Transform", Label = "旋转")]
        public Quaternion Rotation
        {
            get 
            {
                return _rotation; 
            }
            set
            {
                _rotation = value;
                MarkSubtreeDirty();
            }
        }

        /// <summary>世界旋转（与父级合成后）。</summary>
        public Quaternion WorldRotation
        {
            get
            {
                if (GetEffectiveWorldMatrix().Decompose(out _, out Quaternion worldRotation, out _))
                {
                    return worldRotation;
                }
                return Quaternion.Identity;
            }
        }

        /// <summary>本地缩放（默认 (1,1,1)）。</summary>
        [SceneProperty(Category = "Transform", Label = "缩放")]
        public Vector3 Scale
        {
            get 
            { 
                return _scale;
            }
            set
            {
                _scale = value;
                MarkSubtreeDirty();
            }
        }

        /// <summary>世界缩放（由世界矩阵基向量长度估算）。</summary>
        public Vector3 WorldScale
        {
            get
            {
                Matrix m = GetEffectiveWorldMatrix();
                return new Vector3(m.Right.Length(), m.Up.Length(), m.Backward.Length());
            }
        }

        /// <summary>本地位置 X 分量。</summary>
        public float X
        {
            get 
            { 
                return _position.X; 
            }
            set
            {
                _position.X = value;
                MarkSubtreeDirty();
            }
        }

        /// <summary>本地位置 Y 分量。</summary>
        public float Y
        {
            get 
            { 
                return _position.Y; 
            }
            set
            {
                _position.Y = value;
                MarkSubtreeDirty();
            }
        }

        /// <summary>本地位置 Z 分量。</summary>
        public float Z
        {
            get 
            { 
                return _position.Z; 
            }
            set
            {
                _position.Z = value;
                MarkSubtreeDirty();
            }
        }

        /// <summary>世界位置 X 分量。</summary>
        public float WorldX
        {
            get 
            { 
                return GetEffectiveWorldMatrix().Translation.X; 
            }
        }

        /// <summary>世界位置 Y 分量。</summary>
        public float WorldY
        {
            get 
            { 
                return GetEffectiveWorldMatrix().Translation.Y; 
            }
        }

        /// <summary>世界位置 Z 分量。</summary>
        public float WorldZ
        {
            get 
            { 
                return GetEffectiveWorldMatrix().Translation.Z; 
            }
        }

        internal bool WorldMatrixDirty { get; set; } = true;

        /// <summary>世界矩阵重算完成时触发。</summary>
        public event EventHandler<EventArgs> WorldMatrixChanged;

        /// <summary>构造单位变换（位置 0、旋转恒等、缩放 1）。</summary>
        public Transform()
        {
            _position = Vector3.Zero;
            _rotation = Quaternion.Identity;
            _scale = Vector3.One;
            _worldMatrix = Matrix.Identity;
        }

        /// <summary>获取本地位置的 XY 分量。</summary>
        /// <returns>2D 位置。</returns>
        public Vector2 GetPosition2D()
        {
            return new Vector2(Position.X, Position.Y);
        }

        /// <summary>设置本地位置的 XY 分量（保留 Z）。</summary>
        /// <param name="value">2D 位置。</param>
        public void SetPosition2D(Vector2 value)
        {
            Position = new Vector3(value.X, value.Y, Position.Z);
        }

        /// <summary>设置本地位置的 XY 分量（保留 Z）。</summary>
        /// <param name="x">X。</param>
        /// <param name="y">Y。</param>
        public void SetPosition2D(float x, float y)
        {
            Position = new Vector3(x, y, Position.Z);
        }

        /// <summary>本地位置 XY 分量增量平移。</summary>
        /// <param name="value">增量向量。</param>
        public void AddPosition2D(Vector2 value)
        {
            Position = new Vector3(Position.X + value.X, Position.Y + value.Y, Position.Z);
        }

        /// <summary>本地位置 XY 分量增量平移。</summary>
        /// <param name="x">X 增量。</param>
        /// <param name="y">Y 增量。</param>
        public void AddPosition2D(float x, float y)
        {
            Position = new Vector3(Position.X + x, Position.Y + y, Position.Z);
        }

        /// <summary>本地位置 3D 增量平移。</summary>
        /// <param name="value">增量向量。</param>
        public void AddPosition(Vector3 value)
        {
            Position += value;
        }

        /// <summary>本地位置 3D 增量平移。</summary>
        public void AddPosition(float x, float y, float z)
        {
            Position += new Vector3(x, y, z);
        }

        /// <summary>获取世界位置的 XY 分量。</summary>
        /// <returns>2D 世界位置。</returns>
        public Vector2 GetWorldPosition2D()
        {
            return new Vector2(WorldPosition.X, WorldPosition.Y);
        }

        /// <summary>获取本地绕 Z 轴旋转角（弧度，范围 -π~π）。</summary>
        /// <returns>旋转角（弧度）。</returns>
        public float GetRotation2D()
        {
            Matrix local = GetLocalMatrix();
            Vector3 right = local.Right;
            return (float)Math.Atan2(right.Y, right.X);
        }

        /// <summary>设置本地绕 Z 轴旋转角（弧度）。</summary>
        /// <param name="radians">旋转角（弧度）。</param>
        public void SetRotation2D(float radians)
        {
            Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, radians);
        }

        /// <summary>本地绕 Z 轴增量旋转（弧度）。</summary>
        /// <param name="radians">增量角（弧度）。</param>
        public void AddRotation2D(float radians)
        {
            var zRot = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, radians);
            Rotation = zRot * _rotation;
        }

        /// <summary>本地四元数增量旋转。</summary>
        /// <param name="quaternion">增量四元数。</param>
        public void AddRotation(Quaternion quaternion)
        {
            Rotation += quaternion;
        }

        /// <summary>获取世界绕 Z 轴旋转角（弧度）。</summary>
        /// <returns>世界旋转角（弧度）。</returns>
        public float GetWorldRotation2D()
        {
            // 获取有效世界矩阵的 X 轴方向（变换后的"右"向量）
            Vector3 right = GetEffectiveWorldMatrix().Right;
            // 计算右向量与 X 轴正向的夹角（范围 -π 到 π）
            return (float)Math.Atan2(right.Y, right.X);
        }

        /// <summary>获取本地缩放的 XY 分量。</summary>
        /// <returns>2D 缩放。</returns>
        public Vector2 GetScale2D()
        {
            return new Vector2(Scale.X, Scale.Y);
        }

        /// <summary>设置本地缩放的 XY 分量（保留 Z）。</summary>
        /// <param name="scale">2D 缩放。</param>
        public void SetScale2D(Vector2 scale)
        {
            Scale = new Vector3(scale.X, scale.Y, Scale.Z);
        }

        /// <summary>设置本地缩放的 XY 分量（保留 Z）。</summary>
        public void SetScale2D(float scaleX, float scaleY)
        {
            Scale = new Vector3(scaleX, scaleY, Scale.Z);
        }

        /// <summary>本地缩放 XY 增量。</summary>
        /// <param name="scale">增量向量。</param>
        public void AddScale2D(Vector2 scale)
        {
            Scale = new Vector3(Scale.X + scale.X, Scale.Y + scale.Y, Scale.Z);
        }

        /// <summary>本地缩放 XY 增量。</summary>
        public void AddScale2D(float scaleX, float scaleY)
        {
            Scale = new Vector3(Scale.X + scaleX, Scale.Y + scaleY, Scale.Z);
        }

        /// <summary>本地缩放 3D 增量。</summary>
        /// <param name="scale">增量向量。</param>
        public void AddScale(Vector3 scale)
        {
            Scale += scale;
        }

        /// <summary>本地缩放 3D 增量。</summary>
        public void AddScale(float scaleX, float scaleY, float scaleZ)
        {
            Scale += new Vector3(scaleX, scaleY, scaleZ);
        }

        /// <summary>获取世界缩放的 XY 分量。</summary>
        /// <returns>2D 世界缩放。</returns>
        public Vector2 GetWorldScale2D()
        {
            return new Vector2(WorldScale.X, WorldScale.Y);
        }

        /// <summary>获取本地旋转的欧拉角（角度制，ZYX 顺序）。</summary>
        /// <returns>欧拉角（角度）。</returns>
        public Vector3 GetRotatingEuler()
        {
            return MathUtil.QuaternionToEuler(_rotation);
        }

        /// <summary>用欧拉角（角度制）设置本地旋转。</summary>
        /// <param name="eulerDeg">欧拉角（角度）。</param>
        public void SetRotatingEuler(Vector3 eulerDeg)
        {
            Rotation = MathUtil.EulerToQuaternion(eulerDeg);
        }

        /// <summary>用欧拉角（角度制）设置本地旋转。</summary>
        /// <param name="pitch">俯仰角（角度）。</param>
        /// <param name="precession">进动角（角度）。</param>
        /// <param name="rotation">自转角（角度）。</param>
        public void SetRotatingEuler(float pitch, float precession, float rotation)
        {
            Rotation = MathUtil.EulerToQuaternion(new Vector3(pitch, precession, rotation));
        }

        /// <summary>本地旋转的欧拉角增量（角度制）。</summary>
        /// <param name="eulerDeg">欧拉角增量（角度）。</param>
        public void AddRotatingEuler(Vector3 eulerDeg)
        {
            Rotation += MathUtil.EulerToQuaternion(eulerDeg);
        }

        /// <summary>本地旋转的欧拉角增量（角度制）。</summary>
        public void AddRotatingEuler(float pitch, float precession, float rotation)
        {
            Rotation += MathUtil.EulerToQuaternion(new Vector3(pitch, precession, rotation));
        }

        /// <summary>获取世界旋转的欧拉角（角度制）。</summary>
        /// <returns>世界欧拉角（角度）。</returns>
        public Vector3 GetWorldRotatingEuler()
        {
            return MathUtil.QuaternionToEuler(WorldRotation);
        }

        /// <summary>本地矩阵 = 缩放 × 旋转 × 平移（S·R·T）。</summary>
        /// <returns>本地变换矩阵。</returns>
        public Matrix GetLocalMatrix()
        {
            return Matrix.CreateScale(_scale) * Matrix.CreateFromQuaternion(_rotation) * Matrix.CreateTranslation(_position);
        }

        /// <summary>世界矩阵（与父级合成；脏标记时按需重算）。</summary>
        /// <returns>世界变换矩阵。</returns>
        public Matrix GetWorldMatrix()
        {
            return GetEffectiveWorldMatrix();
        }

        /// <summary>把本地坐标变换到世界坐标。</summary>
        /// <param name="localSpatialPoint">本地坐标点。</param>
        /// <returns>世界坐标点。</returns>
        public Vector3 LocalToWorld(Vector3 localSpatialPoint)
        {
            return Vector3.Transform(localSpatialPoint, GetWorldMatrix());
        }

        /// <summary>把世界坐标变换到本地坐标。</summary>
        /// <param name="worldSpatialPoint">世界坐标点。</param>
        /// <returns>本地坐标点。</returns>
        public Vector3 WorldToLocal(Vector3 worldSpatialPoint)
        {
            return Vector3.Transform(worldSpatialPoint, Matrix.Invert(GetWorldMatrix()));
        }

        /// <summary>把本地 2D 坐标变换到世界 2D 坐标。</summary>
        /// <param name="localPoint">本地 2D 点。</param>
        /// <returns>世界 2D 点。</returns>
        public Vector2 Local2DToWorld2D(Vector2 localPoint)
        {
            return Vector2.Transform(localPoint, GetWorldMatrix());
        }

        /// <summary>把世界 2D 坐标变换到本地 2D 坐标。</summary>
        /// <param name="worldPoint">世界 2D 点。</param>
        /// <returns>本地 2D 点。</returns>
        public Vector2 World2DToLocal2D(Vector2 worldPoint)
        {
            return Vector2.Transform(worldPoint, Matrix.Invert(GetWorldMatrix()));
        }

        void IComponent.Mount(Node node)
        {
            if (_mountNode != null)
            {
                throw new InvalidOperationException($"Component '{typeof(Transform)}' has been mounted on node '{_mountNode.Name}', and it is not possible to modify the mounted component.");
            }
            _mountNode = node;
        }

        /// <summary>由 Scene 每帧调用：以父级世界矩阵合成世界矩阵（仅脏时重算并触发 <see cref="WorldMatrixChanged"/>）。</summary>
        /// <param name="parentWorld">父级世界矩阵。</param>
        internal void UpdateWorldMatrix(ref Matrix parentWorld)
        {
            if (WorldMatrixDirty)
            {
                _worldMatrix = GetLocalMatrix() * parentWorld;
                WorldMatrixDirty = false;
                OnWorldMatrixChanged(this, EventArgs.Empty);
            }
        }

        /// <summary>触发 <see cref="WorldMatrixChanged"/>。</summary>
        protected virtual void OnWorldMatrixChanged(object sender, EventArgs e)
        {
            WorldMatrixChanged?.Invoke(sender, e);
        }

        private Matrix GetEffectiveWorldMatrix()
        {
            if (WorldMatrixDirty && _mountNode != null)
            {
                Matrix parentWorld = (_mountNode.Parent != null) ? _mountNode.Parent.Transform.GetEffectiveWorldMatrix() : Matrix.Identity;
                // 乘法顺序与 Scene.UpdateNodeTransforms 保持一致：local * parentWorld
                return GetLocalMatrix() * parentWorld;
            }
            return _worldMatrix;
        }

        private void MarkSubtreeDirty()
        {
            if (WorldMatrixDirty)
            {
                return; // 避免重复标记
            }
            WorldMatrixDirty = true;

            // 遍历所有子节点，递归标记
            foreach (var child in MountNode.Children)
            {
                var childTransform = child.GetComponent<Transform>();
                childTransform?.MarkSubtreeDirty();
            }
        }
    }
}
