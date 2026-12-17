using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Microsoft.Xna.Framework;

namespace StoneEngine.AI.Navigation
{
    /// <summary>
    /// <c>.ainav</c>（AI 导航网格，JSON / UTF-8）读写。
    /// <para>格式见实施计划 §2.2：<c>cells</c> 为恰好 height 行、每行 width 个字符的字符串数组
    /// （<c>.</c>/<c>0</c> = 可走，<c>#</c>/<c>1</c> = 阻挡）；<c>costs</c> 为可选额外代价增量列表
    /// （<c>cost</c> 字段是额外增量，最终进入格代价 = 1 + cost；非可走格条目忽略）。</para>
    /// <para>读取容错：行不足补 <c>.</c>、超长截断、缺行补全、未知字符按可走处理、非法 costs 条目跳过、
    /// 更高 format 版本尽量解析——这些情况都会写入 <c>warnings</c>。结构性损坏（非 JSON、缺少有效 width/height/cells 等）
    /// 在 <see cref="FromJson"/> 中抛出 <see cref="FormatException"/>/<see cref="JsonException"/>，
    /// 在 <see cref="TryFromJson"/> / <see cref="TryLoadFromBytes"/> 中返回 null 并记 warning。</para>
    /// </summary>
    public static class NavGridAssetIO
    {
        /// <summary>当前 <c>.ainav</c> 格式版本。</summary>
        public const int FormatVersion = 1;

        /// <summary>文件扩展名（含点）。</summary>
        public const string Extension = ".ainav";

        private const string LogPrefix = "[AINAV]";
        private const int MaxDimension = 4096;
        private const long MaxCells = 4L * 1024L * 1024L;
        private const float DefaultCellSize = 32f;

        /// <summary>将导航网格序列化为 JSON 文本（UTF-8 字符串，无 BOM）。</summary>
        /// <param name="grid">导航网格。</param>
        /// <param name="name">写入 JSON 的显示名；null 时写 <c>"NavGrid"</c>。</param>
        /// <param name="indented">是否缩进（true 为多行美化，false 为紧凑单行）。</param>
        /// <returns>JSON 文本。</returns>
        public static string ToJson(NavGrid grid, string? name = null, bool indented = true)
        {
            if (grid == null) throw new ArgumentNullException(nameof(grid));
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = indented }))
            {
                writer.WriteStartObject();
                writer.WriteNumber("format", FormatVersion);
                writer.WriteString("name", name ?? "NavGrid");
                writer.WriteNumber("width", grid.Width);
                writer.WriteNumber("height", grid.Height);
                writer.WriteNumber("cellSize", grid.CellSize);
                writer.WriteStartArray("origin");
                writer.WriteNumberValue(grid.Origin.X);
                writer.WriteNumberValue(grid.Origin.Y);
                writer.WriteEndArray();
                writer.WriteBoolean("allowDiagonal", grid.AllowDiagonal);
                writer.WriteBoolean("preventCornerCutting", grid.PreventCornerCutting);
                writer.WriteStartArray("cells");
                for (int y = 0; y < grid.Height; y++)
                {
                    var row = new char[grid.Width];
                    for (int x = 0; x < grid.Width; x++) row[x] = grid.IsWalkable(x, y) ? '.' : '#';
                    writer.WriteStringValue(new string(row));
                }
                writer.WriteEndArray();
                writer.WriteStartArray("costs");
                for (int y = 0; y < grid.Height; y++)
                {
                    for (int x = 0; x < grid.Width; x++)
                    {
                        if (!grid.IsWalkable(x, y)) continue;
                        float extra = grid.GetExtraCost(x, y);
                        if (extra <= 0f) continue;
                        writer.WriteStartObject();
                        writer.WriteNumber("x", x);
                        writer.WriteNumber("y", y);
                        writer.WriteNumber("cost", extra);
                        writer.WriteEndObject();
                    }
                }
                writer.WriteEndArray();
                writer.WriteEndObject();
            }
            return Encoding.UTF8.GetString(stream.ToArray());
        }

        /// <summary>
        /// 从 JSON 文本解析导航网格。
        /// <para>可恢复的格式问题（行长度不足/超长、缺行、未知字符、非法 costs 条目、更高 format 版本等）写入
        /// <paramref name="warnings"/> 并尽量解析；不可恢复时抛出 <see cref="FormatException"/> 或 <see cref="JsonException"/>。</para>
        /// </summary>
        /// <param name="json">JSON 文本（可带 UTF-8 BOM 字符）。</param>
        /// <param name="fallbackName">JSON 内缺少 name 时用于 warning 前缀的资产名。</param>
        /// <param name="warnings">警告收集（可空）。</param>
        /// <returns>解析得到的导航网格。</returns>
        public static NavGrid FromJson(string json, string? fallbackName = null, List<string>? warnings = null)
        {
            warnings ??= new List<string>();
            string defaultAsset = string.IsNullOrWhiteSpace(fallbackName) ? "NavGrid" : fallbackName!;
            if (json == null) throw new FormatException($"{LogPrefix} 导航网格 JSON 为 null。");
            if (json.Length > 0 && json[0] == '\uFEFF') json = json.Substring(1);
            if (string.IsNullOrWhiteSpace(json)) throw new FormatException($"{LogPrefix} '{defaultAsset}': 内容为空。");

            using JsonDocument document = JsonDocument.Parse(json);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new FormatException($"{LogPrefix} '{defaultAsset}': 根节点必须是 JSON 对象。");

            string asset = defaultAsset;
            if (root.TryGetProperty("name", out JsonElement nameElement) && nameElement.ValueKind == JsonValueKind.String)
            {
                string? jsonName = nameElement.GetString();
                if (!string.IsNullOrWhiteSpace(jsonName)) asset = jsonName!;
            }

            // format：缺失/1 接受；更高版本 warning 后尽量解析；非法值仅 warning。
            if (root.TryGetProperty("format", out JsonElement formatElement))
            {
                if (formatElement.ValueKind == JsonValueKind.Number && TryReadNumber(formatElement, out double formatNumber)
                    && formatNumber == Math.Floor(formatNumber) && Math.Abs(formatNumber) <= int.MaxValue)
                {
                    int format = (int)formatNumber;
                    if (format > FormatVersion)
                        warnings.Add($"{LogPrefix} '{asset}': format={format} 高于当前支持的版本 {FormatVersion}，将尽量解析。");
                    else if (format < 1)
                        warnings.Add($"{LogPrefix} '{asset}': format={format} 无效，将按版本 {FormatVersion} 尝试解析。");
                }
                else
                {
                    warnings.Add($"{LogPrefix} '{asset}': format 字段不是整数，已忽略并按版本 {FormatVersion} 解析。");
                }
            }

            if (!TryReadInt(root, "width", out int width) || width <= 0)
                throw new FormatException($"{LogPrefix} '{asset}': 缺少有效的 width（必须为正整数）。");
            if (!TryReadInt(root, "height", out int height) || height <= 0)
                throw new FormatException($"{LogPrefix} '{asset}': 缺少有效的 height（必须为正整数）。");
            if (width > MaxDimension || height > MaxDimension || (long)width * height > MaxCells)
                throw new FormatException($"{LogPrefix} '{asset}': 网格尺寸 {width}x{height} 过大（上限 {MaxDimension}x{MaxDimension}、{MaxCells} 格）。");

            float cellSize = DefaultCellSize;
            if (root.TryGetProperty("cellSize", out JsonElement cellSizeElement))
            {
                if (TryReadNumber(cellSizeElement, out double cs) && cs > 0.0 && cs <= float.MaxValue)
                    cellSize = (float)cs;
                else
                    warnings.Add($"{LogPrefix} '{asset}': cellSize 无效（需为正数），已回退为 {DefaultCellSize}。");
            }

            Vector2 origin = Vector2.Zero;
            if (root.TryGetProperty("origin", out JsonElement originElement))
            {
                if (originElement.ValueKind == JsonValueKind.Array && originElement.GetArrayLength() >= 2
                    && TryReadNumber(originElement[0], out double ox) && TryReadNumber(originElement[1], out double oy)
                    && Math.Abs(ox) <= float.MaxValue && Math.Abs(oy) <= float.MaxValue)
                {
                    origin = new Vector2((float)ox, (float)oy);
                }
                else
                {
                    warnings.Add($"{LogPrefix} '{asset}': origin 无效（需为 [x, y] 数字数组），已回退为 (0, 0)。");
                }
            }

            bool allowDiagonal = true;
            if (root.TryGetProperty("allowDiagonal", out JsonElement allowDiagonalElement))
            {
                if (allowDiagonalElement.ValueKind == JsonValueKind.True || allowDiagonalElement.ValueKind == JsonValueKind.False)
                    allowDiagonal = allowDiagonalElement.GetBoolean();
                else
                    warnings.Add($"{LogPrefix} '{asset}': allowDiagonal 不是布尔值，已回退为 true。");
            }

            bool preventCornerCutting = true;
            if (root.TryGetProperty("preventCornerCutting", out JsonElement preventElement))
            {
                if (preventElement.ValueKind == JsonValueKind.True || preventElement.ValueKind == JsonValueKind.False)
                    preventCornerCutting = preventElement.GetBoolean();
                else
                    warnings.Add($"{LogPrefix} '{asset}': preventCornerCutting 不是布尔值，已回退为 true。");
            }

            if (!root.TryGetProperty("cells", out JsonElement cellsElement) || cellsElement.ValueKind != JsonValueKind.Array)
                throw new FormatException($"{LogPrefix} '{asset}': 缺少 cells 数组。");

            int rowCount = cellsElement.GetArrayLength();
            if (rowCount > height)
                warnings.Add($"{LogPrefix} '{asset}': cells 共 {rowCount} 行，多于 height={height}，多余行已忽略。");
            var walkable = new bool[width * height];
            int firstMissingRow = -1;
            int missingRows = 0;
            var unknownChars = new SortedSet<char>();
            int unknownCount = 0;
            for (int y = 0; y < height; y++)
            {
                int rowStart = y * width;
                if (y >= rowCount)
                {
                    if (firstMissingRow < 0) firstMissingRow = y;
                    missingRows++;
                    for (int x = 0; x < width; x++) walkable[rowStart + x] = true;
                    continue;
                }
                JsonElement rowElement = cellsElement[y];
                if (rowElement.ValueKind != JsonValueKind.String)
                {
                    warnings.Add($"{LogPrefix} '{asset}': cells 第 {y} 行不是字符串，已按全部可走 '.' 补全。");
                    for (int x = 0; x < width; x++) walkable[rowStart + x] = true;
                    continue;
                }
                string row = rowElement.GetString() ?? string.Empty;
                if (row.Length < width)
                    warnings.Add($"{LogPrefix} '{asset}': cells 第 {y} 行长度 {row.Length} 小于 width={width}，缺的 {width - row.Length} 格已用 '.' 补齐。");
                else if (row.Length > width)
                    warnings.Add($"{LogPrefix} '{asset}': cells 第 {y} 行长度 {row.Length} 大于 width={width}，超出部分已截断。");
                for (int x = 0; x < width; x++)
                {
                    char ch = x < row.Length ? row[x] : '.';
                    switch (ch)
                    {
                        case '.':
                        case '0':
                            walkable[rowStart + x] = true;
                            break;
                        case '#':
                        case '1':
                            walkable[rowStart + x] = false;
                            break;
                        default:
                            unknownChars.Add(ch);
                            unknownCount++;
                            walkable[rowStart + x] = true;
                            break;
                    }
                }
            }
            if (missingRows > 0)
                warnings.Add($"{LogPrefix} '{asset}': cells 缺行：缺少第 {firstMissingRow}~{height - 1} 行（共 {missingRows} 行），已按全部可走 '.' 补全。");
            if (unknownCount > 0)
            {
                string chars = string.Join(", ", unknownChars.Select(c => $"'{c}'"));
                warnings.Add($"{LogPrefix} '{asset}': cells 含未知字符 {chars}（共 {unknownCount} 处），已按可走 '.' 处理。");
            }

            var extraCost = new float[width * height];
            if (root.TryGetProperty("costs", out JsonElement costsElement))
            {
                if (costsElement.ValueKind != JsonValueKind.Array)
                {
                    warnings.Add($"{LogPrefix} '{asset}': costs 不是数组，已忽略。");
                }
                else
                {
                    int entryIndex = 0;
                    foreach (JsonElement item in costsElement.EnumerateArray())
                    {
                        int currentIndex = entryIndex++;
                        if (item.ValueKind != JsonValueKind.Object)
                        {
                            warnings.Add($"{LogPrefix} '{asset}': costs[{currentIndex}] 不是对象，已忽略。");
                            continue;
                        }
                        if (!TryReadInt(item, "x", out int costX) || !TryReadInt(item, "y", out int costY))
                        {
                            warnings.Add($"{LogPrefix} '{asset}': costs[{currentIndex}] 缺少有效的整数 x/y，已忽略。");
                            continue;
                        }
                        if (costX < 0 || costY < 0 || costX >= width || costY >= height)
                        {
                            warnings.Add($"{LogPrefix} '{asset}': costs[{currentIndex}] 坐标 ({costX}, {costY}) 越界，已忽略。");
                            continue;
                        }
                        if (!walkable[costY * width + costX]) continue; // 非可走格忽略（规范约定）
                        if (!item.TryGetProperty("cost", out JsonElement costElement) || !TryReadNumber(costElement, out double cost)
                            || cost < 0.0 || cost > float.MaxValue)
                        {
                            warnings.Add($"{LogPrefix} '{asset}': costs[{currentIndex}] ({costX}, {costY}) 的 cost 无效（需为非负有限数），已忽略。");
                            continue;
                        }
                        extraCost[costY * width + costX] = (float)cost;
                    }
                }
            }

            return new NavGrid(width, height, cellSize, origin, allowDiagonal, preventCornerCutting, walkable, extraCost);
        }

        /// <summary>尝试从 JSON 文本解析导航网格：不抛异常；失败时写入 warning 并返回 null。</summary>
        /// <param name="json">JSON 文本。</param>
        /// <param name="fallbackName">JSON 内缺少 name 时用于 warning 前缀的资产名。</param>
        /// <param name="warnings">警告收集（可空）。</param>
        /// <returns>成功返回网格；失败返回 null。</returns>
        public static NavGrid? TryFromJson(string json, string? fallbackName = null, List<string>? warnings = null)
        {
            warnings ??= new List<string>();
            string asset = string.IsNullOrWhiteSpace(fallbackName) ? "NavGrid" : fallbackName!;
            try
            {
                return FromJson(json, fallbackName, warnings);
            }
            catch (Exception ex)
            {
                string reason = ex is JsonException ? $"JSON 语法错误：{ex.Message}" : ex.Message;
                warnings.Add($"{LogPrefix} '{asset}': 解析失败：{reason}");
                return null;
            }
        }

        /// <summary>
        /// 从 UTF-8 字节尝试加载导航网格（跳过 UTF-8 BOM；严格 UTF-8 解码）。不抛异常；失败时写入 warning 并返回 null。
        /// </summary>
        /// <param name="utf8">文件字节（UTF-8，可带 BOM）。</param>
        /// <param name="assetName">资产名（用于 fallbackName 与 warning 文本）。</param>
        /// <param name="warnings">警告收集（可空）。</param>
        /// <returns>成功返回网格；失败返回 null。</returns>
        public static NavGrid? TryLoadFromBytes(byte[] utf8, string assetName, List<string>? warnings = null)
        {
            warnings ??= new List<string>();
            string asset = string.IsNullOrWhiteSpace(assetName) ? "NavGrid" : assetName;
            if (utf8 == null || utf8.Length == 0)
            {
                warnings.Add($"{LogPrefix} '{asset}': 内容为空（0 字节）。");
                return null;
            }
            int offset = utf8.Length >= 3 && utf8[0] == 0xEF && utf8[1] == 0xBB && utf8[2] == 0xBF ? 3 : 0;
            if (offset == utf8.Length)
            {
                warnings.Add($"{LogPrefix} '{asset}': 内容为空（仅 BOM）。");
                return null;
            }
            string json;
            try
            {
                json = new UTF8Encoding(false, true).GetString(utf8, offset, utf8.Length - offset);
            }
            catch (Exception ex)
            {
                warnings.Add($"{LogPrefix} '{asset}': UTF-8 解码失败：{ex.Message}");
                return null;
            }
            return TryFromJson(json, asset, warnings);
        }

        /// <summary>
        /// 从文件加载导航网格。文件不存在/内容不可恢复时抛出异常（<see cref="FileNotFoundException"/> / <see cref="FormatException"/> /
        /// <see cref="JsonException"/>）；可恢复问题写入 <paramref name="warnings"/>。
        /// </summary>
        /// <param name="path">文件路径。</param>
        /// <param name="warnings">警告收集（可空）。</param>
        /// <returns>解析得到的导航网格。</returns>
        public static NavGrid LoadFromFile(string path, List<string>? warnings = null)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("路径为空。", nameof(path));
            warnings ??= new List<string>();
            if (!File.Exists(path))
            {
                warnings.Add($"{LogPrefix} 文件不存在：{path}");
                throw new FileNotFoundException($"导航网格文件不存在：{path}", path);
            }
            byte[] bytes = File.ReadAllBytes(path);
            string asset = Path.GetFileNameWithoutExtension(path);
            NavGrid? grid = TryLoadFromBytes(bytes, asset, warnings);
            if (grid == null) throw new FormatException($"{LogPrefix} 导航网格文件解析失败：{path}");
            return grid;
        }

        /// <summary>保存导航网格到文件（UTF-8 无 BOM；目录不存在时自动创建）。</summary>
        /// <param name="path">目标文件路径。</param>
        /// <param name="grid">导航网格。</param>
        /// <param name="name">写入 JSON 的显示名；null 时取文件名（去扩展名）。</param>
        public static void SaveToFile(string path, NavGrid grid, string? name = null)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("路径为空。", nameof(path));
            if (grid == null) throw new ArgumentNullException(nameof(grid));
            string? directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            string effectiveName = name ?? Path.GetFileNameWithoutExtension(path);
            File.WriteAllText(path, ToJson(grid, effectiveName, indented: true), new UTF8Encoding(false));
        }

        /// <summary>读取 JSON 对象的整数属性（接受 4 与 4.0 这类整值数字）。</summary>
        private static bool TryReadInt(JsonElement obj, string propertyName, out int value)
        {
            value = 0;
            if (obj.ValueKind != JsonValueKind.Object) return false;
            if (!obj.TryGetProperty(propertyName, out JsonElement element) || element.ValueKind != JsonValueKind.Number) return false;
            if (element.TryGetInt32(out value)) return true;
            if (element.TryGetDouble(out double number) && double.IsFinite(number)
                && number >= int.MinValue && number <= int.MaxValue && Math.Floor(number) == number)
            {
                value = (int)number;
                return true;
            }
            return false;
        }

        /// <summary>读取有限数字（非数字/NaN/Infinity 返回 false）。</summary>
        private static bool TryReadNumber(JsonElement element, out double value)
        {
            value = 0.0;
            if (element.ValueKind != JsonValueKind.Number) return false;
            if (!element.TryGetDouble(out value)) return false;
            return double.IsFinite(value);
        }
    }
}