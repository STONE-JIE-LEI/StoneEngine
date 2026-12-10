using System;
using System.Collections.Generic;

namespace StoneEngine.Tilemap
{
    /// <summary>
    /// 网格单元格：网格数据层的统一最小单位（结构体，值语义）。
    /// <para>
    /// 由 <see cref="Grid"/> 以行优先一维数组持有；瓦片地图场景中 <see cref="Value"/> 即
    /// 全局瓦片 ID（GID），0 表示空单元格（<see cref="IsEmpty"/>）。
    /// </para>
    /// <para>
    /// 本次模块化升级把原先散落的裸 <c>int</c> 单元格数据统一收敛到本结构，
    /// 让"单元格"同时携带坐标与值，便于后续按单元格做批量操作、事件通知与多数据集扩展。
    /// </para>
    /// </summary>
    public struct Cell : IEquatable<Cell>
    {
        /// <summary>列坐标（从左到右，0 基）。</summary>
        public int X { get; }

        /// <summary>行坐标（从上到下，0 基）。</summary>
        public int Y { get; }

        /// <summary>
        /// 单元格值。瓦片地图场景即全局瓦片 ID（GID），0 = 空单元格。
        /// 可变：允许在数组内原地改写而不整体替换结构体。
        /// </summary>
        public int Value { get; set; }

        /// <summary>是否为空单元格（<see cref="Value"/> == 0）。</summary>
        public bool IsEmpty => Value == 0;

        /// <summary>构造位于 (x,y) 的空单元格。</summary>
        /// <param name="x">列坐标。</param>
        /// <param name="y">行坐标。</param>
        public Cell(int x, int y) : this(x, y, 0)
        {

        }

        /// <summary>构造位于 (x,y)、值为 value 的单元格。</summary>
        /// <param name="x">列坐标。</param>
        /// <param name="y">行坐标。</param>
        /// <param name="value">单元格值（GID）。</param>
        public Cell(int x, int y, int value)
        {
            X = x;
            Y = y;
            Value = value;
        }

        /// <summary>按行优先排布换算一维下标。宽度非法或坐标越界返回 -1。</summary>
        /// <param name="width">网格列数。</param>
        /// <returns>一维下标；不可换算返回 -1。</returns>
        public int ToIndex(int width) => width <= 0 || (uint)X >= (uint)width ? -1 : Y * width + X;

        /// <summary>解构为 (x, y, value)。</summary>
        /// <param name="x">列坐标。</param>
        /// <param name="y">行坐标。</param>
        /// <param name="value">单元格值。</param>
        public void Deconstruct(out int x, out int y, out int value)
        {
            x = X;
            y = Y;
            value = Value;
        }

        /// <summary>值相等（坐标与值都相等）。</summary>
        /// <param name="other">另一单元格。</param>
        /// <returns>相等返回 true。</returns>
        public bool Equals(Cell other) => X == other.X && Y == other.Y && Value == other.Value;

        /// <summary>值相等。</summary>
        /// <param name="obj">比较对象。</param>
        /// <returns>相等返回 true。</returns>
        public override bool Equals(object? obj) => obj is Cell other && Equals(other);

        /// <summary>哈希码（坐标 + 值）。</summary>
        /// <returns>哈希码。</returns>
        public override int GetHashCode() => HashCode.Combine(X, Y, Value);

        /// <summary>值相等运算符。</summary>
        /// <param name="left">左操作数。</param>
        /// <param name="right">右操作数。</param>
        /// <returns>相等返回 true。</returns>
        public static bool operator ==(Cell left, Cell right) => left.Equals(right);

        /// <summary>值不等运算符。</summary>
        /// <param name="left">左操作数。</param>
        /// <param name="right">右操作数。</param>
        /// <returns>不等返回 true。</returns>
        public static bool operator !=(Cell left, Cell right) => !left.Equals(right);

        /// <summary>调试字符串：<c>Cell(x,y)=value</c>。</summary>
        /// <returns>可读字符串。</returns>
        public override string ToString() => $"Cell({X},{Y})={Value}";
    }

    /// <summary>
    /// 泛型网格单元格：与 <see cref="Cell"/> 同构，但把值类型开放为用户自定义类型。
    /// 保留作强类型网格（如 <c>Cell&lt;TileDef&gt;</c>、<c>Cell&lt;float&gt;</c> 高度场）的扩展位；
    /// 引擎内建网格一律使用 <see cref="Cell"/>（值为 GID）。
    /// </summary>
    /// <typeparam name="T">单元格值的类型。</typeparam>
    public struct Cell<T> : IEquatable<Cell<T>>
    {
        /// <summary>列坐标（从左到右，0 基）。</summary>
        public int X { get; }

        /// <summary>行坐标（从上到下，0 基）。</summary>
        public int Y { get; }

        /// <summary>单元格值。</summary>
        public T Value { get; set; }

        /// <summary>值是否为该类型的默认值（视为空单元格）。</summary>
        public bool IsEmpty => EqualityComparer<T>.Default.Equals(Value, default!);

        /// <summary>构造位于 (x,y) 的空单元格。</summary>
        /// <param name="x">列坐标。</param>
        /// <param name="y">行坐标。</param>
        public Cell(int x, int y)
        {
            X = x;
            Y = y;
            Value = default!;
        }

        /// <summary>构造位于 (x,y)、值为 value 的单元格。</summary>
        /// <param name="x">列坐标。</param>
        /// <param name="y">行坐标。</param>
        /// <param name="value">单元格值。</param>
        public Cell(int x, int y, T value)
        {
            X = x;
            Y = y;
            Value = value;
        }

        /// <summary>按行优先排布换算一维下标。宽度非法或坐标越界返回 -1。</summary>
        /// <param name="width">网格列数。</param>
        /// <returns>一维下标；不可换算返回 -1。</returns>
        public int ToIndex(int width) => width <= 0 || (uint)X >= (uint)width ? -1 : Y * width + X;

        /// <summary>解构为 (x, y, value)。</summary>
        /// <param name="x">列坐标。</param>
        /// <param name="y">行坐标。</param>
        /// <param name="value">单元格值。</param>
        public void Deconstruct(out int x, out int y, out T value)
        {
            x = X;
            y = Y;
            value = Value;
        }

        /// <summary>值相等（坐标与值都相等）。</summary>
        /// <param name="other">另一单元格。</param>
        /// <returns>相等返回 true。</returns>
        public bool Equals(Cell<T> other) =>
            X == other.X && Y == other.Y && EqualityComparer<T>.Default.Equals(Value, other.Value);

        /// <summary>值相等。</summary>
        /// <param name="obj">比较对象。</param>
        /// <returns>相等返回 true。</returns>
        public override bool Equals(object? obj) => obj is Cell<T> other && Equals(other);

        /// <summary>哈希码（坐标 + 值）。</summary>
        /// <returns>哈希码。</returns>
        public override int GetHashCode() => HashCode.Combine(X, Y, Value);

        /// <summary>值相等运算符。</summary>
        /// <param name="left">左操作数。</param>
        /// <param name="right">右操作数。</param>
        /// <returns>相等返回 true。</returns>
        public static bool operator ==(Cell<T> left, Cell<T> right) => left.Equals(right);

        /// <summary>值不等运算符。</summary>
        /// <param name="left">左操作数。</param>
        /// <param name="right">右操作数。</param>
        /// <returns>不等返回 true。</returns>
        public static bool operator !=(Cell<T> left, Cell<T> right) => !left.Equals(right);

        /// <summary>调试字符串：<c>Cell&lt;T&gt;(x,y)=value</c>。</summary>
        /// <returns>可读字符串。</returns>
        public override string ToString() => $"Cell<{typeof(T).Name}>({X},{Y})={Value}";
    }
}
