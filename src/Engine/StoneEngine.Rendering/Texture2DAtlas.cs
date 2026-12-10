using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Utils;
using System.Collections.ObjectModel;

namespace StoneEngine.Rendering
{
    /// <summary>
    /// 纹理图集（Atlas）：把多张 <see cref="Texture2D"/> 打包到一张大纹理上，减少绘制切换（合批）。
    /// 支持按 <typeparamref name="TKey"/> 键管理子纹理、<see cref="Build"/> 打包生成图集纹理、
    /// 查询子纹理的 <see cref="UVTransform"/>（UV 偏移/缩放）。
    /// </summary>
    /// <typeparam name="TKey">子纹理键类型（如 int/string）。</typeparam>
    public class Texture2DAtlas<TKey> : IDisposable
    {
        private struct Slot
        {
            public Texture2D Texture;

            public Rectangle DestinationRectangle;

            public UVTransform UVTransform;
        }

        private readonly GraphicsDevice _graphicsDevice;
        private readonly int _maxWidth;
        private readonly int _maxHeight;
        private readonly SurfaceFormat _surfaceFormat;
        private readonly bool _mipmap;

        private Texture2D _atlasTexture;
        private Dictionary<TKey, Slot> _slots;
        private bool _isDirty;
        private bool _isWrapped;   // true = 包装既有大图（区域表由外部给定）

        /// <summary>按键存取子纹理（索引器赋值会标记图集为脏，需重新 <see cref="Build"/>）。</summary>
        /// <param name="key">键。</param>
        /// <returns>子纹理。</returns>
        public Texture2D this[TKey key]
        {
            get
            {
                return _slots[key].Texture;
            }
            set
            {
                _slots[key] = new Slot()
                {
                    Texture = value
                };
                _isDirty = true;
            }
        }

        /// <summary>全部键集合（只读）。</summary>
        public IReadOnlyCollection<TKey> Keys
        {
            get { return _slots.Keys; }
        }

        /// <summary>打包后的图集纹理（<see cref="Build"/> 成功后才非 null）。</summary>
        public Texture2D AtlasTexture { get { return _atlasTexture; } }

        /// <summary>构造图集（指定设备、最大尺寸、表面格式与 mipmap）。</summary>
        /// <param name="device">图形设备。</param>
        /// <param name="maxWidth">图集最大宽度（默认 4096）。</param>
        /// <param name="maxHeight">图集最大高度（默认 4096）。</param>
        /// <param name="surfaceFormat">表面格式。</param>
        /// <param name="mipmap">是否生成 mipmap。</param>
        public Texture2DAtlas(GraphicsDevice device, int maxWidth = 4096, int maxHeight = 4096, SurfaceFormat surfaceFormat = SurfaceFormat.Color, bool mipmap = false)
        {
            _graphicsDevice = device;
            _maxWidth = maxWidth;
            _maxHeight = maxHeight;
            _surfaceFormat = surfaceFormat;
            _mipmap = mipmap;
            _slots = new Dictionary<TKey, Slot>();
        }

        /// <summary>按编号从纹理集合创建图集（键为递增整数 0,1,2,…）。</summary>
        /// <param name="graphicsDevice">图形设备。</param>
        /// <param name="textures">纹理集合。</param>
        /// <param name="maxWidth">最大宽度。</param>
        /// <param name="maxHeight">最大高度。</param>
        /// <param name="surfaceFormat">表面格式。</param>
        /// <param name="mipmap">是否 mipmap。</param>
        /// <returns>图集。</returns>
        public static Texture2DAtlas<int> CreateFromTexturesByNumber(GraphicsDevice graphicsDevice, IEnumerable<Texture2D> textures, int maxWidth = 4096, int maxHeight = 4096, SurfaceFormat surfaceFormat = SurfaceFormat.Color, bool mipmap = false)
        {
            Texture2DAtlas<int> atlas = new Texture2DAtlas<int>(graphicsDevice, maxWidth, maxHeight, surfaceFormat, mipmap);
            int key = 0;
            foreach (Texture2D texture in textures)
            {
                atlas.Add(key++, texture);
            }
            return atlas;
        }

        /// <summary>按编号从纹理参数列表创建图集（键为递增整数 0,1,2,…）。</summary>
        /// <param name="graphicsDevice">图形设备。</param>
        /// <param name="maxWidth">最大宽度。</param>
        /// <param name="maxHeight">最大高度。</param>
        /// <param name="surfaceFormat">表面格式。</param>
        /// <param name="mipmap">是否 mipmap。</param>
        /// <param name="textures">纹理列表。</param>
        /// <returns>图集。</returns>
        public static Texture2DAtlas<int> CreateFromTexturesByNumber(GraphicsDevice graphicsDevice, int maxWidth = 4096, int maxHeight = 4096, SurfaceFormat surfaceFormat = SurfaceFormat.Color, bool mipmap = false, params Texture2D[] textures)
        {
            Texture2DAtlas<int> atlas = new Texture2DAtlas<int>(graphicsDevice, maxWidth, maxHeight, surfaceFormat, mipmap);
            int key = 0;
            foreach (Texture2D texture in textures)
            {
                atlas.Add(key++, texture);
            }
            return atlas;
        }

        /// <summary>按名称从纹理集合创建图集（键为纹理名称字符串+整数 0,1,2,…）。</summary>
        /// <param name="graphicsDevice">图形设备。</param>
        /// <param name="textures">纹理集合。</param>
        /// <param name="maxWidth">最大宽度。</param>
        /// <param name="maxHeight">最大高度。</param>
        /// <param name="surfaceFormat">表面格式。</param>
        /// <param name="mipmap">是否 mipmap。</param>
        /// <returns>图集。</returns>
        public static Texture2DAtlas<string> CreateFromTexturesByName(GraphicsDevice graphicsDevice, int maxWidth = 4096, int maxHeight = 4096, SurfaceFormat surfaceFormat = SurfaceFormat.Color, bool mipmap = false, params Texture2D[] textures)
        {
            Texture2DAtlas<string> atlas = new Texture2DAtlas<string>(graphicsDevice, maxWidth, maxHeight, surfaceFormat, mipmap);
            int index = 0;
            foreach (Texture2D texture in textures)
            {
                string key = $"{texture.Name}{index}";
                atlas.Add(key, texture);
            }
            return atlas;
        }

        /// <summary>按名称从纹理集合创建图集（键为纹理名称字符串+整数 0,1,2,…）。</summary>
        /// <param name="graphicsDevice">图形设备。</param>
        /// <param name="textures">纹理集合。</param>
        /// <param name="maxWidth">最大宽度。</param>
        /// <param name="maxHeight">最大高度。</param>
        /// <param name="surfaceFormat">表面格式。</param>
        /// <param name="mipmap">是否 mipmap。</param>
        /// <returns>图集。</returns>
        public static Texture2DAtlas<string> CreateFromTexturesByName(GraphicsDevice graphicsDevice, IEnumerable<Texture2D> textures, int maxWidth = 4096, int maxHeight = 4096, SurfaceFormat surfaceFormat = SurfaceFormat.Color, bool mipmap = false)
        {
            Texture2DAtlas<string> atlas = new Texture2DAtlas<string>(graphicsDevice, maxWidth, maxHeight, surfaceFormat, mipmap);
            int index = 0;
            foreach (Texture2D texture in textures)
            {
                string key = $"{texture.Name}{index}";
                atlas.Add(key, texture);
            }
            return atlas;
        }

        /// <summary>添加子纹理（键重复抛 <see cref="InvalidOperationException"/>），标记图集为脏。</summary>
        /// <param name="key">键。</param>
        /// <param name="texture">子纹理。</param>
        public void Add(TKey key, Texture2D texture)
        {
            if (texture == null) throw new ArgumentNullException(nameof(texture));
            if (_slots.ContainsKey(key)) throw new InvalidOperationException($"The key '{nameof(key)}' already exists. An element with the same key cannot be added.");
            _slots.Add(key, new Slot 
            { 
                Texture = texture 
            });
            _isDirty = true;
        }

        /// <summary>设置子纹理（替换已有键；相同纹理则跳过），标记图集为脏。</summary>
        /// <param name="key">键。</param>
        /// <param name="texture">子纹理。</param>
        public void Set(TKey key, Texture2D texture)
        {
            if (texture == null) throw new ArgumentNullException(nameof(texture));
            if (_slots.TryGetValue(key, out var existing) && existing.Texture == texture) return;
            _slots[key] = new Slot { Texture = texture };
            _isDirty = true;
        }

        /// <summary>尝试设置子纹理（失败/相同返回 false）。</summary>
        /// <param name="key">键。</param>
        /// <param name="texture">子纹理。</param>
        /// <returns>实际写入返回 true。</returns>
        public bool TrySet(TKey key, Texture2D texture)
        {
            if (texture == null) return false;
            if (!(_slots.TryGetValue(key, out var existing) && existing.Texture == texture))
            {
                _slots[key] = new Slot { Texture = texture };
                _isDirty = true;
                return true;
            }
            return false;
        }

        /// <summary>尝试添加子纹理（键已存在返回 false）。</summary>
        /// <param name="key">键。</param>
        /// <param name="texture">子纹理。</param>
        /// <returns>添加成功返回 true。</returns>
        public bool TryAdd(TKey key, Texture2D texture)
        {
            if (texture == null) return false;
            if (_slots.TryAdd(key, new Slot { Texture = texture }))
            {
                _isDirty = true;
                return true;
            }
            return false;
        }

        /// <summary>移除子纹理。</summary>
        /// <param name="key">键。</param>
        /// <returns>移除成功返回 true。</returns>
        public bool Remove(TKey key)
        {
            if (_slots.Remove(key))
            {
                _isDirty = true;
                return true;
            }
            return false;
        }

        /// <summary>是否包含指定键。</summary>
        /// <param name="key">键。</param>
        /// <returns>包含返回 true。</returns>
        public bool ContainsKey(TKey key)
        {
            return _slots.ContainsKey(key);
        }

        /// <summary>是否包含指定纹理实例。</summary>
        /// <param name="texture">纹理。</param>
        /// <returns>包含返回 true。</returns>
        public bool ContainsTexture(Texture2D texture)
        {
            return _slots.Where(kv => kv.Value.Texture == texture).Any();
        }

        /// <summary>获取全部子纹理数组。</summary>
        /// <returns>纹理数组。</returns>
        public Texture2D[] GetTextures()
        {
            return _slots.Values.Select(slot => slot.Texture).ToArray();
        }

        /// <summary>获取子纹理在图集中的 UV 变换（偏移/缩放；未找到返回 <see cref="UVTransform.Zero"/>）。</summary>
        /// <param name="key">键。</param>
        /// <returns>UV 变换。</returns>
        /// <summary>
        /// <b>包装一张既有的大图集</b>（不重新打包）：按给定的区域表填槽位，图集纹理就是你传入的那张。
        /// <para>
        /// 用途：把"已经拼好的整图"变成 <see cref="Texture2DAtlas{TKey}"/> 对象，再由它生成 <c>.sepa</c>
        /// （图集元数据）—— 与"多张纹理合并"共用同一套区域/UV 语义，因此两条路径产出的元数据同构。
        /// </para>
        /// <para>区域越界会被夹取到图集范围内；返回 null 表示参数非法（无纹理/无区域）。</para>
        /// </summary>
        /// <param name="graphicsDevice">图形设备。</param>
        /// <param name="atlasTexture">既有的大图集纹理（不会被本对象 Dispose）。</param>
        /// <param name="regions">键 → 在图集里的像素矩形（左上角原点，与 Texture2D 一致）。</param>
        /// <returns>包装后的图集；参数非法时为 null。</returns>
        public static Texture2DAtlas<TKey>? FromExistingAtlas(GraphicsDevice graphicsDevice,
            Texture2D atlasTexture, IEnumerable<KeyValuePair<TKey, Rectangle>> regions)
        {
            if (graphicsDevice == null || atlasTexture == null || regions == null) return null;
            var list = regions.ToList();
            if (list.Count == 0) return null;

            var atlas = new Texture2DAtlas<TKey>(graphicsDevice, atlasTexture.Width, atlasTexture.Height);
            atlas._atlasTexture = atlasTexture;
            atlas._isWrapped = true;
            atlas._isDirty = false;
            foreach (var kv in list)
            {
                var rect = ClampRegion(atlasTexture.Width, atlasTexture.Height, kv.Value);
                if (rect.Width <= 0 || rect.Height <= 0) continue;
                atlas._slots[kv.Key] = new Slot
                {
                    Texture = atlasTexture,
                    DestinationRectangle = rect,
                    UVTransform = new UVTransform(
                        new Vector2(rect.X / (float)atlasTexture.Width, rect.Y / (float)atlasTexture.Height),
                        new Vector2(rect.Width / (float)atlasTexture.Width, rect.Height / (float)atlasTexture.Height)),
                };
            }
            return atlas._slots.Count == 0 ? null : atlas;
        }

        /// <summary>把区域夹取到图集范围内（纯函数，可无头断言）。</summary>
        /// <param name="atlasWidth">图集宽。</param>
        /// <param name="atlasHeight">图集高。</param>
        /// <param name="region">待夹取区域。</param>
        /// <returns>夹取后的区域；完全越界时宽/高为 0。</returns>
        public static Rectangle ClampRegion(int atlasWidth, int atlasHeight, Rectangle region)
        {
            int x0 = Math.Clamp(region.Left, 0, Math.Max(0, atlasWidth));
            int y0 = Math.Clamp(region.Top, 0, Math.Max(0, atlasHeight));
            int x1 = Math.Clamp(region.Right, 0, Math.Max(0, atlasWidth));
            int y1 = Math.Clamp(region.Bottom, 0, Math.Max(0, atlasHeight));
            return new Rectangle(x0, y0, Math.Max(0, x1 - x0), Math.Max(0, y1 - y0));
        }

        /// <summary>按区域取回像素矩形（包装模式 = 原样返回）。</summary>
        /// <param name="key">键。</param>
        /// <returns>区域；不存在时为空矩形。</returns>
        public Rectangle GetRegion(TKey key)
            => _slots.TryGetValue(key, out var slot) ? slot.DestinationRectangle : Rectangle.Empty;
        public UVTransform GetUVTransform(TKey key)
        {
            if (_slots.TryGetValue(key, out var slot))
            {
                return new UVTransform(slot.UVTransform.UVOffset, slot.UVTransform.UVScale);
            }
            return UVTransform.Zero;
        }

        /// <summary>图集纹理是否已构建。</summary>
        /// <returns>已构建返回 true。</returns>
        public bool IsValid()
        {
            return _atlasTexture != null;
        }

        /// <summary>
        /// 打包全部子纹理生成图集纹理（自上次修改后首次调用才真正执行）。
        /// 打包失败（超出最大尺寸）返回 false。
        /// </summary>
        /// <returns>构建成功返回 true。</returns>
        public bool Build()
        {
            if (!_isDirty) return true;
            if (_isWrapped)   // 包装既有大图（FromExistingAtlas）：矩形/UV 已给定，不重新打包
            {
                _isDirty = false;
                return _atlasTexture != null;
            }
            if (_slots.Count == 0)
            {
                _atlasTexture?.Dispose();
                _atlasTexture = null;
                _isDirty = false;
                return true;
            }

            var textures = _slots.Values.Select(s => s.Texture).ToList();
            var packing = PackTextures(textures, _maxWidth, _maxHeight);
            if (!packing.success) return false;

            var newAtlas = new Texture2D(_graphicsDevice, packing.width, packing.height, _mipmap, _surfaceFormat);
            var colorData = new Color[packing.width * packing.height];
            Array.Clear(colorData, 0, colorData.Length);

            int idx = 0;
            var slotList = _slots.ToList();
            foreach (var kvp in slotList)
            {
                var rect = packing.rects[idx];
                var tex = kvp.Value.Texture;
                var texData = new Color[tex.Width * tex.Height];
                tex.GetData(texData);

                for (int y = 0; y < rect.Height; y++)
                {
                    int srcStart = y * tex.Width;
                    int dstStart = (rect.Y + y) * packing.width + rect.X;
                    Array.Copy(texData, srcStart, colorData, dstStart, rect.Width);
                }

                var updated = kvp.Value;
                updated.DestinationRectangle = rect;
                updated.UVTransform.UVOffset = new Vector2(rect.X / (float)packing.width, rect.Y / (float)packing.height);
                updated.UVTransform.UVScale = new Vector2(rect.Width / (float)packing.width, rect.Height / (float)packing.height);
                _slots[kvp.Key] = updated;
                idx++;
            }

            newAtlas.SetData(colorData);
            _atlasTexture?.Dispose();
            _atlasTexture = newAtlas;
            _isDirty = false;
            return true;
        }

        /// <summary>释放图集纹理。</summary>
        public void Dispose()
        {
            _atlasTexture.Dispose();
            GC.SuppressFinalize(this);
        }

        private (bool success, int width, int height, List<Rectangle> rects) PackTextures(List<Texture2D> textures, int maxW, int maxH)
        {
            int totalArea = textures.Sum(t => t.Width * t.Height);
            int guessW = (int)Math.Sqrt(totalArea);
            guessW = Math.Min(maxW, Math.Max(256, guessW));
            int guessH = guessW;

            for (int w = guessW; w <= maxW; w *= 2)
            {
                for (int h = guessH; h <= maxH; h *= 2)
                {
                    var rects = new List<Rectangle>();
                    int curX = 0, curY = 0, rowH = 0;
                    bool ok = true;
                    foreach (var tex in textures)
                    {
                        if (curX + tex.Width > w)
                        {
                            curX = 0;
                            curY += rowH;
                            rowH = 0;
                        }
                        if (curY + tex.Height > h)
                        {
                            ok = false;
                            break;
                        }
                        rects.Add(new Rectangle(curX, curY, tex.Width, tex.Height));
                        rowH = Math.Max(rowH, tex.Height);
                        curX += tex.Width;
                    }
                    if (ok) return (true, w, h, rects);
                }
            }
            return (false, 0, 0, null);
        }
    }

    /// <summary>UV 变换：子纹理在图集中的偏移与缩放（用于采样校正）。</summary>
    public struct UVTransform
    {
        /// <summary>零 UV 变换单例。</summary>
        public static readonly UVTransform Zero;

        /// <summary>UV 偏移（图集内左上角归一化坐标）。</summary>
        public Vector2 UVOffset;

        /// <summary>UV 缩放（子纹理占图集的归一化宽高）。</summary>
        public Vector2 UVScale;

        /// <summary>构造 UV 变换。</summary>
        /// <param name="uvOffset">UV 偏移。</param>
        /// <param name="uvScale">UV 缩放。</param>
        public UVTransform(Vector2 uvOffset, Vector2 uvScale)
        {
            UVOffset = uvOffset;
            UVScale = uvScale;
        }
    }
}
