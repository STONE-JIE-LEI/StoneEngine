using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using StoneEngine.Core;
using StoneEngine.Nodes;

namespace StoneEngine.GUI
{
    /// <summary>
    /// GUI 数据绑定的运行时（**单向**：组件 <c>[SceneProperty]</c> → 控件）。
    /// <para>
    /// 设计要点：
    /// <list type="bullet">
    /// <item>组件属性**不发变更通知** ⇒ 每帧轮询；每个绑定缓存「上次写入的字符串」，相同则零写入
    ///   （这条同时保护 <c>TextBox.Text</c>：它的 setter 每次赋值都会重置光标并触发 textChanged）。</item>
    /// <item>存**活的 <see cref="GuiNodeData"/> 引用**并每帧比对绑定表 ⇒ 编辑器改绑定即时生效、无需重建控件树。</item>
    /// <item>写入整体包在 <see cref="GuiControlEvents"/> 的抑制区内 ⇒ 绑定写入**不会**触发脚本事件。</item>
    /// <item>任何单条绑定的异常都被吞掉并限频记录，绝不打断 <c>Desktop.Update/Draw</c>。</item>
    /// </list>
    /// </para>
    /// </summary>
    public static class GuiBindings
    {
        /// <summary>逃生开关：false 时所有绑定停止写入（自检/排障用）。</summary>
        public static bool Enabled { get; set; } = true;

        /// <summary>每个绑定最多打几条失败日志（限频，防每帧刷屏）。</summary>
        private const int MaxErrorLogsPerBinding = 3;

        private sealed class TargetBinding
        {
            public string Target = string.Empty;
            public string PathText = string.Empty;
            public string? Format;
            public bool IsText;
            public GuiPropertyDef? Def;
            public GuiBindingPath? Path;
            public string? LastWritten;
            public string? LastError;
            public int ErrorLogs;
        }

        private sealed class NodeEntry
        {
            public GuiNodeData Data = null!;
            public Control Control = null!;
            public readonly List<TargetBinding> Targets = new();
        }

        private sealed class DesktopState
        {
            public readonly List<NodeEntry> Entries = new();
            public Func<Node?>? Owner;
            public GuiTextureResolver? Textures;
        }

        private static readonly ConditionalWeakTable<Desktop, DesktopState> States = new();

        /// <summary>已挂接的绑定目标总数（自检用）。</summary>
        public static int AttachedBindingCount(Desktop? desktop)
        {
            if (desktop == null || !States.TryGetValue(desktop, out DesktopState? state)) return 0;
            int total = 0;
            foreach (NodeEntry entry in state.Entries)
            {
                // 目标列表是「首次 tick 时编译」的：这里按需编译，查询结果才反映真实挂接数。
                EnsureCompiled(entry);
                total += entry.Targets.Count;
            }
            return total;
        }

        /// <summary>
        /// 构建/重建后挂接绑定（与 <see cref="GuiControlEvents.AttachAll"/> 并列调用）。
        /// <para>★ 只收「有 bindings 的节点」；桌面更换时先移除旧状态再挂。</para>
        /// </summary>
        public static void AttachAll(Desktop? desktop, IDictionary<GuiNodeData, Control>? map,
            Func<Node?>? owner, GuiTextureResolver? textures)
        {
            if (desktop == null) return;
            // 合并：保留已有条目的编译结果与「上次写入值」，只补新节点（这样在每次就地 Apply 后调用也幂等）。
            States.TryGetValue(desktop, out DesktopState? previous);
            var state = new DesktopState { Owner = owner, Textures = textures };
            if (map != null)
            {
                foreach (KeyValuePair<GuiNodeData, Control> pair in map)
                {
                    if (pair.Value == null || !HasBindings(pair.Key)) continue;
                    NodeEntry? reuse = null;
                    if (previous != null)
                    {
                        foreach (NodeEntry old in previous.Entries)
                        {
                            if (!ReferenceEquals(old.Data, pair.Key)) continue;
                            if (!ReferenceEquals(old.Control, pair.Value)) continue;
                            reuse = old;
                            break;
                        }
                    }
                    state.Entries.Add(reuse ?? new NodeEntry { Data = pair.Key, Control = pair.Value });
                }
            }
            States.Remove(desktop);
            if (state.Entries.Count > 0) States.Add(desktop, state);
        }

        /// <summary>解绑（桌面销毁 / 活预览 Clear 时调用；CWT 本身也会随桌面回收）。</summary>
        public static void DetachAll(Desktop? desktop)
        {
            if (desktop == null) return;
            States.Remove(desktop);
        }

        /// <summary>
        /// 每帧驱动（由 <see cref="Desktop.Update"/> 与 <see cref="Desktop.Draw"/> 各调一次，幂等）。
        /// </summary>
        public static void Tick(Desktop? desktop)
        {
            if (!Enabled || desktop == null) return;
            if (!States.TryGetValue(desktop, out DesktopState? state) || state.Entries.Count == 0) return;
            Node? owner = state.Owner?.Invoke();
            GuiControlEvents.BeginSuppress();
            try
            {
                foreach (NodeEntry entry in state.Entries)
                {
                    if (entry.Control == null) continue;
                    if (!ReferenceEquals(entry.Control.Desktop, desktop)) continue; // 已被移出桌面
                    EnsureCompiled(entry);
                    if (entry.Targets.Count == 0) continue;
                    foreach (TargetBinding target in entry.Targets)
                        ApplyOne(entry, target, owner, state.Textures);
                }
            }
            finally
            {
                GuiControlEvents.EndSuppress();
            }
        }

        /// <summary>
        /// 该节点是否把 <paramref name="target"/> 绑出去了（大小写不敏感）。
        /// <para>★ 资产写入路径用它决定"这个字段要不要让位给绑定"——
        /// 只读 <see cref="GuiNodeData.Bindings"/>，不依赖 desktop/运行时状态，保持纯静态。</para>
        /// </summary>
        public static bool IsTargetBound(GuiNodeData? data, string? target)
        {
            if (data?.Bindings == null || data.Bindings.Count == 0) return false;
            if (string.IsNullOrWhiteSpace(target)) return false;
            foreach (GuiBinding binding in data.Bindings)
            {
                if (binding == null) continue;
                if (string.Equals(binding.Target, target, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        /// <summary>该节点是否声明了任何绑定（编辑器/构建期快速判断）。</summary>
        public static bool HasBindings(GuiNodeData? data)
            => data?.Bindings != null && data.Bindings.Count > 0;

        // ------------------------------------------------------------------
        // 编译（绑定表变化时重编；路径/格式没变的条目沿用 LastWritten，避免重写一次）
        // ------------------------------------------------------------------
        private static void EnsureCompiled(NodeEntry entry)
        {
            List<GuiBinding>? bindings = entry.Data.Bindings;
            int count = bindings?.Count ?? 0;
            bool changed = count != entry.Targets.Count;
            if (!changed && bindings != null)
            {
                for (int i = 0; i < count; i++)
                {
                    GuiBinding binding = bindings[i];
                    TargetBinding compiled = entry.Targets[i];
                    if (binding == null
                        || !string.Equals(binding.Target, compiled.Target, StringComparison.OrdinalIgnoreCase)
                        || !string.Equals(binding.Path ?? string.Empty, compiled.PathText, StringComparison.Ordinal)
                        || !string.Equals(binding.Format ?? string.Empty, compiled.Format ?? string.Empty,
                            StringComparison.Ordinal))
                    {
                        changed = true;
                        break;
                    }
                }
            }
            if (!changed) return;

            List<TargetBinding> previous = new(entry.Targets);
            entry.Targets.Clear();
            if (bindings == null) return;
            foreach (GuiBinding binding in bindings)
            {
                if (binding == null) continue;
                var compiled = new TargetBinding
                {
                    Target = binding.Target ?? string.Empty,
                    PathText = binding.Path ?? string.Empty,
                    Format = binding.Format,
                };
                if (!GuiBindableTargets.TryFind(entry.Data.Type, compiled.Target,
                        out GuiPropertyDef? def, out bool isText))
                {
                    compiled.LastError = $"目标不可绑定：{compiled.Target}";
                }
                else
                {
                    compiled.Def = def;
                    compiled.IsText = isText;
                }
                if (!GuiBindingPath.TryParse(compiled.PathText, out GuiBindingPath? path, out string? pathError))
                {
                    compiled.LastError ??= pathError ?? "路径非法";
                }
                else
                {
                    compiled.Path = path;
                }
                // 同目标、同路径、同格式 ⇒ 沿用「上次写入值」（否则每次改别的绑定都会重写一遍）。
                foreach (TargetBinding old in previous)
                {
                    if (!string.Equals(old.Target, compiled.Target, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!string.Equals(old.PathText, compiled.PathText, StringComparison.Ordinal)) continue;
                    if (!string.Equals(old.Format ?? string.Empty, compiled.Format ?? string.Empty,
                            StringComparison.Ordinal)) continue;
                    compiled.LastWritten = old.LastWritten;
                    break;
                }
                entry.Targets.Add(compiled);
            }
        }

        // ------------------------------------------------------------------
        // 单条应用
        // ------------------------------------------------------------------
        private static void ApplyOne(NodeEntry entry, TargetBinding target, Node? owner,
            GuiTextureResolver? textures)
        {
            if (target.Def == null && !target.IsText)
            {
                Report(entry, target, target.LastError ?? "目标不可绑定");
                return;
            }
            if (target.Path == null)
            {
                Report(entry, target, target.LastError ?? "路径非法");
                return;
            }

            object? value;
            string? error;
            try
            {
                if (!GuiBindingSources.Current.TryResolve(owner, target.Path, out value, out error))
                {
                    Report(entry, target, error ?? "源不可用");
                    return;
                }
            }
            catch (Exception ex)
            {
                Report(entry, target, $"{ex.GetType().Name}: {ex.Message}");
                return;
            }

            value = CoerceValueForTarget(target.Def, value);
            if (!GuiBindingValueFormat.TryFormat(value, target.Format, out string text, out string? formatError))
            {
                // formatError == null ⇒ 源值为 null（暂无值）：静默跳过，不算失败。
                if (formatError != null) Report(entry, target, formatError);
                return;
            }

            // 焦点保护：文本目标在获得焦点时不写（否则会把用户正在编辑的内容顶掉；失焦后下一帧补写）。
            if (target.IsText && entry.Control.HasFocus) return;

            // 值没变就不写：保护 TextBox 光标 / 避免无意义的事件与布局重算。
            if (string.Equals(text, target.LastWritten, StringComparison.Ordinal))
            {
                ClearError(target);
                return;
            }

            try
            {
                if (target.IsText) GuiTextTargets.Apply(entry.Control, text);
                else target.Def!.Apply(entry.Control, text, textures);
                target.LastWritten = text;
                ClearError(target);
            }
            catch (Exception ex)
            {
                Report(entry, target, $"{ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>
        /// 目标类型对齐（写入前）：整数型目标（如 TrackBar.value）若收到浮点源值，
        /// 格式化出的 "0.5" 会被目标的 <c>ParseInt(int.TryParse)</c> 判为非法并写成 0。
        /// 这里先按四舍五入（AwayFromZero）转成整数，布尔转 1/0；其它类型原样保留。
        /// </summary>
        internal static object? CoerceValueForTarget(GuiPropertyDef? def, object? value)
        {
            if (value == null || def == null || def.Kind != GuiPropertyKind.Int) return value;
            switch (value)
            {
                case bool b:
                    return b ? 1 : 0;
                case float f when !float.IsNaN(f) && !float.IsInfinity(f):
                    return ClampRoundToInt(f);
                case double d when !double.IsNaN(d) && !double.IsInfinity(d):
                    return ClampRoundToInt(d);
                case decimal m:
                    decimal rounded = Math.Round(m, MidpointRounding.AwayFromZero);
                    return rounded > int.MaxValue ? int.MaxValue : rounded < int.MinValue ? int.MinValue : (int)rounded;
                default:
                    return value;
            }
        }

        private static int ClampRoundToInt(double value)
        {
            double rounded = Math.Round(value, MidpointRounding.AwayFromZero);
            if (rounded > int.MaxValue) return int.MaxValue;
            if (rounded < int.MinValue) return int.MinValue;
            return (int)rounded;
        }

        private static void Report(NodeEntry entry, TargetBinding target, string reason)
        {
            if (string.Equals(target.LastError, reason, StringComparison.Ordinal)) return;
            target.LastError = reason;
            if (target.ErrorLogs >= MaxErrorLogsPerBinding) return;
            target.ErrorLogs++;
            DebugLog.Warn($"[GUI] 绑定失效：{entry.Data.Name}（{entry.Data.Type}）. {target.Target} ← " +
                          $"{target.PathText}：{reason}");
        }

        private static void ClearError(TargetBinding target)
        {
            if (target.LastError == null) return;
            target.LastError = null;
            target.ErrorLogs = 0;
        }
    }
}
