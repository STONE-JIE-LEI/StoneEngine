using System;
using System.IO;

namespace StoneEngine.Save.Serialization
{
    /// <summary>
    /// 底层流的<b>有界只读视图</b>：把 <c>[origin, origin+length)</c> 区间暴露为一个从 0 开始的独立流。
    /// <para>
    /// 用途：组件负载的"流式 seek"读取。相比把负载整段拷进 <c>byte[]</c>，
    /// 本类型不复制任何数据，只在读取时把偏移映射到底层文件流上。
    /// </para>
    /// <para>
    /// <b>不拥有底层流</b>：<see cref="Dispose"/> 不会关闭它（多个负载视图共享同一个文件流）。
    /// 由于视图自带长度上界，参与者即使读多了也只会读到 0，不会越界读到下一个组件的负载。
    /// </para>
    /// </summary>
    internal sealed class FileSubStream : Stream
    {
        private readonly Stream _base;
        private readonly long _origin;
        private readonly long _length;
        private long _position;

        /// <summary>构造有界子流。</summary>
        /// <param name="baseStream">底层可 seek 流（不被本实例关闭）。</param>
        /// <param name="origin">子流起点在底层流中的绝对偏移。</param>
        /// <param name="length">子流长度字节数。</param>
        public FileSubStream(Stream baseStream, long origin, long length)
        {
            _base = baseStream ?? throw new ArgumentNullException(nameof(baseStream));
            if (!baseStream.CanSeek)
                throw new ArgumentException("底层流必须可 seek。", nameof(baseStream));
            if (origin < 0) throw new ArgumentOutOfRangeException(nameof(origin));
            if (length < 0) throw new ArgumentOutOfRangeException(nameof(length));
            _origin = origin;
            _length = length;
        }

        /// <inheritdoc />
        public override bool CanRead => true;

        /// <inheritdoc />
        public override bool CanSeek => true;

        /// <inheritdoc />
        public override bool CanWrite => false;

        /// <inheritdoc />
        public override long Length => _length;

        /// <inheritdoc />
        public override long Position
        {
            get => _position;
            set => _position = value;
        }

        /// <inheritdoc />
        public override int Read(byte[] buffer, int offset, int count)
        {
            int allowed = Clamp(count);
            if (allowed <= 0) return 0;

            _base.Position = _origin + _position;
            int read = _base.Read(buffer, offset, allowed);
            _position += read;
            return read;
        }

        /// <inheritdoc />
        public override int Read(Span<byte> buffer)
        {
            int allowed = Clamp(buffer.Length);
            if (allowed <= 0) return 0;

            _base.Position = _origin + _position;
            int read = _base.Read(buffer[..allowed]);
            _position += read;
            return read;
        }

        /// <inheritdoc />
        public override int ReadByte()
        {
            if (Clamp(1) <= 0) return -1;
            _base.Position = _origin + _position;
            int b = _base.ReadByte();
            if (b >= 0) _position++;
            return b;
        }

        /// <inheritdoc />
        public override long Seek(long offset, SeekOrigin origin)
        {
            long target = origin switch
            {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => _position + offset,
                SeekOrigin.End => _length + offset,
                _ => throw new ArgumentOutOfRangeException(nameof(origin))
            };
            _position = target;
            return _position;
        }

        /// <inheritdoc />
        public override void Flush() { }

        /// <inheritdoc />
        public override void SetLength(long value) => throw new NotSupportedException("子流为只读。");

        /// <inheritdoc />
        public override void Write(byte[] buffer, int offset, int count)
            => throw new NotSupportedException("子流为只读。");

        /// <summary>不关闭底层流（多个负载视图共享同一文件流）。</summary>
        protected override void Dispose(bool disposing) { }

        /// <summary>把请求字节数收窄到子流剩余长度内。</summary>
        private int Clamp(int count)
        {
            long remaining = _length - _position;
            if (remaining <= 0) return 0;
            return count > remaining ? (int)remaining : count;
        }
    }
}
