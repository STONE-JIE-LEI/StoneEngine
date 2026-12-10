using Microsoft.Xna.Framework;
using StoneEngine.Core;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace StoneEngine.Save
{
    /// <summary>
    /// <see cref="ISaveReader"/> 的二进制实现（包装 <see cref="BinaryReader"/>）。
    /// <para>
    /// 记录段机制：<see cref="TryBeginRecord"/> 读类型键 + 负载长度，计算负载结束位置；
    /// <see cref="RecordRemaining"/> 动态反映剩余字节；<see cref="SkipRecordRemainder"/> 跳过。
    /// 这是"旧引擎读新存档"时跳过未知尾部字段的关键。
    /// </para>
    /// </summary>
    internal sealed class SaveReader : ISaveReader, IDisposable
    {
        private readonly BinaryReader _br;
        private readonly Guid[] _refTable;

        private long _recordEnd = -1;

        /// <summary>底层流当前位置。</summary>
        public long Position
        {
            get => _br.BaseStream.Position;
            set => _br.BaseStream.Position = value;
        }

        /// <summary>构造读取器。</summary>
        /// <param name="stream">源流。</param>
        /// <param name="refTable">引用表（Guid 引用解析用）。</param>
        /// <param name="ownsStream">为 true 时 Dispose 会关闭流。</param>
        public SaveReader(Stream stream, Guid[]? refTable = null, bool ownsStream = false)
        {
            _br = new BinaryReader(stream, Encoding.UTF8, leaveOpen: !ownsStream);
            _refTable = refTable ?? Array.Empty<Guid>();
        }

        public bool ReadBool() => _br.ReadBoolean();
        public byte ReadByte() => _br.ReadByte();
        public short ReadInt16() => _br.ReadInt16();
        public int ReadInt32() => _br.ReadInt32();
        public long ReadInt64() => _br.ReadInt64();
        public float ReadFloat() => _br.ReadSingle();
        public double ReadDouble() => _br.ReadDouble();
        public string ReadString() => _br.ReadString();

        public Vector2 ReadVector2() => new(_br.ReadSingle(), _br.ReadSingle());

        public Vector3 ReadVector3() => new(_br.ReadSingle(), _br.ReadSingle(), _br.ReadSingle());

        public Quaternion ReadQuaternion() =>
            new(_br.ReadSingle(), _br.ReadSingle(), _br.ReadSingle(), _br.ReadSingle());

        public Color ReadColor() => new Color(_br.ReadUInt32());

        public Rectangle ReadRectangle() => new(_br.ReadInt32(), _br.ReadInt32(), _br.ReadInt32(), _br.ReadInt32());

        public Guid ReadGuid() => new(_br.ReadBytes(16));

        public Guid ReadGuidRef()
        {
            ushort index = _br.ReadUInt16();
            if (index == SaveFormat.EmptyRefIndex) return Guid.Empty;
            return index < _refTable.Length ? _refTable[index] : Guid.Empty;
        }

        public Guid? ReadGuidRefOrEmpty()
        {
            ushort index = _br.ReadUInt16();
            if (index == SaveFormat.EmptyRefIndex) return null;
            if (index >= _refTable.Length) return null;
            Guid g = _refTable[index];
            return g == Guid.Empty ? null : g;
        }

        public byte[] ReadBytes(int count) => _br.ReadBytes(count);

        public int RecordRemaining
        {
            get
            {
                if (_recordEnd < 0) return 0;
                long remaining = _recordEnd - _br.BaseStream.Position;
                return remaining > 0 ? (int)remaining : 0;
            }
        }

        public bool TryBeginRecord(out string typeKey)
        {
            typeKey = _br.ReadString();
            int payloadLen = _br.ReadInt32();
            _recordEnd = _br.BaseStream.Position + payloadLen;
            return true;
        }

        public void SkipRecordRemainder()
        {
            if (_recordEnd < 0) return;
            long remaining = _recordEnd - _br.BaseStream.Position;
            if (remaining > 0) _br.BaseStream.Position = _recordEnd;
        }

        public void EndRecord()
        {
            SkipRecordRemainder();
            _recordEnd = -1;
        }

        public void Dispose() => _br.Dispose();
    }
}
