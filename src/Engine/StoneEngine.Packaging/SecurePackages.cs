using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace StoneEngine.Packaging
{
    /// <summary>安全包（SEP2）的常量与通用定义。</summary>
    public static class SecurePackageConstants
    {
        /// <summary>SEP2 容器格式版本。</summary>
        public const int FormatVersion = 1;

        /// <summary>SEP2 文件头魔数（ASCII）。</summary>
        public static readonly byte[] Magic = Encoding.ASCII.GetBytes("SEP2");

        /// <summary>自解压引擎包 footer 魔数（8 字节 ASCII，固定长度）。</summary>
        public static readonly byte[] EngineBundleMagic = Encoding.ASCII.GetBytes("SEXBNDL1");

        /// <summary>自解压引擎包 footer 固定长度：8+4+8+8+32 = 60。</summary>
        public const int EngineBundleFooterSize = 60;

        /// <summary>引擎包/游戏资产包扩展名约定。</summary>
        public const string GamePackageExtension = ".gpkg";
        public const string ScriptPackageExtension = ".spak";
        public const string EngineBundleExtension = ".exe";

        /// <summary>游戏包内 game.json 使用的脚本包文件名（Launcher 复制到资产缓存根）。</summary>
        public const string ScriptsPackageFileName = "scripts.spak";

        /// <summary>game.json / build-info.json 固定文件名。</summary>
        public const string GameManifestFileName = "game.json";
        public const string BuildInfoFileName = "build-info.json";
    }

    /// <summary>SEP2 容器种类。</summary>
    public enum SecurePackageKind : byte
    {
        /// <summary>引擎载荷（由启动器/Launcher 解密；使用平台密钥 K0）。</summary>
        Engine = 1,

        /// <summary>游戏资产包（使用每次构建的 K_game；K_game 用 K0 包装在 header）。</summary>
        GameAssets = 2,
    }

    /// <summary>
    /// 引擎包（自解压 exe）尾部的 footer 信息。
    /// <para>
    /// 布局（little-endian，60 字节）：Magic[8]="SEXBNDL1" + int32 Version + int64 PayloadOffset +
    /// int64 PayloadLength + byte[32] PayloadHash（SHA-256 of encrypted payload）。
    /// </para>
    /// </summary>
    public sealed class EngineBundleFooter
    {
        public int FormatVersion { get; init; } = 1;

        /// <summary>加密引擎载荷在 exe 文件中的起始偏移（= Launcher 存根字节数）。</summary>
        public long PayloadOffset { get; init; }

        /// <summary>加密引擎载荷长度（字节）。</summary>
        public long PayloadLength { get; init; }

        /// <summary>加密引擎载荷的 SHA-256（32 字节）。</summary>
        public byte[] PayloadHash { get; init; } = Array.Empty<byte>();

        public long PayloadEnd => PayloadOffset + PayloadLength;

        /// <summary>载荷哈希的小写十六进制（64 字符）。</summary>
        public string PayloadHashHex => Convert.ToHexString(PayloadHash).ToLowerInvariant();
    }

    /// <summary>自解压引擎包的内容摘要（供 Launcher 缓存命名/校验）。</summary>
    public sealed class EngineBundleInfo
    {
        public string ExePath { get; init; } = string.Empty;
        public string Name { get; init; } = "StoneEngine";
        public string Version { get; init; } = "1.0.0";
        public Guid PackageId { get; init; }
        public string PayloadHash { get; init; } = string.Empty;
        public int FormatVersion { get; init; } = 1;
        public long PayloadOffset { get; init; }
        public long PayloadLength { get; init; }
        public int EntryCount { get; init; }
        public long TotalPlainBytes { get; init; }
        public IReadOnlyList<string> EntryPaths { get; init; } = Array.Empty<string>();
    }

    /// <summary>游戏资产包（.gpkg）的内容摘要；DataKey 为 K_game（32 字节，供 Launcher 传 env 给 Player）。</summary>
    public sealed class SecureGamePackageInfo
    {
        public string PackagePath { get; init; } = string.Empty;
        public string Name { get; init; } = "Game";
        public string Version { get; init; } = "1.0.0";
        public Guid PackageId { get; init; }

        /// <summary>整个 .gpkg 文件的 SHA-256（小写 hex，64 字符）。</summary>
        public string PackageHash { get; init; } = string.Empty;

        /// <summary>资源包内容哈希；当前与 PackageHash 相同（用于 assets-&lt;hash16&gt; 命名）。</summary>
        public string AssetHash { get; init; } = string.Empty;

        /// <summary>K_game（32 字节）。</summary>
        public byte[] DataKey { get; init; } = Array.Empty<byte>();

        public int EntryCount { get; init; }
        public long TotalPlainBytes { get; init; }
        public IReadOnlyList<string> EntryPaths { get; init; } = Array.Empty<string>();
    }

    /// <summary>
    /// 平台密钥 K0（32 字节）的混淆载体 + AES-GCM KeyWrap。
    /// <para>
    /// 客户端加密边界：K0 终归可被提取；它只用于解包 SEP2 容器内的 K_game / 引擎载荷，
    /// 目标是防止发布物被随手解压/静态读取，不抵御内存 dump、调试或逆向。
    /// </para>
    /// </summary>
    public static class SecurePackagePlatformKey
    {
        public const int KeySize = 32;
        public const int NonceSize = 12;
        public const int TagSize = 16;
        public const int WrappedKeySize = NonceSize + KeySize + TagSize;

        /// <summary>平台密钥版本；未来轮换 K0 时递增（进入构建缓存键）。</summary>
        public const int KeyVersion = 1;

        // K0 = Scrambled XOR Mask；原值不直接以连续字节出现在源码/二进制中。
        private static readonly byte[] Scrambled =
        {
            0xE3, 0x53, 0x90, 0xFD, 0x1C, 0x6A, 0xA5, 0xAA, 0xE5, 0x63, 0xA7, 0x1C, 0x5B, 0xC3, 0xA2, 0xDD,
            0xF5, 0x20, 0x86, 0x6C, 0x5A, 0x35, 0x5D, 0x7D, 0xEA, 0x4F, 0xFF, 0x85, 0x0C, 0xBD, 0xB0, 0x35,
        };

        private static readonly byte[] Mask =
        {
            0x71, 0xEE, 0xC6, 0x7A, 0xFB, 0xC7, 0xED, 0x89, 0x5F, 0xE8, 0x60, 0xAA, 0x08, 0x59, 0xFD, 0xB4,
            0xA1, 0x37, 0x1A, 0x6B, 0xC0, 0x01, 0x58, 0xBA, 0x16, 0x15, 0xA7, 0xC5, 0xEC, 0x3C, 0x11, 0x44,
        };

        /// <summary>取平台密钥 K0 的副本（32 字节）。</summary>
        public static byte[] GetKey()
        {
            var key = new byte[KeySize];
            for (int i = 0; i < KeySize; i++) key[i] = (byte)(Scrambled[i] ^ Mask[i]);
            return key;
        }

        /// <summary>用 K0 包装 32 字节数据密钥；返回 nonce(12)+cipher(32)+tag(16) 共 60 字节。</summary>
        public static byte[] WrapKey(byte[] dataKey, byte[] associatedData)
        {
            if (dataKey == null || dataKey.Length != KeySize)
                throw new ArgumentException($"数据密钥必须为 {KeySize} 字节。", nameof(dataKey));
            byte[] k0 = GetKey();
            var nonce = RandomNumberGenerator.GetBytes(NonceSize);
            var cipher = new byte[KeySize];
            var tag = new byte[TagSize];
            using (var gcm = new AesGcm(k0, TagSize))
                gcm.Encrypt(nonce, dataKey, cipher, tag, associatedData ?? Array.Empty<byte>());
            var result = new byte[WrappedKeySize];
            Buffer.BlockCopy(nonce, 0, result, 0, NonceSize);
            Buffer.BlockCopy(cipher, 0, result, NonceSize, KeySize);
            Buffer.BlockCopy(tag, 0, result, NonceSize + KeySize, TagSize);
            return result;
        }

        /// <summary>解封由 <see cref="WrapKey"/> 产生的 60 字节密钥封装；失败抛 <see cref="InvalidDataException"/>。</summary>
        public static byte[] UnwrapKey(byte[] wrapped, byte[] associatedData)
        {
            if (wrapped == null || wrapped.Length != WrappedKeySize)
                throw new InvalidDataException("包密钥封装长度非法。");
            byte[] k0 = GetKey();
            var nonce = new byte[NonceSize];
            var cipher = new byte[KeySize];
            var tag = new byte[TagSize];
            Buffer.BlockCopy(wrapped, 0, nonce, 0, NonceSize);
            Buffer.BlockCopy(wrapped, NonceSize, cipher, 0, KeySize);
            Buffer.BlockCopy(wrapped, NonceSize + KeySize, tag, 0, TagSize);
            var key = new byte[KeySize];
            try
            {
                using var gcm = new AesGcm(k0, TagSize);
                gcm.Decrypt(nonce, cipher, tag, key, associatedData ?? Array.Empty<byte>());
            }
            catch (CryptographicException ex)
            {
                throw new InvalidDataException("包密钥解封失败（密钥封装被篡改或平台密钥不匹配）。", ex);
            }
            return key;
        }
    }

    /// <summary>安全包/运行时缓存路径约定（构建、Launcher、Player 共用）。</summary>
    public static class SecurePackagePaths
    {
        /// <summary>默认包缓存根：%LOCALAPPDATA%\StoneEngine\Packages；不可用时退回 TEMP。</summary>
        public static string DefaultCacheRoot
        {
            get
            {
                string root;
                try
                {
                    root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                }
                catch { root = string.Empty; }
                if (string.IsNullOrWhiteSpace(root)) root = Path.GetTempPath();
                return Path.Combine(root, "StoneEngine", "Packages");
            }
        }

        /// <summary>用户数据根（存档/日志）：%LOCALAPPDATA%\StoneEngine\Games。</summary>
        public static string DefaultUserDataRoot
        {
            get
            {
                string root;
                try
                {
                    root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                }
                catch { root = string.Empty; }
                if (string.IsNullOrWhiteSpace(root)) root = Path.GetTempPath();
                return Path.Combine(root, "StoneEngine", "Games");
            }
        }

        /// <summary>把任意工程名收敛为文件/目录名（不改变常规字母数字名称）。</summary>
        public static string SanitizeName(string? name)
        {
            char[] invalid = Path.GetInvalidFileNameChars();
            var chars = (string.IsNullOrWhiteSpace(name) ? "Game" : name!.Trim())
                .Select(c => invalid.Contains(c) || c == '\\' || c == '/' ? '_' : c).ToArray();
            string result = new string(chars).Trim();
            return string.IsNullOrWhiteSpace(result) ? "Game" : result;
        }

        /// <summary>引擎缓存目录：%LOCALAPPDATA%\StoneEngine\Packages\engine\&lt;name&gt;-&lt;version&gt;-&lt;hash16&gt;。</summary>
        public static string GetEngineCacheDirectory(string name, string version, string hash16, string? cacheRoot = null)
            => Path.Combine(cacheRoot ?? DefaultCacheRoot, "engine",
                $"{SanitizeName(name)}-{SanitizeName(version)}-{hash16}");

        /// <summary>游戏用户数据根：%LOCALAPPDATA%\StoneEngine\Games\&lt;name&gt;。</summary>
        public static string GetUserDataDirectory(string name, string? userDataRoot = null)
            => Path.Combine(userDataRoot ?? DefaultUserDataRoot, SanitizeName(name));

        /// <summary>正式用户存档根：...\Games\&lt;name&gt;\Saves。</summary>
        public static string GetUserSavesDirectory(string name, string? userDataRoot = null)
            => Path.Combine(GetUserDataDirectory(name, userDataRoot), "Saves");

        /// <summary>运行时日志目录：...\Games\&lt;name&gt;\Logs。</summary>
        public static string GetUserLogsDirectory(string name, string? userDataRoot = null)
            => Path.Combine(GetUserDataDirectory(name, userDataRoot), "Logs");
    }

    /// <summary>
    /// SEP2 游戏资产包（.gpkg）读取器/解包器。
    /// <para>
    /// .gpkg 内部：加密的 content/game.json/build-info/game.ico/Content/**/Scenes/**；
    /// 不含 Content/Saves、Saves、Scripts、*.spak（解包器也显式拒绝这些路径）。
    /// K_game 由 header 中 K0 包装的密钥解出；DataKey 返回给 Launcher 以环境变量传给 Player。
    /// </para>
    /// </summary>
    public static class SecureGamePackage
    {
        /// <summary>校验并打开 .gpkg，读取（解密的）索引；不写磁盘。</summary>
        public static SecureGamePackageInfo Open(string packagePath)
        {
            if (string.IsNullOrWhiteSpace(packagePath)) throw new ArgumentException("包路径为空。", nameof(packagePath));
            if (!File.Exists(packagePath)) throw new FileNotFoundException("游戏资产包不存在。", packagePath);
            using var fs = new FileStream(packagePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            return ReadInfo(fs, 0, packagePath, expectedKind: SecurePackageKind.GameAssets,
                requireFileHash: true);
        }

        /// <summary>同 <see cref="Open"/>（别名，便于调用方语义化）。</summary>
        public static SecureGamePackageInfo ReadInfo(string packagePath) => Open(packagePath);

        /// <summary>
        /// 解包 .gpkg 到 destinationDirectory（逐条 AES-GCM 解密 + 解压 + SHA-256 校验）。
        /// 不删除 destinationDirectory 中已存在的其它文件（例如调用方保留的 Content/Saves）。
        /// </summary>
        public static SecureGamePackageInfo ExtractTo(string packagePath, string destinationDirectory,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(packagePath)) throw new ArgumentException("包路径为空。", nameof(packagePath));
            if (!File.Exists(packagePath)) throw new FileNotFoundException("游戏资产包不存在。", packagePath);
            if (string.IsNullOrWhiteSpace(destinationDirectory)) throw new ArgumentException("解包目录为空。", nameof(destinationDirectory));
            using var fs = new FileStream(packagePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            var info = ReadInfo(fs, 0, packagePath, expectedKind: SecurePackageKind.GameAssets, requireFileHash: true);
            var parsed = ReadParsed(fs, 0, SecurePackageKind.GameAssets);
            ExtractEntries(fs, 0, parsed.Header, parsed.Entries, parsed.DataKey, destinationDirectory,
                SecurePackageKind.GameAssets, cancellationToken);
            return info;
        }

        internal static (SecurePackageHeader Header, List<SecurePackageEntry> Entries, byte[] DataKey) ReadParsed(
            Stream stream, long baseOffset, SecurePackageKind expectedKind)
        {
            var header = SecurePackageHeader.Read(stream, baseOffset, expectedKind);
            byte[] dataKey = ResolveDataKey(header);
            var entries = SecurePackageIndex.Read(stream, baseOffset, header, dataKey, expectedKind);
            return (header, entries, dataKey);
        }

        internal static SecureGamePackageInfo ReadInfo(Stream fs, long baseOffset, string packagePath,
            SecurePackageKind expectedKind, bool requireFileHash)
        {
            var parsed = ReadParsed(fs, baseOffset, expectedKind);
            string fileHash = string.Empty;
            if (requireFileHash)
            {
                long pos = fs.Position;
                fs.Position = 0;
                fileHash = Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
                fs.Position = pos;
            }
            return new SecureGamePackageInfo
            {
                PackagePath = packagePath,
                Name = parsed.Header.Name,
                Version = parsed.Header.Version,
                PackageId = parsed.Header.PackageId,
                PackageHash = fileHash,
                AssetHash = fileHash,
                DataKey = parsed.DataKey,
                EntryCount = parsed.Entries.Count,
                TotalPlainBytes = parsed.Entries.Sum(e => (long)e.PlainLength),
                EntryPaths = parsed.Entries.Select(e => e.Path).ToArray(),
            };
        }

        internal static byte[] ResolveDataKey(SecurePackageHeader header)
        {
            if (header.KeyMode == SecurePackageHeader.KeyModePlatform)
                return SecurePackagePlatformKey.GetKey();
            if (header.KeyMode != SecurePackageHeader.KeyModeWrappedGameKey)
                throw new InvalidDataException($"不支持的包密钥模式：{header.KeyMode}。");
            if (header.WrappedKey == null || header.WrappedKey.Length != SecurePackagePlatformKey.WrappedKeySize)
                throw new InvalidDataException("游戏资产包缺少有效的 K_game 密钥封装。");
            return SecurePackagePlatformKey.UnwrapKey(header.WrappedKey,
                SecurePackageHeader.KeyAssociatedData(header.Kind, header.PackageId));
        }

        private static void ExtractEntries(Stream fs, long baseOffset, SecurePackageHeader header,
            List<SecurePackageEntry> entries, byte[] dataKey, string destinationDirectory,
            SecurePackageKind kind, CancellationToken ct)
        {
            string root = Path.GetFullPath(destinationDirectory)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            Directory.CreateDirectory(root);
            using var gcm = new AesGcm(dataKey, SecurePackagePlatformKey.TagSize);
            foreach (var entry in entries)
            {
                ct.ThrowIfCancellationRequested();
                if (kind == SecurePackageKind.GameAssets && SecurePackageHeader.IsForbiddenGameAssetPath(entry.Path))
                    throw new InvalidDataException($"游戏资产包包含禁止的路径：{entry.Path}");
                byte[] cipher = new byte[entry.CipherLength];
                fs.Position = baseOffset + entry.Offset;
                ReadExactly(fs, cipher, "条目密文");
                byte[] payload = new byte[entry.CipherLength];
                try
                {
                    gcm.Decrypt(entry.Nonce, cipher, entry.Tag, payload, SecurePackageHeader.EntryAssociatedData(header.PackageId, entry.Path));
                }
                catch (CryptographicException ex)
                {
                    throw new InvalidDataException($"条目 '{entry.Path}' 解密/认证失败（包被篡改或损坏）。", ex);
                }
                byte[] plain;
                if (entry.Compression == SecurePackageEntry.CompressionDeflate)
                {
                    try
                    {
                        using var input = new MemoryStream(payload, writable: false);
                        using var deflate = new DeflateStream(input, CompressionMode.Decompress);
                        using var output = new MemoryStream(Math.Max(16, entry.PlainLength));
                        deflate.CopyTo(output);
                        plain = output.ToArray();
                    }
                    catch (Exception ex) when (ex is not InvalidDataException)
                    {
                        throw new InvalidDataException($"条目 '{entry.Path}' 解压失败：{ex.Message}", ex);
                    }
                }
                else
                {
                    plain = payload;
                }
                if (plain.Length != entry.PlainLength)
                    throw new InvalidDataException($"条目 '{entry.Path}' 明文长度不符（期望 {entry.PlainLength}，实际 {plain.Length}）。");
                string actualHash = Convert.ToHexString(SHA256.HashData(plain)).ToLowerInvariant();
                if (!string.Equals(actualHash, entry.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"条目 '{entry.Path}' 内容哈希不匹配（可能被篡改）。");

                string relative = entry.Path.Replace('/', Path.DirectorySeparatorChar);
                string target = Path.GetFullPath(Path.Combine(root, relative));
                if (!target.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"条目路径越出解包目录：{entry.Path}");
                string? dir = Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllBytes(target, plain);
            }
        }

        internal static void ReadExactly(Stream stream, byte[] buffer, string what)
        {
            int offset = 0;
            while (offset < buffer.Length)
            {
                int read = stream.Read(buffer, offset, buffer.Length - offset);
                if (read <= 0) throw new InvalidDataException($"{what} 数据不完整（流提前结束）。");
                offset += read;
            }
        }
    }

    /// <summary>SEP2 包头（明文最小元数据 + 密钥封装 + 索引位置）。</summary>
    public sealed class SecurePackageHeader
    {
        public const byte KeyModePlatform = 0;
        public const byte KeyModeWrappedGameKey = 1;

        private const int MaxNameBytes = 1024;
        private const int MaxVersionBytes = 256;
        private const int MaxEntryCount = 1_000_000;

        public int FormatVersion { get; init; } = SecurePackageConstants.FormatVersion;
        public SecurePackageKind Kind { get; init; }
        public byte KeyMode { get; init; }
        public Guid PackageId { get; init; }
        public string Name { get; init; } = "Game";
        public string Version { get; init; } = "1.0.0";
        public byte[]? WrappedKey { get; init; }
        public long IndexOffset { get; init; }
        public long IndexLength { get; init; }
        public byte[] IndexNonce { get; init; } = Array.Empty<byte>();
        public byte[] IndexTag { get; init; } = Array.Empty<byte>();
        public int IndexPlainLength { get; init; }
        public int EntryCount { get; init; }
        public int HeaderSize { get; init; }

        public static byte[] KeyAssociatedData(SecurePackageKind kind, Guid packageId)
            => Encoding.UTF8.GetBytes($"SEP2|Key|{(int)kind}|{packageId:N}");

        public static byte[] IndexAssociatedData(Guid packageId)
            => Encoding.UTF8.GetBytes($"SEP2|Index|{packageId:N}");

        public static byte[] EntryAssociatedData(Guid packageId, string path)
            => Encoding.UTF8.GetBytes($"SEP2|Entry|{packageId:N}|{path}");

        /// <summary>游戏资产包禁止的路径（存档/脚本不该进资产包；读侧同样强制拒绝）。</summary>
        public static bool IsForbiddenGameAssetPath(string path)
        {
            string p = path.Replace('\\', '/');
            if (p.Equals("Saves", StringComparison.OrdinalIgnoreCase) || p.StartsWith("Saves/", StringComparison.OrdinalIgnoreCase)) return true;
            if (p.Equals("Scripts", StringComparison.OrdinalIgnoreCase) || p.StartsWith("Scripts/", StringComparison.OrdinalIgnoreCase)) return true;
            if (p.StartsWith("Content/Saves/", StringComparison.OrdinalIgnoreCase) || p.Equals("Content/Saves", StringComparison.OrdinalIgnoreCase)) return true;
            if (p.EndsWith(".spak", StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        public byte[] Build()
        {
            using var ms = new MemoryStream();
            using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
            bw.Write(SecurePackageConstants.Magic);
            bw.Write(FormatVersion);
            bw.Write((byte)Kind);
            bw.Write(KeyMode);
            bw.Write((ushort)0);
            bw.Write(PackageId.ToByteArray());
            bw.Write(Name ?? string.Empty);
            bw.Write(Version ?? string.Empty);
            byte[] wrapped = WrappedKey ?? new byte[SecurePackagePlatformKey.WrappedKeySize];
            if (wrapped.Length != SecurePackagePlatformKey.WrappedKeySize)
                throw new InvalidOperationException("密钥封装长度非法。");
            bw.Write(wrapped);
            bw.Write(IndexOffset);
            bw.Write(IndexLength);
            byte[] nonce = IndexNonce ?? Array.Empty<byte>();
            byte[] tag = IndexTag ?? Array.Empty<byte>();
            if (nonce.Length != SecurePackagePlatformKey.NonceSize || tag.Length != SecurePackagePlatformKey.TagSize)
                throw new InvalidOperationException("索引 nonce/tag 长度非法。");
            bw.Write(nonce);
            bw.Write(tag);
            bw.Write(IndexPlainLength);
            bw.Write(EntryCount);
            bw.Flush();
            return ms.ToArray();
        }

        public static SecurePackageHeader Read(Stream stream, long baseOffset, SecurePackageKind expectedKind)
        {
            if (stream == null) throw new ArgumentNullException(nameof(stream));
            if (baseOffset < 0 || baseOffset >= stream.Length)
                throw new InvalidDataException("SEP2 包头越界（载荷偏移非法）。");
            stream.Position = baseOffset;
            using var br = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
            try
            {
                byte[] magic = br.ReadBytes(4);
                if (magic.Length != 4 || !magic.AsSpan().SequenceEqual(SecurePackageConstants.Magic))
                    throw new InvalidDataException("不是有效的 SEP2 安全包（魔数不匹配）。");
                int version = br.ReadInt32();
                if (version != SecurePackageConstants.FormatVersion)
                    throw new InvalidDataException($"SEP2 格式版本不匹配：包内 v{version}，当前支持 v{SecurePackageConstants.FormatVersion}。");
                byte kindByte = br.ReadByte();
                if (kindByte != (byte)SecurePackageKind.Engine && kindByte != (byte)SecurePackageKind.GameAssets)
                    throw new InvalidDataException($"SEP2 包种类非法：{kindByte}。");
                var kind = (SecurePackageKind)kindByte;
                if (kind != expectedKind)
                    throw new InvalidDataException($"SEP2 包种类不匹配：期望 {expectedKind}，实际 {kind}。");
                byte keyMode = br.ReadByte();
                br.ReadUInt16(); // reserved
                byte[] idBytes = br.ReadBytes(16);
                if (idBytes.Length != 16) throw new InvalidDataException("SEP2 包头缺少 PackageId。");
                var packageId = new Guid(idBytes);
                string name = br.ReadString();
                string ver = br.ReadString();
                if (name.Length == 0 || Encoding.UTF8.GetByteCount(name) > MaxNameBytes)
                    throw new InvalidDataException("SEP2 包名非法。");
                if (ver.Length == 0 || Encoding.UTF8.GetByteCount(ver) > MaxVersionBytes)
                    throw new InvalidDataException("SEP2 包版本非法。");
                byte[] wrapped = br.ReadBytes(SecurePackagePlatformKey.WrappedKeySize);
                if (wrapped.Length != SecurePackagePlatformKey.WrappedKeySize)
                    throw new InvalidDataException("SEP2 包头密钥封装不完整。");
                long indexOffset = br.ReadInt64();
                long indexLength = br.ReadInt64();
                byte[] indexNonce = br.ReadBytes(SecurePackagePlatformKey.NonceSize);
                byte[] indexTag = br.ReadBytes(SecurePackagePlatformKey.TagSize);
                int indexPlainLength = br.ReadInt32();
                int entryCount = br.ReadInt32();
                long headerSize = stream.Position - baseOffset;

                if (keyMode == KeyModePlatform)
                {
                    if (kind != SecurePackageKind.Engine)
                        throw new InvalidDataException("只有引擎载荷允许使用平台密钥模式。");
                }
                else if (keyMode == KeyModeWrappedGameKey)
                {
                    if (kind != SecurePackageKind.GameAssets)
                        throw new InvalidDataException("只有游戏资产包允许携带 wrapped K_game。");
                }
                else
                {
                    throw new InvalidDataException($"不支持的 SEP2 密钥模式：{keyMode}。");
                }
                if (entryCount < 0 || entryCount > MaxEntryCount)
                    throw new InvalidDataException($"SEP2 条目数非法：{entryCount}。");
                if (indexPlainLength <= 0 || indexPlainLength > 512 * 1024 * 1024)
                    throw new InvalidDataException("SEP2 索引明文长度非法。");
                if (indexOffset < headerSize || indexLength <= 0)
                    throw new InvalidDataException("SEP2 索引偏移/长度非法。");
                if (indexOffset + indexLength > stream.Length - baseOffset)
                    throw new InvalidDataException("SEP2 索引越界（包被截断或篡改）。");
                if (indexNonce.Length != SecurePackagePlatformKey.NonceSize || indexTag.Length != SecurePackagePlatformKey.TagSize)
                    throw new InvalidDataException("SEP2 索引密钥参数不完整。");

                byte[]? wrappedKey = keyMode == KeyModeWrappedGameKey ? wrapped : null;
                return new SecurePackageHeader
                {
                    FormatVersion = version,
                    Kind = kind,
                    KeyMode = keyMode,
                    PackageId = packageId,
                    Name = name,
                    Version = ver,
                    WrappedKey = wrappedKey,
                    IndexOffset = indexOffset,
                    IndexLength = indexLength,
                    IndexNonce = indexNonce,
                    IndexTag = indexTag,
                    IndexPlainLength = indexPlainLength,
                    EntryCount = entryCount,
                    HeaderSize = checked((int)headerSize),
                };
            }
            catch (EndOfStreamException ex)
            {
                throw new InvalidDataException("SEP2 包头数据不完整（文件被截断或损坏）。", ex);
            }
        }
    }

    /// <summary>SEP2 索引条目（解密后）。</summary>
    public sealed class SecurePackageEntry
    {
        public const int CompressionNone = 0;
        public const int CompressionDeflate = 1;

        public string Path { get; init; } = string.Empty;
        public long Offset { get; init; }
        public int CipherLength { get; init; }
        public int PlainLength { get; init; }
        public int Compression { get; init; }
        public byte[] Nonce { get; init; } = Array.Empty<byte>();
        public byte[] Tag { get; init; } = Array.Empty<byte>();
        public string Sha256 { get; init; } = string.Empty;
    }

    internal static class SecurePackageIndex
    {
        private sealed class Dto
        {
            public string p { get; set; } = string.Empty;
            public long o { get; set; }
            public int l { get; set; }
            public int s { get; set; }
            public int c { get; set; }
            public string n { get; set; } = string.Empty;
            public string t { get; set; } = string.Empty;
            public string h { get; set; } = string.Empty;
        }

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNameCaseInsensitive = true,
            WriteIndented = false,
        };

        public static byte[] Serialize(IReadOnlyList<SecurePackageEntry> entries)
        {
            var dtos = entries.Select(e => new Dto
            {
                p = e.Path,
                o = e.Offset,
                l = e.CipherLength,
                s = e.PlainLength,
                c = e.Compression,
                n = Convert.ToBase64String(e.Nonce),
                t = Convert.ToBase64String(e.Tag),
                h = e.Sha256,
            }).ToList();
            return JsonSerializer.SerializeToUtf8Bytes(dtos, JsonOptions);
        }

        public static List<SecurePackageEntry> Read(Stream stream, long baseOffset, SecurePackageHeader header,
            byte[] dataKey, SecurePackageKind kind)
        {
            if (header.IndexLength > int.MaxValue - 1)
                throw new InvalidDataException("SEP2 索引过大。");
            byte[] cipher = new byte[checked((int)header.IndexLength)];
            stream.Position = baseOffset + header.IndexOffset;
            SecureGamePackage.ReadExactly(stream, cipher, "索引密文");
            byte[] plain = new byte[checked((int)header.IndexLength)];
            try
            {
                using var gcm = new AesGcm(dataKey, SecurePackagePlatformKey.TagSize);
                gcm.Decrypt(header.IndexNonce, cipher, header.IndexTag, plain,
                    SecurePackageHeader.IndexAssociatedData(header.PackageId));
            }
            catch (CryptographicException ex)
            {
                throw new InvalidDataException("SEP2 索引解密/认证失败（包被篡改、损坏或密钥不匹配）。", ex);
            }
            if (plain.Length != header.IndexPlainLength)
                throw new InvalidDataException($"SEP2 索引长度不符（期望 {header.IndexPlainLength}，实际 {plain.Length}）。");
            List<Dto>? dtos;
            try
            {
                dtos = JsonSerializer.Deserialize<List<Dto>>(plain, JsonOptions);
            }
            catch (Exception ex)
            {
                throw new InvalidDataException($"SEP2 索引解析失败：{ex.Message}", ex);
            }
            if (dtos == null || dtos.Count != header.EntryCount)
                throw new InvalidDataException($"SEP2 索引条目数不符（header={header.EntryCount}，index={dtos?.Count ?? 0}）。");

            var result = new List<SecurePackageEntry>(dtos.Count);
            long entriesEnd = baseOffset + header.IndexOffset;
            foreach (var d in dtos)
            {
                string path = NormalizeEntryPath(d.p);
                if (kind == SecurePackageKind.GameAssets && SecurePackageHeader.IsForbiddenGameAssetPath(path))
                    throw new InvalidDataException($"游戏资产包包含禁止的路径：{path}");
                if (d.o < header.HeaderSize || d.l < 0 || d.s < 0 || d.o + d.l > header.IndexOffset)
                    throw new InvalidDataException($"条目 '{path}' 的偏移/长度非法（越出数据区）。");
                if (d.l > int.MaxValue - 1 || d.s > int.MaxValue - 1)
                    throw new InvalidDataException($"条目 '{path}' 过大。");
                byte[] nonce;
                byte[] tag;
                try
                {
                    nonce = Convert.FromBase64String(d.n ?? string.Empty);
                    tag = Convert.FromBase64String(d.t ?? string.Empty);
                }
                catch (FormatException)
                {
                    throw new InvalidDataException($"条目 '{path}' 的 nonce/tag 格式非法。");
                }
                if (nonce.Length != SecurePackagePlatformKey.NonceSize || tag.Length != SecurePackagePlatformKey.TagSize)
                    throw new InvalidDataException($"条目 '{path}' 的 nonce/tag 长度非法。");
                if (string.IsNullOrWhiteSpace(d.h) || d.h.Length != 64)
                    throw new InvalidDataException($"条目 '{path}' 缺少有效的 SHA-256。");
                if (d.c != SecurePackageEntry.CompressionNone && d.c != SecurePackageEntry.CompressionDeflate)
                    throw new InvalidDataException($"条目 '{path}' 的压缩方式非法：{d.c}。");
                result.Add(new SecurePackageEntry
                {
                    Path = path,
                    Offset = d.o,
                    CipherLength = d.l,
                    PlainLength = d.s,
                    Compression = d.c,
                    Nonce = nonce,
                    Tag = tag,
                    Sha256 = d.h.ToLowerInvariant(),
                });
            }
            return result;
        }

        /// <summary>规范化并校验包内相对路径（拒绝绝对路径、盘符、..、非法字符、重复分隔符）。</summary>
        public static string NormalizeEntryPath(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) throw new InvalidDataException("条目路径为空。");
            if (raw.Length > 1024) throw new InvalidDataException("条目路径过长。");
            string p = raw.Replace('\\', '/');
            if (p.StartsWith("/", StringComparison.Ordinal) || p.Contains(':'))
                throw new InvalidDataException($"条目路径非法（绝对路径/盘符）：{raw}");
            string[] parts = p.Split('/');
            if (parts.Length == 0 || parts.Length > 64) throw new InvalidDataException($"条目路径层级非法：{raw}");
            char[] invalid = Path.GetInvalidFileNameChars();
            foreach (string part in parts)
            {
                if (string.IsNullOrEmpty(part) || part == "." || part == "..")
                    throw new InvalidDataException($"条目路径非法（空段/上跳）：{raw}");
                if (part.IndexOfAny(invalid) >= 0)
                    throw new InvalidDataException($"条目路径含非法字符：{raw}");
                if (part.EndsWith(" ", StringComparison.Ordinal) || part.EndsWith(".", StringComparison.Ordinal))
                    throw new InvalidDataException($"条目路径含非法结尾：{raw}");
            }
            return string.Join("/", parts);
        }
    }

    /// <summary>SEP2 容器写入器（构建期使用；读取用 <see cref="SecureGamePackage"/> / <see cref="SecureEngineBundle"/>）。</summary>
    public static class SecurePackageWriter
    {
        /// <summary>生成随机 32 字节 K_game（CSPRNG）。</summary>
        public static byte[] GenerateGameKey() => RandomNumberGenerator.GetBytes(SecurePackagePlatformKey.KeySize);

        /// <summary>
        /// 把 sourceDirectory 中 include 选中的文件打成 .gpkg：
        /// 每条目 AES-256-GCM + 可选 Deflate；加密索引；K_game 用 K0 包装写入 header。
        /// </summary>
        public static void CreateGamePackage(string sourceDirectory, string outputPath, byte[] gameKey,
            string name, string version, Func<string, bool>? include = null, CancellationToken cancellationToken = default)
        {
            if (gameKey == null || gameKey.Length != SecurePackagePlatformKey.KeySize)
                throw new ArgumentException($"K_game 必须为 {SecurePackagePlatformKey.KeySize} 字节。", nameof(gameKey));
            CreatePackageCore(sourceDirectory, outputPath, SecurePackageKind.GameAssets, name, version,
                gameKey, SecurePackageHeader.KeyModeWrappedGameKey, include, cancellationToken);
        }

        /// <summary>把 sourceDirectory 中 include 选中的引擎文件打成 SEP2 Engine 载荷（data key = 平台 K0）。</summary>
        public static void CreateEnginePayload(string sourceDirectory, string outputPath, string name, string version,
            Func<string, bool>? include = null, CancellationToken cancellationToken = default)
        {
            CreatePackageCore(sourceDirectory, outputPath, SecurePackageKind.Engine, name, version,
                SecurePackagePlatformKey.GetKey(), SecurePackageHeader.KeyModePlatform, include, cancellationToken);
        }

        private static void CreatePackageCore(string sourceDirectory, string outputPath, SecurePackageKind kind,
            string name, string version, byte[] dataKey, byte keyMode, Func<string, bool>? include,
            CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(sourceDirectory) || !Directory.Exists(sourceDirectory))
                throw new DirectoryNotFoundException($"安全包源目录不存在：{sourceDirectory}");
            if (string.IsNullOrWhiteSpace(outputPath)) throw new ArgumentException("输出路径为空。", nameof(outputPath));
            if (string.IsNullOrWhiteSpace(name)) name = "Game";
            if (string.IsNullOrWhiteSpace(version)) version = "1.0.0";

            string fullSource = Path.GetFullPath(sourceDirectory)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var files = Directory.EnumerateFiles(fullSource, "*", SearchOption.AllDirectories)
                .Select(f => new
                {
                    Full = f,
                    Rel = SecurePackageIndex.NormalizeEntryPath(Path.GetRelativePath(fullSource, f).Replace('\\', '/')),
                })
                .Where(f => include == null || include(f.Rel))
                .OrderBy(f => f.Rel, StringComparer.OrdinalIgnoreCase)
                .ToList();
            foreach (var f in files)
            {
                if ((kind == SecurePackageKind.GameAssets && SecurePackageHeader.IsForbiddenGameAssetPath(f.Rel)))
                    throw new InvalidOperationException($"游戏资产包不能包含路径：{f.Rel}");
            }

            var packageId = Guid.NewGuid();
            string? dir = Path.GetDirectoryName(Path.GetFullPath(outputPath));
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string temp = outputPath + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                using (var fs = new FileStream(temp, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
                {
                    byte[] wrappedKey = keyMode == SecurePackageHeader.KeyModeWrappedGameKey
                        ? SecurePackagePlatformKey.WrapKey(dataKey, SecurePackageHeader.KeyAssociatedData(kind, packageId))
                        : Array.Empty<byte>();
                    var placeholder = new SecurePackageHeader
                    {
                        Kind = kind,
                        KeyMode = keyMode,
                        PackageId = packageId,
                        Name = name,
                        Version = version,
                        WrappedKey = wrappedKey.Length > 0 ? wrappedKey : null,
                        IndexNonce = new byte[SecurePackagePlatformKey.NonceSize],
                        IndexTag = new byte[SecurePackagePlatformKey.TagSize],
                    };
                    byte[] headerTemplate = placeholder.Build();
                    long headerSize = headerTemplate.Length;
                    fs.Write(headerTemplate, 0, headerTemplate.Length);

                    var entries = new List<SecurePackageEntry>(files.Count);
                    using var gcm = new AesGcm(dataKey, SecurePackagePlatformKey.TagSize);
                    foreach (var file in files)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        byte[] plain = File.ReadAllBytes(file.Full);
                        int compression = SecurePackageEntry.CompressionNone;
                        byte[] payload = plain;
                        if (plain.Length > 0)
                        {
                            using var ms = new MemoryStream();
                            using (var deflate = new DeflateStream(ms, CompressionLevel.Fastest, leaveOpen: true))
                                deflate.Write(plain, 0, plain.Length);
                            byte[] compressed = ms.ToArray();
                            if (compressed.Length < plain.Length)
                            {
                                payload = compressed;
                                compression = SecurePackageEntry.CompressionDeflate;
                            }
                        }
                        byte[] nonce = RandomNumberGenerator.GetBytes(SecurePackagePlatformKey.NonceSize);
                        byte[] cipher = new byte[payload.Length];
                        byte[] tag = new byte[SecurePackagePlatformKey.TagSize];
                        gcm.Encrypt(nonce, payload, cipher, tag, SecurePackageHeader.EntryAssociatedData(packageId, file.Rel));
                        long offset = fs.Position;
                        fs.Write(cipher, 0, cipher.Length);
                        entries.Add(new SecurePackageEntry
                        {
                            Path = file.Rel,
                            Offset = offset,
                            CipherLength = cipher.Length,
                            PlainLength = plain.Length,
                            Compression = compression,
                            Nonce = nonce,
                            Tag = tag,
                            Sha256 = Convert.ToHexString(SHA256.HashData(plain)).ToLowerInvariant(),
                        });
                    }

                    byte[] indexPlain = SecurePackageIndex.Serialize(entries);
                    byte[] indexNonce = RandomNumberGenerator.GetBytes(SecurePackagePlatformKey.NonceSize);
                    byte[] indexCipher = new byte[indexPlain.Length];
                    byte[] indexTag = new byte[SecurePackagePlatformKey.TagSize];
                    gcm.Encrypt(indexNonce, indexPlain, indexCipher, indexTag,
                        SecurePackageHeader.IndexAssociatedData(packageId));
                    long indexOffset = fs.Position;
                    fs.Write(indexCipher, 0, indexCipher.Length);

                    var finalHeader = new SecurePackageHeader
                    {
                        Kind = kind,
                        KeyMode = keyMode,
                        PackageId = packageId,
                        Name = name,
                        Version = version,
                        WrappedKey = wrappedKey.Length > 0 ? wrappedKey : null,
                        IndexOffset = indexOffset,
                        IndexLength = indexCipher.Length,
                        IndexNonce = indexNonce,
                        IndexTag = indexTag,
                        IndexPlainLength = indexPlain.Length,
                        EntryCount = entries.Count,
                    };
                    byte[] header = finalHeader.Build();
                    if (header.Length != headerSize)
                        throw new InvalidOperationException("SEP2 包头长度不一致（内部错误）。");
                    fs.Position = 0;
                    fs.Write(header, 0, header.Length);
                    fs.Flush();
                }
                if (File.Exists(outputPath)) File.Delete(outputPath);
                File.Move(temp, outputPath);
            }
            finally
            {
                try { if (File.Exists(temp)) File.Delete(temp); } catch { }
            }
        }
    }

    /// <summary>
    /// 自解压引擎包（&lt;SafeName&gt;.exe = 单文件 Launcher 存根 + SEP2 加密引擎载荷 + 60B footer）的读写。
    /// <para>
    /// 构建期：<see cref="AppendPayload"/> 生成 exe；运行时：Launcher 以
    /// <c>Environment.ProcessPath</c> 调用 <see cref="ReadFooter"/> / <see cref="ReadInfo"/> /
    /// <see cref="ExtractTo"/>，用 K0 解密载荷（payload 是 SEP2 Engine 容器，key=K0）。
    /// </para>
    /// </summary>
    public static class SecureEngineBundle
    {
        public const int FooterSize = SecurePackageConstants.EngineBundleFooterSize;

        /// <summary>尝试读取 footer；不是自解压引擎包（或 footer 损坏）返回 false。</summary>
        public static bool TryReadFooter(string exePath, out EngineBundleFooter footer)
        {
            footer = new EngineBundleFooter();
            try
            {
                if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath)) return false;
                using var fs = new FileStream(exePath, FileMode.Open, FileAccess.Read, FileShare.Read);
                if (fs.Length < FooterSize) return false;
                fs.Position = fs.Length - FooterSize;
                byte[] footerBytes = new byte[FooterSize];
                int read = 0;
                while (read < footerBytes.Length)
                {
                    int n = fs.Read(footerBytes, read, footerBytes.Length - read);
                    if (n <= 0) return false;
                    read += n;
                }
                if (!footerBytes.AsSpan(0, 8).SequenceEqual(SecurePackageConstants.EngineBundleMagic)) return false;
                using var br = new BinaryReader(new MemoryStream(footerBytes, 8, FooterSize - 8, writable: false));
                int version = br.ReadInt32();
                long offset = br.ReadInt64();
                long length = br.ReadInt64();
                byte[] hash = br.ReadBytes(32);
                long fileLength = fs.Length;
                if (version != 1 || offset < 0 || length <= 0 || hash.Length != 32) return false;
                if (offset + length != fileLength - FooterSize) return false;
                footer = new EngineBundleFooter
                {
                    FormatVersion = version,
                    PayloadOffset = offset,
                    PayloadLength = length,
                    PayloadHash = hash,
                };
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>读取 footer；不是自解压引擎包或损坏时抛 <see cref="InvalidDataException"/>。</summary>
        public static EngineBundleFooter ReadFooter(string exePath)
        {
            if (string.IsNullOrWhiteSpace(exePath)) throw new ArgumentException("exe 路径为空。", nameof(exePath));
            if (!File.Exists(exePath)) throw new FileNotFoundException("引擎包 exe 不存在。", exePath);
            if (!TryReadFooter(exePath, out var footer))
                throw new InvalidDataException($"不是有效的自解压引擎包（缺少/损坏 SEXBNDL1 footer）：{exePath}");
            return footer;
        }

        /// <summary>读取并校验引擎包摘要（校验 footer 载荷哈希 + 解密 payload 索引）；不解包到磁盘。</summary>
        public static EngineBundleInfo ReadInfo(string exePath)
        {
            var footer = ReadFooter(exePath);
            using var fs = new FileStream(exePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            VerifyPayloadHash(fs, footer);
            var parsed = SecureGamePackage.ReadParsed(fs, footer.PayloadOffset, SecurePackageKind.Engine);
            return BuildInfo(exePath, footer, parsed.Header, parsed.Entries);
        }

        /// <summary>
        /// 解包自解压引擎包到 destinationDirectory（逐个 entry 解密 + 校验）；返回 info。
        /// 篡改/损坏抛 <see cref="InvalidDataException"/>。
        /// </summary>
        public static EngineBundleInfo ExtractTo(string exePath, string destinationDirectory,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(destinationDirectory))
                throw new ArgumentException("解包目录为空。", nameof(destinationDirectory));
            var footer = ReadFooter(exePath);
            using var fs = new FileStream(exePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            VerifyPayloadHash(fs, footer);
            var parsed = SecureGamePackage.ReadParsed(fs, footer.PayloadOffset, SecurePackageKind.Engine);
            var info = BuildInfo(exePath, footer, parsed.Header, parsed.Entries);
            string root = Path.GetFullPath(destinationDirectory)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            Directory.CreateDirectory(root);
            using var gcm = new AesGcm(parsed.DataKey, SecurePackagePlatformKey.TagSize);
            foreach (var entry in parsed.Entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                byte[] cipher = new byte[entry.CipherLength];
                fs.Position = footer.PayloadOffset + entry.Offset;
                SecureGamePackage.ReadExactly(fs, cipher, "引擎条目密文");
                byte[] payload = new byte[entry.CipherLength];
                try
                {
                    gcm.Decrypt(entry.Nonce, cipher, entry.Tag, payload,
                        SecurePackageHeader.EntryAssociatedData(parsed.Header.PackageId, entry.Path));
                }
                catch (CryptographicException ex)
                {
                    throw new InvalidDataException($"引擎条目 '{entry.Path}' 解密/认证失败。", ex);
                }
                byte[] plain;
                if (entry.Compression == SecurePackageEntry.CompressionDeflate)
                {
                    using var input = new MemoryStream(payload, writable: false);
                    using var deflate = new DeflateStream(input, CompressionMode.Decompress);
                    using var output = new MemoryStream(Math.Max(16, entry.PlainLength));
                    deflate.CopyTo(output);
                    plain = output.ToArray();
                }
                else plain = payload;
                if (plain.Length != entry.PlainLength)
                    throw new InvalidDataException($"引擎条目 '{entry.Path}' 明文长度不符。");
                string actual = Convert.ToHexString(SHA256.HashData(plain)).ToLowerInvariant();
                if (!string.Equals(actual, entry.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"引擎条目 '{entry.Path}' 哈希不匹配。");
                string target = Path.GetFullPath(Path.Combine(root, entry.Path.Replace('/', Path.DirectorySeparatorChar)));
                if (!target.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"引擎条目路径越界：{entry.Path}");
                string? dir = Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllBytes(target, plain);
            }
            return info;
        }

        /// <summary>
        /// 构建期：把单文件 Launcher 存根 + SEP2 加密引擎载荷 + footer 组装为自解压 &lt;SafeName&gt;.exe。
        /// 输出先写临时文件再替换；不改动存根/载荷源文件。
        /// </summary>
        public static void AppendPayload(string launcherStubPath, string securePayloadPath, string outputExePath)
        {
            if (string.IsNullOrWhiteSpace(launcherStubPath) || !File.Exists(launcherStubPath))
                throw new FileNotFoundException("Launcher 存根不存在。", launcherStubPath);
            if (string.IsNullOrWhiteSpace(securePayloadPath) || !File.Exists(securePayloadPath))
                throw new FileNotFoundException("加密引擎载荷不存在。", securePayloadPath);
            if (string.IsNullOrWhiteSpace(outputExePath)) throw new ArgumentException("输出 exe 路径为空。", nameof(outputExePath));
            string stubFull = Path.GetFullPath(launcherStubPath);
            string outFull = Path.GetFullPath(outputExePath);
            if (string.Equals(stubFull, outFull, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("输出 exe 不能覆盖 Launcher 存根。");
            string? dir = Path.GetDirectoryName(outFull);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string temp = outFull + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                using (var output = new FileStream(temp, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
                {
                    using (var stub = new FileStream(stubFull, FileMode.Open, FileAccess.Read, FileShare.Read))
                        stub.CopyTo(output);
                    long payloadOffset = output.Position;
                    long payloadLength;
                    byte[] payloadHash;
                    using (var payload = new FileStream(securePayloadPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                    {
                        using var sha = SHA256.Create();
                        byte[] buffer = new byte[64 * 1024];
                        int read;
                        long total = 0;
                        while ((read = payload.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            output.Write(buffer, 0, read);
                            sha.TransformBlock(buffer, 0, read, null, 0);
                            total += read;
                        }
                        sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                        payloadLength = total;
                        payloadHash = sha.Hash!;
                    }
                    if (payloadLength <= 0) throw new InvalidDataException("加密引擎载荷为空。");
                    using var bw = new BinaryWriter(output, Encoding.UTF8, leaveOpen: true);
                    bw.Write(SecurePackageConstants.EngineBundleMagic);
                    bw.Write(1);
                    bw.Write(payloadOffset);
                    bw.Write(payloadLength);
                    bw.Write(payloadHash);
                    bw.Flush();
                }
                if (File.Exists(outFull)) File.Delete(outFull);
                File.Move(temp, outFull);
            }
            finally
            {
                try { if (File.Exists(temp)) File.Delete(temp); } catch { }
            }
        }

        private static EngineBundleInfo BuildInfo(string exePath, EngineBundleFooter footer,
            SecurePackageHeader header, List<SecurePackageEntry> entries)
            => new()
            {
                ExePath = exePath,
                Name = header.Name,
                Version = header.Version,
                PackageId = header.PackageId,
                PayloadHash = footer.PayloadHashHex,
                FormatVersion = footer.FormatVersion,
                PayloadOffset = footer.PayloadOffset,
                PayloadLength = footer.PayloadLength,
                EntryCount = entries.Count,
                TotalPlainBytes = entries.Sum(e => (long)e.PlainLength),
                EntryPaths = entries.Select(e => e.Path).ToArray(),
            };

        private static void VerifyPayloadHash(FileStream fs, EngineBundleFooter footer)
        {
            fs.Position = footer.PayloadOffset;
            using var sha = SHA256.Create();
            byte[] buffer = new byte[64 * 1024];
            long remaining = footer.PayloadLength;
            while (remaining > 0)
            {
                int want = (int)Math.Min(buffer.Length, remaining);
                int read = fs.Read(buffer, 0, want);
                if (read <= 0) throw new InvalidDataException("引擎载荷数据不完整（文件被截断）。");
                sha.TransformBlock(buffer, 0, read, null, 0);
                remaining -= read;
            }
            sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
            if (sha.Hash == null || !sha.Hash.AsSpan().SequenceEqual(footer.PayloadHash))
                throw new InvalidDataException("引擎载荷哈希不匹配（引擎包被篡改或损坏）。");
        }
    }
}
