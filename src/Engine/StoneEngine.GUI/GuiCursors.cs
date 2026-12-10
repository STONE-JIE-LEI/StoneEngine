using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework.Input;

namespace StoneEngine.GUI
{
    /// <summary>
    /// 鼠标光标名 ↔ <see cref="MouseCursor"/> 的映射（资产里只存名字）。
    /// <para>
    /// ★ 为什么不在资产里直接存光标对象：<see cref="MouseCursor"/> 是平台资源（不同图形后端实例不同），
    /// 只能存名字，构建时再解析；未知名字回退 <see cref="MouseCursor.Arrow"/>（不抛）。
    /// </para>
    /// </summary>
    public static class GuiCursors
    {
        /// <summary>可选光标（顺序 = 下拉顺序；名字即资产里的存储值）。</summary>
        public static readonly (string Name, string Label, MouseCursor Cursor)[] All =
        {
            ("Arrow", "箭头（默认）", MouseCursor.Arrow),
            ("Hand", "手形（可点）", MouseCursor.Hand),
            ("IBeam", "文本输入", MouseCursor.IBeam),
            ("Crosshair", "十字", MouseCursor.Crosshair),
            ("Wait", "忙等待", MouseCursor.Wait),
            ("No", "禁止", MouseCursor.No),
        };

        /// <summary>下拉选项（写进 schema 的 Options）。</summary>
        public static readonly string[] Names = BuildNames();

        private static string[] BuildNames()
        {
            var names = new string[All.Length];
            for (int i = 0; i < All.Length; i++) names[i] = All[i].Name;
            return names;
        }

        /// <summary>名字 → 光标；空/未知回退 Arrow。</summary>
        public static MouseCursor Resolve(string? name)
        {
            if (!string.IsNullOrWhiteSpace(name))
            {
                foreach ((string key, _, MouseCursor cursor) in All)
                {
                    if (string.Equals(key, name!.Trim(), StringComparison.OrdinalIgnoreCase)) return cursor;
                }
            }
            return MouseCursor.Arrow;
        }

        /// <summary>光标 → 名字（属性框显示用；未登记的实例返回 "Arrow"）。</summary>
        public static string NameOf(MouseCursor? cursor)
        {
            if (cursor != null)
            {
                foreach ((string key, _, MouseCursor value) in All)
                {
                    if (ReferenceEquals(value, cursor)) return key;
                }
            }
            return "Arrow";
        }

        /// <summary>名字 → 中文标签（下拉显示）。</summary>
        public static string Label(string? name)
        {
            if (!string.IsNullOrWhiteSpace(name))
            {
                foreach ((string key, string label, _) in All)
                {
                    if (string.Equals(key, name!.Trim(), StringComparison.OrdinalIgnoreCase)) return label;
                }
            }
            return name ?? string.Empty;
        }
    }
}
