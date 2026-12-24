using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Xna.Framework;

namespace StoneEngine.Skeletal
{
    /// <summary>
    /// .skatlas v1 严格文本解析器（25A §5 冻结文法）：
    /// 页名行 → 页属性（含 ':'）→ 区域（首行不含 ':'，其属性含 ':'）；空行=页分隔；页内不得空行。
    /// 所有错误抛 <see cref="SkeletonLoadException"/>，Path 为 file:line。P1 只接受 rotate:false / 未裁剪 / index:-1 / RGBA8888 / pma:false / repeat:none。
    /// </summary>
    public static class SkeletonAtlasParser
    {
        public const int MaxBytes = 1024 * 1024;
        public const int MaxPages = 64;
        public const int MaxRegionsPerPage = 4096;
        public const int MaxPageDimension = 16384;

        private static readonly Regex ResourceNameRegex = new Regex("^[A-Za-z0-9_][A-Za-z0-9_./-]*$", RegexOptions.CultureInvariant);

        /// <summary>解析 .skatlas 文本。</summary>
        public static SkeletonAtlas Parse(string text, string? file = null)
        {
            if (text == null) throw new ArgumentNullException(nameof(text));
            file ??= "<memory>";
            return ParseCore(text, file);
        }

        /// <summary>解析 .skatlas UTF-8 字节（容忍 BOM；超 1 MiB → LIMIT_EXCEEDED）。</summary>
        public static SkeletonAtlas Parse(byte[] utf8, string? file = null)
        {
            if (utf8 == null) throw new ArgumentNullException(nameof(utf8));
            file ??= "<memory>";
            if (utf8.Length > MaxBytes)
                throw new SkeletonLoadException("LIMIT_EXCEEDED", file, "bytes", ".skatlas 超过 " + MaxBytes + " 字节上限。");
            int offset = (utf8.Length >= 3 && utf8[0] == 0xEF && utf8[1] == 0xBB && utf8[2] == 0xBF) ? 3 : 0;
            string text = Encoding.UTF8.GetString(utf8, offset, utf8.Length - offset);
            return ParseCore(text, file);
        }

        /// <summary>从磁盘读取并解析 .skatlas。</summary>
        public static SkeletonAtlas ParseFile(string path)
        {
            if (string.IsNullOrEmpty(path)) throw new ArgumentException("path 不能为空", nameof(path));
            return Parse(File.ReadAllBytes(path), path);
        }

        private static SkeletonLoadException Err(string code, string file, int line, string message)
            => new SkeletonLoadException(code, file, file + ":" + line, message);

        private static SkeletonAtlas ParseCore(string rawText, string file)
        {
            if (rawText.Length > 0 && rawText[0] == '\uFEFF') rawText = rawText.Substring(1);
            string[] rawLines = rawText.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            var lines = new string[rawLines.Length];
            for (int k = 0; k < rawLines.Length; k++) lines[k] = rawLines[k].Trim();

            var pages = new List<AtlasPage>();
            var regionIndex = new Dictionary<string, AtlasRegion>(StringComparer.Ordinal);
            var pageNames = new HashSet<string>(StringComparer.Ordinal);

            int i = 0;
            int n = lines.Length;
            while (i < n && lines[i].Length == 0) i++;
            if (i >= n) throw Err("ATLAS_SYNTAX", file, 1, "空图集文件（至少需要一页）。");

            while (i < n)
            {
                int pageLine = i + 1;
                string pageName = lines[i++];
                if (pageName.Length == 0) continue;
                if (pageName.Contains(':')) throw Err("ATLAS_SYNTAX", file, pageLine, "页名不得含 ':'。");
                if (!ResourceNameRegex.IsMatch(pageName) || pageName.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                    throw Err("ATLAS_SYNTAX", file, pageLine, "页名必须是纹理资源名（Content 相对、去扩展名、不得带 .png）：" + pageName);
                if (!pageNames.Add(pageName)) throw Err("DUPLICATE_NAME", file, pageLine, "页名重复：" + pageName);
                if (pages.Count >= MaxPages) throw Err("LIMIT_EXCEEDED", file, pageLine, "页数超过上限 " + MaxPages);

                // ---- 页属性 ----
                string? sizeRaw = null, filterRaw = null, repeatRaw = null, pmaRaw = null, formatRaw = null;
                int propCount = 0;
                var seenPageProps = new HashSet<string>(StringComparer.Ordinal);
                while (i < n && lines[i].Length > 0 && lines[i].Contains(':'))
                {
                    int propLine = i + 1;
                    SplitKeyValue(lines[i], out string key, out string value);
                    if (!seenPageProps.Add(key)) throw Err("ATLAS_SYNTAX", file, propLine, "页属性重复：" + key);
                    switch (key)
                    {
                        case "size": sizeRaw = value; break;
                        case "filter": filterRaw = value; break;
                        case "repeat": repeatRaw = value; break;
                        case "pma": pmaRaw = value; break;
                        case "format": formatRaw = value; break;
                        default: throw Err("UNKNOWN_FIELD", file, propLine, "未知页属性：" + key);
                    }
                    propCount++;
                    i++;
                }
                if (propCount == 0) throw Err("MISSING_FIELD", file, pageLine, "页至少需要一个属性（size 必填）且不能以空行结束。");

                if (sizeRaw == null) throw Err("MISSING_FIELD", file, pageLine, "页缺少必填属性 size。");
                ParseIntPair(sizeRaw, out int pageW, out int pageH, file, pageLine, "size");
                if (pageW <= 0 || pageH <= 0 || pageW > MaxPageDimension || pageH > MaxPageDimension)
                    throw Err("VALUE_OUT_OF_RANGE", file, pageLine, "页尺寸必须在 (0, " + MaxPageDimension + "] 内：" + pageW + "," + pageH);

                SkeletalFilter filter = SkeletalFilter.Inherit;
                if (filterRaw != null) filter = ParseFilter(filterRaw, file, pageLine);
                if (repeatRaw != null && repeatRaw != "none") throw Err("UNSUPPORTED_REPEAT", file, pageLine, "v1 仅支持 repeat: none，实际：" + repeatRaw);
                bool pagePma = false;
                if (pmaRaw != null)
                {
                    if (pmaRaw == "true") pagePma = true;
                    else if (pmaRaw != "false") throw Err("ATLAS_SYNTAX", file, pageLine, "pma 必须是 true/false：" + pmaRaw);
                }
                if (formatRaw != null && formatRaw != "RGBA8888") throw Err("UNSUPPORTED_FORMAT", file, pageLine, "v1 仅支持 format: RGBA8888，实际：" + formatRaw);

                // ---- 区域 ----
                var regions = new List<AtlasRegion>();
                while (i < n && lines[i].Length > 0)
                {
                    int regionLine = i + 1;
                    string regionName = lines[i++];
                    if (regionName.Contains(':')) throw Err("ATLAS_SYNTAX", file, regionLine, "区域名不得含 ':'（缺少上一个区域的属性？）：" + regionName);
                    if (!IsOrdinaryName(regionName)) throw Err("ATLAS_SYNTAX", file, regionLine, "区域名非法：" + regionName);
                    if (regionName == "size" || regionName == "filter" || regionName == "repeat" || regionName == "pma" || regionName == "format")
                        throw Err("ATLAS_SYNTAX", file, regionLine, "区域名不得等于页属性键：" + regionName);
                    if (regions.Count >= MaxRegionsPerPage) throw Err("LIMIT_EXCEEDED", file, regionLine, "单页区域数超过上限 " + MaxRegionsPerPage);

                    string? rotateRaw = null, xyRaw = null, sizeRawR = null, origRaw = null, offsetRaw = null, indexRaw = null;
                    int rPropCount = 0;
                    var seenRegionProps = new HashSet<string>(StringComparer.Ordinal);
                    while (i < n && lines[i].Length > 0 && lines[i].Contains(':'))
                    {
                        int rpLine = i + 1;
                        SplitKeyValue(lines[i], out string rk, out string rv);
                        if (!seenRegionProps.Add(rk)) throw Err("ATLAS_SYNTAX", file, rpLine, "区域属性重复：" + rk);
                        switch (rk)
                        {
                            case "rotate": rotateRaw = rv; break;
                            case "xy": xyRaw = rv; break;
                            case "size": sizeRawR = rv; break;
                            case "orig": origRaw = rv; break;
                            case "offset": offsetRaw = rv; break;
                            case "index": indexRaw = rv; break;
                            default: throw Err("UNKNOWN_FIELD", file, rpLine, "未知区域属性：" + rk);
                        }
                        rPropCount++;
                        i++;
                    }
                    if (rPropCount == 0) throw Err("MISSING_FIELD", file, regionLine, "区域缺少属性（至少 xy 与 size）。");

                    bool rotate = false;
                    if (rotateRaw != null)
                    {
                        if (rotateRaw is "false" or "0") rotate = false;
                        else if (rotateRaw is "true" or "90") rotate = true;
                        else throw Err("UNSUPPORTED_ROTATE", file, regionLine, "rotate 只接受 false/0 或 true/90（180/270 暂不支持）：" + rotateRaw);
                    }
                    if (xyRaw == null) throw Err("MISSING_FIELD", file, regionLine, "区域缺少必填属性 xy。");
                    if (sizeRawR == null) throw Err("MISSING_FIELD", file, regionLine, "区域缺少必填属性 size。");
                    ParseIntPair(xyRaw, out int rx, out int ry, file, regionLine, "xy");
                    ParseIntPair(sizeRawR, out int rw, out int rh, file, regionLine, "size");
                    if (rw <= 0 || rh <= 0) throw Err("VALUE_OUT_OF_RANGE", file, regionLine, "区域 size 必须 > 0：" + rw + "," + rh);

                    int ow = rw, oh = rh;
                    if (origRaw != null)
                    {
                        ParseIntPair(origRaw, out ow, out oh, file, regionLine, "orig");
                        if (ow <= 0 || oh <= 0) throw Err("VALUE_OUT_OF_RANGE", file, regionLine, "orig 必须 > 0：" + ow + "," + oh);
                        if (ow < rw || oh < rh) throw Err("VALUE_OUT_OF_RANGE", file, regionLine, "orig 不能小于 size（orig=" + ow + "," + oh + " size=" + rw + "," + rh + "）。");
                    }
                    float ox = 0f, oy = 0f;
                    if (offsetRaw != null)
                    {
                        ParseFloatPair(offsetRaw, out ox, out oy, file, regionLine, "offset");
                    }
                    int index = -1;
                    if (indexRaw != null)
                    {
                        if (!int.TryParse(indexRaw, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out index))
                            throw Err("ATLAS_SYNTAX", file, regionLine, "index 必须是整数：" + indexRaw);
                        if (index != -1) throw Err("UNSUPPORTED_REGION_INDEX", file, regionLine, "P1 仅支持 index = -1。");
                    }
                    int packedW = rotate ? rh : rw, packedH = rotate ? rw : rh;
                    if (rx < 0 || ry < 0 || rx + packedW > pageW || ry + packedH > pageH)
                        throw Err("REGION_OUT_OF_PAGE", file, regionLine, "区域越出页面范围：" + regionName + " xy=" + rx + "," + ry + " size=" + rw + "," + rh + " page=" + pageW + "x" + pageH);
                    if (regionIndex.ContainsKey(regionName)) throw Err("DUPLICATE_NAME", file, regionLine, "区域名跨页重复：" + regionName);

                    var region = new AtlasRegion(regionName, rx, ry, rw, rh, pages.Count, ow, oh, ox, oy, index, rotate);
                    regionIndex[regionName] = region;
                    regions.Add(region);
                }

                if (regions.Count == 0) throw Err("MISSING_FIELD", file, pageLine, "页至少需要一个区域。");
                pages.Add(new AtlasPage(pages.Count, pageName, pageW, pageH, filter, regions, pagePma));

                // 空行 = 页分隔；允许连续空行与 EOF 末尾空行
                if (i < n && lines[i].Length == 0)
                {
                    while (i < n && lines[i].Length == 0) i++;
                }
                else if (i < n)
                {
                    // 上一区域结束后仍是带 ':' 的行？— 已在上面的属性循环中消费；这里属于文法错。
                    throw Err("ATLAS_SYNTAX", file, i + 1, "页与页之间必须用空行分隔。");
                }
            }

            if (pages.Count == 0) throw Err("ATLAS_SYNTAX", file, 1, "空图集文件。");
            return new SkeletonAtlas(pages, regionIndex);
        }

        private static bool IsOrdinaryName(string s)
        {
            if (string.IsNullOrEmpty(s) || s.Length > 128) return false;
            if (char.IsControl(s[0]) || char.IsControl(s[s.Length - 1])) return false;
            if (s[0] != s.TrimStart()[0] || s[s.Length - 1] != s.TrimEnd()[s.Length - 1]) return false;
            foreach (char c in s) if (char.IsControl(c)) return false;
            return true;
        }

        private static void SplitKeyValue(string line, out string key, out string value)
        {
            int idx = line.IndexOf(':');
            key = line.Substring(0, idx).Trim();
            value = line.Substring(idx + 1).Trim();
        }

        private static SkeletalFilter ParseFilter(string raw, string file, int line)
        {
            string[] parts = raw.Split(',');
            if (parts.Length == 2)
            {
                string a = parts[0].Trim(), b = parts[1].Trim();
                if (a == "Nearest" && b == "Nearest") return SkeletalFilter.Point;
                if (a == "Linear" && b == "Linear") return SkeletalFilter.Linear;
            }
            throw Err("UNSUPPORTED_FILTER", file, line, "v1 filter 仅支持 Nearest,Nearest 或 Linear,Linear：" + raw);
        }

        private static void ParseIntPair(string raw, out int a, out int b, string file, int line, string what)
        {
            string[] parts = raw.Split(',');
            if (parts.Length != 2
                || !int.TryParse(parts[0].Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out a)
                || !int.TryParse(parts[1].Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out b))
                throw Err("ATLAS_SYNTAX", file, line, what + " 必须是两个整数（逗号分隔）：" + raw);
        }

        private static void ParseFloatPair(string raw, out float a, out float b, string file, int line, string what)
        {
            string[] parts = raw.Split(',');
            if (parts.Length != 2
                || !float.TryParse(parts[0].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out a)
                || !float.TryParse(parts[1].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out b)
                || !float.IsFinite(a) || !float.IsFinite(b))
                throw Err("ATLAS_SYNTAX", file, line, what + " 必须是两个数字（逗号分隔）：" + raw);
        }
    }
}
