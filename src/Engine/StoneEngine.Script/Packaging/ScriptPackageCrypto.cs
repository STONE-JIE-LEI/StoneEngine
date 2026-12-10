using System.Security.Cryptography;

namespace StoneEngine.Script.Packaging
{
    /// <summary>
    /// 脚本包（<c>.spak</c>）的加解密与密钥混淆工具。
    /// <para>
    /// 算法：AES-256-GCM（认证加密，自带 16 字节完整性标签，无需额外校验字段）；
    /// 每条脚本使用独立随机 12 字节 nonce（nonce 明文随包存储，非机密）。
    /// </para>
    /// <para>
    /// <b>威胁模型</b>：目标是防止发布产物被随手用记事本/IDE 打开即看到游戏逻辑源码。
    /// 密钥终归会在进程内存中还原，因此<b>无法</b>抵御能 dump 内存、反编译 IL 或下断点
    /// 的逆向者——这是客户端加密的固有边界，文档与使用方须知悉。
    /// </para>
    /// </summary>
    public static class ScriptPackageCrypto
    {
        /// <summary>AES-256 密钥长度（字节）。</summary>
        public const int KeySize = 32;

        /// <summary>GCM 推荐的 nonce 长度（字节）。</summary>
        public const int NonceSize = 12;

        /// <summary>GCM 认证标签长度（字节）。</summary>
        public const int TagSize = 16;

        /// <summary>生成随机 AES-256 密钥（构建期调用，每次不同）。</summary>
        public static byte[] GenKey()
        {
            var key = new byte[KeySize];
            RandomNumberGenerator.Fill(key);
            return key;
        }

        /// <summary>生成随机 nonce（每条脚本一个）。</summary>
        public static byte[] GenNonce()
        {
            var nonce = new byte[NonceSize];
            RandomNumberGenerator.Fill(nonce);
            return nonce;
        }

        /// <summary>
        /// 混淆密钥：用一次性随机掩码 XOR 拆分。还原需同时拿到两份数据（见 <see cref="RestoreKey"/>）。
        /// 目的是提高"直接搜索字节还原密钥"的成本，不是强加密。
        /// </summary>
        /// <param name="key">原始密钥。</param>
        /// <returns>混淆后数据与配套掩码。</returns>
        public static (byte[] Scrambled, byte[] Mask) Obfuscate(byte[] key)
        {
            var mask = new byte[key.Length];
            RandomNumberGenerator.Fill(mask);
            var scrambled = new byte[key.Length];
            for (int i = 0; i < key.Length; i++)
                scrambled[i] = (byte)(key[i] ^ mask[i]);
            return (scrambled, mask);
        }

        /// <summary>还原 <see cref="Obfuscate"/> 混淆后的密钥。</summary>
        /// <param name="scrambled">混淆数据。</param>
        /// <param name="mask">掩码。</param>
        /// <returns>原始密钥；长度不一致时按较短长度处理。</returns>
        public static byte[] RestoreKey(byte[] scrambled, byte[] mask)
        {
            int n = Math.Min(scrambled.Length, mask.Length);
            var key = new byte[n];
            for (int i = 0; i < n; i++)
                key[i] = (byte)(scrambled[i] ^ mask[i]);
            return key;
        }

        /// <summary>AES-GCM 加密（密文长度 = 明文长度）。</summary>
        public static void Encrypt(byte[] key, byte[] nonce, byte[] plain, out byte[] cipher, out byte[] tag)
        {
            using var gcm = new AesGcm(key, TagSize);
            cipher = new byte[plain.Length];
            tag = new byte[TagSize];
            gcm.Encrypt(nonce, plain, cipher, tag);
        }

        /// <summary>
        /// AES-GCM 解密并校验认证标签。
        /// </summary>
        /// <exception cref="CryptographicException">标签校验失败（包被篡改或损坏）。</exception>
        public static byte[] Decrypt(byte[] key, byte[] nonce, byte[] cipher, byte[] tag)
        {
            using var gcm = new AesGcm(key, TagSize);
            var plain = new byte[cipher.Length];
            gcm.Decrypt(nonce, cipher, tag, plain);
            return plain;
        }
    }
}
