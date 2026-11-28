using System;
using System.Collections.Generic;

namespace EscapeFromWork.Rules
{
    /// <summary>
    /// 10×6 网格背包（M3「网格背包与负重」的规则层）。只管格子与重量/价值，不管 UI 与拾取表现。
    /// 负重 v1 = 装不下就拒绝（不做减速）；减速留给 Gameplay 读 WeightRatio。
    /// </summary>
    public sealed class GridInventory
    {
        private sealed class Placement
        {
            public ItemDef Def;
            public int Count;
            public int X;
            public int Y;
            public bool Rotated;
        }

        private readonly int _width;
        private readonly int _height;
        private readonly int[,] _cells; // 0 = 空，否则 = placements 下标 + 1
        private readonly List<Placement> _placements = new List<Placement>();

        /// <summary>默认 10 列 × 6 行、负重上限 25kg（占位）。</summary>
        public GridInventory(int width = 10, int height = 6, float maxWeightKg = 25f)
        {
            if (width <= 0 || height <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(width), "网格尺寸必须为正");
            }

            if (maxWeightKg <= 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(maxWeightKg), "负重上限必须为正");
            }

            _width = width;
            _height = height;
            _cells = new int[width, height];
            MaxWeightKg = maxWeightKg;
        }

        /// <summary>列数。</summary>
        public int Width => _width;

        /// <summary>行数。</summary>
        public int Height => _height;

        /// <summary>负重上限（kg）。</summary>
        public float MaxWeightKg { get; }

        /// <summary>当前总重（kg）。</summary>
        public float TotalWeight
        {
            get
            {
                float total = 0f;
                for (int i = 0; i < _placements.Count; i++)
                {
                    Placement p = _placements[i];
                    total += p.Def.WeightKg * p.Count;
                }

                return total;
            }
        }

        /// <summary>当前总价 = Σ Value × Count。</summary>
        public long TotalValue
        {
            get
            {
                long total = 0L;
                for (int i = 0; i < _placements.Count; i++)
                {
                    Placement p = _placements[i];
                    total += (long)p.Def.Value * p.Count;
                }

                return total;
            }
        }

        /// <summary>已占用格数。</summary>
        public int OccupiedCells
        {
            get
            {
                int used = 0;
                for (int y = 0; y < _height; y++)
                {
                    for (int x = 0; x < _width; x++)
                    {
                        if (_cells[x, y] != 0)
                        {
                            used++;
                        }
                    }
                }

                return used;
            }
        }

        /// <summary>负重占比（可能 &gt; 1），留给 Gameplay 做减速。</summary>
        public float WeightRatio => MaxWeightKg > 0f ? TotalWeight / MaxWeightKg : 0f;

        /// <summary>
        /// 能否把 count 件 def 放在 (x, y)（rotated 时宽高互换）。
        /// 目标格必须全空，或整块正好覆盖一个同 id 未满的堆叠（原地续堆）。
        /// </summary>
        public bool CanPlace(ItemDef def, int count, int x, int y, bool rotated)
        {
            if (def == null || count <= 0)
            {
                return false;
            }

            int w = rotated ? def.Height : def.Width;
            int h = rotated ? def.Width : def.Height;
            if (!Fits(x, y, w, h))
            {
                return false;
            }

            if (TotalWeight + def.WeightKg * count > MaxWeightKg + 1e-4f)
            {
                return false;
            }

            int mergeInto = -1;
            for (int dy = 0; dy < h; dy++)
            {
                for (int dx = 0; dx < w; dx++)
                {
                    int value = _cells[x + dx, y + dy];
                    if (value == 0)
                    {
                        continue;
                    }

                    int index = value - 1;
                    if (_placements[index].Def.Id != def.Id)
                    {
                        return false;
                    }

                    if (mergeInto >= 0 && mergeInto != index)
                    {
                        return false;
                    }

                    mergeInto = index;
                }
            }

            if (mergeInto < 0)
            {
                return true;
            }

            Placement target = _placements[mergeInto];
            if (target.X != x || target.Y != y || target.Rotated != rotated)
            {
                return false; // 只能在原堆叠自己的矩形上续堆
            }

            return target.Count + count <= target.Def.MaxStack;
        }

        /// <summary>放置 count 件 def；整块正好盖住同 id 未满堆叠时合并进去。</summary>
        public bool TryPlace(ItemDef def, int count, int x, int y, bool rotated)
        {
            if (!CanPlace(def, count, x, y, rotated))
            {
                return false;
            }

            int existing = _cells[x, y];
            if (existing != 0)
            {
                _placements[existing - 1].Count += count;
                return true;
            }

            int w = rotated ? def.Height : def.Width;
            int h = rotated ? def.Width : def.Height;
            _placements.Add(new Placement
            {
                Def = def,
                Count = count,
                X = x,
                Y = y,
                Rotated = rotated,
            });
            int index = _placements.Count - 1;
            for (int dy = 0; dy < h; dy++)
            {
                for (int dx = 0; dx < w; dx++)
                {
                    _cells[x + dx, y + dy] = index + 1;
                }
            }

            return true;
        }

        /// <summary>先补同 id 未满的堆叠，再按固定顺序扫描所有格子 × 两种朝向；整批放不下则不改动。</summary>
        public bool TryAdd(ItemDef def, int count)
        {
            if (def == null || count <= 0)
            {
                return false;
            }

            if (TotalWeight + def.WeightKg * count > MaxWeightKg + 1e-4f)
            {
                return false;
            }

            int remaining = count;
            for (int i = 0; i < _placements.Count && remaining > 0; i++)
            {
                Placement p = _placements[i];
                if (p.Def.Id != def.Id || p.Count >= p.Def.MaxStack)
                {
                    continue;
                }

                int merged = Math.Min(p.Def.MaxStack - p.Count, remaining);
                p.Count += merged;
                remaining -= merged;
            }

            while (remaining > 0)
            {
                if (!TryFindSlot(def, out int x, out int y, out bool rotated))
                {
                    return false;
                }

                int chunk = Math.Min(remaining, def.MaxStack);
                if (!TryPlace(def, chunk, x, y, rotated))
                {
                    return false;
                }

                remaining -= chunk;
            }

            return true;
        }

        /// <summary>按 id 移除 count 件，返回实际移除数（跨多个堆叠凑）。</summary>
        public int Remove(string itemId, int count)
        {
            if (string.IsNullOrEmpty(itemId) || count <= 0)
            {
                return 0;
            }

            int removed = 0;
            for (int i = 0; i < _placements.Count && removed < count; i++)
            {
                Placement p = _placements[i];
                if (p.Def.Id != itemId)
                {
                    continue;
                }

                int take = Math.Min(p.Count, count - removed);
                p.Count -= take;
                removed += take;
                if (p.Count == 0)
                {
                    RemovePlacement(i);
                    i--;
                }
            }

            return removed;
        }

        /// <summary>取走 (x, y) 所在的那一整摞；空格返回 null。</summary>
        public ItemStack? TakeAt(int x, int y)
        {
            ItemStack? stack = At(x, y);
            if (!stack.HasValue)
            {
                return null;
            }

            RemovePlacement(_cells[x, y] - 1);
            return stack;
        }

        /// <summary>把 (x, y) 所在的堆叠移到 (toX, toY)（rotated 时宽高互换）；目标格只能是它自己或空。</summary>
        public bool Move(int x, int y, int toX, int toY, bool rotated)
        {
            if (!InRange(x, y))
            {
                return false;
            }

            int value = _cells[x, y];
            if (value == 0)
            {
                return false;
            }

            int index = value - 1;
            Placement p = _placements[index];
            int w = rotated ? p.Def.Height : p.Def.Width;
            int h = rotated ? p.Def.Width : p.Def.Height;
            if (!Fits(toX, toY, w, h))
            {
                return false;
            }

            for (int dy = 0; dy < h; dy++)
            {
                for (int dx = 0; dx < w; dx++)
                {
                    int cell = _cells[toX + dx, toY + dy];
                    if (cell != 0 && cell - 1 != index)
                    {
                        return false;
                    }
                }
            }

            ClearCells(index);
            p.X = toX;
            p.Y = toY;
            p.Rotated = rotated;
            for (int dy = 0; dy < h; dy++)
            {
                for (int dx = 0; dx < w; dx++)
                {
                    _cells[toX + dx, toY + dy] = index + 1;
                }
            }

            return true;
        }

        /// <summary>某物品当前件数。</summary>
        public int CountOf(string itemId)
        {
            if (string.IsNullOrEmpty(itemId))
            {
                return 0;
            }

            int total = 0;
            for (int i = 0; i < _placements.Count; i++)
            {
                Placement p = _placements[i];
                if (p.Def.Id == itemId)
                {
                    total += p.Count;
                }
            }

            return total;
        }

        /// <summary>覆盖 (x, y) 的那一摞；空格返回 null。</summary>
        public ItemStack? At(int x, int y)
        {
            if (!InRange(x, y))
            {
                return null;
            }

            int value = _cells[x, y];
            if (value == 0)
            {
                return null;
            }

            Placement p = _placements[value - 1];
            return new ItemStack(p.Def, p.Count);
        }

        private bool TryFindSlot(ItemDef def, out int x, out int y, out bool rotated)
        {
            for (int pass = 0; pass < 2; pass++)
            {
                bool rot = pass == 1;
                int w = rot ? def.Height : def.Width;
                int h = rot ? def.Width : def.Height;
                for (int row = 0; row + h <= _height; row++)
                {
                    for (int column = 0; column + w <= _width; column++)
                    {
                        if (_cells[column, row] == 0 && CanPlace(def, 1, column, row, rot))
                        {
                            x = column;
                            y = row;
                            rotated = rot;
                            return true;
                        }
                    }
                }
            }

            x = 0;
            y = 0;
            rotated = false;
            return false;
        }

        private bool Fits(int x, int y, int w, int h)
        {
            return x >= 0 && y >= 0 && x + w <= _width && y + h <= _height;
        }

        private bool InRange(int x, int y)
        {
            return x >= 0 && y >= 0 && x < _width && y < _height;
        }

        private void ClearCells(int index)
        {
            Placement p = _placements[index];
            int w = p.Rotated ? p.Def.Height : p.Def.Width;
            int h = p.Rotated ? p.Def.Width : p.Def.Height;
            for (int dy = 0; dy < h; dy++)
            {
                for (int dx = 0; dx < w; dx++)
                {
                    _cells[p.X + dx, p.Y + dy] = 0;
                }
            }
        }

        private void RemovePlacement(int index)
        {
            ClearCells(index);
            _placements.RemoveAt(index);
            for (int y = 0; y < _height; y++)
            {
                for (int x = 0; x < _width; x++)
                {
                    int value = _cells[x, y];
                    if (value > 0 && value - 1 > index)
                    {
                        _cells[x, y] = value - 1;
                    }
                }
            }
        }
    }
}
