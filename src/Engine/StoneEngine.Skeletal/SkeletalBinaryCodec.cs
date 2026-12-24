using System;
using System.Buffers.Binary;
using System.IO;

namespace StoneEngine.Skeletal
{
    /// <summary>
    /// P4 <c>.skelb</c> 二进制容器 v1（自研；小端序）。**重要：v1 只是「STSK 头 + 长度 + CRC32 + 原样 UTF-8 Stone JSON payload」的封装**，
    /// payload 与源 <c>.skel</c> 文本逐字节相同（去 BOM），**不是紧凑二进制编码、不做压缩、无 string-table/扁平数组**；
    /// 目的是稳定的魔数/版本/完整性校验与加载器按魔数分流；真正紧凑编码留给后续 v2（见 25A §21 文档）。
    /// <para>布局（小端）：0..3 magic "STSK"；4..5 uint16 version=1；6..7 uint16 flags=0；
    /// 8..11 uint32 payloadLength；12..15 uint32 crc32（IEEE 802.3 / 反射多项式 0xEDB88320，仅对 payload 计算，初值 0xFFFFFFFF、末异或 0xFFFFFFFF）；
    /// 16.. payload UTF-8 JSON（无 BOM）。</para>
    /// <para>错误（SkeletonLoadException；file=传入 file 或 &lt;memory&gt;）：TRUNCATED（&lt;4 字节/头不足/声明长度大于可用）、BAD_MAGIC、UNSUPPORTED_VERSION、
    /// UNSUPPORTED_FLAGS、LIMIT_EXCEEDED（payloadLength &gt; MaxPayloadBytes=16MiB）、TRAILING_BYTES（尾部多余）、CRC_MISMATCH；
    /// payload 的 JSON 语义错误沿用 SkeletonJsonReader 的码（INVALID_JSON 等）与 JSON path。</para>
    /// </summary>
    public static class SkeletalBinaryCodec
    {
        public const string MagicText = "STSK";
        public const int HeaderSize = 16;
        public const ushort FormatVersion = 1;
        public const int MaxPayloadBytes = SkeletonJsonReader.MaxBytes;
        public const int OffsetMagic = 0;
        public const int OffsetVersion = 4;
        public const int OffsetFlags = 6;
        public const int OffsetPayloadLength = 8;
        public const int OffsetCrc32 = 12;

        private static readonly uint[] CrcTable = BuildCrcTable();

        private static uint[] BuildCrcTable()
        {
            var table = new uint[256];
            for (uint i = 0; i < 256; i++)
            {
                uint c = i;
                for (int k = 0; k < 8; k++) c = (c & 1u) != 0u ? (0xEDB88320u ^ (c >> 1)) : (c >> 1);
                table[i] = c;
            }
            return table;
        }

        /// <summary>标准 CRC-32（IEEE 802.3；反射多项式 0xEDB88320；"123456789" → 0xCBF43926）。</summary>
        public static uint ComputeCrc32(ReadOnlySpan<byte> data)
        {
            uint crc = 0xFFFFFFFFu;
            for (int i = 0; i < data.Length; i++) crc = CrcTable[(crc ^ data[i]) & 0xFFu] ^ (crc >> 8);
            return crc ^ 0xFFFFFFFFu;
        }

        public static uint ComputeCrc32(byte[] data)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            return ComputeCrc32(new ReadOnlySpan<byte>(data));
        }

        /// <summary>是否以 STSK 魔数开头（null/不足 4 字节 → false）。加载器据此在 binary / JSON 间分流。</summary>
        public static bool IsBinary(byte[]? bytes)
            => bytes != null && bytes.Length >= 4 && bytes[0] == (byte)'S' && bytes[1] == (byte)'T' && bytes[2] == (byte)'S' && bytes[3] == (byte)'K';

        /// <summary>是否以 STSK 魔数开头（span 版）。</summary>
        public static bool IsBinary(ReadOnlySpan<byte> bytes)
            => bytes.Length >= 4 && bytes[0] == (byte)'S' && bytes[1] == (byte)'T' && bytes[2] == (byte)'S' && bytes[3] == (byte)'K';

        private static SkeletonLoadException Err(string code, string file, string path, string message)
            => new SkeletonLoadException(code, file, path, message);

        /// <summary>
        /// 把 <see cref="SkeletonData"/> 写成 .skelb v1 容器（payload=其源 UTF-8 JSON 字节，去 BOM）。
        /// 同一 data 两次 Write 逐字节一致；Read(Write(data)) 后再 Write 也一致。
        /// 若 data 不是由 SkeletonJsonReader 解析得到（无源 JSON），抛 InvalidOperationException（v1 无对象→JSON 序列化器）。
        /// </summary>
        public static byte[] Write(SkeletonData data)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            byte[]? payload = data.SourceUtf8;
            if (payload == null)
                throw new InvalidOperationException("SkeletonData 缺少源 JSON 文本，无法写 .skelb v1（请使用 SkeletonJsonReader 解析得到的数据；v1 不做对象→JSON 序列化）。");
            if (payload.Length > MaxPayloadBytes)
                throw Err("LIMIT_EXCEEDED", "<memory>", "payload", ".skelb payload 超过上限 " + MaxPayloadBytes + " 字节：" + payload.Length);
            var result = new byte[HeaderSize + payload.Length];
            result[0] = (byte)'S'; result[1] = (byte)'T'; result[2] = (byte)'S'; result[3] = (byte)'K';
            BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(OffsetVersion, 2), FormatVersion);
            BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(OffsetFlags, 2), 0);
            BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(OffsetPayloadLength, 4), (uint)payload.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(OffsetCrc32, 4), ComputeCrc32(payload));
            Array.Copy(payload, 0, result, HeaderSize, payload.Length);
            return result;
        }

        /// <summary>
        /// 读取 .skelb v1：校验魔数/版本/flags/长度/尾随/CRC 后，把 payload 交给 SkeletonJsonReader 严格解析（语义校验同 .skel）。
        /// 错误抛 SkeletonLoadException（码见类注释）。
        /// </summary>
        public static SkeletonData Read(byte[] bytes, string? file = null, string? assetName = null)
        {
            if (bytes == null) throw new ArgumentNullException(nameof(bytes));
            file ??= "<memory>";
            if (bytes.Length < 4) throw Err("TRUNCATED", file, "header", ".skelb 少于 4 字节（缺少 STSK 魔数）。");
            if (!IsBinary(bytes)) throw Err("BAD_MAGIC", file, "magic", "不是 STSK 二进制容器（魔数不匹配；若为 .skel JSON 请走 SkeletonJsonReader）。");
            if (bytes.Length < HeaderSize) throw Err("TRUNCATED", file, "header", ".skelb 头部不足 " + HeaderSize + " 字节（实际 " + bytes.Length + "）。");
            ushort version = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(OffsetVersion, 2));
            if (version != FormatVersion)
                throw Err("UNSUPPORTED_VERSION", file, "version", "不支持的 .skelb 版本：" + version + "（仅支持 " + FormatVersion + "）。");
            ushort flags = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(OffsetFlags, 2));
            if (flags != 0)
                throw Err("UNSUPPORTED_FLAGS", file, "flags", "不支持的 .skelb flags：" + flags + "（v1 必须为 0）。");
            uint payloadLength = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(OffsetPayloadLength, 4));
            if (payloadLength > MaxPayloadBytes)
                throw Err("LIMIT_EXCEEDED", file, "payloadLength", ".skelb payload 超过上限 " + MaxPayloadBytes + " 字节：" + payloadLength);
            long expectedLength = (long)HeaderSize + payloadLength;
            if (bytes.Length < expectedLength)
                throw Err("TRUNCATED", file, "payload", ".skelb payload 截断：声明 " + payloadLength + " 字节，实际可用 " + (bytes.Length - HeaderSize) + "。");
            if (bytes.Length > expectedLength)
                throw Err("TRAILING_BYTES", file, "payload", ".skelb 尾部有多余 " + (bytes.Length - expectedLength) + " 字节（v1 要求长度严格等于头+payload）。");
            uint crc = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(OffsetCrc32, 4));
            var payload = new byte[(int)payloadLength];
            Array.Copy(bytes, HeaderSize, payload, 0, payload.Length);
            uint actual = ComputeCrc32(payload);
            if (actual != crc)
                throw Err("CRC_MISMATCH", file, "crc", "CRC32 不匹配：header=0x" + crc.ToString("X8") + "，实际=0x" + actual.ToString("X8") + "。");
            return SkeletonJsonReader.Parse(payload, file, assetName);
        }

        /// <summary>非抛异常版 Read：成功 data!=null/error=null；失败 data=null/error=异常消息（含错误码）；仅捕获 SkeletonLoadException。</summary>
        public static bool TryRead(byte[] bytes, out SkeletonData? data, out string? error, string? file = null, string? assetName = null)
        {
            try
            {
                data = Read(bytes, file, assetName);
                error = null;
                return true;
            }
            catch (SkeletonLoadException ex)
            {
                data = null;
                error = ex.Message;
                return false;
            }
        }

        /// <summary>从磁盘读 .skelb（错误 file=path；assetName 缺省由文件名去扩展名）。</summary>
        public static SkeletonData ReadFile(string path, string? assetName = null)
        {
            if (string.IsNullOrEmpty(path)) throw new ArgumentException("path 不能为空。", nameof(path));
            byte[] raw = File.ReadAllBytes(path);
            return Read(raw, path, assetName ?? SkeletonDataLoader.GetAssetName(path));
        }

        /// <summary>把 SkeletonData 写为 .skelb 磁盘文件（原子性由调用方决定；直接 WriteAllBytes）。</summary>
        public static void WriteFile(string path, SkeletonData data)
        {
            if (string.IsNullOrEmpty(path)) throw new ArgumentException("path 不能为空。", nameof(path));
            File.WriteAllBytes(path, Write(data));
        }
    }
}
