using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using StoneEngine.Core;
using StoneEngine.GUI.Controls;
using StoneEngine.Nodes;

namespace StoneEngine.GUI
{
    /// <summary>
    /// 单条「双向数据源绑定」的运行时会话：强类型读源写控件、订阅控件用户事件回写源。
    /// <para>设计要点（全部独立实现，不复用旧 <c>GuiBindings</c>）：</para>
    /// <list type="bullet">
    /// <item><b>防回环</b>：源→控件写控件时进入 <see cref="TwoWayDataBindingEngine.CodeWriteScope"/> 抑制区；
    ///   抑制区内触发的控件事件一律忽略，不回写源。</item>
    /// <item><b>用户操作当帧优先</b>：用户回写源成功的当帧跳过源→控件覆盖，且把规范值记入去抖缓存，防刚拖完的值被拉回。</item>
    /// <item><b>编辑态保护</b>：组件/节点脚本源在 EditorScene 下由 <see cref="TwoWayDataSources.TryWrite"/> 拒绝写源。</item>
    /// </list>
    /// <para>本类不依赖 <see cref="Desktop"/>，可直接对任意控件实例调用 <see cref="Tick"/> 驱动（便于无头自检与宿主自定义挂载）。</para>
    /// </summary>
    public sealed class TwoWayBindingSession : IDisposable
    {
        private readonly Control _control;
        private readonly TwoWayDataBinding _binding;
        private readonly Func<Node?>? _ownerGetter;
        private readonly string _controlTypeName;

        private TwoWayDataBinding _snapshot;
        private TwoWayTargetAdapter? _adapter;
        private IDisposable? _subscription;
        private object? _lastWritten;
        private bool _lastWrittenValid;

        private bool _externalChange;
        private bool _externalCommit;

        /// <summary>最近一次失败原因（成功或暂无值时为 null，供编辑器检查器实时显示）。</summary>
        public string? LastError { get; private set; }

        /// <summary>是否已成功同步过至少一次。</summary>
        public bool HasWritten { get; private set; }

        public TwoWayBindingSession(Control control, TwoWayDataBinding binding, Func<Node?>? ownerGetter)
        {
            _control = control ?? throw new ArgumentNullException(nameof(control));
            _binding = binding ?? throw new ArgumentNullException(nameof(binding));
            _ownerGetter = ownerGetter;
            _snapshot = binding.Clone();
            _controlTypeName = ResolveControlTypeName(control);
            RefreshAdapterAndSubscription();
        }

        private static string ResolveControlTypeName(Control control) => control switch
        {
            TrackBar => "TrackBar",
            NumericUpDown => "NumericUpDown",
            HorizontalProgressBar => "HorizontalProgressBar",
            CheckBox => "CheckBox",
            ComboBox => "ComboBox",
            ListBox => "ListBox",
            TextBox => "TextBox",
            InputBox => "InputBox",
            Label => "Label",
            Button => "Button",
            GroupBox => "GroupBox",
            RichTextBox => "RichTextBox",
            TabPage => "TabPage",
            GameForm => "GameForm",
            TextArea => "TextArea",
            _ => control.GetType().Name,
        };

        private void RefreshAdapterAndSubscription()
        {
            _subscription?.Dispose();
            _subscription = null;
            _adapter = TwoWayTargets.Find(_controlTypeName, _binding.Target);
            if (_adapter != null)
                _subscription = _adapter.SubscribeChanges(_control, OnControlEvent);
        }

        private void OnControlEvent(bool isCommit)
        {
            // 代码写入（源→控件同步）引发的控件事件绝不回写源。
            if (TwoWayDataBindingEngine.IsWritingFromCode) return;
            _externalChange = true;
            if (isCommit) _externalCommit = true;
        }

        /// <summary>驱动一帧同步（在 Desktop.Update 或宿主主循环中调用；测试可手动逐帧调用）。</summary>
        public void Tick()
        {
            try
            {
                if (!_binding.SameAs(_snapshot))
                {
                    _snapshot = _binding.Clone();
                    RefreshAdapterAndSubscription();
                    _lastWritten = null;
                    _lastWrittenValid = false;
                }

                TwoWayTargetAdapter? adapter = _adapter;
                if (adapter == null)
                {
                    LastError = $"该控件不支持双向绑定目标：{_binding.Target}";
                    return;
                }

                TwoWayBindingMode mode = _binding.Mode;
                bool canReadSource = mode is TwoWayBindingMode.OneWay or TwoWayBindingMode.TwoWay;
                bool canWriteSource = (mode is TwoWayBindingMode.TwoWay or TwoWayBindingMode.OneWayToSource)
                    && (adapter.CanUserEdit || adapter.IsTextual);

                // ① 先处理「控件 → 源」用户回写
                bool wroteToSource = false;
                if (canWriteSource && (_externalChange || _externalCommit))
                {
                    TwoWayUpdateTrigger effTrigger = EffectiveTrigger(adapter);
                    bool shouldCommit = effTrigger switch
                    {
                        TwoWayUpdateTrigger.PropertyChanged => true,
                        _ => _externalCommit || (_externalChange && !_control.HasFocus), // Default 文本 / LostFocus
                    };

                    if (shouldCommit)
                    {
                        _externalChange = false;
                        _externalCommit = false;
                        object? rawControlValue = adapter.GetValue(_control);
                        if (TwoWayDataSources.TryWrite(_ownerGetter?.Invoke(), _binding, rawControlValue,
                                out string? writeErr))
                        {
                            wroteToSource = true;
                            LastError = null;
                            // 去抖缓存记录「源当前值对应的规范控件值」，而非控件当前原文：
                            // 这样下帧源→控件比对源值未变就不会重写，用户输入的格式（如 "25.50"）或吸附后位置不被顶掉。
                            if (TryReadConvertedTargetValue(adapter, out object? normalized, out _))
                            {
                                _lastWritten = normalized;
                                _lastWrittenValid = normalized != null;
                            }
                            else
                            {
                                _lastWrittenValid = false;
                            }
                        }
                        else if (!string.IsNullOrEmpty(writeErr))
                        {
                            // 解析失败/编辑态保护：源保持原值；_lastWritten 不变，源未外部变化时下一帧也不覆盖用户输入。
                            LastError = writeErr;
                        }
                    }
                }
                else if (!canWriteSource)
                {
                    _externalChange = false;
                    _externalCommit = false;
                }

                // ② 再处理「源 → 控件」（本帧刚完成用户回写则跳过，实现「用户操作当帧优先」）
                if (canReadSource && !wroteToSource)
                    PullSourceToControl(adapter);
            }
            catch (Exception ex)
            {
                LastError = $"{ex.GetType().Name}: {ex.Message}";
            }
        }

        private TwoWayUpdateTrigger EffectiveTrigger(TwoWayTargetAdapter adapter)
        {
            if (_binding.Trigger != TwoWayUpdateTrigger.Default) return _binding.Trigger;
            return adapter.IsTextual ? TwoWayUpdateTrigger.LostFocus : TwoWayUpdateTrigger.PropertyChanged;
        }

        private bool TryReadConvertedTargetValue(TwoWayTargetAdapter adapter, out object? converted, out string? error)
        {
            converted = null;
            if (TwoWayDataSources.TryRead(_ownerGetter?.Invoke(), _binding, out object? src, out _, out _, out error)
                && src != null)
            {
                if (TwoWayValueConverter.TryConvertFromSource(src, adapter.ValueType, _binding,
                        out converted, out error))
                    return true;
            }
            return false;
        }

        private void PullSourceToControl(TwoWayTargetAdapter adapter)
        {
            bool ok = TwoWayDataSources.TryRead(_ownerGetter?.Invoke(), _binding, out object? src,
                out _, out _, out string? readErr);
            if (!ok)
            {
                LastError = readErr ?? "源不可用";
                return;
            }
            if (src == null)
            {
                // 暂无值（如编辑态脚本无配置覆盖）：不算错误，保留控件值。
                LastError = null;
                return;
            }

            if (adapter.IsTextual && _control.HasFocus) return; // 焦点保护：用户正在输入时不顶掉文本

            if (!TwoWayValueConverter.TryConvertFromSource(src, adapter.ValueType, _binding,
                    out object? converted, out string? convErr))
            {
                LastError = convErr; // convErr == null 表示 null 源跳过
                return;
            }

            if (_lastWrittenValid && Equals(converted, _lastWritten))
            {
                LastError = null;
                HasWritten = true;
                return;
            }

            using (TwoWayDataBindingEngine.EnterCodeWrite())
            {
                adapter.SetValue(_control, converted);
            }
            _lastWritten = converted;
            _lastWrittenValid = true;
            HasWritten = true;
            LastError = null;
        }

        /// <summary>释放控件事件订阅。</summary>
        public void Dispose()
        {
            _subscription?.Dispose();
            _subscription = null;
        }
    }

    /// <summary>
    /// 「双向数据源绑定」的全局运行时挂接器（独立于旧 <see cref="GuiBindings"/>）。
    /// <para>在 <c>UIDesktop.BuildAssetTree</c> / 编辑器活预览构建后调用 <see cref="AttachAll"/>，
    /// 由 <see cref="Desktop.Update"/> / <c>Draw</c> 调 <see cref="Tick"/> 驱动。</para>
    /// </summary>
    public static class TwoWayDataBindingEngine
    {
        private sealed class Entry
        {
            public GuiNodeData Data = null!;
            public Control Control = null!;
            public TwoWayDataBinding BindingRef = null!;
            public TwoWayBindingSession Session = null!;
        }

        private sealed class DesktopState
        {
            public readonly List<Entry> Entries = new();
            public Func<Node?>? Owner;
        }

        private sealed class CodeWriteScope : IDisposable
        {
            public void Dispose() => _codeWriteDepth = Math.Max(0, _codeWriteDepth - 1);
        }

        private static readonly ConditionalWeakTable<Desktop, DesktopState> States = new();
        private static int _codeWriteDepth;

        /// <summary>总开关（false 时全部双向会话暂停）。</summary>
        public static bool Enabled { get; set; } = true;

        /// <summary>当前是否处于引擎「代码写控件」抑制区内（供调试/测试断言）。</summary>
        public static bool IsWritingFromCode => _codeWriteDepth > 0;

        internal static IDisposable EnterCodeWrite()
        {
            _codeWriteDepth++;
            return new CodeWriteScope();
        }

        /// <summary>指定节点是否声明了某目标的双向数据源绑定（供资产 Apply 让位守卫使用）。</summary>
        public static bool IsTargetBound(GuiNodeData? data, string? target)
        {
            if (data?.TwoWayBindings == null || string.IsNullOrWhiteSpace(target)) return false;
            foreach (TwoWayDataBinding binding in data.TwoWayBindings)
            {
                if (binding == null || binding.IsEmpty) continue;
                if (string.Equals(binding.Target, target, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        /// <summary>
        /// 挂接/合并桌面上的双向绑定（就地 Apply 后重复调用安全：引用未变的会话复用，不重复订阅事件）。
        /// </summary>
        public static void AttachAll(Desktop? desktop, IDictionary<GuiNodeData, Control>? map,
            Func<Node?>? owner)
        {
            if (desktop == null) return;
            States.TryGetValue(desktop, out DesktopState? oldState);
            var next = new DesktopState { Owner = owner };
            var reused = new HashSet<TwoWayBindingSession>();

            if (map != null)
            {
                foreach (KeyValuePair<GuiNodeData, Control> pair in map)
                {
                    GuiNodeData data = pair.Key;
                    Control control = pair.Value;
                    if (data?.TwoWayBindings == null || data.TwoWayBindings.Count == 0 || control == null) continue;
                    foreach (TwoWayDataBinding binding in data.TwoWayBindings)
                    {
                        if (binding == null || binding.IsEmpty) continue;

                        Entry? reuse = null;
                        if (oldState != null)
                        {
                            foreach (Entry old in oldState.Entries)
                            {
                                if (reused.Contains(old.Session)) continue;
                                if (!ReferenceEquals(old.Data, data) || !ReferenceEquals(old.Control, control)
                                    || !ReferenceEquals(old.BindingRef, binding)) continue;
                                reuse = old;
                                break;
                            }
                        }
                        if (reuse != null)
                        {
                            reused.Add(reuse.Session);
                            next.Entries.Add(reuse);
                        }
                        else
                        {
                            var session = new TwoWayBindingSession(control, binding, owner);
                            next.Entries.Add(new Entry
                            {
                                Data = data,
                                Control = control,
                                BindingRef = binding,
                                Session = session,
                            });
                        }
                    }
                }
            }

            // 释放未被复用的旧会话（退订控件事件，防泄漏与重复回调）。
            if (oldState != null)
            {
                foreach (Entry old in oldState.Entries)
                    if (!reused.Contains(old.Session)) old.Session.Dispose();
            }

            States.Remove(desktop);
            if (next.Entries.Count > 0) States.Add(desktop, next);
        }

        /// <summary>解绑指定桌面的全部双向绑定并退订事件。</summary>
        public static void DetachAll(Desktop? desktop)
        {
            if (desktop == null || !States.TryGetValue(desktop, out DesktopState? state)) return;
            foreach (Entry entry in state.Entries) entry.Session.Dispose();
            States.Remove(desktop);
        }

        /// <summary>每帧驱动（Desktop.Update / Draw 调用）。</summary>
        public static void Tick(Desktop? desktop)
        {
            if (!Enabled || desktop == null) return;
            if (!States.TryGetValue(desktop, out DesktopState? state) || state.Entries.Count == 0) return;
            foreach (Entry entry in state.Entries)
            {
                if (entry.Control == null || !ReferenceEquals(entry.Control.Desktop, desktop)) continue;
                entry.Session.Tick();
            }
        }
    }
}
