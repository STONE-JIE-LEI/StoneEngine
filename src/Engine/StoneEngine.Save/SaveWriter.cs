using Microsoft.Xna.Framework;
using StoneEngine.Core;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace StoneEngine.Save
{
    /// <summary>
    /// <see cref="ISaveWriter"/> 的二进制实现（包装 <see cref="BinaryWriter"/>）。
    /// <para>
    /// 记录段机制：<see cref="BeginRecord"/> 写类型键 + int 长度占位并记录起点，
    /// <see cref="EndRecord"/> 回填实际负载长度。支持嵌套（内部维护栈，但常规只一层）。
    /// </para>
    /// <para>
    /// Guid 引用表：<see cref="WriteGuidRef"/> 写入引用索引而非 16 字节，由外部在文件头统一写引用表。
    /// </para>
    /// </summary>
    internal sealed class SaveWriter : ISaveWriter, IDisposable
    {
        private readonly BinaryWriter _bw;
        private readonly bool _ownsWriter;
        private readonly List<Guid> _refTable;
        private readonly Dictionary<Guid, ushort> _refIndex;

        private readonly Stack<long> _recordStartPos = new();
        private readonly Stack<long> _recordLengthPos = new();

        /// <summary>引用表（按索引顺序）。序列化完成后由上层写入文件头。</summary>
        public IReadOnlyList<Guid> ReferenceTable => _refTable;

        /// <summary>构造写入器。</summary>
        /// <param name="stream">目标流。</param>
        /// <param name="ownsStream">为 true 时 Dispose 会一并关闭流。</param>
        /// <param name="refTable">可选的引用表（需与其他写入器共享索引时传入）。</param>
        /// <param name="refIndex">可选的引用索引字典（与 refTable 配套）。</param>
        public SaveWriter(Stream stream, bool ownsStream = false,
            List<Guid>? refTable = null, Dictionary<Guid, ushort>? refIndex = null)
        {
            _bw = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: !ownsStream);
            _ownsWriter = true;
            _refTable = refTable ?? new List<Guid>();
            _refIndex = refIndex ?? new Dictionary<Guid, ushort>();
        }

        /// <summary>底层流当前位置。</summary>
        public long Position
        {
            get => _bw.BaseStream.Position;
            set => _bw.BaseStream.Position = value;
        }

        public void Write(bool value) => _bw.Write(value);
        public void Write(byte value) => _bw.Write(value);
        public void Write(short value) => _bw.Write(value);
        public void Write(int value) => _bw.Write(value);
        public void Write(long value) => _bw.Write(value);
        public void Write(float value) => _bw.Write(value);
        public void Write(double value) => _bw.Write(value);

        public void Write(string? value)
        {
            // 7-bit 编码长度 + UTF8 负载（BinaryWriter.Write(string) 即此实现）
            _bw.Write(value ?? string.Empty);
        }

        public void WriteVector2(in Vector2 value)
        {
            _bw.Write(value.X);
            _bw.Write(value.Y);
        }

        public void WriteVector3(in Vector3 value)
        {
            _bw.Write(value.X);
            _bw.Write(value.Y);
            _bw.Write(value.Z);
        }

        public void WriteQuaternion(in Quaternion value)
        {
            _bw.Write(value.X);
            _bw.Write(value.Y);
            _bw.Write(value.Z);
            _bw.Write(value.W);
        }

        public void WriteColor(in Color value) => _bw.Write(value.PackedValue);

        public void WriteRectangle(in Rectangle value)
        {
            _bw.Write(value.X);
            _bw.Write(value.Y);
            _bw.Write(value.Width);
            _bw.Write(value.Height);
        }

        public void WriteGuid(in Guid value) => _bw.Write(value.ToByteArray());

        public void WriteGuidRef(Guid value)
        {
            if (value == Guid.Empty)
            {
                _bw.Write(SaveFormat.EmptyRefIndex);
                return;
            }
            _bw.Write(InternGuid(value));
        }

        public void WriteGuidRefOrEmpty(Guid? value)
        {
            if (value == null || value.Value == Guid.Empty)
            {
                _bw.Write(SaveFormat.EmptyRefIndex);
                return;
            }
            _bw.Write(InternGuid(value.Value));
        }

        /// <summary>登记一个 Guid 到引用表并返回索引（幂等）。</summary>
        internal ushort InternGuid(Guid guid)
        {
            if (guid == Guid.Empty) return SaveFormat.EmptyRefIndex;
            if (_refIndex.TryGetValue(guid, out ushort existing)) return existing;
            if (_refTable.Count >= SaveFormat.EmptyRefIndex)
                throw new InvalidOperationException("[Save] 引用表条目超过上限（65535）。");
            ushort index = (ushort)_refTable.Count;
            _refTable.Add(guid);
            _refIndex[guid] = index;
            return index;
        }

        public void WriteRaw(byte[] data) => _bw.Write(data);

        public void WriteRaw(byte[] data, int offset, int count) => _bw.Write(data, offset, count);

        public void BeginRecord(string typeKey)
        {
            _bw.Write(typeKey);
            _recordLengthPos.Push(_bw.BaseStream.Position);
            _bw.Write(0);                          // 负载长度占位（int）
            _recordStartPos.Push(_bw.BaseStream.Position);
        }

        public void EndRecord()
        {
            if (_recordLengthPos.Count == 0)
                throw new InvalidOperationException("[Save] EndRecord 没有匹配的 BeginRecord。");

            long payloadStart = _recordStartPos.Pop();
            long lengthPos = _recordLengthPos.Pop();
            long end = _bw.BaseStream.Position;
            int payloadLen = checked((int)(end - payloadStart));

            _bw.BaseStream.Position = lengthPos;
            _bw.Write(payloadLen);
            _bw.BaseStream.Position = end;
        }

        public void Dispose()
        {
            if (_ownsWriter) _bw.Dispose();
        }
    }
}
