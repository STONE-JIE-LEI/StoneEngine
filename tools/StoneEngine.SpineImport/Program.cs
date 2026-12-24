using System.Text;
using StoneEngine.SpineImport;

// ============================================================
// StoneEngine.SpineImport —— 纯自研最小 Spine 4.x JSON → Stone .skel/.skatlas 导入器
//   · 目标 schema：StoneEngine.Skeletal 25A v1.7（P1 + P2-A + P2-B + P2-C1 + P2-C2 path + P3a-1 dark/rgb2/rgba2/四 blend + §17 physics + §18 约束 mix 时间轴）
//   · 不引用任何 Spine / 第三方运行时；仅引用自研 StoneEngine.Skeletal（用于输出读回校验）
//   · 自编夹具在 Fixtures/；--self-test 为 smoke harness
//
// 退出码：0 成功；1 参数/用法错误；2 输入/转换/校验错误（严格模式遇不支持项也是 2）；--self-test 失败为 1。
// ============================================================

int exitCode = Run(args);
return exitCode;

static int Run(string[] args)
{
    if (args.Length == 0 || args.Contains("--help") || args.Contains("-h"))
    {
        PrintUsage();
        return args.Length == 0 ? 1 : 0;
    }

    if (args.Contains("--self-test")) return SelfTestRunner.Run();

    var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    var flags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    for (int i = 0; i < args.Length; i++)
    {
        string arg = args[i];
        if (!arg.StartsWith("--", StringComparison.Ordinal)) { Console.Error.WriteLine("[SpineImport] 无法识别的参数：" + arg); return 1; }
        int eq = arg.IndexOf('=');
        string name = eq > 0 ? arg[..eq] : arg;
        if (name is "--best-effort" or "--strict") { flags.Add(name); continue; }
        if (!IsValueOption(name)) { Console.Error.WriteLine("[SpineImport] 未知选项：" + name); PrintUsage(); return 1; }
        string value;
        if (eq > 0) value = arg[(eq + 1)..];
        else if (i + 1 < args.Length) value = args[++i];
        else { Console.Error.WriteLine("[SpineImport] 选项缺少值：" + name); return 1; }
        values[name] = value;
    }

    if (flags.Contains("--best-effort") && flags.Contains("--strict"))
    {
        Console.Error.WriteLine("[SpineImport] --best-effort 与 --strict 不能同时使用。");
        return 1;
    }
    bool bestEffort = flags.Contains("--best-effort");

    values.TryGetValue("--spine", out string? spinePath);
    values.TryGetValue("--out", out string? outPath);
    if (string.IsNullOrWhiteSpace(spinePath) || string.IsNullOrWhiteSpace(outPath))
    {
        Console.Error.WriteLine("[SpineImport] 参数不全：至少需要 --spine <input.json> 与 --out <output.skel>。");
        PrintUsage();
        return 1;
    }

    values.TryGetValue("--atlas", out string? atlasPath);
    values.TryGetValue("--out-atlas", out string? outAtlasPath);
    values.TryGetValue("--atlas-name", out string? atlasNameOpt);
    values.TryGetValue("--skeleton-name", out string? skeletonNameOpt);
    values.TryGetValue("--report", out string? reportPath);
    values.TryGetValue("--spine-version", out string? spineVersionOpt);
    string? expectedVersion = null;
    if (!string.IsNullOrWhiteSpace(spineVersionOpt))
    {
        expectedVersion = SpineBinaryToJson.NormalizeVersion(spineVersionOpt);
        if (expectedVersion is not ("4.0" or "4.1" or "4.2" or "4.3"))
        {
            Console.Error.WriteLine("[SpineImport] --spine-version 只接受 4.0 / 4.1 / 4.2 / 4.3：" + spineVersionOpt);
            return 1;
        }
    }
    if (!string.IsNullOrEmpty(outAtlasPath) && string.IsNullOrEmpty(atlasPath))
    {
        Console.Error.WriteLine("[SpineImport] --out-atlas 需要同时提供 --atlas <input.atlas>。");
        return 1;
    }

    string spineFull = Path.GetFullPath(spinePath!);
    string outFull = Path.GetFullPath(outPath!);
    if (!File.Exists(spineFull)) { Console.Error.WriteLine("[SpineImport] 找不到输入 Spine 文件：" + spineFull); return 2; }
    byte[] spineBytes;
    try { spineBytes = File.ReadAllBytes(spineFull); }
    catch (Exception ex) { Console.Error.WriteLine("[SpineImport] 读取输入失败：" + ex.Message); return 2; }
    bool isBinarySpine = SpineBinaryToJson.LooksLikeBinary(spineBytes);
    string spineText;
    var binaryWarnings = new List<string>();
    if (isBinarySpine)
    {
        // Spine 4.2 二进制 .skel → 4.2 风格 JSON；之后复用同一 SpineJsonImporter / 读回校验 / 报告管线。
        SpineBinaryConversionResult bconv = SpineBinaryToJson.Convert(spineBytes, spineFull, expectedVersion);
        if (!bconv.Success || bconv.Json == null)
        {
            Console.Error.WriteLine("[SpineImport] Spine 二进制解析失败：" + (bconv.Error ?? "unknown"));
            foreach (string w in bconv.Warnings) Console.Error.WriteLine("[SpineImport][warn] " + w);
            return 2;
        }
        spineText = bconv.Json;
        binaryWarnings.AddRange(bconv.Warnings);
        foreach (string w in binaryWarnings) Console.Error.WriteLine("[SpineImport][warn] " + w);
    }
    else
    {
        try { spineText = File.ReadAllText(spineFull, Encoding.UTF8); }
        catch (Exception ex) { Console.Error.WriteLine("[SpineImport] 读取输入失败：" + ex.Message); return 2; }
    }

    string skeletonName = !string.IsNullOrWhiteSpace(skeletonNameOpt)
        ? skeletonNameOpt!.Trim()
        : ToResourceName(outFull, stripLastExtension: true);
    string atlasName = !string.IsNullOrWhiteSpace(atlasNameOpt)
        ? atlasNameOpt!.Trim()
        : !string.IsNullOrEmpty(outAtlasPath) ? ToResourceName(Path.GetFullPath(outAtlasPath!), stripLastExtension: true) : skeletonName + ".atlas";

    var finalReport = new ImportReport();
    foreach (string w in binaryWarnings) finalReport.Warning("BINARY_CONVERT_WARN", "$", w);
    SpineAtlasConversionResult? atlasResult = null;
    if (!string.IsNullOrEmpty(atlasPath))
    {
        string atlasFull = Path.GetFullPath(atlasPath!);
        if (!File.Exists(atlasFull)) { Console.Error.WriteLine("[SpineImport] 找不到输入 atlas：" + atlasFull); return 2; }
        string atlasText;
        try { atlasText = File.ReadAllText(atlasFull, Encoding.UTF8); }
        catch (Exception ex) { Console.Error.WriteLine("[SpineImport] 读取 atlas 失败：" + ex.Message); return 2; }
        string pagePrefix = !string.IsNullOrEmpty(outAtlasPath) ? ContentRelativeDirectory(Path.GetFullPath(outAtlasPath!)) : string.Empty;
        atlasResult = SpineAtlasConverter.Convert(atlasText, atlasPath!, pagePrefix, bestEffort, Path.GetFileNameWithoutExtension(outFull));
        finalReport.Merge(atlasResult.Report);
    }

    SpineImportResult skelResult = SpineJsonImporter.Convert(
        spineText, spinePath!, skeletonName, atlasName, atlasResult?.RegionSizes, bestEffort, atlasResult?.RegionInfos);
    finalReport.Merge(skelResult.Report);

    bool preOk = !finalReport.HasErrors && skelResult.SkelJson != null && (atlasResult == null || atlasResult.SkatlasText != null);
    if (preOk && atlasResult != null && !string.IsNullOrEmpty(outAtlasPath))
        CopyPageTextures(atlasResult, atlasPath!, outAtlasPath!, finalReport);

    var outputs = new List<string> { outFull };
    if (!string.IsNullOrEmpty(outAtlasPath)) outputs.Add(Path.GetFullPath(outAtlasPath!));
    string reportText = finalReport.ToText(
        "StoneEngine.SpineImport report (Spine 4.x " + (isBinarySpine ? "BINARY .skel" : "JSON") + " -> Stone .skel v1.7 subset)", spineFull, outputs.ToArray());

    Console.WriteLine(reportText);
    if (!string.IsNullOrEmpty(reportPath))
    {
        try
        {
            string rp = Path.GetFullPath(reportPath!);
            Directory.CreateDirectory(Path.GetDirectoryName(rp)!);
            File.WriteAllText(rp, reportText, new UTF8Encoding(false));
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("[SpineImport] 写报告失败：" + ex.Message);
            return 2;
        }
    }

    bool success = !finalReport.HasErrors && skelResult.SkelJson != null
        && (atlasResult == null || atlasResult.SkatlasText != null);
    if (!success)
    {
        Console.Error.WriteLine("[SpineImport] 转换失败：见上方 ERROR 诊断（未写出输出文件）。");
        return 2;
    }

    try
    {
        Directory.CreateDirectory(Path.GetDirectoryName(outFull)!);
        File.WriteAllText(outFull, skelResult.SkelJson!, new UTF8Encoding(false));
        if (atlasResult != null && !string.IsNullOrEmpty(outAtlasPath))
        {
            string oa = Path.GetFullPath(outAtlasPath!);
            Directory.CreateDirectory(Path.GetDirectoryName(oa)!);
            File.WriteAllText(oa, atlasResult.SkatlasText!, new UTF8Encoding(false));
        }
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine("[SpineImport] 写输出失败：" + ex.Message);
        return 2;
    }

    Console.WriteLine("[SpineImport] 已写出：" + outFull + (atlasResult != null && !string.IsNullOrEmpty(outAtlasPath) ? "；" + Path.GetFullPath(outAtlasPath!) : string.Empty));
    return 0;
}

/// <summary>2026-12-21：把 atlas 页 PNG 从 atlas 源目录自动拷贝到输出 .skatlas 同目录（页资源 basename.png）并报告。</summary>
static void CopyPageTextures(SpineAtlasConversionResult ar, string atlasPath, string outAtlasPath, ImportReport report)
{
    string srcDir = Path.GetDirectoryName(Path.GetFullPath(atlasPath)) ?? "";
    string dstDir = Path.GetDirectoryName(Path.GetFullPath(outAtlasPath)) ?? "";
    if (srcDir.Length == 0 || dstDir.Length == 0) return;
    foreach (AtlasPageImportInfo pg in ar.Pages)
    {
        string raw = pg.SourceName.Replace('\\', '/');
        string src = Path.GetFullPath(Path.Combine(srcDir, raw.Replace('/', Path.DirectorySeparatorChar)));
        if (!File.Exists(src))
        {
            string alt = Path.Combine(srcDir, Path.GetFileName(raw));
            if (File.Exists(alt)) src = Path.GetFullPath(alt);
        }
        string dst = Path.Combine(dstDir, Path.GetFileName(pg.OutputResourceName) + ".png");
        if (!File.Exists(src))
        {
            report.Warning("PAGE_TEXTURE_MISSING", raw, "找不到 atlas 页贴图源文件：" + src + "；请手动拷贝到 " + dst + "。");
            continue;
        }
        if (string.Equals(Path.GetFullPath(src), Path.GetFullPath(dst), StringComparison.OrdinalIgnoreCase)) continue;
        try
        {
            bool same = File.Exists(dst) && new FileInfo(dst).Length == new FileInfo(src).Length && File.GetLastWriteTimeUtc(dst) == File.GetLastWriteTimeUtc(src);
            if (!same) { File.Copy(src, dst, overwrite: true); report.Count("pageTexturesCopied"); }
        }
        catch (Exception ex)
        {
            report.Warning("PAGE_TEXTURE_COPY_FAILED", raw, "page 贴图拷贝失败：" + ex.Message + "（请手动拷贝 " + src + " → " + dst + "）");
        }
    }
}

static bool IsValueOption(string name)
    => name is "--spine" or "--out" or "--atlas" or "--out-atlas" or "--atlas-name" or "--skeleton-name" or "--report" or "--spine-version";

static void PrintUsage()
{
    Console.WriteLine("StoneEngine.SpineImport —— 纯自研最小 Spine 4.x JSON → Stone .skel v1.7 导入器");
    Console.WriteLine();
    Console.WriteLine("用法：");
    Console.WriteLine("  StoneEngine.SpineImport --spine <input.skel|input.json> --out <output.skel>");
    Console.WriteLine("      [--spine-version <4.0|4.1|4.2|4.3>] [--atlas <input.atlas> --out-atlas <output.skatlas>]");
    Console.WriteLine("      [--atlas-name <resourceName>] [--skeleton-name <resourceName>]");
    Console.WriteLine("      [--report <report.txt>] [--best-effort | --strict]");
    Console.WriteLine("  StoneEngine.SpineImport --self-test");
    Console.WriteLine();
    Console.WriteLine("选项：");
    Console.WriteLine("  --spine <file>        Spine 4.x JSON，或 Spine 二进制 .skel（自动识别；二进制支持 4.0/4.1/4.2/4.3 基础子集）");
    Console.WriteLine("  --spine-version <v>   （可选）预期 Spine 版本 4.0/4.1/4.2/4.3；与二进制文件头不一致直接报 SPINE_VERSION_MISMATCH（4.3 二进制基础子集：无约束骨架；统一约束待后续）");
    Console.WriteLine("  --out <file>          输出 Stone .skel JSON（UTF-8 无 BOM；写出前用 SkeletonJsonReader 校验）");
    Console.WriteLine("  --atlas <file>        （可选）Spine 4.x .atlas 输入；用于导出 .skatlas，并作为 region 缺省 width/height 回退");
    Console.WriteLine("  --out-atlas <file>    （可选）输出 Stone .skatlas；需同时给 --atlas");
    Console.WriteLine("  --atlas-name <name>   （可选）写入 .skel 的 skeleton.atlas 资源名；缺省由 --out-atlas 路径推导或 <skeleton>.atlas");
    Console.WriteLine("  --skeleton-name <name>（可选）SkeletonData 资源名；缺省由 --out 路径（Content 相对去扩展名）推导");
    Console.WriteLine("  --report <file>       （可选）写转换报告（成功项/不支持项/计数/诊断）；不写则只打印 stdout");
    Console.WriteLine("  --best-effort         不支持项跳过并在报告记 SKIPPED（输出仍须通过 Reader 校验）；默认严格模式遇不支持项报 ERROR 且不写输出");
    Console.WriteLine("  --strict              （默认）等价于不加 --best-effort");
    Console.WriteLine("  --self-test           运行内置 smoke harness（自编夹具 → 转换 → SkeletonJsonReader 读回断言）");
    Console.WriteLine();
    Console.WriteLine("支持：bones/slots/skins（多皮肤）/region/mesh（加权/非加权）/point/boundingbox/path/events/animations（bones rotate|translate|scale|shear|inherit、slots.attachment|rgba|rgb|alpha|rgb2|rgba2、events、deform、drawOrder、constraints mix 时间轴及 Spine 原生 ik|transform|path|physics 段）/constraints（ik、transform、path、physics；4.3 constraints[] 或 4.0–4.2 根级数组）/atlas（无裁剪、无旋转、pma:false、index:-1）。");
    Console.WriteLine("不支持（默认 ERROR；--best-effort 跳过并记报告）：LinkedMesh/Clipping 附件、加权 BBox、slider 约束、约束非 mix 时间轴字段（IK bend/softness、physics strength/damping 等）与 *Global 开关、physics 小数通道系数、rgb3/alpha2、事件 audio 与内联载荷、逐分量曲线、deform 的非 default 皮肤段、trim/rotate/pma:true atlas。");
    Console.WriteLine("坐标映射：Y 取反、rotation/shear 取反、translate.y 取反、网格/权重/bbox/point/path 局部 y 取反、deform dy 取反、point/约束 rotation 取反；IK bendPositive 取反；Transform 的 Spine target → Stone source；颜色/inherit/drawOrder/约束 mix 标量不翻转；physics gravity/wind 标量→[v,0]，数组 y 镜像。详见 docs/CodeWiki/26-spine-import.md。");
}

static string ToResourceName(string fullPath, bool stripLastExtension)
{
    string p = fullPath.Replace('\\', '/');
    int c = p.LastIndexOf("/Content/", StringComparison.OrdinalIgnoreCase);
    string rel;
    if (c >= 0) rel = p[(c + "/Content/".Length)..];
    else if (p.StartsWith("Content/", StringComparison.OrdinalIgnoreCase)) rel = p["Content/".Length..];
    else rel = p[(p.LastIndexOf('/') + 1)..];
    if (stripLastExtension)
    {
        int slash = rel.LastIndexOf('/');
        int dot = rel.LastIndexOf('.');
        if (dot > slash && dot > 0) rel = rel[..dot];
    }
    return rel;
}

static string ContentRelativeDirectory(string fullPath)
{
    string p = fullPath.Replace('\\', '/');
    int c = p.LastIndexOf("/Content/", StringComparison.OrdinalIgnoreCase);
    string rel;
    if (c >= 0) rel = p[(c + "/Content/".Length)..];
    else if (p.StartsWith("Content/", StringComparison.OrdinalIgnoreCase)) rel = p["Content/".Length..];
    else rel = string.Empty;
    int slash = rel.LastIndexOf('/');
    return slash > 0 ? rel[..slash] : string.Empty;
}
