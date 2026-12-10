using System.Security.Cryptography;
using System.Text;

namespace StoneEngine.Script.Packaging
{
    /// <summary>
    /// 脚本包 <c>.spak</c> 读取器：解析容器并逐条 AES-GCM 解密，得到内存脚本源
    /// （<see cref="ScriptSourceUnit"/>），全程在内存中完成、绝不写回磁盘。
    /// </summary>
    public static class ScriptPackageReader
    {
        /// <summary>
        /// 读取并解密脚本包。
        /// </summary>
        /// <param name="package">包字节。</param>
        /// <param name="key">AES-256 密钥。</param>
        /// <param name="sources">解密得到的脚本源列表。</param>
        /// <param name="error">失败原因（成功时为空）。</param>
        /// <returns>成功返回 true。</returns>
        public static bool TryRead(byte[] package, byte[] key, out List<ScriptSourceUnit> sources, out string error)
        {
            sources = new List<ScriptSourceUnit>();
            error = string.Empty;

            try
            {
                using var ms = new MemoryStream(package, writable: false);
                using var br = new BinaryReader(ms, Encoding.UTF8, leaveOpen: true);

                var magic = br.ReadBytes(ScriptPackageFormat.Magic.Length);
                for (int i = 0; i < magic.Length; i++)
                {
                    if (magic[i] != ScriptPackageFormat.Magic[i])
                    {
                        error = "SE9103 脚本包魔数不匹配（文件不是有效的 .spak 或已损坏）。";
                        return false;
                    }
                }

                byte version = br.ReadByte();
                if (version != ScriptPackageFormat.Version)
                {
                    error = $"SE9103 脚本包版本不匹配：包内 v{version}，当前支持 v{ScriptPackageFormat.Version}。";
                    return false;
                }
                br.ReadByte();      // flags（当前仅 AES-GCM）
                br.ReadUInt16();    // KdfId

                int count = br.ReadInt32();
                for (int i = 0; i < count; i++)
                {
                    int plainLen = br.ReadInt32();
                    int nonceLen = br.ReadInt32();
                    byte[] nonce = br.ReadBytes(nonceLen);
                    int cipherLen = br.ReadInt32();
                    byte[] cipher = br.ReadBytes(cipherLen);
                    int tagLen = br.ReadInt32();
                    byte[] tag = br.ReadBytes(tagLen);

                    // 加密载荷 = UTF8(虚拟路径 + '\n' + 源码文本)，路径与源码一并加密
                    byte[] plain = ScriptPackageCrypto.Decrypt(key, nonce, cipher, tag);
                    if (plainLen != plain.Length)
                    {
                        error = $"SE9103 脚本条目 #{i} 解密长度不符（期望 {plainLen}，实际 {plain.Length}）。";
                        return false;
                    }

                    string payload = Encoding.UTF8.GetString(plain);
                    int sep = payload.IndexOf('\n');
                    if (sep < 0)
                    {
                        error = $"SE9103 脚本条目 #{i} 载荷格式非法（缺少路径分隔）。";
                        return false;
                    }
                    sources.Add(new ScriptSourceUnit(payload[..sep], payload[(sep + 1)..]));
                }
                return true;
            }
            catch (CryptographicException)
            {
                error = "SE9103 脚本包解密失败（GCM 认证标签不匹配，包体可能被篡改或损坏）。";
                return false;
            }
            catch (EndOfStreamException)
            {
                error = "SE9103 脚本包数据不完整（流提前结束）。";
                return false;
            }
            catch (Exception ex)
            {
                error = $"SE9103 脚本包解析异常：{ex.Message}";
                return false;
            }
        }
    }
}
