using StoneEngine.Rendering.Canvas;
using System;
using System.Collections.Generic;

namespace StoneEngine.Editor.CanvasEdit
{
    /// <summary>
    /// 画布图元剪贴板（<b>进程内</b>，不是系统剪贴板）：复制时深拷贝，与来源资产解耦，
    /// 因此可以跨图层 / 跨画布节点 / 跨场景粘贴。
    /// <para>
    /// <b>为什么不用系统剪贴板</b>：图元是引擎对象（含纹理引用/字体句柄），序列化成文本再解析会丢引用，
    /// 还得处理版本兼容；进程内深拷贝既快又不丢信息。跨进程粘贴不在需求内。
    /// </para>
    /// <para>
    /// <b>粘贴偏移</b>：每次粘贴整体再偏移 (8,8)，最多累计 16 次后归零 —— 连续粘贴不会互相完全重叠，
    /// 也不会飘到画布外面。
    /// </para>
    /// </summary>
    public static class CanvasShapeClipboard
    {
        /// <summary>每次粘贴的偏移步长（画布局部单位）。</summary>
        public const float PasteStep = 8f;

        /// <summary>偏移累计上限（超过后回到原点附近）。</summary>
        public const int MaxPasteSteps = 16;

        private static readonly List<CanvasShape> _items = new();

        /// <summary>剪贴板里是否有内容。</summary>
        public static bool HasContent => _items.Count > 0;

        /// <summary>剪贴板里的图元数量。</summary>
        public static int Count => _items.Count;

        /// <summary>已粘贴次数（用于偏移；复制时归零）。</summary>
        public static int PasteCount { get; private set; }

        /// <summary>复制一批图元（深拷贝）。空集合 = 不改动剪贴板。</summary>
        public static int Copy(IEnumerable<CanvasShape>? shapes)
        {
            if (shapes == null) return 0;
            var copies = new List<CanvasShape>();
            foreach (CanvasShape shape in shapes)
            {
                if (shape == null) continue;
                copies.Add(shape.Clone());
            }
            if (copies.Count == 0) return 0;

            _items.Clear();
            _items.AddRange(copies);
            PasteCount = 0;
            return _items.Count;
        }

        /// <summary>生成一份可直接插入的副本（新 Id + 按粘贴次数偏移）。</summary>
        public static List<CanvasShape> CreatePaste()
        {
            var result = new List<CanvasShape>(_items.Count);
            if (_items.Count == 0) return result;

            // 第一次粘贴就偏移一格：偏移 0 会与原件完全重合，看起来"没反应"
            int step = PasteCount % MaxPasteSteps + 1;
            float offset = PasteStep * step;
            foreach (CanvasShape shape in _items)
            {
                CanvasShape copy = shape.CloneWithBase();   // 保留 Rotation
                copy.Id = Guid.NewGuid().ToString("N");
                copy.Name = string.IsNullOrEmpty(shape.Name) ? "副本" : shape.Name + " 副本";
                if (offset != 0f)
                    copy.Translate(new Microsoft.Xna.Framework.Vector2(offset, offset));
                result.Add(copy);
            }
            PasteCount++;
            return result;
        }

        /// <summary>清空剪贴板（测试/放弃工程时用）。</summary>
        public static void Clear()
        {
            _items.Clear();
            PasteCount = 0;
        }
    }
}
