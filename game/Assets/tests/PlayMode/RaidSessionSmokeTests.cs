using System.Collections;
using EscapeFromWork.Gameplay;
using EscapeFromWork.LevelGen;
using EscapeFromWork.Rules;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace EscapeFromWork.Tests
{
    public sealed class RaidSessionSmokeTests
    {
        [UnityTest]
        public IEnumerator RaidSession_InitializesFromPlanAndTicks()
        {
            var go = new GameObject("RaidSessionSmoke");
            var session = go.AddComponent<RaidSession>();
            session.DebugKeys = false;

            RaidPlan raid = SlicePlanner.Generate(1);
            session.InitializeFrom(raid, SpawnSide.Bottom);
            yield return null;

            Assert.IsNotNull(session.Run);
            Assert.AreEqual(1, session.Run.MemberCount);
            Assert.AreEqual(RaidPhase.Infiltration, session.Run.Phase);
            Assert.That(session.Run.TimeRemaining, Is.EqualTo(1800f).Within(1.5f));

            session.Run.Tick(360f);
            Assert.AreEqual(RaidPhase.Sweep, session.Run.Phase);

            for (int i = 0; i < 20 && session.Run.Local.Vitals.State != VitalState.Downed; i++)
            {
                session.Run.DamageTo("local", new DamagePacket(35f, AmmoTier.T2, HitZone.Thorax));
            }
            Assert.AreEqual(VitalState.Downed, session.Run.Local.Vitals.State);
            Assert.IsFalse(session.Run.Local.Vitals.CanShoot);

            Object.DestroyImmediate(go);
            yield return null;
        }

        [UnityTest]
        public IEnumerator RaidSession_SpawnsFourChannelsAndTwoGates()
        {
            var go = new GameObject("RaidSessionSmoke");
            var session = go.AddComponent<RaidSession>();
            session.DebugKeys = false;

            RaidPlan raid = SlicePlanner.Generate(1);
            session.InitializeFrom(raid, SpawnSide.Bottom);
            yield return null;

            Assert.AreEqual(4, session.Channels.Count);
            Assert.AreEqual(2, session.Gates.Count);

            for (int i = 0; i < session.Channels.Count; i++)
            {
                string id = session.Channels[i].ExtractionId;
                PlannedExtraction match = null;
                for (int j = 0; j < raid.Extraction.Points.Count; j++)
                {
                    if (raid.Extraction.Points[j].Id == id) { match = raid.Extraction.Points[j]; break; }
                }
                Assert.IsNotNull(match, "未知的撤离点 Id: " + id);
                Assert.AreEqual(SpawnEnd.Bottom, match.OwnerEnd);
            }

            bool sawBottom = false;
            bool sawTop = false;
            for (int i = 0; i < session.Gates.Count; i++)
            {
                int gateId = session.Gates[i].GateId;
                ExtractionGate match = null;
                for (int j = 0; j < raid.Extraction.Gates.Count; j++)
                {
                    if (raid.Extraction.Gates[j].Id == gateId) { match = raid.Extraction.Gates[j]; break; }
                }
                Assert.IsNotNull(match, "未知的闸 Id: " + gateId);
                if (match.ControlsEnd == SpawnEnd.Bottom) sawBottom = true; else sawTop = true;
            }
            Assert.IsTrue(sawBottom && sawTop, "两个闸应分别控制两端");

            Object.DestroyImmediate(go);
            yield return null;
        }
    }
}
