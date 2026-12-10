using Microsoft.Xna.Framework;
using System;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.Serialization;

namespace StoneEngine.Rendering.Rendering3D
{
    /// <summary>
    /// <b>真立方体</b>（轴对齐；中心 + 棱长）：三轴等长的 3D 几何值类型，
    /// 设计风格对齐 <c>StoneEngine.Core.RectangleF</c>（<see cref="DataContractAttribute"/> /
    /// <see cref="DebuggerDisplayAttribute"/> / <see cref="Empty"/> 单例 / 派生属性 /
    /// <c>ref/out</c> 重载 / <c>==</c> 运算符 / 解构）。
    /// <para>
    /// 与 2D 的 <c>RectangleF</c> 对照：X/Y/Z = <b>几何中心</b>（而非最小角）、
    /// <see cref="Size"/> = <b>单一边长</b>（真立方体三轴等长 ⇒ 不需要三个尺寸）；
    /// <see cref="Min"/>/<see cref="Max"/> 为派生包围盒角点；可作为 3D 世界中的 AABB 使用。
    /// </para>
    /// <para>
    /// ★ 与渲染的对接（"一次性绘制一个完整立方体"的数据源）：<see cref="GetWorldMatrix"/>
    /// 把单位立方体网格（棱长 1、中心原点，见 <see cref="CubeMesh"/> / <see cref="Mesh3D.UnitCube"/>）
    /// 缩放平移到本立方体的位置与尺寸；带旋转的完整形态用 <see cref="CreateWorldMatrix"/>。
    /// 提交给 <see cref="MeshBatch.Draw(Cube)"/> 即完成一次完整立方体（6 面 / 12 三角形）的绘制提交。
    /// </para>
    /// <para>纯数据、无 GPU 依赖（可在控制台直接断言）；行向量约定 <c>v*M</c> 左→右连乘。</para>
    /// </summary>
    [DataContract]
    [DebuggerDisplay("{DebugDisplayString,nq}")]
    public struct Cube : IEquatable<Cube>
    {
        private static Cube emptyCube;

        /// <summary>几何中心 X 坐标。</summary>
        [DataMember]
        public float X;

        /// <summary>几何中心 Y 坐标。</summary>
        [DataMember]
        public float Y;

        /// <summary>几何中心 Z 坐标。</summary>
        [DataMember]
        public float Z;

        /// <summary>棱长（真立方体：X/Y/Z 三轴等长；正值为有效尺寸）。</summary>
        [DataMember]
        public float Size;

        /// <summary>表示空立方体（所有分量为 0）的单例。</summary>
        public static Cube Empty => emptyCube;

        /// <summary>半棱长（= <see cref="Size"/> × 0.5）。</summary>
        public float HalfSize => Size * 0.5f;

        /// <summary>是否为退化立方体（棱长非正 ⇒ 无体积，不参与绘制）。</summary>
        public bool IsEmpty => Size <= 0f;

        /// <summary>几何中心（<see cref="X"/>, <see cref="Y"/>, <see cref="Z"/>）。</summary>
        public Vector3 Center
        {
            get
            {
                return new Vector3(X, Y, Z);
            }
            set
            {
                X = value.X;
                Y = value.Y;
                Z = value.Z;
            }
        }

        /// <summary>最小角点（= 中心 − 半棱长）。</summary>
        public Vector3 Min => new Vector3(X - HalfSize, Y - HalfSize, Z - HalfSize);

        /// <summary>最大角点（= 中心 + 半棱长）。</summary>
        public Vector3 Max => new Vector3(X + HalfSize, Y + HalfSize, Z + HalfSize);

        internal string DebugDisplayString => X + "  " + Y + "  " + Z + "  " + Size;

        /// <summary>用中心坐标与棱长构造立方体。</summary>
        /// <param name="x">中心 X。</param>
        /// <param name="y">中心 Y。</param>
        /// <param name="z">中心 Z。</param>
        /// <param name="size">棱长。</param>
        public Cube(float x, float y, float z, float size)
        {
            X = x;
            Y = y;
            Z = z;
            Size = size;
        }

        /// <summary>用中心点与棱长构造立方体。</summary>
        /// <param name="center">几何中心。</param>
        /// <param name="size">棱长。</param>
        public Cube(Vector3 center, float size)
        {
            X = center.X;
            Y = center.Y;
            Z = center.Z;
            Size = size;
        }

        public static bool operator ==(Cube left, Cube right)
        {
            if (left.X == right.X && left.Y == right.Y && left.Z == right.Z)
            {
                return left.Size == right.Size;
            }

            return false;
        }

        public static bool operator !=(Cube left, Cube right)
        {
            return !(left == right);
        }

        /// <summary>
        /// 本立方体的世界矩阵（缩放 → 平移；无旋转）：把单位立方体网格（棱长 1、中心原点）
        /// 变换到 <see cref="Center"/> 位置与 <see cref="Size"/> 尺寸。与
        /// <see cref="CreateWorldMatrix"/>（含旋转）同为立方体变换的单一真源。
        /// </summary>
        /// <returns>行向量约定 <c>v*M</c> 的世界矩阵。</returns>
        public Matrix GetWorldMatrix()
        {
            return Matrix.CreateScale(Size) * Matrix.CreateTranslation(X, Y, Z);
        }

        /// <summary>
        /// 立方体世界矩阵（缩放 → 绕轴旋转 → 平移，行向量约定 <c>v*M</c> 左→右连乘）。
        /// 轴为零向量（长度² ≤ 1e-12）时退化为纯缩放+平移（不旋转）。
        /// </summary>
        /// <param name="position">立方体中心。</param>
        /// <param name="size">棱长。</param>
        /// <param name="axis">旋转轴（世界坐标，无需归一化）。</param>
        /// <param name="angle">旋转角（弧度）。</param>
        /// <returns>世界矩阵。</returns>
        public static Matrix CreateWorldMatrix(Vector3 position, float size, Vector3 axis, float angle)
        {
            Matrix scale = Matrix.CreateScale(size);
            Matrix rotation = axis.LengthSquared() > 1e-12f
                ? Matrix.CreateFromAxisAngle(axis, angle)
                : Matrix.Identity;
            Matrix translation = Matrix.CreateTranslation(position);
            return scale * rotation * translation;
        }

        /// <summary>
        /// 判断点是否落在立方体内（半开区间 <c>[Min, Max)</c>，与 <c>RectangleF.Contains</c> 的边界约定一致）。
        /// 另有 <see cref="Vector3"/> 与 <c>ref/out</c> 重载。
        /// </summary>
        /// <param name="x">点 X。</param>
        /// <param name="y">点 Y。</param>
        /// <param name="z">点 Z。</param>
        /// <returns>在内返回 true。</returns>
        public bool Contains(float x, float y, float z)
        {
            if (X - HalfSize <= x && x < X + HalfSize && Y - HalfSize <= y && y < Y + HalfSize)
            {
                return Z - HalfSize <= z && z < Z + HalfSize;
            }

            return false;
        }

        /// <summary>判断点是否落在立方体内（半开区间 <c>[Min, Max)</c>）。</summary>
        /// <param name="value">待测点。</param>
        /// <returns>在内返回 true。</returns>
        public bool Contains(Vector3 value)
        {
            return Contains(value.X, value.Y, value.Z);
        }

        public void Contains(ref Vector3 value, out bool result)
        {
            result = Contains(value.X, value.Y, value.Z);
        }

        /// <summary>
        /// 判断另一立方体是否完全被本立方体包含（含边界）。另有 <c>ref/out</c> 重载。
        /// </summary>
        /// <param name="value">另一立方体。</param>
        /// <returns>被包含返回 true。</returns>
        public bool Contains(Cube value)
        {
            if (X - HalfSize <= value.X - value.HalfSize && value.X + value.HalfSize <= X + HalfSize
                && Y - HalfSize <= value.Y - value.HalfSize && value.Y + value.HalfSize <= Y + HalfSize)
            {
                return Z - HalfSize <= value.Z - value.HalfSize && value.Z + value.HalfSize <= Z + HalfSize;
            }

            return false;
        }

        public void Contains(ref Cube value, out bool result)
        {
            result = Contains(value);
        }

        /// <summary>
        /// 判断两立方体是否相交（AABB 重叠测试；贴面不算相交，与 <c>RectangleF.Intersects</c> 约定一致）。
        /// 另有 <c>ref/out</c> 重载。
        /// </summary>
        /// <param name="value">另一立方体。</param>
        /// <returns>相交返回 true。</returns>
        public bool Intersects(Cube value)
        {
            if (value.X - value.HalfSize < X + HalfSize && X - HalfSize < value.X + value.HalfSize
                && value.Y - value.HalfSize < Y + HalfSize && Y - HalfSize < value.Y + value.HalfSize)
            {
                return value.Z - value.HalfSize < Z + HalfSize && Z - HalfSize < value.Z + value.HalfSize;
            }

            return false;
        }

        public void Intersects(ref Cube value, out bool result)
        {
            result = Intersects(value);
        }

        /// <summary>
        /// 按偏移量平移立方体（不改变棱长）。另有 <see cref="Vector3"/> 重载。
        /// </summary>
        /// <param name="offsetX">X 方向偏移。</param>
        /// <param name="offsetY">Y 方向偏移。</param>
        /// <param name="offsetZ">Z 方向偏移。</param>
        public void Offset(float offsetX, float offsetY, float offsetZ)
        {
            X += offsetX;
            Y += offsetY;
            Z += offsetZ;
        }

        /// <summary>按向量平移立方体（不改变棱长）。</summary>
        /// <param name="amount">偏移向量。</param>
        public void Offset(Vector3 amount)
        {
            X += amount.X;
            Y += amount.Y;
            Z += amount.Z;
        }

        /// <summary>
        /// 按指定量向四周膨胀（负值为收缩）：中心不变，棱长增减两倍量 ⇒ 始终是立方体。
        /// </summary>
        /// <param name="amount">各方向增量（负值为收缩）。</param>
        public void Inflate(float amount)
        {
            Size += amount * 2f;
        }

        public override bool Equals([NotNullWhen(true)] object? obj)
        {
            if (obj is Cube)
            {
                return this == (Cube)obj;
            }

            return false;
        }

        public bool Equals(Cube other)
        {
            return this == other;
        }

        public override int GetHashCode()
        {
            return (((17 * 23 + X.GetHashCode()) * 23 + Y.GetHashCode()) * 23 + Z.GetHashCode()) * 23 + Size.GetHashCode();
        }

        public override string ToString()
        {
            return "{X:" + X + " Y:" + Y + " Z:" + Z + " Size:" + Size + "}";
        }

        /// <summary>解构为 (x, y, z, size) 四个分量。</summary>
        /// <param name="x">中心 X。</param>
        /// <param name="y">中心 Y。</param>
        /// <param name="z">中心 Z。</param>
        /// <param name="size">棱长。</param>
        public void Deconstruct(out float x, out float y, out float z, out float size)
        {
            x = X;
            y = Y;
            z = Z;
            size = Size;
        }
    }
}
