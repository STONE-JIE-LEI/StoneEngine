using System;
using System.Collections.Generic;
using System.Linq;

namespace StoneEngine.Core
{
    /// <summary>
    /// <c>[Flags]</c> 枚举的「面板编辑」元数据：把位掩码枚举拆成一组可切换的选项，
    /// 供编辑器 Inspector 绘制<b>多选</b>控件（单选 Combo 无法表达组合值）。
    /// <para>
    /// 全部为无副作用纯函数，无图形设备即可自检（<c>verify-scene-property-flags</c>）。
    /// </para>
    /// <para>
    /// ★ 为什么必须单列一套：<c>Enum.GetName</c> 对<b>组合值</b>（<c>A | B</c>）返回 <c>null</c> ——
    /// 旧实现在组合值上直接回退到下标 0，把 <c>Category1 | Category2</c> 显示成 <c>None</c>，
    /// 用户看到的值与实际值不符，且单选控件一碰就把其它位抹掉。
    /// </para>
    /// </summary>
    public static class ScenePropertyFlags
    {
        /// <summary>
        /// 一个可切换的枚举位选项。
        /// <para><see cref="Bits"/> 是该定义值对应的位掩码（已按底层类型符号扩展归一为 <see cref="ulong"/>）。</para>
        /// </summary>
        /// <param name="Name">主名称（同值别名只保留先声明的那个）。</param>
        /// <param name="Value">该定义值的装箱枚举实例。</param>
        /// <param name="Bits">位掩码。</param>
        public readonly record struct FlagOption(string Name, object Value, ulong Bits);

        /// <summary>是否为 <c>[Flags]</c> 标注的枚举（面板需多选编辑）。</summary>
        public static bool IsFlagsEnum(Type? type)
            => type != null && type.IsEnum && type.IsDefined(typeof(FlagsAttribute), false);

        /// <summary>
        /// 枚举可切换的位选项：按值升序、<b>去重</b>、<b>跳过 0 值</b>。
        /// <list type="bullet">
        /// <item>去重：<c>Default = Category1</c> 这类同值别名不重复出现（沿用 <c>Enum.GetValues</c> 的主名）；</item>
        /// <item>跳过 0：全不选即表达 <c>None</c>，把 0 列为可切换项会与「清空」重复；</item>
        /// <item>复合定义值（<c>All = 0xFFFF</c>）保留为普通选项 —— 勾选/取消即整组置位/清位，语义自洽。</item>
        /// </list>
        /// 非 <c>[Flags]</c> 枚举返回空列表（调用方应回退到单选 Combo）。
        /// </summary>
        public static IReadOnlyList<FlagOption> EnumerateFlags(Type? enumType)
        {
            var list = new List<FlagOption>();
            if (!IsFlagsEnum(enumType)) return list;

            var seen = new HashSet<ulong>();
            foreach (object value in Enum.GetValues(enumType!))
            {
                ulong bits = ToBits(value, enumType!);
                if (bits == 0UL) continue;       // 0 值不列为可切换项
                if (!seen.Add(bits)) continue;   // 同值别名去重（防御：不依赖运行时行为）
                // ★ 名字来源必须与 <see cref="DescribeFlags"/>（→ JsonStringEnumConverter 的落盘文本）同源。
                //   同值别名下 Enum.GetName 与 Enum.ToString 会给出<b>不同</b>的名字
                //   （实测 CollisionCategory：GetName(1)="Default"，而 ToString 拆值是 "Category1"），
                //   混用会出现「选项列表显示 A、预览与存档却是 B」的自相矛盾。
                list.Add(new FlagOption(DescribeFlags(value, enumType!), value, bits));
            }
            return list;
        }

        /// <summary>
        /// 枚举值 → 位掩码（<see cref="ulong"/>），按<b>底层类型</b>归一：有符号类型做符号扩展，
        /// 无符号类型零扩展。传入 null 或类型不符时返回 0，不抛异常。
        /// </summary>
        public static ulong ToBits(object? value, Type enumType)
        {
            if (value == null) return 0UL;
            Type underlying = Enum.GetUnderlyingType(enumType);
            object raw;
            try
            {
                raw = Convert.ChangeType(value, underlying, System.Globalization.CultureInfo.InvariantCulture);
            }
            catch { return 0UL; }

            // 统一先归到 ulong：有符号走符号扩展（All = -1 之类的全 1 掩码要能被表达）
            if (underlying == typeof(sbyte)) return unchecked((ulong)(long)(sbyte)raw);
            if (underlying == typeof(short)) return unchecked((ulong)(long)(short)raw);
            if (underlying == typeof(int)) return unchecked((ulong)(long)(int)raw);
            if (underlying == typeof(long)) return unchecked((ulong)(long)raw);
            if (underlying == typeof(byte)) return (byte)raw;
            if (underlying == typeof(ushort)) return (ushort)raw;
            if (underlying == typeof(uint)) return (uint)raw;
            return (ulong)raw;
        }

        /// <summary>
        /// 位掩码 → 枚举值（按底层类型截断后再 <see cref="Enum.ToObject"/>）。
        /// 与 <see cref="ToBits"/> 构成往返，不依赖 <c>Convert</c>（避免越界抛异常）。
        /// </summary>
        public static object FromBits(ulong bits, Type enumType)
        {
            Type underlying = Enum.GetUnderlyingType(enumType);
            object raw;
            if (underlying == typeof(sbyte)) raw = unchecked((sbyte)bits);
            else if (underlying == typeof(byte)) raw = (byte)bits;
            else if (underlying == typeof(short)) raw = unchecked((short)bits);
            else if (underlying == typeof(ushort)) raw = (ushort)bits;
            else if (underlying == typeof(int)) raw = unchecked((int)bits);
            else if (underlying == typeof(uint)) raw = (uint)bits;
            else if (underlying == typeof(long)) raw = unchecked((long)bits);
            else raw = bits;
            return Enum.ToObject(enumType, raw);
        }

        /// <summary>当前值是否<b>完整包含</b>该选项的全部比特（复合选项需所有位都在才判定为勾选）。</summary>
        public static bool HasFlag(object? value, Type enumType, FlagOption option)
            => option.Bits != 0UL && (ToBits(value, enumType) & option.Bits) == option.Bits;

        /// <summary>
        /// 切换该选项的勾选态，返回同类型的新枚举值（不修改入参）。
        /// <para>
        /// ★ 语义是<b>勾选 / 取消勾选</b>，不是简单的位翻转（<c>XOR</c>）：
        /// 复合选项（如 <c>All = 0xFFFF</c>）用 XOR 会在「已勾了低位」时把那些位<b>翻掉</b> ——
        /// 值 <c>3</c> 点 All 得到 <c>0xFFFC</c> 而不是 <c>0xFFFF</c>，界面上表现为「全选反而少了两层」。
        /// 正确规则：已<b>完整</b>包含该选项的全部位 → 清位；否则 → 置位。
        /// 对单 bit 选项这与 XOR 等价。
        /// </para>
        /// </summary>
        public static object ToggleFlag(object? value, Type enumType, FlagOption option)
        {
            ulong current = ToBits(value, enumType);
            ulong next = (current & option.Bits) == option.Bits
                ? current & ~option.Bits      // 已完整勾选 → 取消
                : current | option.Bits;      // 未勾选（或只勾了一部分）→ 置位
            return FromBits(next, enumType);
        }

        /// <summary>全部已定义位的并集（「全选」）。仅覆盖枚举里声明过的位，未定义位不会被置上。</summary>
        public static object AllFlags(Type enumType)
        {
            ulong bits = 0UL;
            foreach (var option in EnumerateFlags(enumType)) bits |= option.Bits;
            return FromBits(bits, enumType);
        }

        /// <summary>零值（「清空」），即掩码为 0 的那个枚举值。</summary>
        public static object ZeroFlags(Type enumType) => FromBits(0UL, enumType);

        /// <summary>
        /// 当前值的显示摘要（Combo 收起时展示）。
        /// <list type="bullet">
        /// <item>0 值 → 0 的声明名（如 <c>None</c>），未命名则 <c>"0"</c>；</item>
        /// <item>其余 → 枚举自身的 <c>ToString()</c>，对 <c>[Flags]</c> 会输出 <c>"A, B"</c> 形式的组合名。</item>
        /// </list>
        /// ★ 这里刻意<b>不用</b> <c>Enum.GetName</c>：它对组合值返回 null，正是「组合值被显示成第一项」的根因。
        /// </summary>
        public static string DescribeFlags(object? value, Type enumType)
        {
            if (value == null) return "—";
            if (ToBits(value, enumType) == 0UL)
                return Enum.GetName(enumType, value) ?? "0";
            return value.ToString() ?? "0";
        }

        // ==================== 自定义命名预设（工程级定义的位组合）====================

        /// <summary>
        /// 用户自定义的命名位组合（编辑器「自定义枚举」面板定义，游戏代码亦可运行时注册）。
        /// <para>
        /// 与枚举自带的位选项语义不同：应用它是<b>覆盖</b>（把属性值设成该组合），
        /// 而不是逐位切换 —— 界面上的表现就是"一键切到某个预设"。
        /// </para>
        /// </summary>
        /// <param name="Name">预设名（如 <c>Grassland</c>）。</param>
        /// <param name="Bits">组合位掩码。</param>
        /// <param name="MemberNames">组成该组合的枚举成员名 —— 持久化用它而非数值：可读、可手编，
        /// 且枚举值被重新定义时仍能按名解析（解析不到的名字会被跳过并告警）。</param>
        public readonly record struct CustomOption(string Name, ulong Bits, IReadOnlyList<string> MemberNames);

        private static readonly Dictionary<Type, List<CustomOption>> _customOptions = new();

        /// <summary>全部自定义预设（按枚举类型分组）—— 供编辑器同步回工程文件。</summary>
        public static IReadOnlyDictionary<Type, IReadOnlyList<CustomOption>> AllCustomOptions
        {
            get
            {
                lock (_customOptions)
                    return _customOptions.ToDictionary(
                        kv => kv.Key,
                        kv => (IReadOnlyList<CustomOption>)kv.Value.ToArray());
            }
        }

        /// <summary>某枚举类型的自定义预设（按注册顺序）；非枚举类型返回空。</summary>
        public static IReadOnlyList<CustomOption> GetCustomOptions(Type? enumType)
        {
            if (enumType == null || !enumType.IsEnum) return Array.Empty<CustomOption>();
            lock (_customOptions)
                return _customOptions.TryGetValue(enumType, out var list)
                    ? list.ToArray()
                    : Array.Empty<CustomOption>();
        }

        /// <summary>
        /// 按位掩码注册自定义预设。<b>同名即重写</b>（编辑器「修改预设」走这条，保持原位置）。
        /// </summary>
        public static void RegisterCustomOption(Type enumType, string name, ulong bits)
            => RegisterCore(enumType, name, bits, MemberNamesOf(enumType, bits));

        /// <summary>
        /// 按<b>成员名</b>注册（持久化读盘专用）：名字解析不到的成员被跳过并告警，
        /// 不会让整条预设失效 —— 枚举改版后旧工程仍能加载。
        /// </summary>
        public static void RegisterCustomOption(Type enumType, string name, IEnumerable<string>? memberNames)
        {
            ulong bits = 0UL;
            foreach (string raw in memberNames ?? Array.Empty<string>())
            {
                string member = raw?.Trim() ?? string.Empty;
                if (member.Length == 0) continue;
                try { bits |= ToBits(Enum.Parse(enumType, member, ignoreCase: true), enumType); }
                catch
                {
                    DebugLog.Warn(
                        $"[ScenePropertyFlags] 预设「{name}」的成员「{member}」在 {enumType.Name} 中不存在，已跳过。");
                }
            }
            RegisterCore(enumType, name, bits, MemberNamesOf(enumType, bits));
        }

        private static void RegisterCore(Type enumType, string name, ulong bits, IReadOnlyList<string> memberNames)
        {
            if (enumType == null || !enumType.IsEnum) return;
            name = name?.Trim() ?? string.Empty;
            if (name.Length == 0) return;
            lock (_customOptions)
            {
                if (!_customOptions.TryGetValue(enumType, out var list))
                {
                    list = new List<CustomOption>();
                    _customOptions[enumType] = list;
                }
                var option = new CustomOption(name, bits, memberNames);
                int index = list.FindIndex(o => string.Equals(o.Name, name, StringComparison.Ordinal));
                if (index >= 0) list[index] = option;   // ★ 同名 = 重写，保持原位置
                else list.Add(option);
            }
        }

        /// <summary>删除一个自定义预设；不存在返回 false。（枚举自带选项不可删 —— 它们来自类型定义。）</summary>
        public static bool UnregisterCustomOption(Type enumType, string name)
        {
            if (enumType == null || string.IsNullOrEmpty(name)) return false;
            lock (_customOptions)
            {
                if (!_customOptions.TryGetValue(enumType, out var list)) return false;
                int index = list.FindIndex(o => string.Equals(o.Name, name, StringComparison.Ordinal));
                if (index < 0) return false;
                list.RemoveAt(index);
                if (list.Count == 0) _customOptions.Remove(enumType);
                return true;
            }
        }

        /// <summary>
        /// 清空自定义预设：<paramref name="enumType"/> 为 null 清空全部。
        /// 打开/新建工程时在按文件重放之前调用（避免上一个工程的预设残留）。
        /// </summary>
        public static void ClearCustomOptions(Type? enumType = null)
        {
            lock (_customOptions)
            {
                if (enumType == null) _customOptions.Clear();
                else _customOptions.Remove(enumType);
            }
        }

        /// <summary>应用一个预设（<b>覆盖</b>语义）：返回该组合对应的枚举值。</summary>
        public static object ApplyCustomOption(Type enumType, CustomOption option)
            => FromBits(option.Bits, enumType);

        /// <summary>位掩码 → 成员名列表（持久化用）。拆分自 <see cref="DescribeFlags"/>，与 UI 显示同源。</summary>
        public static IReadOnlyList<string> MemberNamesOf(Type enumType, ulong bits)
        {
            if (bits == 0UL) return Array.Empty<string>();
            return DescribeFlags(FromBits(bits, enumType), enumType)
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        }
    }
}
