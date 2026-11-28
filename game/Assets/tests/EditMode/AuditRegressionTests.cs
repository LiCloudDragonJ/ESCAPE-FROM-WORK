using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using EscapeFromWork.LevelGen;
using NUnit.Framework;
using UnityEngine;

namespace EscapeFromWork.Tests
{
    /// <summary>
    /// WP2b 审计回归：seed 1..20 的结构指标 + 1m 行走栅格哈希。
    /// 基线（audit-seeds-1-20.txt）是改造前的输出，改造后每个整数字段必须逐个相等、
    /// 浮点误差 ≤ 1e-4、gridHash 必须完全一致。任何不一致都说明“输出不变”的重构被打破了。
    /// </summary>
    public class AuditRegressionTests
    {
        const int SeedFirst = 1;
        const int SeedLast = 20;
        const float FloatTolerance = 1e-4f;

        /// <summary>fixture 字段顺序（固定，空格分隔 key=value）。</summary>
        static readonly string[] FieldOrder =
        {
            "seed", "rooms", "corridors", "longest", "overlong", "missingSide", "maxGap", "deadEndCorr",
            "unattached", "deadEndRooms", "deadRatio", "cycleRank", "targetCycles", "skeleton", "endpoints",
            "sightCorr", "sightRoom", "sightMax", "sightSamples", "gridW", "gridH", "gridWalk", "gridHash",
        };

        static readonly string[] IntFields =
        {
            "seed", "rooms", "corridors", "overlong", "missingSide", "deadEndCorr", "unattached", "deadEndRooms",
            "cycleRank", "targetCycles", "skeleton", "endpoints", "sightSamples", "gridW", "gridH", "gridWalk",
        };

        static readonly string[] FloatFields = { "longest", "maxGap", "deadRatio", "sightCorr", "sightRoom", "sightMax" };

        static string FixturePath
        {
            get { return Path.Combine(Application.dataPath, "tests", "EditMode", "Fixtures", "audit-seeds-1-20.txt"); }
        }

        static int Int(Dictionary<string, string> f, string key, int seed, int lineNo)
        {
            string raw;
            if (!f.TryGetValue(key, out raw)) Assert.Fail(Where(seed, lineNo) + "缺少字段 " + key);
            int v;
            if (!int.TryParse(f[key], NumberStyles.Integer, CultureInfo.InvariantCulture, out v))
                Assert.Fail(Where(seed, lineNo) + "字段 " + key + " 不是整数: '" + f[key] + "'");
            return v;
        }

        static float Float(Dictionary<string, string> f, string key, int seed, int lineNo)
        {
            string raw;
            if (!f.TryGetValue(key, out raw)) Assert.Fail(Where(seed, lineNo) + "缺少字段 " + key);
            float v;
            if (!float.TryParse(f[key], NumberStyles.Float, CultureInfo.InvariantCulture, out v))
                Assert.Fail(Where(seed, lineNo) + "字段 " + key + " 不是浮点数: '" + f[key] + "'");
            return v;
        }

        static ulong ULong(Dictionary<string, string> f, string key, int seed, int lineNo)
        {
            string raw;
            if (!f.TryGetValue(key, out raw)) Assert.Fail(Where(seed, lineNo) + "缺少字段 " + key);
            ulong v;
            if (!ulong.TryParse(f[key], NumberStyles.Integer, CultureInfo.InvariantCulture, out v))
                Assert.Fail(Where(seed, lineNo) + "字段 " + key + " 不是 ulong: '" + f[key] + "'");
            return v;
        }

        static string Where(int seed, int lineNo)
        {
            return "seed=" + seed + "（fixture 行 " + lineNo + "）";
        }

        /// <summary>按固定顺序量一遍 seed 的全部字段，值已用 invariant culture 格式化。</summary>
        static Dictionary<string, string> Measure(int seed)
        {
            FloorPlan plan = FloorGenerator.Generate(FloorSpec.Default(seed));
            LevelAudit.FloorReport report = LevelAudit.AuditFloor(plan, true);
            FloorValidator.Grid grid = FloorValidator.BuildGrid(plan);

            // FNV-1a 64：把整张 1m 可走栅格压成一个数，任何一格变化都会翻掉哈希。
            int walk = 0;
            ulong hash = 1469598103934665603UL;
            for (int i = 0; i < grid.Walkable.Length; i++)
            {
                bool w = grid.Walkable[i];
                if (w) walk++;
                hash ^= w ? 1UL : 0UL;
                hash = unchecked(hash * 1099511628211UL);
            }

            Dictionary<string, string> f = new Dictionary<string, string>(FieldOrder.Length, StringComparer.Ordinal);
            f["seed"] = seed.ToString(CultureInfo.InvariantCulture);
            f["rooms"] = report.RoomCount.ToString(CultureInfo.InvariantCulture);
            f["corridors"] = plan.Corridors.Count.ToString(CultureInfo.InvariantCulture);
            f["longest"] = report.LongestCorridor.ToString("R", CultureInfo.InvariantCulture);
            f["overlong"] = report.OverlongCorridors.ToString(CultureInfo.InvariantCulture);
            f["missingSide"] = report.MissingSideExits.ToString(CultureInfo.InvariantCulture);
            f["maxGap"] = report.MaxLateralExitGap.ToString("R", CultureInfo.InvariantCulture);
            f["deadEndCorr"] = report.DeadEndCorridors.ToString(CultureInfo.InvariantCulture);
            f["unattached"] = report.UnattachedRooms.ToString(CultureInfo.InvariantCulture);
            f["deadEndRooms"] = report.DeadEndRooms.ToString(CultureInfo.InvariantCulture);
            f["deadRatio"] = report.DeadEndRoomRatio.ToString("R", CultureInfo.InvariantCulture);
            f["cycleRank"] = report.CycleRank.ToString(CultureInfo.InvariantCulture);
            f["targetCycles"] = report.TargetCycles.ToString(CultureInfo.InvariantCulture);
            f["skeleton"] = report.SkeletonCells.ToString(CultureInfo.InvariantCulture);
            f["endpoints"] = report.SkeletonEndpoints.ToString(CultureInfo.InvariantCulture);
            f["sightCorr"] = report.Sightlines.CorridorMax.ToString("R", CultureInfo.InvariantCulture);
            f["sightRoom"] = report.Sightlines.RoomMax.ToString("R", CultureInfo.InvariantCulture);
            f["sightMax"] = report.Sightlines.GlobalMax.ToString("R", CultureInfo.InvariantCulture);
            f["sightSamples"] = report.Sightlines.Samples.ToString(CultureInfo.InvariantCulture);
            f["gridW"] = grid.W.ToString(CultureInfo.InvariantCulture);
            f["gridH"] = grid.H.ToString(CultureInfo.InvariantCulture);
            f["gridWalk"] = walk.ToString(CultureInfo.InvariantCulture);
            f["gridHash"] = hash.ToString(CultureInfo.InvariantCulture);
            return f;
        }

        static string Format(Dictionary<string, string> f)
        {
            StringBuilder sb = new StringBuilder(256);
            for (int i = 0; i < FieldOrder.Length; i++)
            {
                if (i > 0) sb.Append(' ');
                string key = FieldOrder[i];
                if (!f.ContainsKey(key)) Assert.Fail("内部字段缺失: " + key);
                sb.Append(key).Append('=').Append(f[key]);
            }
            return sb.ToString();
        }

        static Dictionary<string, string> Parse(string line, int lineNo)
        {
            Dictionary<string, string> f = new Dictionary<string, string>(FieldOrder.Length, StringComparer.Ordinal);
            string[] parts = line.Split(' ');
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i];
                int eq = part.IndexOf('=');
                if (eq <= 0 || eq == part.Length - 1) Assert.Fail("fixture 行 " + lineNo + " 字段格式非法: '" + part + "'");
                string key = part.Substring(0, eq);
                if (f.ContainsKey(key)) Assert.Fail("fixture 行 " + lineNo + " 字段重复: " + key);
                f[key] = part.Substring(eq + 1);
            }
            return f;
        }

        static void CompareFields(int seed, int lineNo, Dictionary<string, string> expected, Dictionary<string, string> actual)
        {
            for (int i = 0; i < IntFields.Length; i++)
            {
                string key = IntFields[i];
                int e = Int(expected, key, seed, lineNo);
                int a = Int(actual, key, seed, lineNo);
                Assert.AreEqual(e, a, Where(seed, lineNo) + "整数字段 " + key + " 不等（基线 " + e + " / 现在 " + a + "）");
            }
            for (int i = 0; i < FloatFields.Length; i++)
            {
                string key = FloatFields[i];
                float e = Float(expected, key, seed, lineNo);
                float a = Float(actual, key, seed, lineNo);
                Assert.LessOrEqual(Mathf.Abs(a - e), FloatTolerance,
                    Where(seed, lineNo) + "浮点字段 " + key + " 偏差过大（基线 " + e.ToString("R", CultureInfo.InvariantCulture) +
                    " / 现在 " + a.ToString("R", CultureInfo.InvariantCulture) + "）");
            }
            ulong eh = ULong(expected, "gridHash", seed, lineNo);
            ulong ah = ULong(actual, "gridHash", seed, lineNo);
            Assert.AreEqual(eh, ah, Where(seed, lineNo) + "gridHash 不等（基线 " + eh + " / 现在 " + ah + "）");
        }

        [Test]
        public void Fixture_MatchesAudit()
        {
            string path = FixturePath;
            if (!File.Exists(path)) Assert.Fail("审计回归 fixture 缺失（先跑 Explicit 的 WriteFixture 生成基线）: " + path);

            string[] lines = File.ReadAllLines(path);
            if (lines.Length != SeedLast - SeedFirst + 1)
                Assert.Fail("fixture 行数应为 " + (SeedLast - SeedFirst + 1) + "（seed " + SeedFirst + ".." + SeedLast + "），实际 " +
                            lines.Length + " 行: " + path);

            Dictionary<int, string> bySeed = new Dictionary<int, string>(lines.Length);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0) Assert.Fail("fixture 第 " + (i + 1) + " 行为空: " + path);
                Dictionary<string, string> f = Parse(line, i + 1);
                int seed = Int(f, "seed", 0, i + 1);
                if (bySeed.ContainsKey(seed)) Assert.Fail("fixture 第 " + (i + 1) + " 行 seed=" + seed + " 重复");
                bySeed[seed] = line;
            }

            for (int seed = SeedFirst; seed <= SeedLast; seed++)
            {
                string baseline;
                if (!bySeed.TryGetValue(seed, out baseline)) Assert.Fail("fixture 缺少 seed=" + seed + " 的行: " + path);
                Dictionary<string, string> expected = Parse(baseline, 0);
                Dictionary<string, string> actual = Measure(seed);
                CompareFields(seed, 0, expected, actual);
            }
        }

        [Test, Explicit]
        public void WriteFixture()
        {
            List<string> lines = new List<string>(SeedLast - SeedFirst + 1);
            for (int seed = SeedFirst; seed <= SeedLast; seed++) lines.Add(Format(Measure(seed)));

            string path = FixturePath;
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);

            string text = string.Join("\n", lines.ToArray()) + "\n";
            File.WriteAllText(path, text, new UTF8Encoding(false));
            Debug.Log("[WP2b] 审计回归 fixture 已写入: " + path + " 行数=" + lines.Count);
            Assert.Pass("写出 " + lines.Count + " 行到 " + path);
        }
    }
}
