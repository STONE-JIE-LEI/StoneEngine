using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Xml;
using Microsoft.Xna.Framework;
using StoneEngine.Core;
using StoneEngine.Script;
using StoneEngine.Script.API;
using SC = System.StringComparison;
using ScriptType = StoneEngine.Script.API.Script;

namespace StoneEngine.ScriptApiDocGen
{
    /// <summary>
    /// 脚本 API 参考文档生成器。
    /// 反射扫描 StoneEngine.Script / StoneEngine.Core 的脚本可见 public API（显式类型清单），
    /// 结合 XML 文档注释，按 <c>generated:begin:KEY/end</c> 标记整段替换
    /// <c>docs/CodeWiki/11-script-api.md</c> 中的成员清单段落。
    /// <para>★ 2026-10-10：默认输出从 <c>06-script-api.md</c> 改为 <c>11-script-api.md</c>——
    /// <c>06</c> 编号已被 <c>06-audio.md</c> 占用，旧默认值导致本工具<b>必然退出 1</b>。</para>
    /// <para>★ 新增 <c>--init</c>：目标文档不存在时自动生成带标记的骨架，
    /// 不再因「缺文件」直接失败（此前无任何自动调用点，等于从未能成功运行过）。</para>
    /// 用法：<c>dotnet run --project tools/ScriptApiDocGen [--out &lt;路径&gt;] [--init]</c>
    /// </summary>
    internal static class Program
    {
        private static int _failures;

        private static int Main(string[] args)
        {
            try
            {
                var root = FindRepoRoot();
                var outPath = ParseArg(args, "--out")
                    ?? Path.Combine(root, "docs", "CodeWiki", "11-script-api.md");
                bool init = Array.IndexOf(args, "--init") >= 0;

                // 1) 程序集（ProjectReference 已载入默认 ALC）
                var scriptAsm = typeof(ScriptType).Assembly;    // StoneEngine.Script.dll
                var coreAsm = typeof(IScriptSystem).Assembly;    // StoneEngine.Core.dll

                // 2) XML 文档索引：member name → 中文说明
                var xml = new XmlDocIndex(FindXmlDocs(scriptAsm, coreAsm));

                // 3) 章节 → 显式类型清单（杜绝内部实现类型混入）
                var chapters = BuildChapters();

                // 4) 生成各章成员表
                foreach (var ch in chapters)
                {
                    ch.Markdown = ch.IsBottomZone
                        ? BuildBottomZoneTable(ch.Types)
                        : ch.IsEnum
                            ? BuildEnumTable(ch.Types, xml)
                            : BuildMemberTable(ch.Types, xml);
                }

                // 5) 按标记整段替换并写回（标记缺失则中止，不破坏手写内容）
                if (!File.Exists(outPath))
                {
                    if (!init)
                    {
                        Console.Error.WriteLine($"目标文档不存在：{outPath}");
                        Console.Error.WriteLine("加 --init 可自动生成带标记的骨架，或用 --out 指定已有文档。");
                        return 1;
                    }
                    Console.WriteLine($"--init：生成骨架 {outPath}");
                    File.WriteAllText(outPath, BuildSkeleton(chapters), new UTF8Encoding(false));
                }

                var replaced = RewriteMarkers(outPath, chapters);
                if (_failures > 0)
                {
                    Console.Error.WriteLine($"生成完成但存在 {_failures} 处问题，见上方。");
                    return 1;
                }
                Console.WriteLine($"已刷新 {outPath}（{replaced} 个 <generated> 段）。");
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"生成失败：{ex.Message}");
                return 1;
            }
        }

        // ===== 章节定义 =====

        private static List<Chapter> BuildChapters()
        {
            return new List<Chapter>
            {
                new Chapter("DirectApi", "① 引擎直连 API 速查（推荐写法）", false,
                    typeof(StoneEngine.Nodes.Node), typeof(StoneEngine.Scene),
                    typeof(StoneEngine.Components.UpdateableComponent),
                    typeof(StoneEngine.Core.IUpdatableSettings),
                    typeof(StoneEngine.Core.IFixedUpdateableSettings)),
                // ★ Types 故意留空：底部禁区表改为**扫描全部已加载引擎程序集**。
                //   手列类型清单天然会漏（实测漏掉 StoneEngine.Script 里的 ScriptManager.FixedUpdate）——
                //   而"文档与实现不漂移"正是本章存在的唯一理由。
                new Chapter("BottomZone", "⚠ 底层入口（[EngineBottom] 文档标注 —— 2026-12-01 起不再拦截）", false, true),
                new Chapter("ScriptEnvironment", "② ScriptEnvironment（脚本环境门面）", false, typeof(ScriptEnvironment)),
                new Chapter("Script", "③ Script 基类", false, typeof(ScriptType)),
                new Chapter("ScriptBehaviour", "③ ScriptBehaviour（节点绑定脚本）", false, typeof(ScriptBehaviour)),
                // ★ 2026-12-01：ScriptInput / ScriptAudio / ScriptTime / ScriptScene / ScriptGame /
                //   ScriptKey / ScriptMouse 门面已随「包装层删除」一并移除（脚本改用引擎真实类型），
                //   对应章节从生成器移除 —— 否则本工具编译失败，文档再也无法刷新。
                new Chapter("ScriptLog", "⑪ ScriptLog（日志门面）", false, typeof(ScriptLog)),
                new Chapter("Events", "⑬ 脚本事件（ScriptEventDispatcher + IEvent）", false,
                    typeof(ScriptEventDispatcher), typeof(IEvent)),
                new Chapter("Host", "⑮ 宿主侧 API（引擎 C# 代码调用脚本用）", false,
                    typeof(Scripts), typeof(ScriptOptions), typeof(ScriptManagerInitializer),
                    typeof(IScriptSystem), typeof(IScriptSystemInitializer),
                    typeof(ScriptCompileError), typeof(ScriptReloadResult)),
            };
        }

        // ===== 成员表生成 =====

        private static string BuildMemberTable(IReadOnlyList<Type> types, XmlDocIndex xml)
        {
            var sb = new StringBuilder();
            sb.AppendLine("| 成员 | 签名 | 说明 |");
            sb.AppendLine("|------|------|------|");

            var members = new List<(string Member, string Signature, string Doc)>();
            foreach (var type in types)
            {
                // 属性
                foreach (var p in type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static)
                             .Where(p => p.GetMethod != null && p.GetMethod.IsPublic)
                             .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase))
                {
                    var setter = p.SetMethod != null && p.SetMethod.IsPublic ? " set;" : string.Empty;
                    members.Add((p.Name,
                        $"public {(p.GetMethod!.IsStatic ? "static " : "")}{Fmt(p.PropertyType)} {p.Name} {{ get;{setter} }}",
                        xml.Doc($"P:{p.DeclaringType!.FullName}.{p.Name}")));
                }

                // 方法（跳过属性访问器与 object 基类成员）
                foreach (var m in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static)
                             .Where(m => m.DeclaringType != typeof(object))
                             .Where(m => !m.IsSpecialName)
                             .OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase))
                {
                    members.Add((m.Name, FmtMethod(m), xml.Doc($"M:{XmlKey(m)}")));
                }

                // 事件
                foreach (var e in type.GetEvents(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static)
                             .OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase))
                {
                    members.Add((e.Name,
                        $"public {(e.AddMethod?.IsStatic == true ? "static " : "")}event {Fmt(e.EventHandlerType!)} {e.Name}",
                        xml.Doc($"E:{e.DeclaringType!.FullName}.{e.Name}")));
                }

                // 字段
                foreach (var f in type.GetFields(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static)
                             .OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
                {
                    members.Add((f.Name,
                        $"public {(f.IsStatic ? "static " : "")}{(f.IsInitOnly ? "readonly " : "")}{Fmt(f.FieldType)} {f.Name}",
                        xml.Doc($"F:{f.DeclaringType!.FullName}.{f.Name}")));
                }
            }

            foreach (var (member, signature, doc) in members)
            {
                sb.AppendLine($"| `{Escape(member)}` | `{Escape(signature)}` | {doc} |");
            }
            return sb.ToString();
        }

        private static string BuildEnumTable(IReadOnlyList<Type> types, XmlDocIndex xml)
        {
            var sb = new StringBuilder();
            foreach (var type in types)
            {
                sb.AppendLine($"**{type.Name}**（{type.Namespace}）");
                sb.AppendLine();
                sb.AppendLine("| 成员 | 值 | 说明 |");
                sb.AppendLine("|------|-----|------|");
                foreach (var name in Enum.GetNames(type))
                {
                    var value = Convert.ToInt64(Enum.Parse(type, name));
                    sb.AppendLine($"| `{name}` | {value} | {xml.Doc($"F:{type.FullName}.{name}")} |");
                }
                sb.AppendLine();
            }
            return sb.ToString();
        }

        // ===== 签名格式化 =====

        private static string FmtMethod(MethodInfo m)
        {
            var sb = new StringBuilder("public ");
            if (m.IsStatic) sb.Append("static ");
            if (m.IsAbstract) sb.Append("abstract ");
            if (m.IsVirtual && !m.IsAbstract && m.DeclaringType != typeof(object)) sb.Append("virtual ");
            sb.Append(Fmt(m.ReturnType)).Append(' ').Append(m.Name);

            if (m.IsGenericMethod)
            {
                sb.Append('<').Append(string.Join(", ", m.GetGenericArguments().Select(a => a.Name))).Append('>');
            }

            sb.Append('(');
            sb.Append(string.Join(", ", m.GetParameters().Select(FmtParameter)));
            sb.Append(')');

            if (m.IsGenericMethod)
            {
                foreach (var constraint in m.GetGenericArguments().Select(FormatConstraints)
                             .Where(c => !string.IsNullOrEmpty(c)))
                {
                    sb.Append(' ').Append(constraint);
                }
            }
            return sb.ToString();
        }

        private static string FmtParameter(ParameterInfo p)
        {
            var sb = new StringBuilder(Fmt(p.ParameterType));
            sb.Append(' ').Append(p.Name);
            if (p.HasDefaultValue)
            {
                sb.Append(" = ").Append(FmtDefault(p.DefaultValue));
            }
            return sb.ToString();
        }

        private static string FormatConstraints(Type genericArg)
        {
            var constraints = new List<string>();
            var attrs = genericArg.GenericParameterAttributes;
            if ((attrs & GenericParameterAttributes.ReferenceTypeConstraint) != 0) constraints.Add("class");
            if ((attrs & GenericParameterAttributes.NotNullableValueTypeConstraint) != 0) constraints.Add("struct");
            foreach (var c in genericArg.GetGenericParameterConstraints())
            {
                if (c != typeof(ValueType)) constraints.Add(Fmt(c));
            }
            if ((attrs & GenericParameterAttributes.DefaultConstructorConstraint) != 0) constraints.Add("new()");
            return constraints.Count == 0 ? string.Empty : $"where {genericArg.Name} : {string.Join(", ", constraints)}";
        }

        private static string FmtDefault(object? value)
        {
            return value switch
            {
                null => "null",
                string s => $"\"{s}\"",
                bool b => b ? "true" : "false",
                float f => f + "f",
                double d => d + "d",
                _ => Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? "null"
            };
        }

        private static string Fmt(Type type)
        {
            if (type.IsByRef) return Fmt(type.GetElementType()!);
            if (type.IsArray)
            {
                return Fmt(type.GetElementType()!) + "[]";
            }
            if (type.IsGenericType)
            {
                var def = type.GetGenericTypeDefinition();
                if (def == typeof(Nullable<>))
                {
                    return Fmt(type.GetGenericArguments()[0]) + "?";
                }
                var name = type.Name;
                var tick = name.IndexOf('`');
                var baseName = tick > 0 ? name[..tick] : name;
                var args = string.Join(", ", type.GetGenericArguments().Select(Fmt));
                return $"{baseName}<{args}>";
            }
            var full = type.FullName ?? type.Name;
            return full switch
            {
                "System.String" => "string",
                "System.Int32" => "int",
                "System.Boolean" => "bool",
                "System.Single" => "float",
                "System.Double" => "double",
                "System.Object" => "object",
                "System.Void" => "void",
                "System.Int64" => "long",
                "System.Byte" => "byte",
                "System.Collections.IEnumerable" => "IEnumerable",
                _ => Shorten(full)
            };
        }

        /// <summary>去掉已知命名空间前缀，保留短名（脚本侧 using StoneEngine.Script.API 后直接可用）。</summary>
        private static string Shorten(string fullName)
        {
            foreach (var ns in new[]
                     {
                         "StoneEngine.Script.API.", "StoneEngine.Script.", "StoneEngine.Core.",
                         "Microsoft.Xna.Framework.", "System.Collections.Generic."
                     })
            {
                if (fullName.StartsWith(ns, SC.Ordinal))
                {
                    return fullName[ns.Length..];
                }
            }
            if (fullName.StartsWith("System.", SC.Ordinal))
            {
                return fullName["System.".Length..];
            }
            return fullName;
        }

        // ===== XML 文档索引 =====

        private static List<string> FindXmlDocs(Assembly scriptAsm, Assembly coreAsm)
        {
            var found = new List<string>();
            void Try(string path)
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path) && !found.Contains(path))
                {
                    found.Add(path);
                }
            }
            // 候选：程序集同目录（生成器输出 / 引擎输出）、仓库 src 输出
            Try(Path.Combine(Path.GetDirectoryName(scriptAsm.Location) ?? ".", "StoneEngine.Script.xml"));
            Try(Path.Combine(Path.GetDirectoryName(scriptAsm.Location) ?? ".", "StoneEngine.Core.xml"));
            Try(Path.Combine(Path.GetDirectoryName(coreAsm.Location) ?? ".", "StoneEngine.Core.xml"));
            return found;
        }

        private sealed class XmlDocIndex
        {
            private readonly Dictionary<string, string> _docs = new Dictionary<string, string>(StringComparer.Ordinal);

            public XmlDocIndex(IEnumerable<string> xmlPaths)
            {
                foreach (var path in xmlPaths)
                {
                    try
                    {
                        var doc = new XmlDocument();
                        doc.Load(path);
                        foreach (XmlElement member in doc.SelectNodes("/doc/members/member")!)
                        {
                            var name = member.GetAttribute("name");
                            var summaryNode = member.SelectSingleNode("summary");
                            var summary = summaryNode == null
                                ? string.Empty
                                : ExtractSummary((XmlElement)summaryNode);
                            if (summary.Length > 0 && !_docs.ContainsKey(name))
                            {
                                _docs[name] = summary;
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Console.Error.WriteLine($"读取 XML 文档失败：{path}（{ex.Message}）");
                    }
                }
            }

            public string Doc(string memberKey)
            {
                return _docs.TryGetValue(memberKey, out var d) ? d : string.Empty;
            }

            /// <summary>提取 summary 文本：<see cref/> 等引用标签取短名，折叠换行与多余空白。</summary>
            private static string ExtractSummary(XmlElement summary)
            {
                var sb = new StringBuilder();
                foreach (XmlNode node in summary.ChildNodes)
                {
                    switch (node.NodeType)
                    {
                        case XmlNodeType.Text:
                        case XmlNodeType.EntityReference:
                        case XmlNodeType.CDATA:
                            sb.Append(node.InnerText);
                            break;
                        case XmlNodeType.Element:
                            var tag = node.LocalName;
                            if (tag is "see" or "seealso" or "paramref" or "typeparamref")
                            {
                                var refValue = node.Attributes?["cref"]?.Value
                                               ?? node.Attributes?["name"]?.Value
                                               ?? string.Empty;
                                var shortName = refValue.Split('.').LastOrDefault() ?? refValue;
                                sb.Append(shortName);
                            }
                            else
                            {
                                sb.Append(node.InnerText); // c / code / para 等
                            }
                            break;
                    }
                }
                var text = System.Net.WebUtility.HtmlDecode(sb.ToString())
                    .Replace("\r", " ")
                    .Replace("\n", " ")
                    .Trim();
                while (text.Contains("  ")) text = text.Replace("  ", " ");
                return text;
            }
        }

        // ===== 标记整段替换 =====

        private static int RewriteMarkers(string outPath, List<Chapter> chapters)
        {
            if (!File.Exists(outPath))
            {
                Console.Error.WriteLine($"目标文档不存在：{outPath}（用 --init 自动生成骨架）");
                _failures++;
                return 0;
            }
            var text = File.ReadAllText(outPath);
            var replaced = 0;
            foreach (var ch in chapters)
            {
                var begin = $"<!-- generated:begin:{ch.Key} -->";
                var end = $"<!-- generated:end:{ch.Key} -->";
                var idxBegin = text.IndexOf(begin, SC.Ordinal);
                var idxEnd = text.IndexOf(end, SC.Ordinal);
                if (idxBegin < 0 || idxEnd < 0 || idxEnd < idxBegin)
                {
                    Console.Error.WriteLine($"文档缺少标记 {ch.Key}（begin={(idxBegin >= 0)}, end={(idxEnd >= 0)}），已中止不写回。");
                    _failures++;
                    return replaced;
                }
                var contentStart = idxBegin + begin.Length;
                var head = text[..contentStart];
                var tail = text[idxEnd..];
                var middle = "\n" + ch.Markdown.TrimEnd() + "\n";
                text = head + middle + tail;
                replaced++;
            }
            File.WriteAllText(outPath, text, new UTF8Encoding(false));
            return replaced;
        }

        /// <summary>
        /// 生成带 <c>generated:begin/end</c> 标记的骨架文档（供 <c>--init</c> 使用）。
        /// <para>★ 手写说明部分保留，只为每章插入空标记段，后续由本工具填充。</para>
        /// </summary>
        private static string BuildSkeleton(List<Chapter> chapters)
        {
            var sb = new StringBuilder();
            sb.AppendLine("# 脚本 API 参考");
            sb.AppendLine();
            sb.AppendLine("> 本文件由 `tools/ScriptApiDocGen` 生成/维护。带 `<!-- generated:* -->` 标记的段落");
            sb.AppendLine("> 每次运行都会被整段替换，**不要在标记内手写内容**。");
            sb.AppendLine();
            sb.AppendLine("> 生成命令：`dotnet run --project tools/ScriptApiDocGen -- --init`");
            sb.AppendLine();
            sb.AppendLine();
            sb.AppendLine("## 概述");
            sb.AppendLine();
            sb.AppendLine("脚本已升级为**引擎全量直连**：可直接 `using` 全部引擎程序集并使用真实类型");
            sb.AppendLine("（`Node` / `Scene` / `Component` / `Transform` / `RigidBody2D` …）。");
            sb.AppendLine("旧的简称 `SE` 门面已移除；全局脚本环境通过 `ScriptEnvironment` 访问。");
            sb.AppendLine();
            sb.AppendLine("**唯一禁止**的是底层调用级成员（渲染循环接管 / 更新驱动入口 / 组件表内核），");
            sb.AppendLine("编译期报 `SE1006`；运行期另有 `[SE-BOUNDARY]` 观测日志（不阻断）。");
            sb.AppendLine();
            sb.AppendLine();
            foreach (var ch in chapters)
            {
                sb.AppendLine($"## {ch.Title}");
                sb.AppendLine();
                sb.AppendLine($"<!-- generated:begin:{ch.Key} -->");
                sb.AppendLine();
                sb.AppendLine($"<!-- generated:end:{ch.Key} -->");
                sb.AppendLine();
            }
            return sb.ToString();
        }

        /// <summary>
        /// 生成「底层禁区」表：<b>遍历真实反射出的 <c>[EngineBottom]</c> 标注</b>，
        /// 含类型级标注（整类封禁）与成员级标注，并带上 <c>Reason</c>（脚本作者看到的替代建议）。
        /// <para>★ 这样生成 ⇒ 文档永远与实现同步，不会出现「文档说禁了但代码已放开」的漂移。</para>
        /// </summary>
        private static string BuildBottomZoneTable(IReadOnlyList<Type> types)
        {
            var rows = new List<(string Symbol, string Category, string Reason)>();

            // ★ 扫全部已加载的 StoneEngine.* 程序集（手列清单会漏，见章节定义的注释）
            var scan = types.ToList();
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                string? name = asm.GetName().Name;
                if (string.IsNullOrEmpty(name) || !name!.StartsWith("StoneEngine", StringComparison.Ordinal)) continue;
                Type[] ts;
                try { ts = asm.GetTypes(); } catch { continue; }
                foreach (var t in ts)
                {
                    // private 内部类型也会被标（如 internal sealed ScriptBehaviourBridge）⇒ 不过滤可见性
                    scan.Add(t);
                }
            }

            foreach (var t in scan.Distinct())
            {
                var typeAttr = t.GetCustomAttribute<EngineBottomAttribute>();
                if (typeAttr != null)
                {
                    rows.Add(($"**{t.Name}**（类型级：全部成员）", typeAttr.Category.ToString(), typeAttr.Reason));
                }

                const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic
                                          | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
                foreach (var m in t.GetMembers(flags))
                {
                    var attr = m.GetCustomAttribute<EngineBottomAttribute>();
                    if (attr == null) continue;
                    string name = m switch
                    {
                        MethodInfo mi => $"{t.Name}.{mi.Name}({string.Join(", ", mi.GetParameters().Select(p => Fmt(p.ParameterType)))})",
                        PropertyInfo pi => $"{t.Name}.{pi.Name}",
                        EventInfo ei => $"{t.Name}.{ei.Name}",
                        FieldInfo fi => $"{t.Name}.{fi.Name}",
                        _ => $"{t.Name}.{m.Name}",
                    };
                    rows.Add((name, attr.Category.ToString(), attr.Reason));
                }
            }

            var sb = new StringBuilder();
            if (rows.Count == 0)
            {
                sb.AppendLine("_（本次扫描的类型上未发现 `[EngineBottom]` 标注）_");
                return sb.ToString();
            }

            sb.AppendLine("| 底层成员 | 类别 | 说明 / 外部替代方案 |");
            sb.AppendLine("|---|---|---|");
            foreach (var (symbol, cat, reason) in rows.Distinct().OrderBy(r => r.Category, StringComparer.Ordinal)
                                                       .ThenBy(r => r.Symbol, StringComparer.Ordinal))
                sb.AppendLine($"| `{symbol}` | {cat} | {reason} |");
            sb.AppendLine();
            sb.AppendLine("> **2026-12-01 架构调整**：编译期扫描器（`DangerousApiScanner`）与代码黑名单已删除，");
            sb.AppendLine("> 上表<b>不再产生任何编译期拦截</b>，`[EngineBottom]` 仅作为「这是引擎内部驱动入口」的文档标注。");
            sb.AppendLine("> 真正的访问限制改由 C# 可见性承担：内部驱动接口 `IUpdatableDriver`/`IFixedUpdateDriver` 为 `internal`");
            sb.AppendLine("> （脚本编译期看不到），外部请实现 `IUpdatable`/`IFixedUpdatable`；");
            sb.AppendLine("> 集合属性 `Scene.Nodes`/`Node.Children`/`Node.Components` 为 `internal`，外部通过公共快照/语义方法访问（如 `Scene.GetNodes()`/`FindNode()`/`CreateNode()`，`Node.GetChildren()`/`GetComponents()`/`AddComponent`/`RemoveComponent`）。");
            sb.AppendLine("> 运行期 `ScriptBoundaryGuard` 仍会记录「脚本主动回调到底层入口」的诊断日志，但<b>不阻断</b>。");
            return sb.ToString();
        }

        // ===== 工具 =====

        private static string? ParseArg(string[] args, string key)
        {
            var idx = Array.FindIndex(args, a => a == key);
            return idx >= 0 && idx + 1 < args.Length ? args[idx + 1] : null;
        }

        private static string FindRepoRoot()
        {
            var env = Environment.GetEnvironmentVariable("STONE_ENGINE_ROOT");
            if (!string.IsNullOrEmpty(env) && Directory.Exists(env)) return env;
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "src", "Engine", "StoneEngine.sln")))
                {
                    return dir.FullName;
                }
                dir = dir.Parent;
            }
            throw new InvalidOperationException("未找到引擎仓库根（无 STONE_ENGINE_ROOT 且未向上找到 src/Engine/StoneEngine.sln）。");
        }

        private static string XmlKey(MethodInfo m)
        {
            // M:命名空间.类型.方法名(参数类型列表)；无参数方法按 C# 文档 ID 规则省略括号
            var declaring = m.DeclaringType!.FullName!;
            var name = m.Name;
            if (m.IsGenericMethod)
            {
                name += "``" + m.GetGenericArguments().Length;
            }
            var ps = m.GetParameters();
            if (ps.Length == 0)
            {
                return $"{declaring}.{name}";
            }
            var sb = new StringBuilder($"{declaring}.{name}(");
            sb.Append(string.Join(",", ps.Select(p => XmlTypeKey(p.ParameterType))));
            sb.Append(')');
            return sb.ToString();
        }

        private static string XmlTypeKey(Type type)
        {
            if (type.IsGenericType)
            {
                var def = type.GetGenericTypeDefinition();
                if (def == typeof(Nullable<>))
                {
                    return "System.Nullable{" + XmlTypeKey(type.GetGenericArguments()[0]) + "}";
                }
                var name = type.Name;
                var tick = name.IndexOf('`');
                var baseName = tick > 0 ? name[..tick] : name;
                return $"{(type.Namespace ?? "").TrimStart('.')}.{baseName}{{{string.Join(",", type.GetGenericArguments().Select(XmlTypeKey))}}}";
            }
            if (type.IsArray)
            {
                return XmlTypeKey(type.GetElementType()!) + "[]";
            }
            return type.FullName ?? type.Name;
        }

        private static string Escape(string s) => s.Replace("|", "\\|");

        private sealed class Chapter
        {
            public string Key { get; }
            public string Title { get; }
            public bool IsEnum { get; }
            public IReadOnlyList<Type> Types { get; }
            public string Markdown { get; set; } = string.Empty;

            /// <summary>
            /// 是否为「底层禁区」章 —— 由<b>真实反射 [EngineBottom] 特性</b>生成，
            /// 因此<b>永远与实现同步，不会漂移</b>（这是本工具存在的核心理由）。
            /// </summary>
            public bool IsBottomZone { get; }

            public Chapter(string key, string title, bool isEnum, params Type[] types)
                : this(key, title, isEnum, false, types) { }

            public Chapter(string key, string title, bool isEnum, bool isBottomZone, params Type[] types)
            {
                Key = key;
                Title = title;
                IsEnum = isEnum;
                IsBottomZone = isBottomZone;
                Types = types;
            }
        }
    }
}
