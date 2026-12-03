using System.Collections;
using EscapeFromWork.Gameplay;
using EscapeFromWork.Rules;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace EscapeFromWork.Tests
{
    public sealed class GoldMap01SmokeTests
    {
        static (GameObject root, GameObject player, HandcraftedRaidRuntime runtime) CreateRig()
        {
            var player = new GameObject("GoldSmokePlayer");
            var root = new GameObject("GoldSmokeRoot");
            HandcraftedMapMetadata meta = root.AddComponent<HandcraftedMapMetadata>();
            GoldMap01Blueprint.Build().ApplyMetadata(meta);

            HandcraftedRaidRuntime runtime = root.AddComponent<HandcraftedRaidRuntime>();
            runtime.ShowFloorHud = false;
            RaidSession session = root.AddComponent<RaidSession>();
            session.DebugKeys = false;

            runtime.Initialize(meta, player.transform, SpawnSide.Bottom, 0, 101);
            return (root, player, runtime);
        }

        [UnityTest]
        public IEnumerator HandcraftedRuntime_InitializesRaidSessionWithFourChannelsAndTwoGates()
        {
            var (root, player, runtime) = CreateRig();
            yield return null;

            Assert.IsNotNull(runtime.Session);
            Assert.IsNotNull(runtime.Session.Run);
            Assert.AreEqual(RaidPhase.Infiltration, runtime.Session.Run.Phase);
            Assert.AreEqual(4, runtime.Session.Channels.Count);
            Assert.AreEqual(2, runtime.Session.Gates.Count);

            for (int i = 0; i < runtime.Session.Channels.Count; i++)
            {
                string id = runtime.Session.Channels[i].ExtractionId;
                Assert.IsTrue(id.StartsWith("F3-") || id.StartsWith("F4-"),
                    "Bottom end channels should only spawn F3/F4 extractions, got: " + id);
            }

            Object.DestroyImmediate(root);
            Object.DestroyImmediate(player);
            yield return null;
        }

        [UnityTest]
        public IEnumerator HandcraftedRuntime_SyncsActiveFloorAcrossAllFourFloors()
        {
            var (root, player, runtime) = CreateRig();
            yield return null;

            float[] heights = { 0.1f, 4.3f, 8.5f, 12.7f };
            for (int i = 0; i < heights.Length; i++)
            {
                player.transform.position = new Vector3(36f, heights[i], 28f);
                yield return null;
                Assert.AreEqual(i, runtime.ActiveFloor);
                Assert.AreEqual(i, runtime.Session.Run.LocalFloor);
                Assert.IsTrue(runtime.Session.Run.HasVisitedFloor(i));
            }

            Object.DestroyImmediate(root);
            Object.DestroyImmediate(player);
            yield return null;
        }

        [UnityTest]
        public IEnumerator HandcraftedRuntime_GatePullUpdatesExtractionVisibility()
        {
            var (root, player, runtime) = CreateRig();
            yield return null;

            RunState run = runtime.Session.Run;
            Assert.AreEqual(ExtractionVisibility.Hidden, run.Visibility("F3-FireStair"));
            Assert.AreEqual(ExtractionVisibility.Hidden, run.Visibility("F3-Freight"));
            Assert.AreEqual(ExtractionVisibility.Hidden, run.Visibility("F4-RoofRappel"));
            Assert.AreEqual(ExtractionVisibility.VisibleUnusable, run.Visibility("F2-FireStair"));

            player.transform.position = new Vector3(4f, 12.7f, 6f);
            yield return null;
            Assert.AreEqual(ExtractionVisibility.VisibleUsable, run.Visibility("F4-RoofRappel"));

            Assert.IsTrue(run.PullGate(0));
            Assert.AreEqual(ExtractionVisibility.VisibleUsable, run.Visibility("F3-FireStair"));
            Assert.AreEqual(ExtractionVisibility.VisibleUsable, run.Visibility("F3-Freight"));
            Assert.AreEqual(ExtractionVisibility.VisibleUnusable, run.Visibility("F2-FireStair"));

            Object.DestroyImmediate(root);
            Object.DestroyImmediate(player);
            yield return null;
        }
    }
}
