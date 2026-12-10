using Microsoft.Xna.Framework;
using System;

namespace StoneEngine.Core
{
    /// <summary>
    /// 存档读取抽象。与 <see cref="ISaveWriter"/> 对称。
    /// <para>
    /// 版本兼容：调用方读完自己认识的字段后，若 <see cref="RecordRemaining"/> 仍大于 0
    /// （说明存档由更新版本写出、含额外字段），应调用 <see cref="SkipRecordRemainder"/> 跳过。
    /// </para>
    /// </summary>
    public interface ISaveReader
    {
        /// <summary>读取布尔值。</summary>
        bool ReadBool();

        /// <summary>读取一个字节。</summary>
        byte ReadByte();

        /// <summary>读取 16 位有符号整数。</summary>
        short ReadInt16();

        /// <summary>读取 32 位有符号整数。</summary>
        int ReadInt32();

        /// <summary>读取 64 位有符号整数。</summary>
        long ReadInt64();

        /// <summary>读取 32 位浮点数。</summary>
        float ReadFloat();

        /// <summary>读取 64 位浮点数。</summary>
        double ReadDouble();

        /// <summary>读取字符串。</summary>
        string ReadString();

        /// <summary>读取二维向量。</summary>
        Vector2 ReadVector2();

        /// <summary>读取三维向量。</summary>
        Vector3 ReadVector3();

        /// <summary>读取四元数。</summary>
        Quaternion ReadQuaternion();

        /// <summary>读取颜色。</summary>
        Microsoft.Xna.Framework.Color ReadColor();

        /// <summary>读取整数矩形（X/Y/Width/Height）。</summary>
        Microsoft.Xna.Framework.Rectangle ReadRectangle();

        /// <summary>读取 16 字节原始 Guid。</summary>
        Guid ReadGuid();

        /// <summary>读取实体引用索引并解析为 Guid（两阶段回填阶段调用）。</summary>
        Guid ReadGuidRef();

        /// <summary>读取可空实体引用。</summary>
        Guid? ReadGuidRefOrEmpty();

        /// <summary>读取指定字节数。</summary>
        byte[] ReadBytes(int count);

        /// <summary>读取当前记录的类型键与负载长度，并把游标推进到负载起始处。</summary>
        /// <param name="typeKey">记录的类型键。</param>
        /// <returns>总是返回 true（记录存在）；调用方自行比对 <paramref name="typeKey"/> 是否认识。</returns>
        bool TryBeginRecord(out string typeKey);

        /// <summary>当前记录剩余未读字节数；不在记录内时为 0。</summary>
        int RecordRemaining { get; }

        /// <summary>跳过当前记录剩余字节（读到未知/多余字段时使用）。</summary>
        void SkipRecordRemainder();

        /// <summary>结束当前记录（断言已读到负载末尾；否则自动跳过剩余）。</summary>
        void EndRecord();
    }
}
