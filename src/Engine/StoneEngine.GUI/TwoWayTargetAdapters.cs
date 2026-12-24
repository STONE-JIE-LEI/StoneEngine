using System;
using System.Collections.Generic;
using StoneEngine.GUI.Controls;

namespace StoneEngine.GUI
{
    /// <summary>
    /// 双向数据源绑定的强类型目标适配器：直接以 CLR 对象读写控件属性（不走字符串 ParseInt），
    /// 并声明「外部变更事件」订阅方式供控件 → 源方向消费。
    /// </summary>
    public sealed class TwoWayTargetAdapter
    {
        public string Key { get; }
        public string Label { get; }
        public Type ValueType { get; }
        public bool IsTextual { get; }

        /// <summary>是否有「用户操作」语义（Label/Button 文本属于展示属性，不做反向编辑）。</summary>
        public bool CanUserEdit { get; }

        private readonly Func<Control, object?> _getter;
        private readonly Action<Control, object?> _setter;
        private readonly Func<Control, Action<bool>, IDisposable?> _subscribe;

        public TwoWayTargetAdapter(string key, string label, Type valueType, bool isTextual, bool canUserEdit,
            Func<Control, object?> getter, Action<Control, object?> setter,
            Func<Control, Action<bool>, IDisposable?>? subscribe = null)
        {
            Key = key;
            Label = label;
            ValueType = valueType;
            IsTextual = isTextual;
            CanUserEdit = canUserEdit;
            _getter = getter;
            _setter = setter;
            _subscribe = subscribe ?? ((_, _) => null);
        }

        public object? GetValue(Control control) => _getter(control);
        public void SetValue(Control control, object? value) => _setter(control, value);

        /// <summary>订阅控件变更事件（回调参数 isCommit = 是否为退出输入/失焦提交信号）。返回退订句柄。</summary>
        public IDisposable? SubscribeChanges(Control control, Action<bool> onChanged)
            => _subscribe(control, onChanged);
    }

    /// <summary>双向数据源绑定的目标目录（独立维护，与旧 <see cref="GuiBindableTargets"/> 解耦）。</summary>
    public static class TwoWayTargets
    {
        private sealed class DelegateSubscription : IDisposable
        {
            private Action? _dispose;
            public DelegateSubscription(Action dispose) => _dispose = dispose;
            public void Dispose()
            {
                Action? d = _dispose;
                _dispose = null;
                d?.Invoke();
            }
        }

        /// <summary>列出该控件类型支持双向数据源绑定的目标。</summary>
        public static IReadOnlyList<TwoWayTargetAdapter> For(string? controlType)
        {
            var list = new List<TwoWayTargetAdapter>();
            if (string.IsNullOrEmpty(controlType)) return list;

            if (GuiTextTargets.Supports(controlType))
            {
                bool canEdit = controlType is "TextBox" or "InputBox";
                list.Add(CreateTextAdapter(canEdit));
            }

            switch (controlType)
            {
                case "TrackBar":
                    list.Add(new TwoWayTargetAdapter("value", "当前值", typeof(int), false, true,
                        c => c is TrackBar t ? t.Value : 0,
                        (c, v) => { if (c is TrackBar t && v != null) t.Value = Convert.ToInt32(v); },
                        (c, notify) =>
                        {
                            if (c is not TrackBar t) return null;
                            EventHandler h = (_, _) => notify(false);
                            t.ValueChanged += h;
                            return new DelegateSubscription(() => t.ValueChanged -= h);
                        }));
                    break;
                case "NumericUpDown":
                    list.Add(new TwoWayTargetAdapter("value", "当前值", typeof(decimal), false, true,
                        c => c is NumericUpDown n ? n.Value : 0m,
                        (c, v) => { if (c is NumericUpDown n && v != null) n.Value = Convert.ToDecimal(v); },
                        (c, notify) =>
                        {
                            if (c is not NumericUpDown n) return null;
                            EventHandler<StoneEngine.GUI.Controls.ValueChangedEventArgs> h =
                                (_, _) => notify(false);
                            n.ValueChanged += h;
                            return new DelegateSubscription(() => n.ValueChanged -= h);
                        }));
                    break;
                case "HorizontalProgressBar":
                    list.Add(new TwoWayTargetAdapter("value", "当前值", typeof(float), false, false,
                        c => c is HorizontalProgressBar p ? p.Value : 0f,
                        (c, v) => { if (c is HorizontalProgressBar p && v != null) p.Value = Convert.ToSingle(v); }));
                    break;
                case "CheckBox":
                    list.Add(new TwoWayTargetAdapter("checked", "勾选", typeof(bool), false, true,
                        c => c is CheckBox cb && cb.Checked,
                        (c, v) => { if (c is CheckBox cb && v != null) cb.Checked = Convert.ToBoolean(v); },
                        (c, notify) =>
                        {
                            if (c is not CheckBox cb) return null;
                            EventHandler<CheckEventArgs> h = (_, _) => notify(false);
                            cb.CheckChanged += h;
                            return new DelegateSubscription(() => cb.CheckChanged -= h);
                        }));
                    break;
            }

            if (controlType is "ComboBox" or "ListBox")
            {
                list.Add(new TwoWayTargetAdapter("selectedIndex", "选中索引", typeof(int), false, true,
                    c => c switch
                    {
                        ComboBox cb => cb.SelectedIndex,
                        ListBox lb => lb.SelectedIndex,
                        _ => -1,
                    },
                    (c, v) =>
                    {
                        int idx = v is int i ? i : Convert.ToInt32(v ?? 0);
                        if (c is ComboBox cb) cb.SelectedIndex = idx;
                        else if (c is ListBox lb) lb.SelectedIndex = idx;
                    },
                    (c, notify) =>
                    {
                        EventHandler h = (_, _) => notify(false);
                        if (c is ComboBox cb)
                        {
                            cb.SelectedIndexChanged += h;
                            return new DelegateSubscription(() => cb.SelectedIndexChanged -= h);
                        }
                        if (c is ListBox lb)
                        {
                            lb.SelectedIndexChanged += h;
                            return new DelegateSubscription(() => lb.SelectedIndexChanged -= h);
                        }
                        return null;
                    }));
            }
            return list;
        }

        /// <summary>按控件类型 + 目标键查找适配器（找不到返回 null）。</summary>
        public static TwoWayTargetAdapter? Find(string? controlType, string? key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            foreach (TwoWayTargetAdapter adapter in For(controlType))
                if (string.Equals(adapter.Key, key, StringComparison.OrdinalIgnoreCase)) return adapter;
            return null;
        }

        private static TwoWayTargetAdapter CreateTextAdapter(bool canEdit)
        {
            return new TwoWayTargetAdapter("text", "文本", typeof(string), true, canEdit,
                c => c switch
                {
                    GameForm gf => gf.Text,
                    RichTextBox rt => rt.Text,
                    TabPage tp => tp.Text,
                    ITextControl tc => tc.Text,
                    _ => string.Empty,
                },
                (c, v) =>
                {
                    string text = v as string ?? string.Empty;
                    switch (c)
                    {
                        case GameForm gf: gf.Text = text; return;
                        case RichTextBox rt: rt.Text = text; return;
                        case TabPage tp: tp.Text = text; return;
                        case ITextControl tc: tc.Text = text; return;
                    }
                },
                (c, notify) =>
                {
                    // 注意：只有文本输入类控件有用户编辑事件；展示类文本不订阅（CanUserEdit=false）。
                    if (c is TextBox tb)
                    {
                        EventHandler changeH = (_, _) => notify(false);
                        EventHandler exitH = (_, _) => notify(true);
                        tb.TextChange += changeH;
                        tb.ExitInputState += exitH;
                        return new DelegateSubscription(() =>
                        {
                            tb.TextChange -= changeH;
                            tb.ExitInputState -= exitH;
                        });
                    }
                    if (c is InputBox ib)
                    {
                        EventHandler changeH = (_, _) => notify(false);
                        EventHandler exitH = (_, _) => notify(true);
                        ib.TextChange += changeH;
                        ib.ExitInputState += exitH;
                        return new DelegateSubscription(() =>
                        {
                            ib.TextChange -= changeH;
                            ib.ExitInputState -= exitH;
                        });
                    }
                    return null;
                });
        }
    }
}
