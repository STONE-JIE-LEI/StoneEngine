using Microsoft.Xna.Framework;
using System;

namespace StoneEngine.Core
{
    /// <summary>
    /// 存档写入抽象。基于二进制写出，提供类型化原语、Node Guid 引用写入，
    /// 以及带长度前缀的"记录段"（<see cref="BeginRecord"/>/<see cref="EndRecord"/>），
    /// 后者是实现字段级可跳过（版本前向兼容）的基础。
    /// </summary>
    public interface ISaveWriter
    {
        /// <summary>写入一个布尔值（1 字节）。</summary>
        void Write(bool value);

        /// <summary>写入一个字节。</summary>
        void Write(byte value);

        /// <summary>写入 16 位有符号整数。</summary>
        void Write(short value);

        /// <summary>写入 32 位有符号整数。</summary>
        void Write(int value);

        /// <summary>写入 64 位有符号整数。</summary>
        void Write(long value);

        /// <summary>写入 32 位浮点数。</summary>
        void Write(float value);

        /// <summary>写入 64 位浮点数。</summary>
        void Write(double value);

        /// <summary>写入字符串（7-bit 编码长度前缀 + UTF8）。null 写为空串。</summary>
        void Write(string? value);

        /// <summary>写入二维向量。</summary>
        void WriteVector2(in Vector2 value);

        /// <summary>写入三维向量。</summary>
        void WriteVector3(in Vector3 value);

        /// <summary>写入四元数。</summary>
        void WriteQuaternion(in Quaternion value);

        /// <summary>写入颜色（4 字节 RGBA）。</summary>
        void WriteColor(in Microsoft.Xna.Framework.Color value);

        /// <summary>写入整数矩形（X/Y/Width/Height 各 4 字节）。</summary>
        void WriteRectangle(in Microsoft.Xna.Framework.Rectangle value);

        /// <summary>写入 16 字节原始 Guid。</summary>
        void WriteGuid(in Guid value);

        /// <summary>
        /// 写入对存档内另一实体的引用：写引用表索引（ushort）。
        /// 若该 Guid 尚未登记，则自动登记。Guid.Empty 写为 0xFFFF（空引用）。
        /// </summary>
        void WriteGuidRef(Guid value);

        /// <summary>写入可空实体引用；null 写为 0xFFFF。</summary>
        void WriteGuidRefOrEmpty(Guid? value);

        /// <summary>写入原始字节（无长度前缀；调用方需自行约定长度）。</summary>
        void WriteRaw(byte[] data);

        /// <summary>写入原始字节片段（无长度前缀）。</summary>
        void WriteRaw(byte[] data, int offset, int count);

        /// <summary>
        /// 开始一个长度前缀的记录段：写入类型键与负载长度占位；
        /// 随后在同一记录内写字段，调用 <see cref="EndRecord"/> 时回填负载长度。
        /// </summary>
        /// <param name="typeKey">参与者的稳定类型键。</param>
        void BeginRecord(string typeKey);

        /// <summary>结束当前记录段并回填负载长度。</summary>
        void EndRecord();
    }
}
