using System;
using System.Collections.Generic;
using EscapeFromWork.Rules;
using NUnit.Framework;

namespace EscapeFromWork.Tests
{
    /// <summary>
    /// 一局规则（30 分钟 / 撤离点揭示 / 拉闸 / 电梯卡 / 倒地救援 / 灭队）。
    /// 用手写描述结构，不碰生成器，几何进了再单独测。
    /// </summary>
    public sealed class RunStateTests
    {
        private static RunState NewRun(SpawnSide localSide, int seed, params string[] memberIds)
        {
            RunConfig cfg = new RunConfig
            {
                LocalSide = localSide,
                Rng = new Random(seed),
            };

            List<ExtractionDescriptor> points = new List<ExtractionDescriptor>
            {
                new ExtractionDescriptor
                {
                    Id = "F1-free", FloorIndex = 0, Owner = SpawnSide.Bottom,
                    ChannelSeconds = 20f, ClosesInFinalThreeMinutes = true, Label = "F1 · 消防梯 · F1端",
                },
                new ExtractionDescriptor
                {
                    Id = "F3-gated", FloorIndex = 2, Owner = SpawnSide.Bottom,
                    Gated = true, GateId = 1, ChannelSeconds = 25f, Label = "F3 · 货梯 · F1端",
                },
                new ExtractionDescriptor
                {
                    Id = "F4-free", FloorIndex = 3, Owner = SpawnSide.Top,
                    ChannelSeconds = 30f, ClosesInFinalThreeMinutes = true, Label = "F4 · 索降 · F4端",
                },
                new ExtractionDescriptor
                {
                    Id = "F2-gated", FloorIndex = 1, Owner = SpawnSide.Top,
                    Gated = true, GateId = 2, ChannelSeconds = 25f, Label = "F2 · 擦窗机 · F4端",
                },
            };

            List<GateDescriptor> gates = new List<GateDescriptor>
            {
                new GateDescriptor { Id = 1, FloorIndex = 2, Controls = SpawnSide.Bottom },
                new GateDescriptor { Id = 2, FloorIndex = 1, Controls = SpawnSide.Top },
            };

            RunState run = new RunState(cfg, points, gates);
            for (int i = 0; i < memberIds.Length; i++)
            {
                run.AddMember(memberIds[i], 1);
            }

            run.Start();
            return run;
        }

        private static bool Has(RunState run, RaidEventKind kind)
        {
            for (int i = 0; i < run.Events.Count; i++)
            {
                if (run.Events[i].Kind == kind)
                {
                    return true;
                }
            }

            return false;
        }

        private static int Count(RunState run, RaidEventKind kind)
        {
            int count = 0;
            for (int i = 0; i < run.Events.Count; i++)
            {
                if (run.Events[i].Kind == kind)
                {
                    count++;
                }
            }

            return count;
        }

        private static DamagePacket Hit(float hp)
        {
            return new DamagePacket(hp, AmmoTier.T1, HitZone.Leg);
        }

        [Test]
        public void Clock_EntersClosingPhaseAt28Min()
        {
            RunState run = NewRun(SpawnSide.Bottom, 1, "a");
            run.Tick(1679f);
            Assert.That(run.Phase, Is.EqualTo(RaidPhase.Extraction));
            run.Tick(2f);
            Assert.That(run.Phase, Is.EqualTo(RaidPhase.Closing));
        }

        [Test]
        public void FinalClosure_ClosesOneFreePointPerEndAt27Min()
        {
            RunState run = NewRun(SpawnSide.Bottom, 2, "a");
            Assert.That(run.Availability("F1-free"), Is.EqualTo(ExtractionAvailability.Usable));
            run.Tick(1620f);
            Assert.That(Has(run, RaidEventKind.FinalClosure), Is.True);
            Assert.That(run.Availability("F1-free"), Is.EqualTo(ExtractionAvailability.ClosedFinal));
            Assert.That(run.Availability("F3-gated"), Is.EqualTo(ExtractionAvailability.GateNotPulled), "拉闸点不受最终关闭影响");
        }

        [Test]
        public void LastWarning_RaisesOnce()
        {
            RunState run = NewRun(SpawnSide.Bottom, 3, "a");
            run.Tick(1670f);
            Assert.That(Count(run, RaidEventKind.LastWarning), Is.EqualTo(0));
            run.Tick(11f);
            Assert.That(Count(run, RaidEventKind.LastWarning), Is.EqualTo(1));
            run.Tick(30f);
            Assert.That(Count(run, RaidEventKind.LastWarning), Is.EqualTo(1), "警告只播一次");
        }

        [Test]
        public void Gate_PullActivatesGatedPointsAndRaises()
        {
            RunState run = NewRun(SpawnSide.Bottom, 4, "a");
            Assert.That(run.PullGate(1), Is.True);
            Assert.That(run.IsGatePulled(1), Is.True);
            Assert.That(run.Availability("F3-gated"), Is.EqualTo(ExtractionAvailability.Usable));
            Assert.That(run.PullGate(1), Is.False, "重复拉闸无效");
            Assert.That(Has(run, RaidEventKind.GatePulled), Is.True);
        }

        [Test]
        public void GatedPoint_NotUsableBeforeGate()
        {
            RunState run = NewRun(SpawnSide.Bottom, 5, "a");
            Assert.That(run.Availability("F3-gated"), Is.EqualTo(ExtractionAvailability.GateNotPulled));
            Assert.That(run.IsUsable("F3-gated"), Is.False);
        }

        [Test]
        public void OpponentEndPoints_NeverUsable()
        {
            RunState run = NewRun(SpawnSide.Bottom, 6, "a");
            run.PullGate(2);
            run.VisitFloor(1);
            run.VisitFloor(3);
            Assert.That(run.Availability("F4-free"), Is.EqualTo(ExtractionAvailability.NotYourEnd));
            Assert.That(run.Availability("F2-gated"), Is.EqualTo(ExtractionAvailability.NotYourEnd));
        }

        [Test]
        public void OpponentFreePoints_AlwaysHidden()
        {
            RunState run = NewRun(SpawnSide.Bottom, 7, "a");
            Assert.That(run.Visibility("F4-free"), Is.EqualTo(ExtractionVisibility.Hidden));
            run.VisitFloor(3);
            Assert.That(run.Visibility("F4-free"), Is.EqualTo(ExtractionVisibility.Hidden), "对端免费点不开图");
        }

        [Test]
        public void OpponentGatedPoints_VisibleButUnusable()
        {
            RunState run = NewRun(SpawnSide.Bottom, 8, "a");
            Assert.That(run.Visibility("F2-gated"), Is.EqualTo(ExtractionVisibility.VisibleUnusable));
            run.PullGate(2);
            Assert.That(run.Visibility("F2-gated"), Is.EqualTo(ExtractionVisibility.VisibleUnusable), "对端拉闸点仍不可用");
        }

        [Test]
        public void OwnFreePoint_HiddenUntilFloorVisited()
        {
            RunState run = NewRun(SpawnSide.Bottom, 9, "a");
            Assert.That(run.Visibility("F1-free"), Is.EqualTo(ExtractionVisibility.Hidden));
            run.VisitFloor(0);
            Assert.That(run.HasVisitedFloor(0), Is.True);
            Assert.That(run.Visibility("F1-free"), Is.EqualTo(ExtractionVisibility.VisibleUsable));
        }

        [Test]
        public void Channel_CompletesAndSetsExtracted()
        {
            RunState run = NewRun(SpawnSide.Bottom, 10, "a");
            run.VisitFloor(0);
            Assert.That(run.BeginChannel("a", "F1-free"), Is.True);
            Assert.That(run.ChannelProgress("a"), Is.EqualTo(0f));
            run.Tick(20f);
            Assert.That(run.MemberAt(0).Extracted, Is.True);
            Assert.That(run.MemberAt(0).ChannelId, Is.Null);
            Assert.That(run.Outcome, Is.EqualTo(RaidOutcome.Extracted));
            Assert.That(run.IsOver, Is.True);
            Assert.That(Has(run, RaidEventKind.ChannelCompleted), Is.True);
        }

        [Test]
        public void Channel_CancelResetsProgress()
        {
            RunState run = NewRun(SpawnSide.Bottom, 11, "a");
            run.VisitFloor(0);
            Assert.That(run.BeginChannel("a", "F1-free"), Is.True);
            run.Tick(5f);
            Assert.That(run.ChannelProgress("a"), Is.EqualTo(5f).Within(1e-4f));
            run.CancelChannel("a");
            Assert.That(run.ChannelProgress("a"), Is.EqualTo(0f));
            Assert.That(run.MemberAt(0).ChannelId, Is.Null);
            Assert.That(Has(run, RaidEventKind.ChannelCancelled), Is.True);
        }

        [Test]
        public void Channel_InterruptedByDamage()
        {
            RunState run = NewRun(SpawnSide.Bottom, 12, "a");
            run.VisitFloor(0);
            Assert.That(run.BeginChannel("a", "F1-free"), Is.True);
            run.Tick(2f);
            run.DamageTo("a", Hit(5f));
            Assert.That(run.MemberAt(0).ChannelId, Is.Null);
            Assert.That(run.ChannelProgress("a"), Is.EqualTo(0f));
            Assert.That(Has(run, RaidEventKind.ChannelCancelled), Is.True);
        }

        [Test]
        public void Channel_RefusedWhileDowned()
        {
            RunState run = NewRun(SpawnSide.Bottom, 13, "a");
            run.VisitFloor(0);
            run.DamageTo("a", Hit(500f));
            Assert.That(run.MemberAt(0).Vitals.State, Is.EqualTo(VitalState.Downed));
            Assert.That(run.BeginChannel("a", "F1-free"), Is.False);
        }

        [Test]
        public void Channel_RefusedAfterRaidOver()
        {
            RunState run = NewRun(SpawnSide.Bottom, 14, "a");
            run.VisitFloor(0);
            run.Tick(1800f);
            Assert.That(run.IsOver, Is.True);
            Assert.That(run.BeginChannel("a", "F1-free"), Is.False);
        }

        [Test]
        public void Timeout_WhenClockEnds()
        {
            RunState run = NewRun(SpawnSide.Bottom, 15, "a");
            run.Tick(1799f);
            Assert.That(run.IsOver, Is.False);
            run.Tick(2f);
            Assert.That(run.Outcome, Is.EqualTo(RaidOutcome.Timeout));
            Assert.That(run.IsOver, Is.True);
            Assert.That(run.TimeRemaining, Is.EqualTo(0f));
        }

        [Test]
        public void SoloDowned_BleedsOutToDead()
        {
            RunState run = NewRun(SpawnSide.Bottom, 16, "a");
            run.DamageTo("a", Hit(500f));
            Assert.That(run.MemberAt(0).Vitals.State, Is.EqualTo(VitalState.Downed));
            Assert.That(run.Outcome, Is.EqualTo(RaidOutcome.None));
            run.Tick(60f);
            Assert.That(run.MemberAt(0).Vitals.State, Is.EqualTo(VitalState.Dead));
            Assert.That(run.Outcome, Is.EqualTo(RaidOutcome.Dead));
            Assert.That(Has(run, RaidEventKind.MemberDied), Is.True);
        }

        [Test]
        public void TeamWipe_AllDownedKillsTeam()
        {
            RunState run = NewRun(SpawnSide.Bottom, 17, "a", "b");
            run.DamageTo("a", Hit(500f));
            Assert.That(run.MemberAt(1).Vitals.State, Is.EqualTo(VitalState.Alive));
            run.DamageTo("b", Hit(500f));
            Assert.That(run.MemberAt(0).Vitals.State, Is.EqualTo(VitalState.Dead));
            Assert.That(run.MemberAt(1).Vitals.State, Is.EqualTo(VitalState.Dead));
            Assert.That(Has(run, RaidEventKind.TeamWiped), Is.True);
            Assert.That(run.Outcome, Is.EqualTo(RaidOutcome.Dead));
        }

        [Test]
        public void TeamWipe_DoesNotTriggerWhileOneAlive()
        {
            RunState run = NewRun(SpawnSide.Bottom, 18, "a", "b");
            run.DamageTo("b", Hit(500f));
            Assert.That(Has(run, RaidEventKind.TeamWiped), Is.False);
            Assert.That(run.MemberAt(1).Vitals.State, Is.EqualTo(VitalState.Downed));
            Assert.That(run.MemberAt(0).Vitals.State, Is.EqualTo(VitalState.Alive));
            Assert.That(run.IsOver, Is.False);
        }

        [Test]
        public void Revive_TakesFiveSeconds()
        {
            RunState run = NewRun(SpawnSide.Bottom, 19, "a", "b");
            run.DamageTo("b", Hit(500f));
            Assert.That(run.BeginRevive("a", "b"), Is.True);
            Assert.That(run.ReviveInProgress, Is.True);
            run.Tick(4f);
            Assert.That(run.MemberAt(1).Vitals.State, Is.EqualTo(VitalState.Downed));
            run.Tick(1.2f);
            Assert.That(run.MemberAt(1).Vitals.State, Is.EqualTo(VitalState.Alive));
            Assert.That(run.MemberAt(1).Vitals.Health, Is.EqualTo(40f).Within(1e-4f));
            Assert.That(run.ReviveInProgress, Is.False);
            Assert.That(Has(run, RaidEventKind.MemberRevived), Is.True);
        }

        [Test]
        public void Revive_InterruptedByDamage()
        {
            RunState run = NewRun(SpawnSide.Bottom, 20, "a", "b");
            run.DamageTo("b", Hit(500f));
            Assert.That(run.BeginRevive("a", "b"), Is.True);
            run.Tick(2f);
            run.DamageTo("a", Hit(5f));
            Assert.That(run.ReviveInProgress, Is.False);
            Assert.That(run.MemberAt(1).Vitals.State, Is.EqualTo(VitalState.Downed));
            Assert.That(Has(run, RaidEventKind.ReviveInterrupted), Is.True);
        }

        [Test]
        public void SelfRescue_SoloOnce()
        {
            RunState run = NewRun(SpawnSide.Bottom, 21, "a");
            run.DamageTo("a", Hit(500f));
            Assert.That(run.TrySelfRescue("a"), Is.True);
            Assert.That(run.MemberAt(0).Vitals.State, Is.EqualTo(VitalState.Alive));
            run.DamageTo("a", Hit(500f));
            Assert.That(run.TrySelfRescue("a"), Is.False);
        }

        [Test]
        public void ElevatorCards_TwoUsesThenFalse()
        {
            RunState run = NewRun(SpawnSide.Bottom, 22, "a");
            Assert.That(run.ElevatorCardsRemaining, Is.EqualTo(2));
            float first;
            float second;
            float third;
            Assert.That(run.TryUseElevatorCard(out first), Is.True);
            Assert.That(first, Is.InRange(5f, 10f));
            Assert.That(run.TryUseElevatorCard(out second), Is.True);
            Assert.That(run.ElevatorCardsRemaining, Is.EqualTo(0));
            Assert.That(run.TryUseElevatorCard(out third), Is.False);
            Assert.That(Has(run, RaidEventKind.ElevatorSummoned), Is.True);
        }

        [Test]
        public void Tick_DoesNotAllocate()
        {
            RunState run = NewRun(SpawnSide.Bottom, 23, "a", "b");
            run.Tick(1f);

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++)
            {
                run.Tick(1.8f);
            }

            long after = GC.GetAllocatedBytesForCurrentThread();
            Assert.That(after - before, Is.EqualTo(0L), "Tick 里不应分配（事件文案必须预生成）");
        }

        [Test]
        public void Determinism_SameSeedSameEvents()
        {
            RunState a = NewRun(SpawnSide.Bottom, 77, "a", "b");
            RunState b = NewRun(SpawnSide.Bottom, 77, "a", "b");
            for (int i = 0; i < 40; i++)
            {
                a.Tick(10f);
                b.Tick(10f);
                if (i == 5)
                {
                    a.DamageTo("b", Hit(120f));
                    b.DamageTo("b", Hit(120f));
                }
            }

            Assert.That(b.Events.Count, Is.EqualTo(a.Events.Count));
            for (int i = 0; i < a.Events.Count; i++)
            {
                Assert.That(b.Events[i].Kind, Is.EqualTo(a.Events[i].Kind), "第 " + i + " 个事件不一致");
                Assert.That(b.Events[i].Elapsed, Is.EqualTo(a.Events[i].Elapsed).Within(1e-4f));
                Assert.That(b.Events[i].Message, Is.EqualTo(a.Events[i].Message));
            }
        }
    }
}
