using System;
using Microsoft.Xna.Framework;

namespace StoneEngine.AI.Navigation
{
    /// <summary>
    /// 二维网格导航图：用规则方格描述可行走区域、地形额外代价与寻路配置。
    /// <para>坐标为格坐标 (x, y)，世界坐标 Y 轴向下；格 (x, y) 的世界矩形左上角 =
    /// <see cref="Origin"/> + (x * <see cref="CellSize"/>, y * <see cref="CellSize"/>)；
    /// 世界点 → 格 = floor((world - Origin) / CellSize)。</para>
    /// <para><see cref="Version"/> 在初始时为 1；任何影响寻路的格状态、额外代价或配置改动都会自增，
    /// 供追击等上层逻辑判断是否需要重寻路。</para>
    /// </summary>
    public sealed class NavGrid
    {
        private const int InitialVersion = 1;

        private int _width;
        private int _height;
        private float _cellSize;
        private Vector2 _origin;
        private bool _allowDiagonal;
        private bool _preventCornerCutting;
        private bool[] _walkable;
        private float[] _extraCost;
        private int _walkableCount;
        private int _version;

        /// <summary>创建导航网格。</summary>
        /// <param name="width">横向格数（必须为正）。</param>
        /// <param name="height">纵向格数（必须为正）。</param>
        /// <param name="cellSize">单格边长（世界像素，必须为正的有限数）。</param>
        /// <param name="origin">格 (0, 0) 左上角的世界坐标。</param>
        /// <param name="defaultWalkable">初始是否全部可走。</param>
        public NavGrid(int width, int height, float cellSize = 32f, Vector2 origin = default, bool defaultWalkable = true)
        {
            if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width), "宽度必须为正整数。");
            if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height), "高度必须为正整数。");
            ValidateCellSize(cellSize);
            ValidateOrigin(origin);
            _width = width;
            _height = height;
            _cellSize = cellSize;
            _origin = origin;
            _allowDiagonal = true;
            _preventCornerCutting = true;
            _walkable = new bool[width * height];
            if (defaultWalkable) Array.Fill(_walkable, true);
            _extraCost = new float[width * height];
            _walkableCount = defaultWalkable ? width * height : 0;
            _version = InitialVersion;
        }

        /// <summary>内部构造：直接接管格状态数组（供 IO / Builder / Clone 使用，<see cref="Version"/> 默认从 1 开始）。</summary>
        internal NavGrid(int width, int height, float cellSize, Vector2 origin, bool allowDiagonal, bool preventCornerCutting,
            bool[] walkable, float[] extraCost, int version = InitialVersion)
        {
            if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width), "宽度必须为正整数。");
            if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height), "高度必须为正整数。");
            ValidateCellSize(cellSize);
            ValidateOrigin(origin);
            if (walkable == null) throw new ArgumentNullException(nameof(walkable));
            if (extraCost == null) throw new ArgumentNullException(nameof(extraCost));
            int total = width * height;
            if (walkable.Length != total) throw new ArgumentException("walkable 长度必须等于 width * height。", nameof(walkable));
            if (extraCost.Length != total) throw new ArgumentException("extraCost 长度必须等于 width * height。", nameof(extraCost));
            _width = width;
            _height = height;
            _cellSize = cellSize;
            _origin = origin;
            _allowDiagonal = allowDiagonal;
            _preventCornerCutting = preventCornerCutting;
            _walkable = walkable;
            _extraCost = extraCost;
            int count = 0;
            for (int i = 0; i < walkable.Length; i++)
            {
                if (walkable[i]) count++;
            }
            _walkableCount = count;
            _version = version < InitialVersion ? InitialVersion : version;
        }

        /// <summary>网格宽度（格数）。</summary>
        public int Width => _width;

        /// <summary>网格高度（格数）。</summary>
        public int Height => _height;

        /// <summary>单格边长（世界像素）。修改后 <see cref="Version"/> 自增。</summary>
        public float CellSize
        {
            get => _cellSize;
            set
            {
                ValidateCellSize(value);
                if (value != _cellSize)
                {
                    _cellSize = value;
                    _version++;
                }
            }
        }

        /// <summary>格 (0, 0) 左上角的世界坐标。修改后 <see cref="Version"/> 自增。</summary>
        public Vector2 Origin
        {
            get => _origin;
            set
            {
                ValidateOrigin(value);
                if (value.X != _origin.X || value.Y != _origin.Y)
                {
                    _origin = value;
                    _version++;
                }
            }
        }

        /// <summary>是否允许 8 邻域对角移动（默认 true）。修改后 <see cref="Version"/> 自增。</summary>
        public bool AllowDiagonal
        {
            get => _allowDiagonal;
            set
            {
                if (_allowDiagonal != value)
                {
                    _allowDiagonal = value;
                    _version++;
                }
            }
        }

        /// <summary>是否禁止对角切角（默认 true）。修改后 <see cref="Version"/> 自增。</summary>
        public bool PreventCornerCutting
        {
            get => _preventCornerCutting;
            set
            {
                if (_preventCornerCutting != value)
                {
                    _preventCornerCutting = value;
                    _version++;
                }
            }
        }

        /// <summary>版本号：初始为 1；任何影响寻路的改动或配置改动都会自增。</summary>
        public int Version => _version;

        /// <summary>当前可走格数。</summary>
        public int WalkableCount => _walkableCount;

        /// <summary>当前阻挡格数（= Width * Height - <see cref="WalkableCount"/>）。</summary>
        public int BlockedCount => _width * _height - _walkableCount;

        /// <summary>格坐标是否在网格范围内。</summary>
        /// <param name="x">格 X。</param>
        /// <param name="y">格 Y。</param>
        /// <returns>在范围内为 true。</returns>
        public bool InBounds(int x, int y) => (uint)x < (uint)_width && (uint)y < (uint)_height;

        /// <summary>指定格是否可走；越界返回 false。</summary>
        /// <param name="x">格 X。</param>
        /// <param name="y">格 Y。</param>
        /// <returns>可走为 true。</returns>
        public bool IsWalkable(int x, int y) => (uint)x < (uint)_width && (uint)y < (uint)_height && _walkable[y * _width + x];

        /// <summary>设置指定格是否可走；越界忽略；状态实际变化时 <see cref="Version"/> 自增。</summary>
        /// <param name="x">格 X。</param>
        /// <param name="y">格 Y。</param>
        /// <param name="walkable">是否可走。</param>
        public void SetWalkable(int x, int y, bool walkable)
        {
            if (!InBounds(x, y)) return;
            int index = y * _width + x;
            if (_walkable[index] == walkable) return;
            _walkable[index] = walkable;
            _walkableCount += walkable ? 1 : -1;
            _version++;
        }

        /// <summary>设置指定格是否阻挡（等价于 <c>SetWalkable(x, y, !blocked)</c>）；越界忽略。</summary>
        /// <param name="x">格 X。</param>
        /// <param name="y">格 Y。</param>
        /// <param name="blocked">是否阻挡。</param>
        public void SetBlocked(int x, int y, bool blocked) => SetWalkable(x, y, !blocked);

        /// <summary>把所有格设为可走/阻挡；格状态实际变化时 <see cref="Version"/> 自增。额外代价保留。</summary>
        /// <param name="walkable">是否全部可走。</param>
        public void SetAllWalkable(bool walkable)
        {
            bool changed = false;
            for (int i = 0; i < _walkable.Length; i++)
            {
                if (_walkable[i] == walkable) continue;
                _walkable[i] = walkable;
                changed = true;
            }
            if (!changed) return;
            _walkableCount = walkable ? _walkable.Length : 0;
            _version++;
        }

        /// <summary>读取指定格的额外地形代价（不含基础 1）；越界返回 0。</summary>
        /// <param name="x">格 X。</param>
        /// <param name="y">格 Y。</param>
        /// <returns>额外代价增量（≥0）。</returns>
        public float GetExtraCost(int x, int y) => InBounds(x, y) ? _extraCost[y * _width + x] : 0f;

        /// <summary>设置指定格的额外地形代价增量（最终进入该格代价 = 基础步长 × (1 + extraCost)）。负值/非有限值按 0 处理；越界忽略。</summary>
        /// <param name="x">格 X。</param>
        /// <param name="y">格 Y。</param>
        /// <param name="extraCost">额外代价增量（≥0）。</param>
        public void SetExtraCost(int x, int y, float extraCost)
        {
            if (!InBounds(x, y)) return;
            if (!float.IsFinite(extraCost) || extraCost < 0f) extraCost = 0f;
            int index = y * _width + x;
            if (_extraCost[index] == extraCost) return;
            _extraCost[index] = extraCost;
            _version++;
        }

        /// <summary>格 (x, y) 左上角的世界坐标（不检查越界）。</summary>
        /// <param name="x">格 X。</param>
        /// <param name="y">格 Y。</param>
        /// <returns>世界坐标。</returns>
        public Vector2 CellToWorld(int x, int y) => new Vector2(_origin.X + x * _cellSize, _origin.Y + y * _cellSize);

        /// <summary>格 (x, y) 中心的世界坐标（不检查越界）。</summary>
        /// <param name="x">格 X。</param>
        /// <param name="y">格 Y。</param>
        /// <returns>世界坐标。</returns>
        public Vector2 CellCenter(int x, int y) => new Vector2(_origin.X + (x + 0.5f) * _cellSize, _origin.Y + (y + 0.5f) * _cellSize);

        /// <summary>世界坐标 → 格坐标（floor 取整；越界时返回 false）。</summary>
        /// <param name="world">世界坐标。</param>
        /// <param name="x">格 X（返回 false 时为 0）。</param>
        /// <param name="y">格 Y（返回 false 时为 0）。</param>
        /// <returns>格坐标在网格内为 true。</returns>
        public bool TryWorldToCell(Vector2 world, out int x, out int y)
        {
            if (!TryWorldToRawCell(world, out x, out y))
            {
                x = 0;
                y = 0;
                return false;
            }
            return InBounds(x, y);
        }

        /// <summary>世界坐标 → 格坐标（floor 取整；可能返回越界格；非有限坐标返回 NaN）。</summary>
        /// <param name="world">世界坐标。</param>
        /// <returns>格坐标（以 <see cref="Vector2"/> 承载整数格坐标）。</returns>
        public Vector2 WorldToCell(Vector2 world)
        {
            if (!float.IsFinite(world.X) || !float.IsFinite(world.Y)) return new Vector2(float.NaN, float.NaN);
            double fx = Math.Floor(((double)world.X - _origin.X) / _cellSize);
            double fy = Math.Floor(((double)world.Y - _origin.Y) / _cellSize);
            return new Vector2((float)fx, (float)fy);
        }

        /// <summary>世界坐标是否位于可走格内（越界/非有限坐标返回 false）。</summary>
        /// <param name="world">世界坐标。</param>
        /// <returns>在网格内且所在格可走为 true。</returns>
        public bool IsWalkableWorld(Vector2 world) => TryWorldToCell(world, out int x, out int y) && IsWalkable(x, y);

        /// <summary>
        /// 在 <paramref name="maxRadius"/> 格范围内寻找离 <paramref name="world"/> 最近的可走格。
        /// <para>候选范围：以 world 所在格为中心的 (2*maxRadius+1) 方形窗口（切比雪夫半径），并裁剪到网格内；
        /// 按 world 到格中心的欧氏距离由近到远排序；距离相同时 y 小优先、再 x 小优先。</para>
        /// </summary>
        /// <param name="world">世界坐标（可位于阻挡格或网格外）。</param>
        /// <param name="maxRadius">搜索半径（单位：格；≤0 时只检查 world 所在格）；负值返回 false。</param>
        /// <param name="x">命中的格 X；失败为 0。</param>
        /// <param name="y">命中的格 Y；失败为 0。</param>
        /// <returns>找到可走格为 true。</returns>
        public bool TryFindNearestWalkable(Vector2 world, int maxRadius, out int x, out int y)
        {
            x = 0;
            y = 0;
            if (maxRadius < 0 || !float.IsFinite(world.X) || !float.IsFinite(world.Y)) return false;
            double fx = Math.Floor(((double)world.X - _origin.X) / _cellSize);
            double fy = Math.Floor(((double)world.Y - _origin.Y) / _cellSize);
            double minX = Math.Max(0.0, fx - maxRadius);
            double maxX = Math.Min(_width - 1.0, fx + maxRadius);
            double minY = Math.Max(0.0, fy - maxRadius);
            double maxY = Math.Min(_height - 1.0, fy + maxRadius);
            if (minX > maxX || minY > maxY) return false;
            int x0 = (int)minX;
            int x1 = (int)maxX;
            int y0 = (int)minY;
            int y1 = (int)maxY;
            double bestDistanceSq = double.PositiveInfinity;
            int bestX = 0;
            int bestY = 0;
            bool found = false;
            for (int yy = y0; yy <= y1; yy++)
            {
                int row = yy * _width;
                for (int xx = x0; xx <= x1; xx++)
                {
                    if (!_walkable[row + xx]) continue;
                    Vector2 center = CellCenter(xx, yy);
                    double dx = (double)center.X - world.X;
                    double dy = (double)center.Y - world.Y;
                    double distanceSq = dx * dx + dy * dy;
                    // 严格小于：迭代按 y 升序、x 升序，等距时自然保留 y 小、再 x 小的候选。
                    if (distanceSq < bestDistanceSq)
                    {
                        bestDistanceSq = distanceSq;
                        bestX = xx;
                        bestY = yy;
                        found = true;
                    }
                }
            }
            if (!found) return false;
            x = bestX;
            y = bestY;
            return true;
        }

        /// <summary>两点之间是否有视线（世界坐标）；委托 <see cref="PathSmoother.HasLineOfSight(NavGrid, Vector2, Vector2, bool?)"/>（切角规则取本网格设置）。</summary>
        /// <param name="from">起点世界坐标。</param>
        /// <param name="to">终点世界坐标。</param>
        /// <returns>视线畅通为 true。</returns>
        public bool HasLineOfSight(Vector2 from, Vector2 to) => PathSmoother.HasLineOfSight(this, from, to);

        /// <summary>
        /// 调整网格尺寸。保留重叠区域（可走性与额外代价）；新格可走且额外代价为 0；
        /// <paramref name="preserve"/> 为 false 时全部按新格（可走、无额外代价）重建。无论是否实际变化，<see cref="Version"/> 自增。
        /// </summary>
        /// <param name="width">新宽度（格数，必须为正）。</param>
        /// <param name="height">新高度（格数，必须为正）。</param>
        /// <param name="preserve">是否保留重叠区域。</param>
        public void Resize(int width, int height, bool preserve = true)
        {
            if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width), "宽度必须为正整数。");
            if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height), "高度必须为正整数。");
            int oldWidth = _width;
            int oldHeight = _height;
            bool[] newWalkable = new bool[width * height];
            float[] newExtraCost = new float[width * height];
            if (preserve)
            {
                int copyWidth = Math.Min(oldWidth, width);
                int copyHeight = Math.Min(oldHeight, height);
                for (int y = 0; y < height; y++)
                {
                    int newRow = y * width;
                    int oldRow = y * oldWidth;
                    bool rowIn = y < copyHeight;
                    for (int x = 0; x < width; x++)
                    {
                        if (rowIn && x < copyWidth)
                        {
                            newWalkable[newRow + x] = _walkable[oldRow + x];
                            newExtraCost[newRow + x] = _extraCost[oldRow + x];
                        }
                        else
                        {
                            newWalkable[newRow + x] = true;
                        }
                    }
                }
            }
            else
            {
                Array.Fill(newWalkable, true);
            }
            _width = width;
            _height = height;
            _walkable = newWalkable;
            _extraCost = newExtraCost;
            int count = 0;
            for (int i = 0; i < _walkable.Length; i++)
            {
                if (_walkable[i]) count++;
            }
            _walkableCount = count;
            _version++;
        }

        /// <summary>深拷贝一份网格（含可走性、额外代价、配置与当前 <see cref="Version"/>）。</summary>
        /// <returns>独立副本。</returns>
        public NavGrid Clone() => new NavGrid(_width, _height, _cellSize, _origin, _allowDiagonal, _preventCornerCutting,
            (bool[])_walkable.Clone(), (float[])_extraCost.Clone(), _version);

        /// <summary>世界坐标 → 原始格坐标（可为越界格）；非有限或超出 int 范围返回 false。</summary>
        internal bool TryWorldToRawCell(Vector2 world, out int x, out int y)
        {
            x = 0;
            y = 0;
            if (!float.IsFinite(world.X) || !float.IsFinite(world.Y)) return false;
            double fx = Math.Floor(((double)world.X - _origin.X) / _cellSize);
            double fy = Math.Floor(((double)world.Y - _origin.Y) / _cellSize);
            if (fx < int.MinValue || fx > int.MaxValue || fy < int.MinValue || fy > int.MaxValue) return false;
            x = (int)fx;
            y = (int)fy;
            return true;
        }

        private static void ValidateCellSize(float cellSize)
        {
            if (!float.IsFinite(cellSize) || cellSize <= 0f)
                throw new ArgumentOutOfRangeException(nameof(cellSize), "格子大小（CellSize）必须为正的有限数。");
        }

        private static void ValidateOrigin(Vector2 origin)
        {
            if (!float.IsFinite(origin.X) || !float.IsFinite(origin.Y))
                throw new ArgumentOutOfRangeException(nameof(origin), "原点（Origin）必须为有限坐标。");
        }
    }
}