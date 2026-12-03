using System.Collections.Generic;
using EscapeFromWork.Gameplay;
using EscapeFromWork.Rules;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace EscapeFromWork.Tests
{
    public sealed class GoldMap01Tests
    {
        [Test]
        public void Blueprint_HasFourFloorsAndCompactPlayableArea()
        {
            GoldMap01Blueprint bp = GoldMap01Blueprint.Build();
            Assert.AreEqual(4, GoldMap01Blueprint.Floors);
            Assert.AreEqual(4.2f, GoldMap01Blueprint.FloorToFloor, 1e-4f);
            Assert.That(bp.PlayableAreaSqm, Is.InRange(12000f, 18000f));

            var holder = new GameObject("MetaProbe");
            try
            {
                HandcraftedMapMetadata meta = holder.AddComponent<HandcraftedMapMetadata>();
                bp.ApplyMetadata(meta);
                Assert.AreEqual(4, meta.FloorCount);
                Assert.AreEqual(new[] { 25, 26, 27, 28 }, meta.WorldFloors);
                Assert.AreEqual("25F", meta.FloorLabel(0));
                Assert.AreEqual("28F", meta.FloorLabel(3));
            }
            finally
            {
                Object.DestroyImmediate(holder);
            }
        }

        [Test]
        public void Blueprint_ZeroSingleDoorNormalRooms_AndAtLeastTwoWallSides()
        {
            GoldMap01Blueprint bp = GoldMap01Blueprint.Build();
            Assert.Greater(bp.Rooms.Count, 50);

            for (int i = 0; i < bp.Rooms.Count; i++)
            {
                MapRoomRecord r = bp.Rooms[i];
                Assert.GreaterOrEqual(r.DoorCount, 2, "Single-door room violation: " + r.Id);
                Assert.IsNotNull(r.WallDoors);
                Assert.GreaterOrEqual(r.WallDoors.Count, 2, "Missing WallDoors on " + r.Id);

                var sides = new HashSet<string>();
                for (int d = 0; d < r.WallDoors.Count; d++)
                {
                    if (r.WallDoors[d].Width > 0.1f) sides.Add(r.WallDoors[d].Side);
                }
                Assert.GreaterOrEqual(sides.Count, 2, "Doors must sit on >= 2 distinct walls: " + r.Id);
            }
        }

        [Test]
        public void Blueprint_AllRoomsMeetMinimumCombatScale()
        {
            GoldMap01Blueprint bp = GoldMap01Blueprint.Build();
            for (int i = 0; i < bp.Rooms.Count; i++)
            {
                MapRoomRecord r = bp.Rooms[i];
                float area = r.Rect.width * r.Rect.height;
                if (r.IsAtrium && r.FloorIndex == 2)
                {
                    // F3 中庭玻璃回廊扣除 16×12m 挑空洞口后仍 >= 56㎡
                    area -= 16f * 12f;
                }
                Assert.GreaterOrEqual(area, 56f, "Room smaller than 56 sqm: " + r.Id + " = " + area);
            }
        }

        [Test]
        public void Blueprint_HasSixStaggeredWalkableStairs_WithUpperCutouts()
        {
            GoldMap01Blueprint bp = GoldMap01Blueprint.Build();
            Assert.AreEqual(6, bp.Stairs.Count);

            for (int pairFloor = 0; pairFloor < 3; pairFloor++)
            {
                var pair = new List<MapStairRecord>();
                for (int i = 0; i < bp.Stairs.Count; i++)
                {
                    if (bp.Stairs[i].FromFloor == pairFloor && bp.Stairs[i].ToFloor == pairFloor + 1)
                        pair.Add(bp.Stairs[i]);
                }
                Assert.AreEqual(2, pair.Count, "Expected 2 stairs from floor " + pairFloor);
                float dist = Vector2.Distance(pair[0].Footprint.center, pair[1].Footprint.center);
                Assert.GreaterOrEqual(dist, 24f, "Same-pair stairs too close on floor " + pairFloor);
            }

            // 跨层楼梯必须错开 >= 10m
            for (int i = 0; i < bp.Stairs.Count; i++)
            {
                for (int j = 0; j < bp.Stairs.Count; j++)
                {
                    if (bp.Stairs[i].ToFloor != bp.Stairs[j].FromFloor) continue;
                    float stagger = Vector2.Distance(bp.Stairs[i].Footprint.center, bp.Stairs[j].Footprint.center);
                    Assert.GreaterOrEqual(stagger, 10f, "Stairs not staggered across floors: " + bp.Stairs[i].Id + " vs " + bp.Stairs[j].Id);
                }
            }

            for (int i = 0; i < bp.Stairs.Count; i++)
            {
                MapStairRecord s = bp.Stairs[i];
                Assert.LessOrEqual(s.SlopeDegrees, 35f);
                Assert.GreaterOrEqual(s.DoorSides.Length, 2);

                bool foundCutout = false;
                for (int v = 0; v < bp.Voids.Count; v++)
                {
                    if (bp.Voids[v].FloorIndex == s.ToFloor && bp.Voids[v].Rect.Overlaps(s.Footprint))
                    {
                        foundCutout = true;
                        break;
                    }
                }
                Assert.IsTrue(foundCutout, "Missing upper floor cutout for stair " + s.Id);
            }
        }

        [Test]
        public void Blueprint_HasF2F3AtriumVoid_AndAlignedElevator()
        {
            GoldMap01Blueprint bp = GoldMap01Blueprint.Build();

            MapVoidRecord atriumVoid = null;
            for (int i = 0; i < bp.Voids.Count; i++)
            {
                if (bp.Voids[i].FloorIndex == 2 && bp.Voids[i].Rect.width * bp.Voids[i].Rect.height >= 120f)
                {
                    atriumVoid = bp.Voids[i];
                    break;
                }
            }
            Assert.IsNotNull(atriumVoid, "Expected F3 atrium cutout >= 120 sqm");

            Assert.AreEqual(4, bp.ElevatorStops.Count);
            Vector2 refCenter = new Vector2(bp.ElevatorStops[0].Center.x, bp.ElevatorStops[0].Center.z);
            for (int f = 0; f < 4; f++)
            {
                Assert.AreEqual(f, bp.ElevatorStops[f].FloorIndex);
                Vector2 c = new Vector2(bp.ElevatorStops[f].Center.x, bp.ElevatorStops[f].Center.z);
                Assert.Less(Vector2.Distance(refCenter, c), 0.01f);
            }
        }

        [Test]
        public void Blueprint_ExtractionsAndGatesMatchTwoEndedRules()
        {
            GoldMap01Blueprint bp = GoldMap01Blueprint.Build();
            Assert.AreEqual(8, bp.Extractions.Count);
            Assert.AreEqual(2, bp.Gates.Count);

            int[] perFloor = new int[4];
            int bottomGated = 0, bottomFree = 0, bottomFinal = 0;
            int topGated = 0, topFree = 0, topFinal = 0;

            for (int i = 0; i < bp.Extractions.Count; i++)
            {
                MapExtractionRecord e = bp.Extractions[i];
                perFloor[e.FloorIndex]++;
                if (e.Owner == SpawnSide.Bottom)
                {
                    if (e.Gated) bottomGated++; else bottomFree++;
                    if (e.ClosesInFinalThreeMinutes) bottomFinal++;
                }
                else
                {
                    if (e.Gated) topGated++; else topFree++;
                    if (e.ClosesInFinalThreeMinutes) topFinal++;
                }
            }

            for (int f = 0; f < 4; f++) Assert.AreEqual(2, perFloor[f]);
            Assert.AreEqual(2, bottomGated);
            Assert.AreEqual(2, bottomFree);
            Assert.AreEqual(1, bottomFinal);
            Assert.AreEqual(2, topGated);
            Assert.AreEqual(2, topFree);
            Assert.AreEqual(1, topFinal);

            Assert.AreEqual(1, bp.Gates[0].FloorIndex);
            Assert.AreEqual(SpawnSide.Bottom, bp.Gates[0].Controls);
            Assert.AreEqual(2, bp.Gates[1].FloorIndex);
            Assert.AreEqual(SpawnSide.Top, bp.Gates[1].Controls);
        }

        [Test]
        public void Blueprint_SpawnsAreSeparatedAndClearOfFreeExtractions()
        {
            GoldMap01Blueprint bp = GoldMap01Blueprint.Build();
            var f1Spawns = new List<MapSpawnRecord>();
            var f4Spawns = new List<MapSpawnRecord>();
            for (int i = 0; i < bp.Spawns.Count; i++)
            {
                if (bp.Spawns[i].FloorIndex == 0 && bp.Spawns[i].Side == SpawnSide.Bottom) f1Spawns.Add(bp.Spawns[i]);
                if (bp.Spawns[i].FloorIndex == 3 && bp.Spawns[i].Side == SpawnSide.Top) f4Spawns.Add(bp.Spawns[i]);
            }

            Assert.GreaterOrEqual(f1Spawns.Count, 3);
            Assert.GreaterOrEqual(f4Spawns.Count, 3);
            AssertMinSpawnPairwise(f1Spawns, 30f);
            AssertMinSpawnPairwise(f4Spawns, 30f);

            for (int i = 0; i < bp.Extractions.Count; i++)
            {
                MapExtractionRecord e = bp.Extractions[i];
                if (e.Gated) continue;
                List<MapSpawnRecord> sameFloorOpposite = e.FloorIndex == 0 ? f1Spawns : f4Spawns;
                for (int s = 0; s < sameFloorOpposite.Count; s++)
                {
                    float d = Vector2.Distance(
                        new Vector2(e.Position.x, e.Position.z),
                        new Vector2(sameFloorOpposite[s].Position.x, sameFloorOpposite[s].Position.z));
                    Assert.GreaterOrEqual(d, 20f, "Free extraction too close to opposite spawn: " + e.Id);
                }
            }
        }

        [Test]
        public void Blueprint_AllPropPrefabsExist_AndClearOfVoidsAndStairs()
        {
            GoldMap01Blueprint bp = GoldMap01Blueprint.Build();
            Assert.GreaterOrEqual(bp.Props.Count, 90);

            var checkedPrefabs = new HashSet<string>();
            for (int i = 0; i < bp.Props.Count; i++)
            {
                GoldMap01Blueprint.PropDef p = bp.Props[i];
                Assert.That(p.Position.x, Is.InRange(0.2f, GoldMap01Blueprint.MapWidth - 0.2f));
                Assert.That(p.Position.z, Is.InRange(0.2f, GoldMap01Blueprint.MapDepth - 0.2f));

                Vector2 pt = new Vector2(p.Position.x, p.Position.z);
                for (int v = 0; v < bp.Voids.Count; v++)
                {
                    if (bp.Voids[v].FloorIndex == p.FloorIndex)
                    {
                        Assert.IsFalse(bp.Voids[v].Rect.Contains(pt), "Prop fell into void: " + p.PrefabId + " at " + pt);
                    }
                }
                for (int s = 0; s < bp.Stairs.Count; s++)
                {
                    MapStairRecord st = bp.Stairs[s];
                    if (st.FromFloor == p.FloorIndex || st.ToFloor == p.FloorIndex)
                    {
                        Assert.IsFalse(st.Footprint.Contains(pt), "Prop overlaps stairwell: " + p.PrefabId + " at " + pt);
                    }
                }

                if (checkedPrefabs.Add(p.PrefabId))
                {
                    string path = "Assets/_Project/Prefabs/Props/" + p.PrefabId + ".prefab";
                    GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    Assert.IsNotNull(prefab, "Missing prefab asset: " + path);
                }
            }
        }

        [Test]
        public void Blueprint_ContainerAnchorsFollowUShapedValueField()
        {
            GoldMap01Blueprint bp = GoldMap01Blueprint.Build();
            Assert.GreaterOrEqual(bp.ContainerAnchors.Count, 32);

            int[] counts = new int[4];
            float midSum = 0f;
            int midCount = 0;
            float endSum = 0f;
            int endCount = 0;

            for (int i = 0; i < bp.ContainerAnchors.Count; i++)
            {
                MapContainerAnchor a = bp.ContainerAnchors[i];
                counts[a.FloorIndex]++;
                if (a.FloorIndex == 1 || a.FloorIndex == 2)
                {
                    midSum += a.ValueTier;
                    midCount++;
                }
                else
                {
                    endSum += a.ValueTier;
                    endCount++;
                }
            }

            for (int f = 0; f < 4; f++) Assert.GreaterOrEqual(counts[f], 8);
            Assert.Greater(midSum / midCount, endSum / endCount, "Middle floors must yield higher average value tier than end floors.");
        }

        [Test]
        public void Blueprint_CorridorSegmentsStayWithinThirtyMeters()
        {
            GoldMap01Blueprint bp = GoldMap01Blueprint.Build();
            for (int i = 0; i < bp.Corridors.Count; i++)
            {
                MapCorridorRecord c = bp.Corridors[i];
                float longest = Mathf.Max(c.Rect.width, c.Rect.height);
                Assert.LessOrEqual(longest, 30f, "Corridor longer than 30m: " + c.Name);
            }
        }

        static void AssertMinSpawnPairwise(List<MapSpawnRecord> spawns, float minDist)
        {
            for (int i = 0; i < spawns.Count; i++)
            {
                for (int j = i + 1; j < spawns.Count; j++)
                {
                    float d = Vector2.Distance(
                        new Vector2(spawns[i].Position.x, spawns[i].Position.z),
                        new Vector2(spawns[j].Position.x, spawns[j].Position.z));
                    Assert.GreaterOrEqual(d, minDist, "Spawns too close: " + spawns[i].Id + " vs " + spawns[j].Id);
                }
            }
        }
    }
}
