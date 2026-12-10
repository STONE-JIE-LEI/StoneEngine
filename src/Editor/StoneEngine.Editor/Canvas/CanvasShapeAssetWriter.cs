using StoneEngine.Rendering.Canvas;
using System;
using System.IO;
using System.Text;

namespace StoneEngine.Editor.CanvasEdit
{
    /// <summary>
    /// 画布矢量资产写盘：原子替换（先写 <c>.tmp</c> 再 <c>File.Replace</c>），失败返回错误文案而不抛。
    /// <para>
    /// 与 <c>TilemapAssetWriter.SaveToAsset</c> 同一契约：调用方拿 <c>null</c> 表示成功、非空字符串表示失败；
    /// 失败时<b>原文件字节保持不变</b>（不会写出半截 JSON）。
    /// </para>
    /// </summary>
    public static class CanvasShapeAssetWriter
    {
        /// <summary>把资产写到绝对路径。</summary>
        /// <param name="asset">画布资产。</param>
        /// <param name="absolutePath">目标文件绝对路径（目录不存在会自动创建）。</param>
        /// <returns>成功返回 null；失败返回错误文案。</returns>
        public static string? SaveToFile(CanvasShapeAsset asset, string absolutePath)
        {
            if (asset == null) return "资产为空";
            if (string.IsNullOrWhiteSpace(absolutePath)) return "目标路径为空";

            string json;
            try { json = CanvasShapeAssetJson.ToJson(asset); }
            catch (Exception ex) { return $"序列化失败：{ex.GetType().Name}: {ex.Message}"; }

            string tmp = absolutePath + ".tmp";
            try
            {
                string? dir = Path.GetDirectoryName(absolutePath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                File.WriteAllText(tmp, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

                if (File.Exists(absolutePath))
                {
                    File.Replace(tmp, absolutePath, destinationBackupFileName: null);
                }
                else
                {
                    File.Move(tmp, absolutePath);
                }
                return null;
            }
            catch (Exception ex)
            {
                TryDelete(tmp);
                return $"写入失败：{ex.GetType().Name}: {ex.Message}";
            }
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { /* 清理失败不影响错误上报 */ }
        }
    }
}
