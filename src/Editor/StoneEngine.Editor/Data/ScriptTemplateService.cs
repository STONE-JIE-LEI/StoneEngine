using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using StoneEngine.Editor.Data;
using ScriptCreationKind = StoneEngine.Editor.EditorApp.ScriptCreationKind;

namespace StoneEngine.Editor
{
    /// <summary>
    /// 新建脚本的模板服务（内置模板 + 工程级自定义模板）。
    /// <para>
    /// 模板占位符：<c>{{ClassName}}</c>（必填）、<c>{{Namespace}}</c>（默认 <c>&lt;Project&gt;.Scripts</c>）、
    /// <c>{{ProjectName}}</c>（原始工程名，可用于注释）。允许花括号内带空格（如 <c>{{ ClassName }}</c>）。
    /// 模板在保存前经 <see cref="Validate"/> 校验；运行时若工程里的自定义模板非法，会 warning 并回退内置模板。
    /// </para>
    /// <para>
    /// 内置模板的生命周期方法使用 <c>protected override</c>：<see cref="StoneEngine.Script.Script"/> 的
    /// <c>OnCreate/OnUpdate/OnSceneActivated/OnDestroy</c> 声明为 <c>protected internal virtual</c>，
    /// 在其它程序集里重写必须写 <c>protected override</c>（写 <c>public override</c> 会触发 CS0507）。
    /// </para>
    /// </summary>
    public static class ScriptTemplateService
    {
        /// <summary>类名占位符（必填）。</summary>
        public const string ClassNameToken = "{{ClassName}}";
        /// <summary>命名空间占位符（默认 <c>&lt;Project&gt;.Scripts</c>）。</summary>
        public const string NamespaceToken = "{{Namespace}}";
        /// <summary>原始工程名占位符。</summary>
        public const string ProjectNameToken = "{{ProjectName}}";

        /// <summary>合法占位符名（大小写敏感，匹配时允许首尾空白）。</summary>
        public static readonly IReadOnlyList<string> AllowedTokens = new[] { "ClassName", "Namespace", "ProjectName" };

        private static readonly Regex TokenRegex = new(@"\{\{\s*([A-Za-z_][A-Za-z0-9_]*)\s*\}\}", RegexOptions.Compiled);

        /// <summary>行为脚本内置模板（占位符形式；生命周期方法 = <c>protected override</c>）。</summary>
        public const string BuiltinBehaviourTemplate =
            "using StoneEngine.Script;\n" +
            "using StoneEngine.Script.API;\n" +
            "using System;\n\n" +
            "namespace {{Namespace}};\n\n" +
            "/// <summary>行为脚本（挂载到节点的游戏逻辑）。保存后自动热重载。</summary>\n" +
            "public sealed class {{ClassName}} : ScriptBehaviour\n" +
            "{\n" +
            "    [ScriptField] public float Speed = 1f;\n\n" +
            "    /// <summary>首次创建（挂载成功、上下文注入后）调用。</summary>\n" +
            "    protected override void OnCreate()\n" +
            "    {\n" +
            "    }\n\n" +
            "    /// <summary>每帧更新（<paramref name=\"deltaTime\"/> 为帧间隔秒数）。</summary>\n" +
            "    protected override void OnUpdate(float deltaTime)\n" +
            "    {\n" +
            "    }\n\n" +
            "    /// <summary>销毁（热重载前 / 行为桥移除 / 引擎退出）时调用。</summary>\n" +
            "    protected override void OnDestroy()\n" +
            "    {\n" +
            "    }\n" +
            "}\n";

        /// <summary>全局脚本内置模板（占位符形式；生命周期方法 = <c>protected override</c>）。</summary>
        public const string BuiltinGlobalTemplate =
            "using StoneEngine.Core;\n" +
            "using StoneEngine.Script.API;\n" +
            "using System;\n\n" +
            "namespace {{Namespace}};\n\n" +
            "/// <summary>全局脚本（由 ScriptHost 自动实例化并驱动，不需要挂载到节点）。保存后自动热重载。</summary>\n" +
            "public sealed class {{ClassName}} : Script\n" +
            "{\n" +
            "    /// <summary>首次创建（上下文注入后）调用。</summary>\n" +
            "    protected override void OnCreate()\n" +
            "    {\n" +
            "    }\n\n" +
            "    /// <summary>每帧更新（<paramref name=\"deltaTime\"/> 为帧间隔秒数）。</summary>\n" +
            "    protected override void OnUpdate(float deltaTime)\n" +
            "    {\n" +
            "    }\n\n" +
            "    /// <summary>活动场景切换时调用。</summary>\n" +
            "    protected override void OnSceneActivated()\n" +
            "    {\n" +
            "    }\n\n" +
            "    /// <summary>销毁（热重载前 / 引擎退出）时调用。</summary>\n" +
            "    protected override void OnDestroy()\n" +
            "    {\n" +
            "    }\n\n" +
            "    /// <summary>可被 GUI 控件事件 / 动画事件 / Timer 订阅的回调示例（在编辑器事件下拉里可见）。</summary>\n" +
            "    [EventCallback(Label = \"示例回调\", Description = \"全局脚本无需挂载节点即可被事件调用\")]\n" +
            "    public void OnUiEvent()\n" +
            "    {\n" +
            "        // 静态全局对象：ScriptGlobals.CurrentGame / ScriptGlobals.ActiveScene\n" +
            "        // 本实例上下文：GameHost / CurrentScene（激活期快照）\n" +
            "        DebugLog.Log(LogLevel.Info, \"全局脚本回调已执行\");\n" +
            "    }\n" +
            "}\n";

        /// <summary>取内置模板（占位符形式）。</summary>
        public static string DefaultTemplate(ScriptCreationKind kind)
            => kind == ScriptCreationKind.Global ? BuiltinGlobalTemplate : BuiltinBehaviourTemplate;

        /// <summary>默认命名空间：<c>&lt;Sanitize(ProjectName)&gt;.Scripts</c>（与旧模板一致）。</summary>
        public static string DefaultNamespace(string? projectName)
        {
            string safe = SanitizeIdentifier(projectName ?? string.Empty);
            return safe + ".Scripts";
        }

        /// <summary>把工程名/类名清理为合法 C# 标识符（规则与旧模板一致）。</summary>
        public static string SanitizeIdentifier(string? name)
        {
            if (string.IsNullOrEmpty(name)) return "Project";
            var sb = new StringBuilder();
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                char value = i != 0
                    ? (char.IsLetterOrDigit(c) || c == '_' ? c : '_')
                    : (char.IsLetter(c) ? c : '_');
                sb.Append(value);
            }
            return sb.Length == 0 ? "Project" : sb.ToString();
        }

        /// <summary>用工程名/类名替换模板占位符；未知占位符保持原样（保存前应经 <see cref="Validate"/>）。</summary>
        public static string Render(string template, string? projectName, string className)
        {
            if (string.IsNullOrEmpty(template)) template = string.Empty;
            string ns = DefaultNamespace(projectName);
            string rawProject = projectName ?? string.Empty;
            return TokenRegex.Replace(template, m =>
            {
                string token = m.Groups[1].Value;
                return token switch
                {
                    "ClassName" => className ?? string.Empty,
                    "Namespace" => ns,
                    "ProjectName" => rawProject,
                    _ => m.Value,
                };
            });
        }

        /// <summary>校验自定义模板：非空、必须包含 <c>{{ClassName}}</c>、不得含未知占位符。</summary>
        public static bool Validate(string? template, out string error)
        {
            error = string.Empty;
            if (string.IsNullOrWhiteSpace(template))
            {
                error = "模板不能为空";
                return false;
            }
            bool hasClass = false;
            var unknown = new List<string>();
            foreach (Match m in TokenRegex.Matches(template!))
            {
                string token = m.Groups[1].Value;
                if (string.Equals(token, "ClassName", StringComparison.Ordinal)) hasClass = true;
                else if (!string.Equals(token, "Namespace", StringComparison.Ordinal)
                         && !string.Equals(token, "ProjectName", StringComparison.Ordinal))
                {
                    if (!unknown.Contains(token)) unknown.Add(token);
                }
            }
            if (unknown.Count > 0)
            {
                error = "包含未知占位符：" + string.Join("、", unknown)
                        + "（仅支持 {{ClassName}} / {{Namespace}} / {{ProjectName}}）";
                return false;
            }
            if (!hasClass)
            {
                error = "模板必须包含 {{ClassName}} 占位符（用于替换为新建脚本的类名，避免多个脚本类名冲突）";
                return false;
            }
            return true;
        }

        /// <summary>读取某类型的自定义模板（未保存/为空返回 null）。</summary>
        public static string? GetCustomTemplate(EditorProject? project, ScriptCreationKind kind)
        {
            if (project == null) return null;
            string? code = kind == ScriptCreationKind.Global
                ? project.CustomScriptTemplateGlobal
                : project.CustomScriptTemplateBehaviour;
            return string.IsNullOrWhiteSpace(code) ? null : code;
        }

        /// <summary>该类型是否启用且拥有合法自定义模板。</summary>
        public static bool IsCustomReady(EditorProject? project, ScriptCreationKind kind)
        {
            if (project == null) return false;
            bool enabled = kind == ScriptCreationKind.Global
                ? project.UseCustomScriptTemplateGlobal
                : project.UseCustomScriptTemplateBehaviour;
            string? code = GetCustomTemplate(project, kind);
            return enabled && code != null && Validate(code, out _);
        }

        /// <summary>该类型是否勾选了「使用自定义模板」（即使模板尚不可用）。</summary>
        public static bool IsCustomEnabled(EditorProject? project, ScriptCreationKind kind)
            => project != null && (kind == ScriptCreationKind.Global
                ? project.UseCustomScriptTemplateGlobal
                : project.UseCustomScriptTemplateBehaviour);

        /// <summary>设置/清除自定义模板并保存到工程对象（不写盘）。</summary>
        public static void SetCustomTemplate(EditorProject project, ScriptCreationKind kind, string? code, bool enabled)
        {
            if (project == null) return;
            code ??= string.Empty;
            if (kind == ScriptCreationKind.Global)
            {
                project.CustomScriptTemplateGlobal = code;
                project.UseCustomScriptTemplateGlobal = enabled;
            }
            else
            {
                project.CustomScriptTemplateBehaviour = code;
                project.UseCustomScriptTemplateBehaviour = enabled;
            }
        }

        /// <summary>设置「使用自定义模板」开关（不写盘）。</summary>
        public static void SetCustomEnabled(EditorProject project, ScriptCreationKind kind, bool enabled)
        {
            if (project == null) return;
            if (kind == ScriptCreationKind.Global) project.UseCustomScriptTemplateGlobal = enabled;
            else project.UseCustomScriptTemplateBehaviour = enabled;
        }

        /// <summary>
        /// 解析本次创建实际使用的模板：启用且合法 ⇒ 自定义；否则内置。
        /// <paramref name="customUsed"/> 表示是否用了自定义；<paramref name="warning"/> 给出回退原因。
        /// </summary>
        public static string ResolveTemplate(EditorProject? project, ScriptCreationKind kind,
            out bool customUsed, out string? warning)
        {
            customUsed = false;
            warning = null;
            string? custom = GetCustomTemplate(project, kind);
            if (custom == null) return DefaultTemplate(kind);
            bool enabled = IsCustomEnabled(project, kind);
            if (!enabled) return DefaultTemplate(kind);
            if (!Validate(custom, out string err))
            {
                warning = $"自定义{(kind == ScriptCreationKind.Global ? "全局" : "行为")}脚本模板无效（{err}），已回退内置模板";
                return DefaultTemplate(kind);
            }
            customUsed = true;
            return custom;
        }

        /// <summary>生成最终脚本源码（解析模板 + 占位符替换）。</summary>
        public static string BuildScriptSource(EditorProject? project, string className, ScriptCreationKind kind,
            out bool customUsed, out string? warning)
        {
            string template = ResolveTemplate(project, kind, out customUsed, out warning);
            return Render(template, project?.Name, className);
        }
    }
}
