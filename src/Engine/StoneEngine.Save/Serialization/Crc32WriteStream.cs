using System;
using System.IO;

namespace StoneEngine.Save.Serialization
{
    /// <summary>
    /// 只写的 CRC32 统计流包装：所有写入原样转发给底层流，并增量累计 CRC32。
    /// 用于 <see cref="SnapshotSerializer"/> 在写文件尾之前取得<b>正文（含头到覆盖块清单）</b>的校验值，
    /// 避免把整份存档再复制一份到内存。
    /// <para>不拥有底层流：<c>Dispose()</c> 不关闭底层流（由调用方管理生命周期）。</para>
    /// </summary>
    internal sealed class Crc32WriteStream : Stream
    {
        private readonly Stream _inner;
        private uint _state = Crc32.Initial;

        public Crc32WriteStream(Stream inner)
            => _inner = inner ?? throw new ArgumentNullException(nameof(inner));

        /// <summary>当前已写入字节的终态 CRC32（可随时读取；写入文件尾前捕获即可）。</summary>
        public uint Checksum => Crc32.Finish(_state);

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            _state = Crc32.Update(_state, new ReadOnlySpan<byte>(buffer, offset, count));
            _inner.Write(buffer, offset, count);
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            _state = Crc32.Update(_state, buffer);
            _inner.Write(buffer);
        }

        public override void WriteByte(byte value)
        {
            Span<byte> one = stackalloc byte[1] { value };
            _state = Crc32.Update(_state, one);
            _inner.WriteByte(value);
        }

        public override void Flush() => _inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            // 不释放底层流：只解除统计包装（底层流的生命周期归调用方）。
            base.Dispose(disposing);
        }
    }
}
