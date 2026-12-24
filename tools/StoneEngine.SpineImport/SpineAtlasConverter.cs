using System.Globalization;
using StoneEngine.Skeletal;

namespace StoneEngine.SpineImport;

/// <summary>2026-12-21：atlas 区域的导入元数据（供 mesh regionUV → page UV 转换，含 rotate 90）。</summary>
public sealed record AtlasPageImportInfo(string SourceName, string OutputResourceName);
public sealed record AtlasRegionImportInfo(int X, int Y, int Width, int Height, int PageWidth, int PageHeight, bool Rotate, int OriginalWidth, int OriginalHeight, float OffsetX, float OffsetY);

/// <summary>Spine .atlas → Stone .skatlas 的结果；RegionSizes 也可作为 skeleton 导入时缺省 region 尺寸的回退来源。</summary>
public sealed class SpineAtlasConversionResult
{
    public ImportReport Report { get; } = new();
    public string? SkatlasText { get; set; }
    public Dictionary<string, (int Width, int Height)> RegionSizes { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, AtlasRegionImportInfo> RegionInfos { get; } = new(StringComparer.Ordinal);
    /// <summary>2026-12-21：成功输出的页（源页名 → .skatlas 页资源名），供导入器自动拷贝页 PNG。</summary>
    public List<AtlasPageImportInfo> Pages { get; } = new();
    public bool Success => SkatlasText != null && !Report.HasErrors;
}

/// <summary>
/// 纯自研简易 Spine 4.x .atlas 文本 → Stone .skatlas v1 转换器（P1/P2-B 可用子集）。
/// 支持页面 size/format/filter/repeat/pma 与区域 bounds/offsets（4.1+）或 xy/size/orig/offset（旧式）。
/// 支持：页 size/format/filter/repeat/pma 与区域 bounds/offsets（4.1+）或 xy/size/orig/offset（旧式）；**rotate: 90/true（2026-12-21）**。
/// 不支持：pma:true、rotate 180/270、trim（orig != size 或 offset != 0）、index != -1、MipMap filter（给清晰诊断/跳过）。
/// </summary>
public static class SpineAtlasConverter
{
    /// <param name="text">Spine .atlas 文本。</param>
    /// <param name="sourceName">源文件名（诊断用）。</param>
    /// <param name="pageResourcePrefix">输出页名目录前缀（Content 相对，如 "Characters"；可为空）。</param>
    /// <param name="bestEffort">true：不支持项跳过并记 Skipped；false：记 Error（默认）。</param>
    public static SpineAtlasConversionResult Convert(string text, string sourceName, string pageResourcePrefix, bool bestEffort, string? skeletonBaseName = null)
    {
        var result = new SpineAtlasConversionResult();
        ImportReport report = result.Report;
        void Unsup(string code, int line, string message)
        {
            string p = sourceName + ":" + line;
            if (bestEffort) report.Skipped(code, p, message + "（--best-effort：已跳过）");
            else report.Error(code, p, message + "（未输出；可加 --best-effort 跳过该项后重试）");
        }

        string[] rawLines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var lines = new string[rawLines.Length];
        for (int k = 0; k < rawLines.Length; k++) lines[k] = rawLines[k].Trim();

        // 每页中间结果：页资源名、尺寸、filter、区域文本块。
        var pageBlocks = new List<string>();
        var pageNames = new HashSet<string>(StringComparer.Ordinal);
        var regionNames = new HashSet<string>(StringComparer.Ordinal);
        int i = 0;
        int n = lines.Length;
        while (i < n)
        {
            while (i < n && lines[i].Length == 0) i++;
            if (i >= n) break;
            int pageLine = i + 1;
            string pageName = lines[i++];
            if (pageName.Contains(':')) { report.Error("ATLAS_SYNTAX", sourceName + ":" + pageLine, "页名行不得含 ':'：" + pageName); break; }

            string? sizeRaw = null, filterRaw = null, repeatRaw = null, pmaRaw = null, formatRaw = null;
            var pageProps = new HashSet<string>(StringComparer.Ordinal);
            while (i < n && lines[i].Length > 0 && lines[i].Contains(':'))
            {
                int pl = i + 1;
                SplitKeyValue(lines[i], out string k, out string v);
                if (!pageProps.Add(k)) report.Error("ATLAS_SYNTAX", sourceName + ":" + pl, "页属性重复：" + k);
                switch (k)
                {
                    case "size": sizeRaw = v; break;
                    case "filter": filterRaw = v; break;
                    case "repeat": repeatRaw = v; break;
                    case "pma": pmaRaw = v; break;
                    case "format": formatRaw = v; break;
                    case "scale": report.Info("IGNORED_NONESSENTIAL", sourceName + ":" + pl, "忽略 atlas 页属性 scale（纹理缩放元数据不进 .skatlas）。"); break;
                    default: Unsup("UNKNOWN_ATLAS_FIELD", pl, "未知 atlas 页属性：" + k); break;
                }
                i++;
            }

            bool pageOk = true;
            int pageW = 0, pageH = 0;
            if (sizeRaw == null) { report.Error("ATLAS_SYNTAX", sourceName + ":" + pageLine, "页缺少必填属性 size。"); pageOk = false; }
            else if (!TryIntPair(sizeRaw, out pageW, out pageH) || pageW <= 0 || pageH <= 0) { report.Error("ATLAS_SYNTAX", sourceName + ":" + pageLine, "页 size 非法：" + sizeRaw); pageOk = false; }

            string? filterOut = null;
            if (filterRaw != null)
            {
                if (TryNormalizeFilter(filterRaw, out string? f)) filterOut = f;
                else Unsup("UNSUPPORTED_FILTER", pageLine, "filter 仅支持 Linear,Linear 或 Nearest,Nearest（不支持 MipMap/混合对）：" + filterRaw);
            }
            if (repeatRaw != null && !string.Equals(repeatRaw, "none", StringComparison.OrdinalIgnoreCase)) Unsup("UNSUPPORTED_REPEAT", pageLine, "repeat 仅支持 none：" + repeatRaw);
            if (formatRaw != null && !string.Equals(formatRaw, "RGBA8888", StringComparison.OrdinalIgnoreCase)) Unsup("UNSUPPORTED_FORMAT", pageLine, "format 仅支持 RGBA8888：" + formatRaw);
            bool pagePma = false;
            if (pmaRaw != null)
            {
                if (string.Equals(pmaRaw, "true", StringComparison.OrdinalIgnoreCase)) pagePma = true;
                else if (!string.Equals(pmaRaw, "false", StringComparison.OrdinalIgnoreCase)) { report.Error("ATLAS_SYNTAX", sourceName + ":" + pageLine, "pma 必须是 true/false：" + pmaRaw); pageOk = false; }
            }

            // 页资源名：Content 相对去扩展名（用输出 atlas 的目录前缀 + page 文件 basename）。
            string pageFile = pageName.Replace('\\', '/');
            string pageBase = System.IO.Path.GetFileNameWithoutExtension(pageFile);
            if (pageBase.Length == 0) { report.Error("ATLAS_SYNTAX", sourceName + ":" + pageLine, "页名无法解析为纹理文件名：" + pageName); pageOk = false; }
            // 2026-12-21：页资源名与骨骼同名时追加 _tex，避免运行时 Texture2D 与 SkeletonData/SkeletonAtlas 同名冲突。
            if (!string.IsNullOrEmpty(skeletonBaseName) && string.Equals(pageBase, skeletonBaseName, StringComparison.OrdinalIgnoreCase)) pageBase += "_tex";
            if (pageFile.Contains('/')) report.Info("PAGE_PATH_BASENAME", sourceName + ":" + pageLine, "atlas 页路径 " + pageName + " 仅取文件 basename 并放到输出 atlas 同目录前缀下。");
            string pageRes = string.IsNullOrWhiteSpace(pageResourcePrefix) ? pageBase : pageResourcePrefix.TrimEnd('/') + "/" + pageBase;
            if (!pageNames.Add(pageRes)) { report.Error("DUPLICATE_NAME", sourceName + ":" + pageLine, "页资源名重复：" + pageRes); pageOk = false; }

            // 区域
            var regionBlocks = new List<string>();
            int regionCountOnPage = 0;
            while (i < n && lines[i].Length > 0)
            {
                int regionLine = i + 1;
                string regionName = lines[i++];
                if (regionName.Contains(':')) { report.Error("ATLAS_SYNTAX", sourceName + ":" + regionLine, "区域名不得含 ':'：" + regionName); break; }
                regionCountOnPage++;
                var props = new Dictionary<string, string>(StringComparer.Ordinal);
                while (i < n && lines[i].Length > 0 && lines[i].Contains(':'))
                {
                    int pl = i + 1;
                    SplitKeyValue(lines[i], out string k, out string v);
                    if (!props.TryAdd(k, v)) report.Error("ATLAS_SYNTAX", sourceName + ":" + pl, "区域属性重复：" + k);
                    i++;
                }

                bool regionOk = true;
                int rx = 0, ry = 0, rw = 0, rh = 0;
                bool hasBounds = props.TryGetValue("bounds", out string? boundsRaw);
                if (hasBounds)
                {
                    if (!TryInt4(boundsRaw!, out rx, out ry, out rw, out rh)) { report.Error("ATLAS_SYNTAX", sourceName + ":" + regionLine, "bounds 必须是 x,y,w,h：" + boundsRaw); regionOk = false; }
                }
                else
                {
                    if (!props.TryGetValue("xy", out string? xyRaw) || !props.TryGetValue("size", out string? sizeRawR) || !TryIntPair(xyRaw, out rx, out ry) || !TryIntPair(sizeRawR, out rw, out rh))
                    { report.Error("ATLAS_SYNTAX", sourceName + ":" + regionLine, "区域 " + regionName + " 缺少 bounds 或 xy+size。"); regionOk = false; }
                }

                int ow = rw, oh = rh;
                float offX = 0f, offY = 0f;
                if (props.TryGetValue("offsets", out string? offsetsRaw))
                {
                    if (!TryInt4(offsetsRaw, out int ol, out int ob, out ow, out oh)) { report.Error("ATLAS_SYNTAX", sourceName + ":" + regionLine, "offsets 必须是 left,bottom,origW,origH：" + offsetsRaw); regionOk = false; }
                    offX = ol; offY = ob; // 非零即裁剪，下方统一报 UNSUPPORTED_TRIM
                }
                else
                {
                    if (props.TryGetValue("orig", out string? origRaw) && !TryIntPair(origRaw, out ow, out oh)) { report.Error("ATLAS_SYNTAX", sourceName + ":" + regionLine, "orig 必须是 w,h：" + origRaw); regionOk = false; }
                    if (props.TryGetValue("offset", out string? offRaw) && !TryFloatPair(offRaw, out offX, out offY)) { report.Error("ATLAS_SYNTAX", sourceName + ":" + regionLine, "offset 必须是 x,y：" + offRaw); regionOk = false; }
                }

                string rotate = props.TryGetValue("rotate", out string? rRaw) ? rRaw.Trim() : "false";
                bool rotate90 = false;
                if (rotate is "true" or "90") rotate90 = true;
                else if (!(rotate is "false" or "0")) { Unsup("UNSUPPORTED_ROTATE", regionLine, "区域 " + regionName + " 的 rotate=" + rotate + " 仅支持 false/0 或 true/90（180/270 仍不支持）。"); regionOk = false; }
                string index = props.TryGetValue("index", out string? idxRaw) ? idxRaw.Trim() : "-1";
                if (index != "-1") { Unsup("UNSUPPORTED_REGION_INDEX", regionLine, "区域 " + regionName + " 的 index=" + index + "（sequence 帧）；仅支持 -1。"); regionOk = false; }
                if (props.TryGetValue("edges", out _)) report.Info("IGNORED_NONESSENTIAL", sourceName + ":" + regionLine, "忽略 atlas 区域 edges（非必要）。");
                foreach (string key in props.Keys)
                {
                    if (key is not ("bounds" or "xy" or "size" or "offsets" or "orig" or "offset" or "rotate" or "index" or "edges"))
                        Unsup("UNKNOWN_ATLAS_FIELD", regionLine, "未知 atlas 区域属性：" + key + "（区域 " + regionName + "）。");
                }

                if (regionOk && pageOk)
                {
                    if (rw <= 0 || rh <= 0) { report.Error("ATLAS_SYNTAX", sourceName + ":" + regionLine, "区域 size 必须 > 0：" + rw + "," + rh); regionOk = false; }
                    else if (rx < 0 || ry < 0 || rx + (rotate90 ? rh : rw) > pageW || ry + (rotate90 ? rw : rh) > pageH) { report.Error("REGION_OUT_OF_PAGE", sourceName + ":" + regionLine, "区域 " + regionName + " 越出页面 " + pageW + "x" + pageH + "（xy=" + rx + "," + ry + " size=" + rw + "," + rh + "）。"); regionOk = false; }
                }
                if (regionName.Length == 0 || regionName.Contains(' ')) { report.Error("ATLAS_SYNTAX", sourceName + ":" + regionLine, "区域名非法：" + regionName); regionOk = false; }
                if (!regionNames.Add(regionName)) { report.Error("DUPLICATE_NAME", sourceName + ":" + regionLine, "区域名跨页重复：" + regionName); regionOk = false; }

                // 记录尺寸（供 skeleton 导入缺省 width/height 回退；即使页输出被跳过也记录，便于给出更完整的诊断）。
                if (rw > 0 && rh > 0) result.RegionSizes[regionName] = (ow > 0 ? ow : rw, oh > 0 ? oh : rh);
                if (regionOk && pageOk && rw > 0 && rh > 0 && pageW > 0 && pageH > 0)
                    result.RegionInfos[regionName] = new AtlasRegionImportInfo(rx, ry, rw, rh, pageW, pageH, rotate90, ow, oh, offX, offY);

                if (regionOk && pageOk)
                {
                    var sb = new System.Text.StringBuilder();
                    sb.Append(regionName).Append('\n');
                    sb.Append(rotate90 ? "  rotate: true\n" : "  rotate: false\n");
                    sb.Append("  xy: ").Append(rx).Append(", ").Append(ry).Append('\n');
                    sb.Append("  size: ").Append(rw).Append(", ").Append(rh).Append('\n');
                    sb.Append("  orig: ").Append(ow).Append(", ").Append(oh).Append('\n');
                    sb.Append("  offset: ").Append(offX).Append(", ").Append(offY).Append('\n');
                    sb.Append("  index: -1\n");
                    regionBlocks.Add(sb.ToString());
                    report.Count("atlasRegions");
                }
            }

            if (regionCountOnPage == 0) { report.Error("ATLAS_SYNTAX", sourceName + ":" + pageLine, "页 " + pageName + " 至少需要一个区域。"); pageOk = false; }
            if (pageOk && regionBlocks.Count > 0)
            {
                var sb = new System.Text.StringBuilder();
                sb.Append(pageRes).Append('\n');
                sb.Append("size: ").Append(pageW).Append(", ").Append(pageH).Append('\n');
                if (filterOut != null) sb.Append("filter: ").Append(filterOut).Append('\n');
                sb.Append("repeat: none\n");
                sb.Append("format: RGBA8888\n");
                sb.Append(pagePma ? "pma: true\n" : "pma: false\n");
                foreach (string block in regionBlocks) sb.Append(block);
                pageBlocks.Add(sb.ToString());
                result.Pages.Add(new AtlasPageImportInfo(pageName, pageRes));
                report.Count("atlasPages");
            }
            else if (pageOk)
            {
                report.Error("ATLAS_SYNTAX", sourceName + ":" + pageLine, "页 " + pageName + " 没有可输出的区域（全部区域被跳过/无效）。");
            }
        }

        if (pageBlocks.Count == 0)
        {
            if (!report.HasErrors) report.Error("ATLAS_SYNTAX", sourceName, "未解析到任何可用 atlas 页。");
            return result;
        }

        string skatlas = string.Join("\n", pageBlocks);
        if (report.HasErrors) return result;
        try
        {
            SkeletonAtlasParser.Parse(skatlas, sourceName + " -> .skatlas");
        }
        catch (SkeletonLoadException ex)
        {
            report.Error(ex.Code, ex.Path, "生成的 .skatlas 未通过 SkeletonAtlasParser 校验：" + ex.Message);
            return result;
        }
        result.SkatlasText = skatlas;
        return result;
    }

    private static void SplitKeyValue(string line, out string key, out string value)
    {
        int c = line.IndexOf(':');
        if (c < 0) { key = line.Trim(); value = string.Empty; return; }
        key = line[..c].Trim();
        value = line[(c + 1)..].Trim();
    }

    private static bool TryIntPair(string raw, out int a, out int b)
    {
        a = b = 0;
        string[] p = raw.Split(',', StringSplitOptions.TrimEntries);
        return p.Length == 2 && int.TryParse(p[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out a) && int.TryParse(p[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out b);
    }

    private static bool TryInt4(string raw, out int a, out int b, out int c, out int d)
    {
        a = b = c = d = 0;
        string[] p = raw.Split(',', StringSplitOptions.TrimEntries);
        return p.Length == 4
            && int.TryParse(p[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out a)
            && int.TryParse(p[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out b)
            && int.TryParse(p[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out c)
            && int.TryParse(p[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out d);
    }

    private static bool TryFloatPair(string raw, out float a, out float b)
    {
        a = b = 0f;
        string[] p = raw.Split(',', StringSplitOptions.TrimEntries);
        return p.Length == 2
            && float.TryParse(p[0], NumberStyles.Float, CultureInfo.InvariantCulture, out a)
            && float.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out b)
            && float.IsFinite(a) && float.IsFinite(b);
    }

    private static bool TryNormalizeFilter(string raw, out string? normalized)
    {
        normalized = null;
        string[] p = raw.Split(',', StringSplitOptions.TrimEntries);
        if (p.Length == 1) p = new[] { p[0], p[0] };
        if (p.Length != 2) return false;
        if (p[0] == "Linear" && p[1] == "Linear") { normalized = "Linear,Linear"; return true; }
        if (p[0] == "Nearest" && p[1] == "Nearest") { normalized = "Nearest,Nearest"; return true; }
        return false;
    }
}
