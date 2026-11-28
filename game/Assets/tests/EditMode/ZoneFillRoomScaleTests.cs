using System.Collections.Generic;
using EscapeFromWork.LevelGen;
using NUnit.Framework;
using UnityEngine;

namespace EscapeFromWork.Tests
{
    /// <summary>
    /// WP4a-cal2 门禁：区域内填充（ZoneFill）产出的房间尺度必须和"结构优先"目标一致。
    ///
    /// 构造流程与 <see cref="ZoneFillTests"/> 一致：旧管线先产出一份完整平面（提供 Envelope/Core/Stairs/
    /// Columns），清空 Rooms/Corridors/Landmarks 后用 ZonePartition.Split + ZoneConnect.Carve 重建区域，
    /// 再交给 ZoneFill.Fill 做区域内填充。
    ///
    /// cal2 口径（lead m00599）：只统计 <see cref="RoomType.Normal"/>；
    /// ① Normal 房 100% ≥ 56㎡；② 12 seed 汇总中位 ≥ 90㎡；③ 单层中位 ≥ 65㎡；
    /// ④ 直方图 56–113 [25,55]% / 113–200 [25,50]% / 200–400 [5,30]% / 400+ [0,15]%。
    /// 服务间（<see cref="RoomType.Riser"/>）不计入以上统计，但必须与 <see cref="ZoneFill.LastStats"/> 的
    /// Risers 计数一致 —— 那是 4d 接 FacilityGrammar 时要用的降级出口。
    /// </summary>
    public class ZoneFillRoomScaleTests
    {
        static readonly int[] Seeds = { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12 };

        static readonly Dictionary<int, FloorPlan> Cache = new Dictionary<int, FloorPlan>();

        static readonly Dictionary<int, int> StatsRisers = new Dictionary<int, int>();

        static FloorPlan Filled(int seed)
        {
            FloorPlan plan;
            if (Cache.TryGetValue(seed, out plan)) return plan;

            FloorSpec spec = FloorSpec.Default(seed);
            plan = FloorGenerator.Generate(spec);
            plan.Rooms.Clear();
            plan.Corridors.Clear();
            plan.Landmarks.Clear();
            ZonePartition.Split(plan, spec, new System.Random(seed * 4517 + 97), RaidThemePlan.Draw(seed));
            ZoneConnect.Carve(plan, new System.Random(seed * 4517 + 97));
            ZoneFill.Fill(plan, spec, new System.Random(seed * 7919 + 11));

            int risers = 0;
            List<ZoneFill.ZoneFillStats> stats = ZoneFill.LastStats;
            for (int i = 0; i < stats.Count; i++) risers += stats[i].Risers;
            StatsRisers[seed] = risers;

            Cache[seed] = plan;
            return plan;
        }

        class Sample
        {
            public readonly List<float> Areas = new List<float>();
            public readonly List<Room> Rooms = new List<Room>();
            public readonly List<float> PerFloorMedian = new List<float>();
            public readonly List<int> PerFloorNormal = new List<int>();
            public readonly List<int> PerFloorRisers = new List<int>();
        }

        static Sample Gather()
        {
            Sample s = new Sample();
            for (int i = 0; i < Seeds.Length; i++)
            {
                int seed = Seeds[i];
                FloorPlan plan = Filled(seed);
                List<float> floor = new List<float>();
                int risers = 0;
                for (int r = 0; r < plan.Rooms.Count; r++)
                {
                    Room room = plan.Rooms[r];
                    float a = RoomShape.AreaOf(room);
                    if (room.Type == RoomType.Normal)
                    {
                        floor.Add(a);
                        s.Areas.Add(a);
                        s.Rooms.Add(room);
                    }
                    else if (room.Type == RoomType.Riser)
                    {
                        // cal5：只有 Riser 算服务间；Storage 是临街畸形小间，不计入任何一侧。
                        risers++;
                    }
                }

                s.PerFloorMedian.Add(Median(floor));
                s.PerFloorNormal.Add(floor.Count);
                s.PerFloorRisers.Add(risers);

                Debug.Log("[ZFRSCALE] seed=" + seed
                    + " normal=" + floor.Count
                    + " risers=" + risers
                    + " median=" + Median(floor).ToString("F1")
                    + " b1=" + Share(floor, 56f, 113f).ToString("F3")
                    + " b2=" + Share(floor, 113f, 200f).ToString("F3")
                    + " b3=" + Share(floor, 200f, 400f).ToString("F3")
                    + " b4=" + Share(floor, 400f, 100000f).ToString("F3"));
                Debug.Log("[ZFGRAM] seed=" + seed + " zones=" + plan.ZoneRegions.Count + GrammarLine(plan));
            }
            return s;
        }

        /// <summary>每区一行：下标 / 语法 / 区域面积 / 该区 Normal 房数，用来判断是不是某个 grammar 主导了一层。</summary>
        static string GrammarLine(FloorPlan plan)
        {
            int[] count = new int[plan.ZoneRegions.Count];
            for (int r = 0; r < plan.Rooms.Count; r++)
            {
                Room room = plan.Rooms[r];
                if (room.Type != RoomType.Normal) continue;
                if (room.ZoneIndex < 0 || room.ZoneIndex >= count.Length) continue;
                count[room.ZoneIndex]++;
            }

            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < plan.ZoneRegions.Count; i++)
            {
                Zone z = plan.ZoneRegions[i];
                sb.Append(" z").Append(i)
                  .Append(":").Append(string.IsNullOrEmpty(z.Grammar) ? "?" : z.Grammar)
                  .Append(":").Append(z.Area.ToString("F0"))
                  .Append(":").Append(count[i]);
            }
            return sb.ToString();
        }

        static float Median(List<float> values)
        {
            List<float> copy = new List<float>(values);
            copy.Sort();
            int n = copy.Count;
            if (n == 0) return 0f;
            return n % 2 == 1 ? copy[n / 2] : (copy[n / 2 - 1] + copy[n / 2]) * 0.5f;
        }

        static float Share(List<float> values, float min, float max)
        {
            int hit = 0;
            for (int i = 0; i < values.Count; i++)
                if (values[i] >= min && values[i] < max) hit++;
            return values.Count == 0 ? 0f : (float)hit / values.Count;
        }

        [Test]
        public void NormalRooms_AreNeverSmallerThan56()
        {
            Sample s = Gather();
            Assert.Greater(s.Areas.Count, 300, "12 个种子合计至少 300 间 Normal 房才有统计意义");
            for (int i = 0; i < s.Areas.Count; i++)
            {
                Assert.GreaterOrEqual(s.Areas[i], 56f - 1e-3f,
                    "Normal 房必须 100% ≥ 56㎡，实际 " + s.Areas[i].ToString("F2") + "㎡");
            }
        }

        [Test]
        public void AggregateMedian_IsAtLeastNinety()
        {
            Sample s = Gather();
            float median = Median(s.Areas);
            Assert.GreaterOrEqual(median, 90f,
                "12 seed 汇总的房间面积中位应 ≥ 90㎡，实际 " + median.ToString("F1"));
        }

        [Test]
        public void PerFloorMedian_IsAtLeastSixtyFive()
        {
            Sample s = Gather();
            for (int i = 0; i < s.PerFloorMedian.Count; i++)
            {
                int seed = Seeds[i];
                Assert.GreaterOrEqual(s.PerFloorMedian[i], 65f,
                    "种子 " + seed + " 的单层中位应 ≥ 65㎡，实际 " + s.PerFloorMedian[i].ToString("F1")
                    + "（normal=" + s.PerFloorNormal[i] + "，语法：" + GrammarLine(Filled(seed)) + "）");
            }
        }

        [Test]
        public void AreaHistogram_MatchesCalibrationTargets()
        {
            Sample s = Gather();
            float b1 = Share(s.Areas, 56f, 113f);
            float b2 = Share(s.Areas, 113f, 200f);
            float b3 = Share(s.Areas, 200f, 400f);
            float b4 = Share(s.Areas, 400f, 100000f);

            Assert.That(b1, Is.InRange(0.25f, 0.55f), "56–113㎡ 应占 25–55%，实际 " + b1.ToString("F3"));
            Assert.That(b2, Is.InRange(0.25f, 0.50f), "113–200㎡ 应占 25–50%，实际 " + b2.ToString("F3"));
            Assert.That(b3, Is.InRange(0.05f, 0.30f), "200–400㎡ 应占 5–30%，实际 " + b3.ToString("F3"));
            Assert.That(b4, Is.InRange(0.00f, 0.15f), "400㎡+ 应占 0–15%，实际 " + b4.ToString("F3"));
        }

        [Test]
        public void RiserCounts_MatchFillStats()
        {
            Sample s = Gather();
            for (int i = 0; i < Seeds.Length; i++)
            {
                int seed = Seeds[i];
                int recorded;
                Assert.IsTrue(StatsRisers.TryGetValue(seed, out recorded), "种子 " + seed + " 没有采集到统计");
                Assert.AreEqual(s.PerFloorRisers[i], recorded,
                    "种子 " + seed + " 的 Riser 房间数与 ZoneFill.LastStats.Risers 不一致");
            }
        }
    }
}
