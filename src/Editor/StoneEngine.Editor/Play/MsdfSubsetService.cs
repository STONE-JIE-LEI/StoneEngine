using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using StoneEngine.Editor.Data;

namespace StoneEngine.Editor.Play
{
    /// <summary>
    /// MSDF 子集图集的"工程侧"管理：扫描工程用到的字符、判断图集是否过期、按需重新生成。
    /// <para>
    /// 生成本身依赖 Node 端工具（msdf-bmfont-xml，见 tools/gen-msdf-subset.ps1），
    /// 这里只负责"何时需要重新生成"与"调用脚本"，并把字符集落到图集旁边（<c>UI.charset.txt</c>）作为过期判据。
    /// </para>
    /// </summary>
    public static class MsdfSubsetService
    {
        /// <summary>工程内 MSDF 字体目录（相对工程根）。</summary>
        public static string SubsetDirectory(EditorProject project)
            => Path.Combine(project.RootPath, "Data", "Content", "EngineContent", "Fonts", "MSDF");

        /// <summary>字符集记录路径（放在 Data 根，**不进 Content**，避免被打包进游戏）。</summary>
        public static string CharsetRecordPath(EditorProject project)
            => Path.Combine(project.RootPath, "Data", "msdf-UI.charset.txt");

        /// <summary>工程是否已启用 MSDF 文本（存在子集图集即视为启用）。</summary>
        public static bool IsEnabled(EditorProject project)
            => File.Exists(Path.Combine(SubsetDirectory(project), "UI.msdf"))
               || File.Exists(Path.Combine(SubsetDirectory(project), "UI.json"));

        /// <summary>扫描工程实际用到的字符（ASCII + 工程内 CJK）。</summary>
        public static string ScanCharset(EditorProject project)
        {
            var chars = new SortedSet<char>();
            for (char c = (char)0x20; c < (char)0x7F; c++) chars.Add(c);
            foreach (char c in "（）【】「」、，。：；！？—…《》·“”‘’￥％＃＠") chars.Add(c);

            foreach (string root in new[]
                     {
                         Path.Combine(project.RootPath, "Data"),
                         Path.Combine(project.RootPath, "CSharpProject-NET8.0"),
                     })
            {
                if (!Directory.Exists(root)) continue;
                foreach (string file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
                {
                    string ext = Path.GetExtension(file).ToLowerInvariant();
                    try
                    {
                        if (ext is ".gui" or ".comc" or ".json" or ".uith" or ".lvlset" or ".smgproj")
                        {
                            // .gui/.json 里的中文以 \\uXXXX 转义存储（实测编辑器保存就是转义形式），
                            // 不解码的话中文永远不会进入子集图集 ⇒ 全部走位图回退。
                            AddCjk(chars, DecodeUnicodeEscapes(File.ReadAllText(file)));
                        }
                        else if (ext == ".cs")
                        {
                            // 只取字符串字面量里的 CJK（注释不计入，省图集）
                            foreach (System.Text.RegularExpressions.Match m in
                                     System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(file), "\"([^\"\\\\]|\\\\.)*\""))
                                AddCjk(chars, m.Value);
                        }
                    }
                    catch
                    {
                        // 读不了的文件跳过（权限/编码），不影响整体
                    }
                }
            }
            var sb = new StringBuilder(chars.Count);
            foreach (char c in chars) sb.Append(c);
            return sb.ToString();
        }

        /// <summary>把 JSON 里以 <c>\uXXXX</c> 转义的中文字符还原（其余反斜杠不动）。</summary>
        private static string DecodeUnicodeEscapes(string text)
        {
            if (string.IsNullOrEmpty(text) || text.IndexOf("\\u", StringComparison.Ordinal) < 0) return text;
            return System.Text.RegularExpressions.Regex.Replace(text, @"\\u([0-9a-fA-F]{4})",
                m => ((char)Convert.ToInt32(m.Groups[1].Value, 16)).ToString());
        }
        private static void AddCjk(SortedSet<char> set, string text)
        {
            foreach (char c in text)
                if (c >= '\u4e00' && c <= '\u9fa5') set.Add(c);
        }

        /// <summary>图集是否过期（字符集与生成时不同 / 没有记录）。</summary>
        public static bool IsStale(EditorProject project, out string reason)
        {
            reason = string.Empty;
            if (!IsEnabled(project)) return false;
            string record = CharsetRecordPath(project);
            string current = ScanCharset(project);
            if (!File.Exists(record))
            {
                reason = "缺少字符集记录（UI.charset.txt），无法判断是否过期";
                return true;
            }
            string previous = File.ReadAllText(record, Encoding.UTF8);
            if (!string.Equals(previous, current, StringComparison.Ordinal))
            {
                reason = $"字符集已变化（{previous.Length} → {current.Length} 字）";
                return true;
            }
            return false;
        }

        /// <summary>
        /// 重新生成子集图集（调用 tools/gen-msdf-subset.ps1）。
        /// 返回 null 表示成功；否则返回错误信息。
        /// </summary>
        public static string? Regenerate(EditorProject project, string? engineRoot = null)
        {
            string root = engineRoot ?? AppContext.BaseDirectory;
            string script = string.Empty;
            for (string? dir = root; dir != null; dir = Path.GetDirectoryName(dir))
            {
                string candidate = Path.Combine(dir, "tools", "gen-msdf-subset.ps1");
                if (File.Exists(candidate)) { script = candidate; break; }
            }
            if (script.Length == 0) return "找不到 tools/gen-msdf-subset.ps1（engineRoot 不对？）";

            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = $"-NoProfile -ExecutionPolicy Bypass -File \"{script}\" -Project \"{project.RootPath}\" -Root \"{Path.GetDirectoryName(Path.GetDirectoryName(script))}\"",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                };
                using Process p = Process.Start(psi)!;
                string stdout = p.StandardOutput.ReadToEnd();
                string stderr = p.StandardError.ReadToEnd();
                p.WaitForExit();
                if (p.ExitCode != 0)
                    return $"生成脚本退出码 {p.ExitCode}：{(stderr.Length > 0 ? stderr : stdout)}".Trim();

                // 记录本次字符集，作为下次过期判据
                string dir2 = SubsetDirectory(project);
                Directory.CreateDirectory(dir2);
                File.WriteAllText(CharsetRecordPath(project), ScanCharset(project), Encoding.UTF8);
                return null;
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
        }
    }
}
