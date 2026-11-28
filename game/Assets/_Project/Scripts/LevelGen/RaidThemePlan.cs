using System.Collections.Generic;

namespace EscapeFromWork.LevelGen
{
    /// <summary>
    /// 整局的主题预算（WP3a）：4 层各自的支配主题、每层 3 套主题调色板、以及 2 层地标。
    /// 只做抽取与下发，不参与生成——平面图还是按 <see cref="FloorSpec"/> 的旧字段铺，
    /// 所以同一 seed 的几何与之前逐像素一致（WP3b 才会按它生成区域）。
    /// </summary>
    public class RaidThemePlan
    {
        /// <summary>整局固定 4 层。</summary>
        public const int FloorCount = 4;
        /// <summary>每层的主题调色板大小（含支配主题）。</summary>
        public const int PaletteSize = 3;
        /// <summary>同一主题在 4 层调色板里最多出现几次。</summary>
        public const int PaletteCap = 3;

        /// <summary>每层的支配主题，4 个互不相同。</summary>
        public FloorTheme[] Dominant = new FloorTheme[FloorCount];
        /// <summary>每层 3 套主题：下标 0 一定是该层 Dominant，同层内互不相同。</summary>
        public List<FloorTheme>[] Palette = new List<FloorTheme>[FloorCount];
        /// <summary>每层地标设施；没有地标的是哨兵 <see cref="FacilityKind.None"/>。</summary>
        public FacilityKind[] FloorLandmark = new FacilityKind[FloorCount];
        /// <summary>
        /// WP3d：每层区域的基准朝向（弧度，∈ [−4°, +4°]）。区域 Yaw = 基准 + 语法抖动（夹到 ±6°），
        /// 所以整层朝向不会各转各的；用独立 rng 抽，不动上面主题/地标的抽取顺序。
        /// </summary>
        public readonly float[] FloorBaseYaw = new float[FloorCount];

        public RaidThemePlan()
        {
            for (int f = 0; f < FloorCount; f++)
            {
                Palette[f] = new List<FloorTheme>(PaletteSize);
                FloorLandmark[f] = FacilityKind.None;
            }
        }

        public bool HasLandmark(int floor)
        {
            return floor >= 0 && floor < FloorCount && FloorLandmark[floor] != FacilityKind.None;
        }

        /// <summary>
        /// 按 seed 抽一整局主题预算。随机源只有 <see cref="System.Random"/>（不碰 SlicePlanner 的 rng），
        /// 所以同 seed 结果完全一致，且不影响任何既有生成输出。
        /// </summary>
        public static RaidThemePlan Draw(int seed)
        {
            RaidThemePlan plan = new RaidThemePlan();
            System.Random rng = new System.Random(unchecked(seed * 9283 + 61));
            int themeCount = ThemeCatalog.All.Length;

            // ① 支配主题：12 选 4（按洗牌取前 4 个，每套 4 元组合等概率），4 个互不相同。
            int[] shuffled = Shuffle(rng, themeCount);
            int[] used = new int[themeCount];
            for (int f = 0; f < FloorCount; f++)
            {
                plan.Dominant[f] = (FloorTheme)shuffled[f];
                used[shuffled[f]] = 1;
            }

            // ②③ 每层补 2 个不是支配主题的邻居主题；同层不重复、全局出现次数 ≤3。
            // 12 个主题要填 4×3=12 个槽、每主题上限 3，容量 36，贪心不会卡死。
            for (int f = 0; f < FloorCount; f++)
            {
                List<FloorTheme> palette = plan.Palette[f];
                palette.Add(plan.Dominant[f]);
                int[] pool = Shuffle(rng, themeCount);
                for (int k = 0; k < pool.Length && palette.Count < PaletteSize; k++)
                {
                    int idx = pool[k];
                    if (used[idx] >= PaletteCap) continue;
                    FloorTheme cand = (FloorTheme)idx;
                    if (palette.Contains(cand)) continue;
                    palette.Add(cand);
                    used[idx]++;
                }
            }

            // ④ 恰好 2 层有地标，只从 F1..F3 里挑（F4 是撤离终点层，不放地标）。
            DrawLandmarks(plan, rng);
            DrawBaseYaw(plan, seed);
            return plan;
        }

        /// <summary>
        /// WP3d：每层基准朝向 ∈ [−4°, +4°]。用独立 rng（不消耗主题 rng），
        /// 所以 Dominant/Palette/Landmark 的既有分布断言不会漂。
        /// </summary>
        static void DrawBaseYaw(RaidThemePlan plan, int seed)
        {
            System.Random yawRng = new System.Random(unchecked(seed * 6173 + 29));
            float maxDeg = 4f;
            float deg2rad = (float)(System.Math.PI / 180.0);
            for (int f = 0; f < FloorCount; f++)
                plan.FloorBaseYaw[f] = ((float)yawRng.NextDouble() * 2f - 1f) * maxDeg * deg2rad;
        }

        static void DrawLandmarks(RaidThemePlan plan, System.Random rng)
        {
            int[] order = Shuffle(rng, FloorCount - 1); // 只在 0..2（F1..F3）里挑
            int[][] pairs =
            {
                new[] { order[0], order[1] },
                new[] { order[0], order[2] },
                new[] { order[1], order[2] },
            };
            for (int p = 0; p < pairs.Length; p++)
            {
                FacilityKind[] a = ThemeCatalog.Get(plan.Dominant[pairs[p][0]]).LandmarkKinds;
                FacilityKind[] b = ThemeCatalog.Get(plan.Dominant[pairs[p][1]]).LandmarkKinds;
                int startA = rng.Next(a.Length);
                int startB = rng.Next(b.Length);
                for (int da = 0; da < a.Length; da++)
                {
                    FacilityKind kindA = a[(startA + da) % a.Length];
                    for (int db = 0; db < b.Length; db++)
                    {
                        FacilityKind kindB = b[(startB + db) % b.Length];
                        if (kindA == kindB) continue;
                        // 4 层里出现的地标种类互不相同：两层只各放一个，这里已经保证不相等。
                        plan.FloorLandmark[pairs[p][0]] = kindA;
                        plan.FloorLandmark[pairs[p][1]] = kindB;
                        return;
                    }
                }
            }
            // 3 个互不相同的支配主题里，最多只有一对"单一种类且相同"的地标表（如仓储/物流都是装卸区），
            // 另外两对一定解得开。走到这里说明数据表坏了，宁可抛也不要静默发一个没有地标的局。
            throw new System.InvalidOperationException("整局主题预算排不出两个互不相同的地标");
        }

        static int[] Shuffle(System.Random rng, int count)
        {
            int[] a = new int[count];
            for (int i = 0; i < count; i++) a[i] = i;
            for (int i = count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                int t = a[i];
                a[i] = a[j];
                a[j] = t;
            }
            return a;
        }
    }
}
