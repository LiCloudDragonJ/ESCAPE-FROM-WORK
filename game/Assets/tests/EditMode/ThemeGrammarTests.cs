using System;
using System.Collections.Generic;
using EscapeFromWork.LevelGen;
using NUnit.Framework;
using UnityEngine;

namespace EscapeFromWork.Tests.EditMode
{
    /// <summary>
    /// WP3a 验收：区域主题池扩到 12 个、主题签名表、5 个新主题的设施映射。
    /// 这里只断言纯数据与纯查表逻辑，不碰平面图生成；切片主题预算（RaidThemePlan）
    /// 与区域语法库在后续提交里追加测试。
    /// </summary>
    public class ThemeGrammarTests
    {
        static readonly FloorTheme[] NewThemes =
        {
            FloorTheme.Logistics, FloorTheme.Utilities, FloorTheme.Control,
            FloorTheme.Infrastructure, FloorTheme.Living,
        };

        // ---- 主题池 -----------------------------------------------------------

        [Test]
        public void ThemeCatalog_CoversEveryEnumValueInOrder()
        {
            Array values = Enum.GetValues(typeof(FloorTheme));
            Assert.AreEqual(12, values.Length, "主题池应为 12 个");
            Assert.AreEqual(values.Length, ThemeCatalog.All.Length, "签名表条数应与枚举一致");
            for (int i = 0; i < ThemeCatalog.All.Length; i++)
            {
                Assert.AreEqual((FloorTheme)i, ThemeCatalog.All[i].Theme, "第 " + i + " 条的 Theme 与下标不一致");
                Assert.AreEqual(i, ThemeCatalog.IndexOf((FloorTheme)i), "IndexOf 与下标不一致");
                Assert.AreEqual(ThemeCatalog.All[i].Name, ThemeCatalog.Get((FloorTheme)i).Name, "Get 与表不一致");
            }
            Assert.AreEqual(-1, ThemeCatalog.IndexOf((FloorTheme)999), "未知枚举应返回 -1");
        }

        [Test]
        public void FloorTheme_OldValuesKeepTheirNumbers()
        {
            // 测试里存在 (FloorTheme)(seed % n) 这类转换：旧值只能保持，新值只能追加。
            Assert.AreEqual(0, (int)FloorTheme.Office);
            Assert.AreEqual(1, (int)FloorTheme.Admin);
            Assert.AreEqual(2, (int)FloorTheme.DataCenter);
            Assert.AreEqual(3, (int)FloorTheme.ColdChain);
            Assert.AreEqual(4, (int)FloorTheme.Manufacturing);
            Assert.AreEqual(5, (int)FloorTheme.Medical);
            Assert.AreEqual(6, (int)FloorTheme.Storage);
            Assert.AreEqual(7, (int)FloorTheme.Logistics);
            Assert.AreEqual(8, (int)FloorTheme.Utilities);
            Assert.AreEqual(9, (int)FloorTheme.Control);
            Assert.AreEqual(10, (int)FloorTheme.Infrastructure);
            Assert.AreEqual(11, (int)FloorTheme.Living);
        }

        static HashSet<string> MaterialSlots()
        {
            var slots = new HashSet<string>();
            foreach (FacilityKind kind in Enum.GetValues(typeof(FacilityKind)))
            {
                if (kind == FacilityKind.None) continue; // 哨兵没有自己的材质槽
                FacilityProfile p = FacilityGrammar.Get(kind);
                slots.Add(p.FloorMaterial);
                slots.Add(p.WallMaterial);
            }
            return slots;
        }

        [Test]
        public void ThemeProfiles_NamesAndMaterialsAreComplete()
        {
            HashSet<string> slots = MaterialSlots();
            for (int i = 0; i < ThemeCatalog.All.Length; i++)
            {
                ThemeProfile p = ThemeCatalog.All[i];
                Assert.IsFalse(string.IsNullOrEmpty(p.Name), p.Theme + " 缺中文名");
                Assert.IsTrue(slots.Contains(p.FloorMaterial),
                    p.Theme + " 地面材质不是已有槽位：" + p.FloorMaterial);
                Assert.IsTrue(slots.Contains(p.WallMaterial),
                    p.Theme + " 墙面材质不是已有槽位：" + p.WallMaterial);
                Assert.AreEqual(255, p.Accent.a, p.Theme + " 主色应为不透明");
            }
        }

        [Test]
        public void ThemeProfiles_AccentsAreDistinct()
        {
            for (int i = 0; i < ThemeCatalog.All.Length; i++)
            {
                for (int j = i + 1; j < ThemeCatalog.All.Length; j++)
                {
                    Assert.AreNotEqual(ThemeCatalog.All[i].Accent, ThemeCatalog.All[j].Accent,
                        ThemeCatalog.All[i].Theme + " 与 " + ThemeCatalog.All[j].Theme + " 主色重复");
                }
            }
        }

        [Test]
        public void ThemeProfiles_HavePlausibleLightAndValueAndDensity()
        {
            for (int i = 0; i < ThemeCatalog.All.Length; i++)
            {
                ThemeProfile p = ThemeCatalog.All[i];
                Assert.GreaterOrEqual(p.LightKelvin, 2700f, p.Theme + " 色温过低");
                Assert.LessOrEqual(p.LightKelvin, 6500f, p.Theme + " 色温过高");
                Assert.GreaterOrEqual(p.ValueTier, 0f, p.Theme + " 价值档越界");
                Assert.LessOrEqual(p.ValueTier, 1f, p.Theme + " 价值档越界");
                Assert.GreaterOrEqual(p.PropDensity, 0.15f, p.Theme + " 容器密度过低");
                Assert.LessOrEqual(p.PropDensity, 0.8f, p.Theme + " 容器密度过高");
            }
        }

        [Test]
        public void ThemeProfiles_LandmarkKindsWithinRange()
        {
            for (int i = 0; i < ThemeCatalog.All.Length; i++)
            {
                ThemeProfile p = ThemeCatalog.All[i];
                Assert.IsNotNull(p.LandmarkKinds, p.Theme + " 缺大厅表");
                Assert.GreaterOrEqual(p.LandmarkKinds.Length, 1, p.Theme + " 至少 1 个大厅");
                Assert.LessOrEqual(p.LandmarkKinds.Length, 3, p.Theme + " 最多 3 个大厅");
                for (int k = 0; k < p.LandmarkKinds.Length; k++)
                {
                    Assert.AreNotEqual(FacilityKind.None, p.LandmarkKinds[k], p.Theme + " 大厅表里不许出现哨兵");
                    for (int m = k + 1; m < p.LandmarkKinds.Length; m++)
                    {
                        Assert.AreNotEqual(p.LandmarkKinds[k], p.LandmarkKinds[m], p.Theme + " 大厅表重复");
                    }
                }
            }
        }

        [Test]
        public void ThemeProfiles_SignatureKindsWithinRange()
        {
            for (int i = 0; i < ThemeCatalog.All.Length; i++)
            {
                ThemeProfile p = ThemeCatalog.All[i];
                Assert.IsNotNull(p.SignatureKinds, p.Theme + " 缺签名设施");
                Assert.GreaterOrEqual(p.SignatureKinds.Length, 2, p.Theme + " 签名设施至少 2 个");
                Assert.LessOrEqual(p.SignatureKinds.Length, 4, p.Theme + " 签名设施最多 4 个");
                for (int k = 0; k < p.SignatureKinds.Length; k++)
                {
                    Assert.AreNotEqual(FacilityKind.None, p.SignatureKinds[k], p.Theme + " 签名设施里不许出现哨兵");
                    for (int m = k + 1; m < p.SignatureKinds.Length; m++)
                    {
                        Assert.AreNotEqual(p.SignatureKinds[k], p.SignatureKinds[m], p.Theme + " 签名设施重复");
                    }
                }
            }
        }

        [Test]
        public void ThemeProfiles_GrammarIdsAreDeclared()
        {
            for (int i = 0; i < ThemeCatalog.All.Length; i++)
            {
                ThemeProfile p = ThemeCatalog.All[i];
                Assert.IsNotNull(p.Grammars, p.Theme + " 缺语法表");
                Assert.GreaterOrEqual(p.Grammars.Length, 3, p.Theme + " 语法至少 3 套");
                for (int k = 0; k < p.Grammars.Length; k++)
                {
                    Assert.IsFalse(string.IsNullOrEmpty(p.Grammars[k]), p.Theme + " 语法 id 为空");
                    Assert.IsTrue(GrammarLibrary.Has(p.Grammars[k]),
                        p.Theme + " 引用了语法库里没有的语法：" + p.Grammars[k]);
                    for (int m = k + 1; m < p.Grammars.Length; m++)
                    {
                        Assert.AreNotEqual(p.Grammars[k], p.Grammars[m], p.Theme + " 语法 id 重复");
                    }
                }
            }
        }

        // ---- 设施映射 ---------------------------------------------------------

        static FloorPlan PlanWithZone(FloorTheme theme, float area)
        {
            var plan = new FloorPlan();
            plan.Zones.Add(new Zone
            {
                Rect = new RectF(0f, 0f, 60f, 60f),
                Name = theme.ToString(),
                Prototype = FloorPrototype.OpenOffice,
                Theme = theme,
            });
            plan.Rooms.Add(new Room
            {
                Rect = new RectF(0f, 0f, 12f, Mathf.Max(1f, area / 12f)),
                ZoneIndex = 0,
                Type = RoomType.Normal,
            });
            return plan;
        }

        [Test]
        public void FacilityGrammar_NewThemesUseTheirOwnKindSets()
        {
            var expected = new Dictionary<FloorTheme, FacilityKind[]>
            {
                { FloorTheme.Logistics, new[] { FacilityKind.LoadingDock, FacilityKind.Storage, FacilityKind.Workshop, FacilityKind.ControlRoom } },
                { FloorTheme.Utilities, new[] { FacilityKind.Substation, FacilityKind.TankRoom, FacilityKind.Riser, FacilityKind.PipeGallery } },
                { FloorTheme.Control, new[] { FacilityKind.ControlRoom, FacilityKind.ServerRoom, FacilityKind.Archive, FacilityKind.Riser } },
                { FloorTheme.Infrastructure, new[] { FacilityKind.PipeGallery, FacilityKind.Riser, FacilityKind.Storage, FacilityKind.Toilet } },
                { FloorTheme.Living, new[] { FacilityKind.LivingPod, FacilityKind.Toilet, FacilityKind.Storage, FacilityKind.Meeting } },
            };
            var areas = new[] { 40f, 120f, 400f };
            foreach (KeyValuePair<FloorTheme, FacilityKind[]> kv in expected)
            {
                for (int a = 0; a < areas.Length; a++)
                {
                    FloorPlan plan = PlanWithZone(kv.Key, areas[a]);
                    FacilityGrammar.Assign(plan, FloorSpec.Default(3));
                    CollectionAssert.Contains(kv.Value, plan.Rooms[0].Facility,
                        kv.Key + " 在 " + areas[a] + "㎡ 抽到了集合外设施 " + plan.Rooms[0].Facility);
                }
            }
        }

        [Test]
        public void FacilityGrammar_NewThemesHaveTheirOwnBiases()
        {
            Assert.AreEqual(0.70f, FacilityGrammar.ZoneStopPBias(FloorTheme.Logistics), 1e-4f);
            Assert.AreEqual(0.55f, FacilityGrammar.ZoneStopPBias(FloorTheme.Utilities), 1e-4f);
            Assert.AreEqual(0.42f, FacilityGrammar.ZoneStopPBias(FloorTheme.Control), 1e-4f);
            Assert.AreEqual(0.60f, FacilityGrammar.ZoneStopPBias(FloorTheme.Infrastructure), 1e-4f);
            Assert.AreEqual(1.35f, FacilityGrammar.ZoneStopPBias(FloorTheme.Living), 1e-4f);

            Assert.AreEqual(1.1f, FacilityGrammar.ZoneMinAreaScale(FloorTheme.Logistics), 1e-4f);
            Assert.AreEqual(1.3f, FacilityGrammar.ZoneMinAreaScale(FloorTheme.Utilities), 1e-4f);
            Assert.AreEqual(1.6f, FacilityGrammar.ZoneMinAreaScale(FloorTheme.Control), 1e-4f);
            Assert.AreEqual(1.1f, FacilityGrammar.ZoneMinAreaScale(FloorTheme.Infrastructure), 1e-4f);
            Assert.AreEqual(1.0f, FacilityGrammar.ZoneMinAreaScale(FloorTheme.Living), 1e-4f);
        }

        [Test]
        public void ThemeProfiles_EveryNewThemeHasSignatures()
        {
            for (int i = 0; i < NewThemes.Length; i++)
            {
                ThemeProfile p = ThemeCatalog.Get(NewThemes[i]);
                Assert.AreEqual(NewThemes[i], p.Theme);
                Assert.IsNotEmpty(p.Name);
            }
        }

        // ---- 区域语法库 -------------------------------------------------------

        [Test]
        public void GrammarLibrary_HasEightGrammarsInFixedOrder()
        {
            string[] expected = { "grid", "cubicle", "gallery", "strip", "span", "hall", "tilt+14", "tilt-9" };
            Assert.AreEqual(expected.Length, GrammarLibrary.All.Length, "语法库应为 8 套");
            for (int i = 0; i < expected.Length; i++)
            {
                Assert.AreEqual(expected[i], GrammarLibrary.All[i].Id, "第 " + i + " 套语法 id 与顺序不符");
                Assert.AreEqual(expected[i], GrammarLibrary.Get(expected[i]).Id);
                Assert.IsTrue(GrammarLibrary.Has(expected[i]));
            }
        }

        [Test]
        public void GrammarLibrary_ParametersAreLegal()
        {
            for (int i = 0; i < GrammarLibrary.All.Length; i++)
            {
                FloorGrammar g = GrammarLibrary.All[i];
                Assert.Greater(g.MinRoomArea, 0f, g.Id + " 最小面积应 > 0");
                Assert.Greater(g.MaxRoomArea, g.MinRoomArea, g.Id + " 最大面积应 > 最小面积");
                Assert.GreaterOrEqual(g.CorridorSpacing, 0f, g.Id + " 走廊间距不应为负");
                Assert.Greater(g.CorridorWidth, 0f, g.Id + " 走廊宽度应 > 0");
                Assert.LessOrEqual(Mathf.Abs(g.YawJitter), 20f * Mathf.Deg2Rad, g.Id + " 朝向抖动超过 ±20°");
                // span/hall 不出走廊：间距 0 但宽度仍填 2.7 是允许的组合。
                if (g.CorridorSpacing <= 0f)
                {
                    Assert.AreEqual(2.7f, g.CorridorWidth, 1e-4f, g.Id + " 无走廊语法的参考宽度应为 2.7");
                }
            }
        }

        [Test]
        public void GrammarLibrary_TiltGrammarsKeepTheirSigns()
        {
            Assert.AreEqual(14f * Mathf.Deg2Rad, GrammarLibrary.Get("tilt+14").YawJitter, 1e-4f);
            Assert.AreEqual(-9f * Mathf.Deg2Rad, GrammarLibrary.Get("tilt-9").YawJitter, 1e-4f);
            Assert.AreEqual(3f * Mathf.Deg2Rad, GrammarLibrary.Get("grid").YawJitter, 1e-4f);
        }

        [Test]
        public void GrammarLibrary_EveryGrammarIsReferencedBySomeTheme()
        {
            for (int i = 0; i < GrammarLibrary.All.Length; i++)
            {
                string id = GrammarLibrary.All[i].Id;
                bool used = false;
                for (int t = 0; t < ThemeCatalog.All.Length && !used; t++)
                {
                    string[] grammars = ThemeCatalog.All[t].Grammars;
                    for (int k = 0; k < grammars.Length; k++)
                    {
                        if (grammars[k] == id) { used = true; break; }
                    }
                }
                Assert.IsTrue(used, "语法 " + id + " 没有被任何主题引用");
            }
        }

        [Test]
        public void GrammarLibrary_GetUnknownThrowsInsteadOfFallingBack()
        {
            Assert.Throws<ArgumentException>(() => GrammarLibrary.Get("nope"));
            Assert.Throws<ArgumentException>(() => GrammarLibrary.Get(""));
            Assert.Throws<ArgumentException>(() => GrammarLibrary.Get(null));
            Assert.IsFalse(GrammarLibrary.Has("nope"));
            Assert.IsFalse(GrammarLibrary.Has("Grid"), "语法 id 区分大小写");
            Assert.IsFalse(GrammarLibrary.Has(null));
        }

        // ---- 整局主题预算（RaidThemePlan） -----------------------------------

        static string Signature(RaidThemePlan p)
        {
            var sb = new System.Text.StringBuilder();
            for (int f = 0; f < RaidThemePlan.FloorCount; f++)
            {
                sb.Append((int)p.Dominant[f]);
                for (int k = 1; k < p.Palette[f].Count; k++)
                {
                    sb.Append('/').Append((int)p.Palette[f][k]);
                }
                sb.Append('|');
            }
            return sb.ToString();
        }

        [Test]
        public void RaidThemePlan_DominantIsFourDistinctThemes()
        {
            for (int seed = 0; seed < 300; seed++)
            {
                RaidThemePlan plan = RaidThemePlan.Draw(seed);
                var seen = new HashSet<FloorTheme>();
                for (int f = 0; f < RaidThemePlan.FloorCount; f++)
                {
                    Assert.IsTrue(seen.Add(plan.Dominant[f]),
                        "seed " + seed + " 第 " + (f + 1) + " 层支配主题与前层重复：" + plan.Dominant[f]);
                }
            }
        }

        [Test]
        public void RaidThemePlan_PaletteIsThreeDistinctWithDominantFirst()
        {
            for (int seed = 0; seed < 300; seed++)
            {
                RaidThemePlan plan = RaidThemePlan.Draw(seed);
                for (int f = 0; f < RaidThemePlan.FloorCount; f++)
                {
                    List<FloorTheme> palette = plan.Palette[f];
                    Assert.AreEqual(RaidThemePlan.PaletteSize, palette.Count, "seed " + seed + " 调色板长度不对");
                    Assert.AreEqual(plan.Dominant[f], palette[0], "调色板第 0 位必须是该层支配主题");
                    Assert.AreEqual(palette.Count, new HashSet<FloorTheme>(palette).Count,
                        "seed " + seed + " 第 " + (f + 1) + " 层调色板内重复");
                }
            }
        }

        [Test]
        public void RaidThemePlan_ThemeAppearsInAtMostThreeFloors()
        {
            for (int seed = 0; seed < 300; seed++)
            {
                RaidThemePlan plan = RaidThemePlan.Draw(seed);
                var counts = new Dictionary<FloorTheme, int>();
                for (int f = 0; f < RaidThemePlan.FloorCount; f++)
                {
                    for (int k = 0; k < plan.Palette[f].Count; k++)
                    {
                        FloorTheme t = plan.Palette[f][k];
                        counts.TryGetValue(t, out int c);
                        counts[t] = c + 1;
                    }
                }
                foreach (KeyValuePair<FloorTheme, int> kv in counts)
                {
                    Assert.LessOrEqual(kv.Value, RaidThemePlan.PaletteCap,
                        "seed " + seed + " 主题 " + kv.Key + " 出现在 " + kv.Value + " 层调色板里");
                }
            }
        }

        [Test]
        public void RaidThemePlan_ExactlyTwoLandmarksFromDistinctKinds()
        {
            for (int seed = 0; seed < 300; seed++)
            {
                RaidThemePlan plan = RaidThemePlan.Draw(seed);
                int landmarks = 0;
                var kinds = new HashSet<FacilityKind>();
                for (int f = 0; f < RaidThemePlan.FloorCount; f++)
                {
                    if (!plan.HasLandmark(f)) continue;
                    landmarks++;
                    Assert.Less(f, RaidThemePlan.FloorCount - 1, "F4 不允许有地标");
                    FacilityKind kind = plan.FloorLandmark[f];
                    CollectionAssert.Contains(ThemeCatalog.Get(plan.Dominant[f]).LandmarkKinds, kind,
                        "seed " + seed + " 第 " + (f + 1) + " 层地标不在该层支配主题的大厅表里");
                    Assert.IsTrue(kinds.Add(kind), "seed " + seed + " 两层地标种类重复：" + kind);
                }
                Assert.AreEqual(2, landmarks, "seed " + seed + " 应恰好 2 层有地标");
                Assert.IsFalse(plan.HasLandmark(RaidThemePlan.FloorCount - 1), "F4 不允许有地标");
                Assert.IsFalse(plan.HasLandmark(-1));
                Assert.IsFalse(plan.HasLandmark(RaidThemePlan.FloorCount));
            }
        }

        [Test]
        public void RaidThemePlan_SameSeedGivesSameResult()
        {
            for (int seed = -7; seed < 9; seed++)
            {
                RaidThemePlan a = RaidThemePlan.Draw(seed);
                RaidThemePlan b = RaidThemePlan.Draw(seed);
                Assert.AreEqual(Signature(a), Signature(b), "seed " + seed + " 两次抽取不一致");
                for (int f = 0; f < RaidThemePlan.FloorCount; f++)
                {
                    Assert.AreEqual(a.FloorLandmark[f], b.FloorLandmark[f], "seed " + seed + " 地标不一致");
                }
            }
        }

        [Test]
        public void RaidThemePlan_DifferentSeedsMostlyDiffer()
        {
            const int seeds = 200;
            var signatures = new HashSet<string>();
            for (int seed = 0; seed < seeds; seed++) signatures.Add(Signature(RaidThemePlan.Draw(seed)));
            Assert.GreaterOrEqual(signatures.Count, (int)(seeds * 0.9f),
                "不同 seed 的 (dominant,palette) 组合重复太多：" + signatures.Count + "/" + seeds);
        }

        [Test]
        public void RaidThemePlan_DominantThemeChanceIsEven()
        {
            const int seeds = 2000;
            int themeCount = ThemeCatalog.All.Length;
            var first = new int[themeCount];
            var anywhere = new int[themeCount];
            for (int seed = 0; seed < seeds; seed++)
            {
                RaidThemePlan plan = RaidThemePlan.Draw(seed);
                first[(int)plan.Dominant[0]]++;
                for (int f = 0; f < RaidThemePlan.FloorCount; f++) anywhere[(int)plan.Dominant[f]]++;
            }
            for (int i = 0; i < themeCount; i++)
            {
                // 单层（F1）期望 2000/12≈166.7，落在 100..300。
                Assert.GreaterOrEqual(first[i], 100, "主题 " + (FloorTheme)i + " 作为 F1 支配主题只有 " + first[i] + " 次");
                Assert.LessOrEqual(first[i], 300, "主题 " + (FloorTheme)i + " 作为 F1 支配主题高达 " + first[i] + " 次");
                // 4 层合计期望 8000/12≈666.7（sd≈25），给 ±5σ。
                Assert.GreaterOrEqual(anywhere[i], 540, "主题 " + (FloorTheme)i + " 4 层合计只有 " + anywhere[i] + " 次");
                Assert.LessOrEqual(anywhere[i], 800, "主题 " + (FloorTheme)i + " 4 层合计高达 " + anywhere[i] + " 次");
            }
        }

        [Test]
        public void FloorSpec_DefaultHasNoRaidThemes()
        {
            Assert.IsNull(FloorSpec.Default(1).RaidThemes);
        }

        [Test]
        public void SlicePlanner_DeliversThemePlanToEveryFloor()
        {
            RaidPlan raid = SlicePlanner.Generate(1);
            Assert.AreEqual(RaidThemePlan.FloorCount, raid.Floors.Count);
            RaidThemePlan expected = RaidThemePlan.Draw(1);
            for (int i = 0; i < raid.Floors.Count; i++)
            {
                FloorSpec spec = raid.Floors[i].Spec;
                Assert.IsNotNull(spec.RaidThemes, "第 " + (i + 1) + " 层没有拿到主题预算");
                Assert.AreEqual(i, spec.FloorIndex);
                Assert.AreEqual(expected.Dominant[i], spec.RaidThemes.Dominant[i],
                    "第 " + (i + 1) + " 层的支配主题与 Draw(seed) 不一致");
            }
            // 同一局 4 层必须共用同一份预算（Palette/地标按层取，不能各层各抽一次）。
            Assert.AreSame(raid.Floors[0].Spec.RaidThemes, raid.Floors[3].Spec.RaidThemes);
        }
    }
}
