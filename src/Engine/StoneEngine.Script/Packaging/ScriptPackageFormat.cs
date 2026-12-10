namespace StoneEngine.Script.Packaging
{
    /// <summary>
    /// 脚本包 <c>.spak</c> 的二进制格式常量与布局定义。
    /// <para>
    /// 布局（小端）：
    /// <code>
    /// Magic(4) Version(1) Flags(1) KdfId(2) EntryCount(4)
    /// 每条：PlainLen(4) NonceLen(4) Nonce(12) CipherLen(4) Ciphertext(n) TagLen(4) Tag(16)
    /// </code>
    /// 每条加密载荷 = UTF8(虚拟路径 + '\n' + 源码文本)——<b>路径与源码一并加密</b>，
    /// 包内不含任何可读信息。密钥不进包（由构建期生成的 <c>ScriptPackageKey.g.cs</c> 提供）；
    /// 完整性由每条的 GCM 认证标签保证，故不再额外存 CRC。
    /// </para>
    /// </summary>
    public static class ScriptPackageFormat
    {
        /// <summary>魔数 "SPK1"（字节序列 'S','P','K','1'）。</summary>
        public static readonly byte[] Magic = { (byte)'S', (byte)'P', (byte)'K', (byte)'1' };

        /// <summary>当前格式版本。</summary>
        public const byte Version = 1;

        /// <summary>Flags 位：使用 AES-GCM（当前固定置位）。</summary>
        public const byte FlagAesGcm = 0x01;

        /// <summary>KdfId：密钥由生成的 <c>ScriptPackageKey</c> 常量类提供（当前唯一取值）。</summary>
        public const ushort KdfEmbeddedKey = 0;
    }
}
