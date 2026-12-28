using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;
using AnoMech.Multiplayer;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.P1Fatebreaker;
using AnoMech.Scenarios.Fru.P1ToP5;
using AnoMech.Scenarios.Fru.P4UsurperAndOracle;
using AnoMech.Scenarios.Fru.P5Pandora;
using FFXIVClientStructs.FFXIV.Client.Game;
using static AnoMech.Scenarios.Fru.FruConstants;

namespace AnoMech.Tests;

public class DutyMultiplayerRestartTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void TwoWipesRestartOnAllClientsAndOnlyTheNewRunsActionsCount(bool disconnectOnWipe)
    {
        var relay = new TestRelay(1, _ => TestRelay.Perfect);
        TestClient Create(string name, PartyRole seat, bool host, int offset)
            => new(name, seat, 7, relay, host, offset, host ? (0, 0) : (2, 6),
                new ScenarioCatalog([new SmallDuty()]));

        var host = Create("Host", PartyRole.MainTank, true, 0);
        var monk = Create("Monk", PartyRole.MeleeDpsB, false, 37);
        var caster = Create("Caster", PartyRole.CasterDps, false, 73);
        var healer = Create("Healer", PartyRole.RegenHealer, false, 95);
        var offTank = Create("OffTank", PartyRole.OffTank, false, 122);
        TestClient[] clients = [host, monk, caster, healer, offTank];
        var starts = clients.ToDictionary(c => c, _ => new List<ScenarioSession>());
        foreach (var client in clients)
            client.Game.RunStarted += (_, _) => starts[client].Add(client.Game.LastRun!);

        var frameNumber = 0;
        void Frame()
        {
            relay.AdvanceTo(++frameNumber / 60d);
            foreach (var client in clients) client.Frame(1f / 60f);
        }
        void Until(Func<bool> condition, string description)
        {
            var until = frameNumber + 30 * 60;
            while (!condition() && frameNumber < until) Frame();
            Assert.That(condition(), Is.True, () => description + "\n" + string.Join("\n", host.Log.Lines.TakeLast(18)));
        }

        host.Do(() =>
        {
            host.Multiplayer.HostSession(TestRelay.Address);
            host.Multiplayer.ClaimRole(host.Seat);
        });
        foreach (var client in clients.Skip(1))
            client.Do(() => client.Multiplayer.JoinSession(TestRelay.Address, host.Multiplayer.SessionCode!));
        Until(() => monk.Multiplayer.Session.Names.ContainsKey(monk.PeerId)
            && caster.Multiplayer.Session.Names.ContainsKey(caster.PeerId)
            && healer.Multiplayer.Session.Names.ContainsKey(healer.PeerId), "the peers joined the lobby");
        foreach (var client in clients.Skip(1)) client.Do(() => client.Multiplayer.ClaimRole(client.Seat));
        Until(() => clients.All(c => c.Multiplayer.MyClaimedRole == c.Seat), "every seat is claimed");
        host.Do(() => host.Multiplayer.StartScenario(new AnoMech.ScenarioSelection(
            host.Game.Catalog.Scenarios.Single(), 0, 0, 81, null)));

        void Ready(int count) => Until(() => clients.All(c => starts[c].Count == count
            && c.Game.ActiveScenario is not null
            && c.Game.World.Children.OfType<SimEnemy>().Any(e => e.IsActive && e.Targetable)),
            $"all clients started run {count} and can see its boss");

        void Press(ushort sourceSequence = 71, ComboRole combo = ComboRole.Starter)
        {
            var bossPosition = host.Game.World.Combat!.Boss!.Position;
            monk.Do(() => monk.Game.Player!.SetPosition(bossPosition + Vector3.UnitZ));
            Until(() => Vector3.Distance(host.Game.World.Party.Get(monk.Seat)!.Position, bossPosition) < 2f,
                "the host received the monk's position beside its boss");
            monk.Do(() =>
            {
                var target = monk.Game.World.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.Targetable);
                var press = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, DutyActions.Bootshine,
                    (ulong)target.GameObjectId) { SourceSequence = sourceSequence, Combo = combo };
                monk.Fake.UserActions.Enabled = true;
                monk.Fake.UserActions.Act(press);
                new ActionEffectHandler().OnAction(press);
            });
        }

        ActedMessage[] Actions() => monk.StreamSent.Select(s => s.Message).OfType<ActedMessage>().ToArray();
        StartMessage[] StartMessages() => host.StreamSent.Select(s => s.Message).OfType<StartMessage>().ToArray();

        Ready(1);
        var firstBoss = host.Game.World.Combat!.Boss!;
        var firstBossId = firstBoss.EntityId;
        var beforeLocalEffect = ((FakeBattleChara)monk.Fake.BattleCharas.LocalPlayer).LastLocalActionEffect;
        Press();
        Assert.That(((FakeBattleChara)monk.Fake.BattleCharas.LocalPlayer).LastLocalActionEffect, Is.EqualTo(beforeLocalEffect), "no local release before the host answers");
        Until(() => host.Game.World.Combat!.BossHp < 10_000, "a peer's attack damaged the host's first boss");
        var afterHit = host.Game.World.Combat!.BossHp;
        Assert.That(CombatStatsTests.HitsTo(10_000 - afterHit, 1_000, CombatStats.Baseline), Is.True, "one roll of the hit");
        var oldAction = Actions().Single();
        var firstRunId = StartMessages().Single().Clock!.RunId;
        Assert.That(oldAction.RunId, Is.EqualTo(firstRunId));
        var local = (FakeBattleChara)monk.Fake.BattleCharas.LocalPlayer;
        Until(() => local.LastLocalActionEffect is { SourceSequence: 71 }, "the owner received the host's first reply");
        var effects = local.LastLocalActionEffect?.Targets?.First().Effects;
        Assert.That(effects?.Select(e => e.Type), Is.EquivalentTo(new byte[] { 3, 0x1B }));

        Press(73);
        Until(() => local.LastLocalActionEffect is { SourceSequence: 73 }, "the host acknowledged a press on cooldown");
        Assert.That(local.LastLocalActionEffect?.Targets?.SelectMany(t => t.Effects ?? []).Any(e => e.Type == 3), Is.False);
        Assert.That(host.Game.World.Combat!.BossHp, Is.EqualTo(afterHit));

        host.Do(() => host.Game.World.Party.Get(monk.Seat)!.AddStatus(2, 0.75f));
        Press(74);
        Until(() => local.LastLocalActionEffect is { SourceSequence: 74 }, "only the owner received the acknowledgment for its stunned press");
        var response = host.StreamSent.Select(s => s.Message).OfType<GamePacketsMessage>().SelectMany(m => m.Packets)
            .OfType<EffectPacket>().Single(p => p.SourceSequence == 74);
        Assert.That(response, Has.Property(nameof(GamePacket.AnswerOnly)).True);
        Assert.That(local.LastLocalActionEffect?.Targets?.SelectMany(t => t.Effects ?? []), Is.Empty);
        Assert.That(host.Game.World.Combat!.BossHp, Is.EqualTo(afterHit));

        host.Do(() => host.Game.Player!.Die(SimCharacterDeathExtensions.Environment, "only the host went down"));
        for (var i = 0; i < 30; i++) Frame();
        Assert.That(StartMessages(), Has.Length.EqualTo(1), "the other living seats keep the run active");

        if (disconnectOnWipe)
            relay.DropBeforeReceiving(2, carried => carried.Message is EndMessage, new LinkDrops(0.5));

        for (var expected = 2; expected <= 3; expected++)
        {
            host.Do(() => host.Game.World.Party.WipeAllPlayers(SimCharacterDeathExtensions.Environment, "test party wipe"));
            Ready(expected);
            Assert.Multiple(() =>
            {
                Assert.That(clients.All(c => c.Game.World.Party.Player is { Dead: false }), Is.True);
                Assert.That(host.Game.World.Party.AllMembers().All(c => c.IsAlive()), Is.True);
                Assert.That(host.Game.World.Combat!.BossHp, Is.EqualTo(10_000));
                Assert.That(starts[host][expected - 2].Ended, Is.True);
                Assert.That(starts[host][expected - 1].Seed, Is.EqualTo(81));
            });
        }
        Assert.That(firstBoss.IsActive, Is.False);
        Assert.That(StartMessages().Select(s => s.Clock!.RunId).Distinct().Count(), Is.EqualTo(3));
        Assert.That(host.StreamSent.Select(s => s.Message).OfType<EndMessage>().Count(e => !e.ReturnedToInn), Is.EqualTo(2));
        if (disconnectOnWipe) Assert.That(relay.FaultsApplied, Is.EqualTo(1));

        var bossId = host.Game.World.Combat!.Boss!.EntityId;
        var newSpawn = host.StreamSent.Select(s => s.Message).OfType<GamePacketsMessage>().SelectMany(m => m.Packets)
            .OfType<SpawnNpcPacket>().Last(s => s.Actor == bossId);
        var stale = oldAction with { Seq = 0, Target = bossId, TargetGeneration = newSpawn.Generation };
        relay.SendFrom(monk.PeerId, stale);
        const ushort reprisal = 1193;
        var staleMitigation = new PeerAppliedEnemyStatusMessage(monk.PeerId, [bossId], reprisal, 10f, RunId: firstRunId);
        var staleReset = new ResetRequestMessage(monk.PeerId, firstRunId);
        relay.SendFrom(monk.PeerId, staleMitigation);
        relay.SendFrom(monk.PeerId, staleReset);
        Until(() => relay.Delivered.Any(d => d.Carried.Message.Equals(stale))
            && relay.Delivered.Any(d => d.Carried.Message is PeerAppliedEnemyStatusMessage { RunId: var runId } && runId == firstRunId)
            && relay.Delivered.Any(d => d.Carried.Message.Equals(staleReset)), "the stale reports reached the host");
        for (var i = 0; i < 10; i++) Frame();
        Assert.Multiple(() =>
        {
            Assert.That(host.Game.World.Combat!.BossHp, Is.EqualTo(10_000), $"the old run's action did no damage (old boss {firstBossId:X})");
            Assert.That(host.Game.World.Combat!.Boss!.HasStatus(reprisal), Is.False);
            Assert.That(host.Game.LastRun, Is.SameAs(starts[host][2]));
        });
        Press();
        Until(() => host.Game.World.Combat!.BossHp < 10_000, "an action in the new run landed");
        var afterNewHit = host.Game.World.Combat!.BossHp;
        Assert.That(CombatStatsTests.HitsTo(10_000 - afterNewHit, 1_000, CombatStats.Baseline), Is.True, "one roll of the new run's hit");
        var newAction = Actions().Last();
        Assert.That(newAction.TargetGeneration, Is.EqualTo(newSpawn.Generation));
        Assert.That(newAction.RunId, Is.EqualTo(StartMessages().Last().Clock!.RunId));
        Assert.That(newAction.PressSeq, Is.EqualTo(oldAction.PressSeq), "press numbering starts over");
        Assert.That(newAction.TargetGeneration, Is.Not.EqualTo(oldAction.TargetGeneration));

        // A current run and press number still cannot name an earlier spawn in a reused actor slot.
        for (var i = 0; i < 3 * 60; i++) Frame();
        var previousSpawnPress = newAction with
        {
            Seq = 0,
            PressSeq = newAction.PressSeq + 1,
            TargetGeneration = oldAction.TargetGeneration,
        };
        relay.SendFrom(monk.PeerId, previousSpawnPress);
        relay.SendFrom(monk.PeerId, new PeerAppliedEnemyStatusMessage(monk.PeerId, [bossId], reprisal, 10f,
            RunId: newAction.RunId, Generations: [oldAction.TargetGeneration]));
        Until(() => relay.Delivered.Any(d => d.Carried.Message.Equals(previousSpawnPress)), "the old-target press reached the host");
        for (var i = 0; i < 10; i++) Frame();
        Assert.That(host.Game.World.Combat!.BossHp, Is.EqualTo(afterNewHit));
        Assert.That(host.Game.World.Combat!.Boss!.HasStatus(reprisal), Is.False);

        monk.Do(() => monk.Multiplayer.ReportAppliedEnemyStatus(
            monk.Game.World.Children.OfType<SimEnemy>().Where(e => e.IsActive && e.Targetable).ToList(), reprisal, 10f, 0));
        Until(() => host.Game.World.Combat!.Boss!.HasStatus(reprisal), "the current-target mitigation took effect");
        Press();
        Until(() => host.Game.World.Combat!.BossHp < afterNewHit, "the current target accepted the next press");
        var afterNextHit = host.Game.World.Combat!.BossHp;
        Assert.That(CombatStatsTests.HitsTo(afterNewHit - afterNextHit, 1_000, CombatStats.Baseline), Is.True, "one roll of the next hit");

        if (disconnectOnWipe)
        {
            // The press enters the numbered stream just before the link drops. It is retried
            // within the room's reconnect window, but outside the combat input window.
            for (var i = 0; i < 3 * 60; ++i) Frame();
            relay.DropAfterSending(1, carried => carried.Message is ActedMessage, new LinkDrops(2.5));
            Press();
            var delayed = Actions().Last();
            Until(() => host.StreamTaken.Any(s => s.Message.Equals(delayed)), "the reconnect delivered the older press");
            Assert.Multiple(() =>
            {
                Assert.That(relay.FaultsApplied, Is.EqualTo(2));
                Assert.That(host.Game.World.Combat!.BossHp, Is.EqualTo(afterNextHit));
                Assert.That(host.Log.Warnings.Any(w => w.Contains("outside its run clock window")), Is.True);
            });
        }

        const uint cast = 141;
        ulong oldTarget = 0;
        caster.Do(() =>
        {
            var target = caster.Game.World.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.Targetable);
            oldTarget = (ulong)target.GameObjectId;
            caster.Fake.UserActions.Act(new PlayerAction(PlayerActionStep.CastStarted, ActionType.Action, cast, oldTarget, 2.5f));
        });
        Until(() => host.StreamTaken.Any(s => s.From == caster.PeerId && s.Message is ActedMessage { Step: PlayerActionStep.CastStarted }),
            "the host received the cast start");
        host.Do(() => ((SmallDuty)host.Game.ActiveScenario!).ReplaceBoss());
        var replacement = host.Game.World.Combat!.Boss!;
        Assert.That(replacement.EntityId, Is.EqualTo(bossId), "the native slot was reused in the same run");
        Until(() => caster.StreamTaken.Select(s => s.Message).OfType<GamePacketsMessage>().SelectMany(m => m.Packets)
            .OfType<SpawnNpcPacket>().Any(s => s.Actor == bossId && s.Generation > newSpawn.Generation), "the caster received the replacement");
        caster.Do(() => caster.Fake.UserActions.Act(new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, cast, oldTarget, 2.5f) { SourceSequence = 72 }));
        Until(() => host.StreamSent.Select(s => s.Message).OfType<GamePacketsMessage>().SelectMany(m => m.Packets)
            .OfType<ControlPacket>().Any(p => p.ShownBy == caster.Seat && p.Category == 0x0F), "the host closed the cast without releasing");
        var castSteps = caster.StreamSent.Select(s => s.Message).OfType<ActedMessage>().Where(a => a.ActionId == cast).ToArray();
        Assert.Multiple(() =>
        {
            Assert.That(castSteps, Has.Length.EqualTo(2));
            Assert.That(castSteps[1].TargetGeneration, Is.EqualTo(castSteps[0].TargetGeneration));
            Assert.That(castSteps[1].PressSeq, Is.EqualTo(castSteps[0].PressSeq));
            Assert.That(host.Game.World.Combat!.BossHp, Is.EqualTo(afterNextHit));
        });

        host.Do(() =>
        {
            host.Game.Player!.SetPosition(replacement.Position + Vector3.UnitZ);
            host.Game.Player.Tick(1f / 60f);
            var press = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, DutyActions.HeavySwing,
                (ulong)replacement.GameObjectId) { SourceSequence = 81, LocalEffectScheduled = true };
            host.Fake.UserActions.Act(press);
            new ActionEffectHandler().OnAction(press);
        });
        Until(() => monk.StreamTaken.Select(s => s.Message).OfType<GamePacketsMessage>().SelectMany(m => m.Packets)
            .OfType<EffectPacket>().Any(p => p.SourceSequence == 81), "the peer received the host's Heavy Swing");
        Assert.Multiple(() =>
        {
            Assert.That(CombatStatsTests.HitsTo(afterNextHit - host.Game.World.Combat!.BossHp, 1_000, CombatStats.Baseline), Is.True, "one roll of the host's own hit");
            Assert.That(host.StreamSent.Select(s => s.Message).OfType<GamePacketsMessage>().SelectMany(m => m.Packets)
                .OfType<EffectPacket>().Count(p => p.ActionId == DutyActions.HeavySwing), Is.EqualTo(1));
        });

        var ledger = host.Game.World.Combat!;
        host.Do(() => ledger.Commit(host.Game.Player!, 40_000));
        healer.Do(() => healer.Game.Player!.SetPosition(replacement.Position + 2f * Vector3.UnitZ));
        caster.Do(() => caster.Game.Player!.SetPosition(replacement.Position + 3f * Vector3.UnitZ));
        Until(() => Vector3.Distance(host.Game.World.Party.Get(healer.Seat)!.Position, replacement.Position) < 4f
            && Vector3.Distance(host.Game.World.Party.Get(caster.Seat)!.Position, replacement.Position) < 4f,
            "healer and caster reached their positions");
        healer.Do(() =>
        {
            var tank = healer.Game.World.Party.Get(host.Seat)!;
            healer.Fake.UserActions.Act(new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, DutyActions.CureII, (ulong)tank.GameObjectId)
                { SourceSequence = 90 });
        });
        Until(() => ledger.Hp(host.Game.Player!) == ledger.Tuning.MaxHp(host.Seat), "a peer's Cure II restored health in the host ledger");
        Until(() => ledger.Cooldown(host.Game.World.Party.Get(healer.Seat)!, DutyActions.Find(JobId.WhiteMage, DutyActions.CureII)!) <= 0.1f,
            "the healer's global cooldown ended");
        healer.Do(() =>
        {
            var target = healer.Game.World.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.Targetable);
            healer.Fake.UserActions.Act(new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, 16532, (ulong)target.GameObjectId)
                { SourceSequence = 91 });
        });
        Until(() => replacement.FindStatus(1871, host.Game.World.Party.Get(healer.Seat)!.GameObjectId) != null,
            "the host applied Dia from the remote healer");
        Until(() => ledger.BossHp < 7_000, "remote Dia ticked in the host's ledger");
        Until(() => caster.StreamTaken.Select(s => s.Message).OfType<GamePacketsMessage>().SelectMany(m => m.Packets)
            .OfType<ControlPacket>().Any(p => p.Category == 0x605 && p.Actor == replacement.EntityId
                && p.Args[0] == 0 && p.Args[1] > 0 && p.ArgActor == PacketActor.Seat(healer.Seat)),
            "a second peer received Dia's damage tick with the healer as its source");

        var tankLb = LimitBreakHandler.ActionId((uint)JobId.Paladin, 3);
        host.Do(() => host.Game.World.Party.LimitBreak.Set(3f));
        offTank.Do(() =>
        {
            var target = (ulong)offTank.Game.Player!.GameObjectId;
            offTank.Fake.UserActions.Act(new PlayerAction(PlayerActionStep.CastStarted, ActionType.Action, tankLb, target, 1f));
            offTank.Fake.UserActions.Act(new PlayerAction(PlayerActionStep.Interrupted, ActionType.Action, tankLb, target));
        });
        Until(() => host.StreamTaken.Any(s => s.From == offTank.PeerId
            && s.Message is ActedMessage { Step: PlayerActionStep.Interrupted }), "the host received the interrupted tank LB");
        Assert.That(host.Game.World.Party.LimitBreak.FilledBars, Is.EqualTo(3));
        Assert.That(host.Game.Player!.HasStatus(196), Is.False);
        offTank.Do(() => offTank.Fake.UserActions.Act(new PlayerAction(PlayerActionStep.Resolved, ActionType.Action,
            tankLb, (ulong)offTank.Game.Player!.GameObjectId) { SourceSequence = 94 }));
        Until(() => host.Game.World.Party.LimitBreak.FilledBars == 0, "the remote tank LB spent the shared gauge");
        Assert.That(host.Game.Player!.HasStatus(196), Is.True);

        host.Do(() => host.Game.World.Party.LimitBreak.Set(1f));
        caster.Do(() => caster.Fake.UserActions.Act(new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, 203, 0,
            GroundTarget: caster.Game.World.Coordinates.ToGlobal(replacement.Position)) { SourceSequence = 92 }));
        Until(() => host.Game.World.Party.LimitBreak.FilledBars == 0, "the remote caster's ground LB spent the shared gauge");
        Assert.That(ledger.BossHp, Is.LessThan(2_000));
        Assert.That(host.StreamSent.Select(s => s.Message).OfType<GamePacketsMessage>().SelectMany(m => m.Packets)
            .OfType<EffectPacket>().Single(p => p.SourceSequence == 92).Targets!.Single().Effects!.Single(e => e.Type == 3).Param1,
            Is.EqualTo(0x78));

        var monkSeat = host.Game.World.Party.Get(monk.Seat)!;
        host.Do(() =>
        {
            ledger.SetMp(monkSeat, 0);
            host.Game.Kill((ISimPartyMember)monkSeat, "a test KO before healer LB3");
            host.Game.World.Party.LimitBreak.Set(3f);
        });
        Until(() => monk.Game.Player is { Dead: true } && monk.Fake.BattleCharas.LocalPlayer.Health == 0,
            "the remote player saw their KO");
        Until(() => clients.All(c => c.Game.World.Party.LimitBreak.FilledBars == 3), "each client received the charged gauge");
        var healerLb = LimitBreakHandler.ActionId((uint)JobId.WhiteMage, 3);
        healer.Do(() => healer.Fake.UserActions.Act(new PlayerAction(PlayerActionStep.CastStarted, ActionType.Action,
            healerLb, (ulong)healer.Game.Player!.GameObjectId, 2f)));
        for (var i = 0; i < 120; i++) Frame();
        healer.Do(() => healer.Fake.UserActions.Act(new PlayerAction(PlayerActionStep.Resolved, ActionType.Action,
            healerLb, (ulong)healer.Game.Player!.GameObjectId) { SourceSequence = 95 }));
        Until(() => monk.Game.Player is { Dead: false }
            && monk.Fake.BattleCharas.LocalPlayer.Health == monk.Fake.BattleCharas.LocalPlayer.MaxHealth,
            "the remote healer raised the KO'd player on both ends");
        Assert.That(ledger.Hp(monkSeat), Is.EqualTo(ledger.MaxHp(monkSeat)));
        Assert.That(ledger.Mp(monkSeat), Is.EqualTo(ledger.Tuning.MaxMp));
        Assert.That(monkSeat.HasStatus(418), Is.True);
        Assert.That(ledger.SnapshotHit(monkSeat, new EnemyAction(0), Severity.Normal, DamageKind.Magic), Is.Zero);
        Assert.That(ledger.SnapshotHit(monkSeat, new EnemyAction(0), Severity.Normal, DamageKind.Unique), Is.Positive);
        Until(() => clients.All(c => c.Game.World.Party.LimitBreak.FilledBars == 0), "the host cleared every gauge after healer LB3");
        Assert.That(host.StreamSent.Select(s => s.Message).OfType<GamePacketsMessage>().SelectMany(m => m.Packets)
            .OfType<ControlPacket>().Any(p => p.Category == ActorControl.ReviveCategory && p.Actor == PacketActor.Seat(monk.Seat) && p.Args[0] == 77), Is.True);

        host.Do(() => ledger.DealBossDamage(ledger.BossHp - 1));
        Press(96);
        Until(() => !monkSeat.HasStatus(418), "the revived player's first skill removed the protection");
        Until(() => clients.All(c => c.Game.Status == SessionStatus.CompletedWithMistake),
            "the revived player defeated the boss and all clients saw the clear with a recorded KO");
        Assert.That(host.StreamSent.Select(s => s.Message).OfType<DutyResultMessage>().Single().RunId,
            Is.EqualTo(StartMessages().Last().Clock!.RunId));
    }

    [Test]
    public void ARemoteRaiseRequiresTheDownedSeatsCurrentDecision()
    {
        var relay = new TestRelay(15, _ => TestRelay.Perfect);
        TestClient Create(PartyRole seat, bool host = false)
            => new(seat.ToString(), seat, 7, relay, host, (int)seat * 13, (0, 0), new ScenarioCatalog([new SmallDuty()]));
        var host = Create(PartyRole.MainTank, true);
        var healer = Create(PartyRole.RegenHealer);
        var fallen = Create(PartyRole.MeleeDpsB);
        TestClient[] clients = [host, healer, fallen];
        var frame = 0;
        void Advance(int frames)
        {
            for (var i = 0; i < frames; i++)
            {
                relay.AdvanceTo(++frame / 60d);
                foreach (var client in clients) client.Frame(1f / 60f);
            }
        }
        void Until(Func<bool> ready, string description)
        {
            var deadline = frame + 1200;
            while (!ready() && frame < deadline) Advance(1);
            Assert.That(ready(), Is.True, description);
        }

        host.Do(() =>
        {
            host.Multiplayer.HostSession(TestRelay.Address);
            host.Multiplayer.ClaimRole(host.Seat);
        });
        foreach (var peer in clients.Skip(1))
            peer.Do(() => peer.Multiplayer.JoinSession(TestRelay.Address, host.Multiplayer.SessionCode!));
        Until(() => clients.All(c => c.Multiplayer.Session.Names.Count == 3), "the peers joined");
        foreach (var peer in clients.Skip(1)) peer.Do(() => peer.Multiplayer.ClaimRole(peer.Seat));
        Until(() => clients.All(c => c.Multiplayer.Session.ClaimedBy.Count == 3), "the seats were claimed");
        host.Do(() => host.Multiplayer.StartScenario(new AnoMech.ScenarioSelection(host.Game.Catalog.Scenarios[0], 0, 0, 15, null)));
        Until(() => clients.All(c => c.Game.ActiveScenario != null && c.Game.World.Children.OfType<SimEnemy>().Any(e => e.Targetable)),
            "the clients started");
        healer.Do(() => healer.Game.Player!.SetPosition(Vector3.UnitX));
        fallen.Do(() => fallen.Game.Player!.SetPosition(Vector3.UnitZ * 8f));
        var ledger = host.Game.World.Combat!;
        var hostFallen = host.Game.World.Party.Get(fallen.Seat)!;
        var hostHealer = host.Game.World.Party.Get(healer.Seat)!;
        Until(() => Vector3.Distance(hostFallen.Position, Vector3.UnitZ * 8f) < 0.5f
            && Vector3.Distance(hostHealer.Position, Vector3.UnitX) < 0.5f, "the host saw the players' positions");
        host.Do(() => host.Game.Kill((ISimPartyMember)hostFallen, "test KO"));
        Until(() => fallen.Game.Player is { Dead: true }, "the remote player saw their KO");

        void Cast(ushort seq, PlayerActionStep step) => healer.Do(() =>
        {
            var target = healer.Game.World.Party.Get(fallen.Seat)!;
            healer.Fake.UserActions.Act(new PlayerAction(step, ActionType.Action, DutyActions.Raise,
                (ulong)target.GameObjectId, 8f) { SourceSequence = seq });
        });
        RaiseOffer? offer = null;
        bool HasOffer()
        {
            fallen.Do(() => offer = fallen.Multiplayer.LocalRaiseOffer());
            return offer is not null;
        }
        Cast(201, PlayerActionStep.CastStarted);
        Advance(60);
        Cast(201, PlayerActionStep.Interrupted);
        Advance(60);
        Assert.That(HasOffer(), Is.False);
        Assert.That(ledger.Mp(hostHealer), Is.EqualTo(ledger.Tuning.MaxMp));

        Cast(202, PlayerActionStep.Resolved);
        Until(HasOffer, "the target received the raise offer");
        var first = offer!.Value;
        Assert.That(first.Caster, Is.EqualTo(healer.Seat));
        Assert.That(ledger.Hp(hostFallen), Is.Zero);
        var sent = host.StreamSent.Select(m => m.Message).OfType<GamePacketsMessage>().SelectMany(m => m.Packets).ToList();
        var effect = sent.OfType<EffectPacket>().Single(packet => packet.ActionId == DutyActions.Raise && packet.SourceSequence == 202);
        Assert.That(effect.Targets!.Single().Effects!.Single(), Is.EqualTo(ActionEffectEntry.RaiseOffer()));
        Assert.That(sent.OfType<EffectResultPacket>().Any(packet => packet.Sequence == effect.Sequence && packet.Actor == PacketActor.Seat(fallen.Seat)
            && packet.Health == 0), Is.True);
        Assert.That(ledger.Mp(hostHealer), Is.InRange(ledger.Tuning.MaxMp - 2400, ledger.Tuning.MaxMp - 2200));
        fallen.Do(() => fallen.Multiplayer.AnswerLocalRaise(first.Id, accept: false));
        Until(() => ledger.OfferFor(hostFallen) is null, "the host received the decline");
        Assert.That(hostFallen.Dead, Is.True);
        Advance(160);
        Cast(203, PlayerActionStep.Resolved);
        Until(HasOffer, "the target received a new offer");
        var second = offer!.Value;
        Assert.That(second.Id, Is.Not.EqualTo(first.Id));
        var runId = host.StreamSent.Select(s => s.Message).OfType<StartMessage>().Single().Clock!.RunId;
        relay.SendFrom(healer.PeerId, new ActedMessage(healer.PeerId, PlayerActionStep.Resolved, ActionType.None,
            0, PacketActor.None, 0f, runId, Raise: new RaiseDecision(second.Id, true)));
        relay.SendFrom(fallen.PeerId, new ActedMessage(fallen.PeerId, PlayerActionStep.Resolved, ActionType.None,
            0, PacketActor.None, 0f, runId, Raise: new RaiseDecision(first.Id, true)));
        Advance(45);
        Assert.That(hostFallen.Dead, Is.True);
        fallen.Do(() => fallen.Multiplayer.AnswerLocalRaise(second.Id, accept: true));
        Until(() => fallen.Game.Player is { Dead: false } && fallen.Fake.BattleCharas.LocalPlayer.Health > 0,
            "the authorized acceptance revived the target");
        Assert.That(ledger.Hp(hostFallen), Is.EqualTo(ledger.MaxHp(hostFallen) / 5));
        Assert.That(ledger.Mp(hostFallen), Is.InRange(ledger.Tuning.MaxMp / 5, ledger.Tuning.MaxMp / 5 + ledger.Tuning.MpPerTick));
        Assert.That(hostFallen.HasStatus(43), Is.True);
        Assert.That(hostFallen.HasStatus(418), Is.True);
        Assert.That(Vector3.Distance(hostFallen.Position, Vector3.UnitX), Is.LessThan(0.5f));
        Until(() => Vector3.Distance(fallen.Game.Player!.Position, Vector3.UnitX) < 0.5f, "the revived peer moved to the caster");
        Advance(160);
        var revivedHp = ledger.Hp(hostFallen)!.Value;
        healer.Do(() =>
        {
            var target = healer.Game.World.Party.Get(fallen.Seat)!;
            healer.Fake.UserActions.Act(new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, DutyActions.Regen,
                (ulong)target.GameObjectId) { SourceSequence = 204 });
        });
        Until(() => ledger.Hp(hostFallen) > revivedHp, "a remote healer's Regen tick restored the other peer's HP");
        Until(() => fallen.Fake.BattleCharas.LocalPlayer.Health > fallen.Fake.BattleCharas.LocalPlayer.MaxHealth / 5,
            "the healed peer received the new HP");
        Assert.That(host.StreamSent.Select(m => m.Message).OfType<GamePacketsMessage>().SelectMany(m => m.Packets)
            .OfType<ControlPacket>().Any(packet => packet.Category == 0x604 && packet.Actor == PacketActor.Seat(fallen.Seat)
                && packet.Args[0] == 0 && packet.ArgActor == PacketActor.Seat(healer.Seat)), Is.True);
    }

    [Test]
    public void ARemoteDragoonMustBuildTheComboThatInflictsChaoticSpring()
    {
        var relay = new TestRelay(19, _ => TestRelay.Perfect);
        var host = new TestClient("Host", PartyRole.MainTank, 7, relay, true, 0, (0, 0), new ScenarioCatalog([new SmallDuty()]));
        var dragoon = new TestClient("Dragoon", PartyRole.MeleeDpsA, 7, relay, false, 37, (0, 0), new ScenarioCatalog([new SmallDuty()]));
        var frame = 0;
        void Step()
        {
            relay.AdvanceTo(++frame / 60d);
            host.Frame(1f / 60f);
            dragoon.Frame(1f / 60f);
        }
        void Until(Func<bool> predicate, string failure)
        {
            var deadline = frame + 1200;
            while (!predicate() && frame < deadline) Step();
            Assert.That(predicate(), Is.True, failure);
        }
        host.Do(() =>
        {
            host.Multiplayer.HostSession(TestRelay.Address);
            host.Multiplayer.ClaimRole(host.Seat);
        });
        dragoon.Do(() => dragoon.Multiplayer.JoinSession(TestRelay.Address, host.Multiplayer.SessionCode!));
        Until(() => dragoon.Multiplayer.Session.Names.ContainsKey(dragoon.PeerId), "the Dragoon joined");
        dragoon.Do(() => dragoon.Multiplayer.ClaimRole(dragoon.Seat));
        Until(() => dragoon.Multiplayer.MyClaimedRole == dragoon.Seat, "the Dragoon claimed a seat");
        host.Do(() => host.Multiplayer.StartScenario(new AnoMech.ScenarioSelection(host.Game.Catalog.Scenarios[0], 0, 0, 19, null)));
        Until(() => dragoon.Game.World.Children.OfType<SimEnemy>().Any(e => e.Targetable), "both ends have the boss");
        var ledger = host.Game.World.Combat!;
        var target = ledger.Boss!;
        var caster = host.Game.World.Party.Get(dragoon.Seat)!;
        dragoon.Do(() => dragoon.Game.Player!.SetPosition(target.Position + Vector3.UnitZ));
        Until(() => Vector3.Distance(caster.Position, target.Position) < 2f, "the Dragoon got in range");
        void Press(uint id, ushort request)
        {
            dragoon.Do(() =>
            {
                var boss = dragoon.Game.World.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.Targetable);
                dragoon.Fake.UserActions.Act(new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, id,
                    (ulong)boss.GameObjectId) { SourceSequence = request, Combo = ComboRole.Continuation });
            });
            Until(() => host.StreamTaken.Any(p => p.Message is ActedMessage act && act.SourceSeq == request), "the host received the press");
            for (var i = 0; i < 150; i++) Step();
        }
        Press(25772, 301);
        Assert.That(target.HasStatus(2719), Is.False, "claiming continuation without the combo grants no damage over time");
        Press(75, 302);
        Press(36955, 303);
        Press(25772, 304);
        Assert.That(target.FindStatus(2719, caster.GameObjectId), Is.Not.Null);
        Until(() => ledger.BossHp < 6_000, "the host applied Chaotic Spring's first periodic hit");
    }

    [Test]
    public void TheLobbyRefusesAClientWithADifferentScenarioAtTheSameIndex()
    {
        var relay = new TestRelay(1, _ => TestRelay.Perfect);
        var host = new TestClient("Host", PartyRole.MainTank, 7, relay, true, 0, (0, 0), new ScenarioCatalog([new SmallDuty()]));
        var peer = new TestClient("Peer", PartyRole.MeleeDpsB, 7, relay, false, 37, (2, 6),
            new ScenarioCatalog([new SmallDuty("A different duty")]));
        var frame = 0;
        void Until(Func<bool> ready, string failure)
        {
            var deadline = frame + 10 * 60;
            while (!ready() && frame < deadline)
            {
                relay.AdvanceTo(++frame / 60d);
                host.Frame(1f / 60f);
                peer.Frame(1f / 60f);
            }
            Assert.That(ready(), Is.True, failure);
        }

        host.Do(() =>
        {
            host.Multiplayer.HostSession(TestRelay.Address);
            host.Multiplayer.ClaimRole(host.Seat);
        });
        peer.Do(() => peer.Multiplayer.JoinSession(TestRelay.Address, host.Multiplayer.SessionCode!));
        Until(() => peer.Multiplayer.Session.Names.ContainsKey(peer.PeerId), "the peer joined");
        peer.Do(() => peer.Multiplayer.ClaimRole(peer.Seat));
        Until(() => peer.Multiplayer.MyClaimedRole == peer.Seat, "the peer claimed its seat");
        host.Do(() => host.Multiplayer.StartScenario(new AnoMech.ScenarioSelection(host.Game.Catalog.Scenarios[0], 0, 0, 81, null)));
        Until(() => host.Multiplayer.StartCheckFailureReason is not null, "a different scenario must fail readiness");
        Assert.That(host.Multiplayer.StartCheckFailureReason, Does.Contain("differ from the host"));
        Assert.That(host.StreamSent.Any(s => s.Message is EnterMessage), Is.False);
    }

    [TestCase(false, false, 8)]
    [TestCase(true, false, 8)]
    [TestCase(false, true, 8)]
    [TestCase(false, false, 2)]
    [TestCase(false, false, 3)]
    public void FruPartySharesEveryPhaseAndTheSameResultOnOneHostLedger(bool enrage, bool prolongedDisconnect, int players)
    {
        var relay = new TestRelay(17, _ => TestRelay.Perfect);
        // The same catalog on every client, so the room picks the whole duty by the index every client has.
        var clients = Enum.GetValues<PartyRole>().Take(players).Select((role, i) => new TestClient(role.ToString(), role, 11, relay,
            i == 0, 17 * i, i == 0 ? (0, 0) : (2, 6), new ScenarioCatalog([new FruP1ToP5Scenario(supportsMultiplayer: true)]))).ToArray();
        var host = clients[0];
        var frame = 0;
        void Until(Func<bool> condition, string description, int seconds = 20)
        {
            var deadline = frame + seconds * 60;
            while (!condition() && frame < deadline)
            {
                relay.AdvanceTo(++frame / 60d);
                foreach (var client in clients) client.Frame(1f / 60f);
            }
            Assert.That(condition(), Is.True, () => description + "\n" + string.Join("\n", host.Log.Lines.TakeLast(18)));
        }

        host.Do(() =>
        {
            host.Game.GodMode = true;
            host.Multiplayer.HostSession(TestRelay.Address);
            host.Multiplayer.ClaimRole(host.Seat);
        });
        foreach (var peer in clients.Skip(1))
            peer.Do(() => peer.Multiplayer.JoinSession(TestRelay.Address, host.Multiplayer.SessionCode!));
        Until(() => clients.All(c => c.Multiplayer.Session.Names.Count == players), "all the clients reached the lobby");
        foreach (var peer in clients.Skip(1)) peer.Do(() => peer.Multiplayer.ClaimRole(peer.Seat));
        Until(() => clients.All(c => c.Multiplayer.Session.ClaimedBy.Count == players && c.Multiplayer.MyClaimedRole == c.Seat),
            "every player claimed a seat");
        // The host and every peer but the first suppress scenario music; that peer plays it.
        foreach (var (client, i) in clients.Select((c, i) => (c, i))) client.Config.SuppressBgm = i != 1;
        var wholeDuty = host.Game.Catalog.Scenarios.OfType<FruP1ToP5Scenario>().Single();
        host.Do(() => host.Multiplayer.StartScenario(new AnoMech.ScenarioSelection(wholeDuty, 0, 0, 11, null)));
        Until(() => clients.All(c => c.Game.ActiveScenario is FruP1ToP5Scenario
            && c.Game.World.Children.OfType<SimEnemy>().Any(e => e.BNpcBaseId == BNpcBaseId.Fatebreaker && e.Targetable)),
            "everyone saw Fatebreaker");
        Assert.That(clients.All(c => ReferenceEquals(c.Game.ActiveScenario, c.Game.Catalog.Scenarios[c.Multiplayer.Session.ScenarioIndex])
            && c.Multiplayer.Session.ScenarioIndex == host.Game.Catalog.Scenarios.ToList().IndexOf(wholeDuty)), Is.True,
            "every client entered the catalog's whole duty");
        var ledger = host.Game.World.Combat!;
        var offTank = clients[(int)PartyRole.OffTank];
        offTank.Do(() => offTank.Game.Player!.SetPosition(Vector3.Zero));
        Until(() => Vector3.Distance(host.Game.World.Party.Get(PartyRole.OffTank)!.Position, ledger.Boss!.Position) < 10f,
            "the off-tank reached the boss");
        int OffTankTargets() => host.StreamSent.Select(s => s.Message).OfType<GamePacketsMessage>().SelectMany(m => m.Packets)
            .OfType<ControlTargetPacket>().Count(p => p.Category == 0x32 && p.Target == PacketActor.Seat(PartyRole.OffTank));
        void ProvokeFromTheOffTank(uint bossBaseId)
        {
            var previousTargets = OffTankTargets();
            offTank.Do(() =>
            {
                var target = offTank.Game.World.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.BNpcBaseId == bossBaseId);
                offTank.Fake.UserActions.Act(new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, FruP1Enmity.ProvokeActionId,
                    (ulong)target.GameObjectId) { SourceSequence = 101 });
            });
            Until(() => OffTankTargets() > previousTargets, "the remote off-tank took the boss's target");
        }

        // The three-player run uses its first Provoke in P2.
        if (players != 3) ProvokeFromTheOffTank(BNpcBaseId.Fatebreaker);
        Until(() => clients.All(c => c.Game.World.Party.LimitBreak.Units == 220),
            "every seat saw 220 units from the first passive limit break tick");
        if (players < 8)
        {
            Assert.That(host.Game.World.Party.AllMembers().OfType<SimPartyNpc>().Count(), Is.EqualTo(8 - players));
            Assert.That(offTank.Game.World.Party.AllMembers().OfType<SimNetworkPuppet>().Count(), Is.EqualTo(7));
            Until(() => ledger.BossHp < ledger.Tuning.BossMaxHp, "the host's AI seats damaged Fatebreaker");
            IEnumerable<GamePacket> PeerPackets() => offTank.StreamTaken.Select(s => s.Message)
                .OfType<GamePacketsMessage>().SelectMany(m => m.Packets);
            EffectPacket? BardHit() => PeerPackets().OfType<EffectPacket>().FirstOrDefault(p =>
                p.Actor == PacketActor.Seat(PartyRole.PhysRangedDps)
                && p.Targets is [{ Effects: { } effects }] && effects.Any(e => e is { Type: 3, Value: > 0 }));
            Until(() => BardHit() is { } hit && PeerPackets().OfType<EffectResultPacket>().Any(r =>
                r.Sequence == hit.Sequence && r.Actor == hit.Targets![0].Target && r.Health < r.MaxHealth),
                "the peer received the AI Bard's damage and matching boss HP confirmation");
        }
        if (players >= 3)
        {
            // The healer seat's own press, settled on the host's ledger.
            var healer = clients[(int)PartyRole.RegenHealer];
            healer.Do(() => healer.Game.Player!.SetPosition(Vector3.Zero));
            Until(() => Vector3.Distance(host.Game.World.Party.Get(healer.Seat)!.Position, host.Game.Player!.Position) < 25f,
                "the healer got in range of the host");
            host.Do(() => ledger.Commit(host.Game.Player!, 20_000));
            healer.Do(() =>
            {
                var tank = healer.Game.World.Party.Get(host.Seat)!;
                healer.Fake.UserActions.Act(new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, DutyActions.CureII, (ulong)tank.GameObjectId)
                    { SourceSequence = 102 });
            });
            Until(() => ledger.Hp(host.Game.Player!) == ledger.Tuning.MaxHp(host.Seat), "a peer's Cure II restored the host's health in the ledger");
        }
        host.Do(() => host.Game.World.Party.LimitBreak.Set(1.3f));
        Until(() => clients.All(c => c.Game.World.Party.LimitBreak.Units == 13_000), "every seat saw the same gauge before P1 ended");
        var before = ledger.Hp(host.Game.Player!)!.Value;
        host.Do(() =>
        {
            ledger.Commit(host.Game.Player!, 17_000);
            ledger.DealBossDamage(ledger.BossHp);
        });
        Until(() => clients.All(c => c.Game.World.Children.OfType<SimEnemy>().Any(e => e.IsActive && e.BNpcBaseId == BNpcBaseId.UsurperP2)),
            "everyone saw the Usurper of Frost");
        Assert.That(ledger.Hp(host.Game.Player!), Is.EqualTo(before - 17_000));
        Assert.That(clients.All(c => c.Game.World.Party.LimitBreak.Units >= 13_000), Is.True, "P1 to P2 never reset the gauge");
        bool EveryoneSees(uint baseId) => clients.All(c => c.Game.World.Children.OfType<SimEnemy>()
            .Any(e => e.IsActive && e.BNpcBaseId == baseId));
        foreach (var client in clients) client.Do(() => client.Game.Player!.SetPosition(Vector3.Zero));
        if (players == 3)
        {
            const uint first = ActionId.QuadrupleSlapFirst;
            const uint second = ActionId.QuadrupleSlapSecond;
            Dictionary<string, string>? Row(TestClient client, string kind, uint actionId) => client.Fake.Timeline.Rows
                .SingleOrDefault(row => row["kind"] == kind && row["id"] == actionId.ToString());
            string TargetOf(TestClient client, PartyRole role) => client.Game.World.Party.Get(role)!.EntityId.ToString("X8");
            Until(() => Row(host, "ability", first) is not null, "the first Slap locked onto the main tank");
            Assert.That(Row(host, "ability", first)!["targets"], Is.EqualTo(TargetOf(host, PartyRole.MainTank)));
            var offTankHealth = ledger.Hp(host.Game.World.Party.Get(PartyRole.OffTank)!);
            ProvokeFromTheOffTank(BNpcBaseId.UsurperP2);
            Until(() => clients.All(c => Row(c, "ability", second) is not null), "all three clients saw the second Slap");
            foreach (var client in clients)
            {
                var target = TargetOf(client, PartyRole.OffTank);
                Assert.That(Row(client, "cast", second)!["target"], Is.EqualTo(target));
                Assert.That(Row(client, "ability", second)!["targets"], Is.EqualTo(target));
            }
            Until(() => Row(offTank, "impact", second) is not null, "the off-tank received the second Slap's HP confirmation");
            Assert.That(Row(offTank, "impact", second)!["target"], Is.EqualTo(TargetOf(offTank, PartyRole.OffTank)));
            Assert.That(ledger.Hp(host.Game.World.Party.Get(PartyRole.OffTank)!), Is.LessThan(offTankHealth!.Value));
        }
        host.Do(() => ledger.DealBossDamage(ledger.BossHp - 1));
        Until(() => EveryoneSees(BNpcBaseId.IceVeil) && host.Game.World.Children.OfType<SimEnemy>()
            .Any(e => e.BNpcBaseId == BNpcBaseId.IceVeil && e.Targetable), "everyone saw the P2 ice intermission", 220);
        var veil = host.Game.World.Children.OfType<SimEnemy>().First(e => e.BNpcBaseId == BNpcBaseId.IceVeil && e.IsActive);
        if (players == 3)
        {
            var peerVeil = offTank.Game.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == BNpcBaseId.IceVeil && e.IsActive);
            var target = veil.EntityId;
            var originalHp = ledger.TargetHp(veil);
            offTank.Do(() => offTank.Game.Player!.SetPosition(peerVeil.Position + Vector3.UnitZ));
            Until(() => Vector3.Distance(host.Game.World.Party.Get(offTank.Seat)!.Position, veil.Position) < 2f,
                "the remote tank reached the sealed Ice Veil");
            offTank.Do(() => offTank.Fake.UserActions.Act(new PlayerAction(PlayerActionStep.Resolved, ActionType.Action,
                AutoAttackHandler.AttackActionId, (ulong)peerVeil.GameObjectId) { LocalEffectScheduled = true }));

            bool ConfirmedImmuneHit(TestClient client)
            {
                var packets = client.StreamTaken.Select(s => s.Message).OfType<GamePacketsMessage>().SelectMany(m => m.Packets).ToList();
                var hit = packets.OfType<EffectPacket>().FirstOrDefault(p => p.ActionId == AutoAttackHandler.AttackActionId
                    && p.Actor == PacketActor.Seat(offTank.Seat) && p.Targets is [var entry]
                    && entry.Target == target && entry.Effects is [{ Type: 0x03, Value: 0 }]);
                return hit is not null && packets.OfType<EffectResultPacket>().Any(p => p.Sequence == hit.Sequence
                    && p.Actor == target && p.TargetIndex == 0 && p.Health == p.MaxHealth);
            }
            Until(() => clients.Skip(1).All(ConfirmedImmuneHit), "both peers saw the sealed Ice Veil's zero-damage hit and unchanged HP");
            Assert.That(ledger.TargetHp(veil), Is.EqualTo(originalHp));
        }
        host.Do(() =>
        {
            var targets = host.Game.World.Children.OfType<SimEnemy>().ToList();
            foreach (var crystal in targets.Where(e => e.BNpcBaseId == BNpcBaseId.CrystalOfLight))
                ledger.DealDamage(crystal, uint.MaxValue);
        });
        Until(() => !veil.HasStatus(StatusId.Invincibility), "the light crystals opened the Ice Veil");
        host.Do(() => Assert.That(ledger.DealDamage(veil, uint.MaxValue), Is.Positive, "the exposed veil could take damage"));
        Until(() => EveryoneSees(BNpcBaseId.OracleP3) && ledger.Boss?.BNpcBaseId == BNpcBaseId.OracleP3, "everyone saw the P3 Oracle", 35);
        if (players == 3)
        {
            var check = clients[1];
            // The off-tank's native health scale differs from the host's puppet.
            check.Fake.BattleCharas.Player.MaxHealth = 40_000;
            IEnumerable<(double At, GamePacket Packet)> Packets(TestClient client) => client.StreamTaken
                .Where(entry => entry.Message is GamePacketsMessage)
                .SelectMany(entry => ((GamePacketsMessage)entry.Message).Packets.Select(packet => (entry.At, packet)));
            bool Released(GamePacket packet) => packet is EffectPacket { ActionId: ActionId.HellsJudgment };
            Until(() => clients.Skip(1).All(c => Packets(c).Any(p => Released(p.Packet))), "both peers received Hell's Judgment", 18);
            var (releasedAt, packet) = Packets(check).Single(p => Released(p.Packet));
            var release = (EffectPacket)packet;
            Assert.Multiple(() =>
            {
                Assert.That(release.AnimationLock, Is.EqualTo(3.1f));
                Assert.That(release.Targets?.Select(target => target.Target), Is.EquivalentTo(Enum.GetValues<PartyRole>().Select(PacketActor.Seat)));
                Assert.That(release.Targets!.All(target => target.Effects is [var setHp, var marker]
                    && setHp == new ActionEffectEntry(0x4A, 0, 0, 0, 0, 0, 1)
                    && marker == ActionEffectEntry.ActionMarker(ActionId.HellsJudgment)), Is.True);
                Assert.That(ledger.Hp(host.Game.Player!), Is.GreaterThan(1u), "the HP assignment is still pending when the effect is released");
            });

            IEnumerable<(double At, EffectResultPacket Result)> Results(TestClient client) => Packets(client)
                .Where(p => p.Packet is EffectResultPacket result && result.Sequence == release.Sequence)
                .Select(p => (p.At, (EffectResultPacket)p.Packet));
            Until(() => clients.Skip(1).All(c => Results(c).Count() >= 8), "both peers received the eight matching HP confirmations", 3);
            Assert.That(((FakeBattleChara)check.Fake.BattleCharas.LocalPlayer).LastEffectResult?.Health, Is.EqualTo(1u),
                "one HP must remain one on the peer's smaller native health scale");
            Assert.That(check.Fake.BattleCharas.LocalPlayer.Health, Is.EqualTo(1u));
            foreach (var client in clients.Skip(1))
            {
                var results = Results(client).ToList();
                Assert.That(results.Select(r => r.Result.TargetIndex), Is.EquivalentTo(Enumerable.Range(0, 8).Select(index => (byte)index)));
                foreach (var (at, result) in results)
                {
                    Assert.That(result.Actor, Is.EqualTo(release.Targets![result.TargetIndex].Target));
                    Assert.That(result.Health, Is.EqualTo(1u));
                    Assert.That(at - releasedAt, Is.InRange(0.732d, 1.189d));
                }
            }
        }
        host.Do(() => ledger.DealBossDamage(ledger.BossHp - 1));

        Until(() => EveryoneSees(BNpcBaseId.UsurperP4) && EveryoneSees(BNpcBaseId.OracleP4), "everyone saw both P4 bosses", 230);
        Until(() => EveryoneSees(BNpcBaseId.FragmentOfFate), "everyone saw the Fragment of Fate");
        var lostSeat = clients[(int)PartyRole.OffTank];
        relay.Schedule((int)PartyRole.OffTank, relay.Now + 0.05, new LinkDrops(prolongedDisconnect ? 14 : 0.5));
        Until(() => !lostSeat.Multiplayer.IsConnected, "the selected seat lost its live connection");
        if (prolongedDisconnect)
        {
            Until(() => clients.Where(c => c != lostSeat).All(c => c.Game.ActiveScenario is null && c.Multiplayer.RunEndReason != null),
                "the run ended for all connected clients and explained the lost seat");
            var reason = host.Multiplayer.RunEndReason;
            Assert.That(reason, Does.Contain("Lost contact").And.Contain(lostSeat.Seat.ToString()));
            Until(() => lostSeat.Multiplayer.IsConnected && lostSeat.Game.ActiveScenario is null
                && lostSeat.Multiplayer.RunEndReason != null, "the disconnected seat caught up on the same run end");
            Assert.That(clients.Select(c => c.Multiplayer.RunEndReason).Distinct(), Is.EqualTo(new[] { reason }));
            Assert.That(host.StreamSent.Select(s => s.Message).OfType<EndMessage>().Count(), Is.EqualTo(1));
            Assert.That(ledger.Closed, Is.True);
            return;
        }
        host.Do(() =>
        {
            var oracle = host.Game.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == BNpcBaseId.OracleP4 && e.IsActive);
            ledger.DealDamage(oracle, uint.MaxValue);
            ledger.DealBossDamage(ledger.BossHp);
            // The idle seats keep no baits off the Fragment, which must stand until the enrage hands over.
            host.Game.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == BNpcBaseId.FragmentOfFate && e.IsActive)
                .SetPosition(new Vector3(0, 0, -500));
        });
        Until(() => EveryoneSees(BNpcBaseId.Pandora) && ledger.Boss?.BNpcBaseId == BNpcBaseId.Pandora,
            "everyone saw P5 Pandora after the intermission", 90 + (int)FruP4UsurperAndOracleScenario.EnrageAt);
        Assert.That(host.Game.World.Combat, Is.SameAs(ledger));
        Assert.That(lostSeat.Multiplayer.IsConnected, Is.True);
        Assert.That(lostSeat.Multiplayer.RunEndReason, Is.Null);
        // 40232's one Attract entry per seat, ahead of Down for the Count's gain, draws each person's own
        // player in from the effect alone, and the host's copy follows the pose.
        var drawIn = host.StreamSent.Select(s => s.Message).OfType<GamePacketsMessage>()
            .SelectMany(m => m.Packets.OfType<EffectPacket>().Select(p => (m.Seq, Effect: p)))
            .Single(p => p.Effect.ActionId == FruP1ToP5Scenario.PartyDownId);
        static float Apart(Vector3 a, Vector3 b) => Vector2.Distance(new Vector2(a.X, a.Z), new Vector2(b.X, b.Z));
        var helperRadius = 0f;
        var seen = new Dictionary<PartyRole, (float Own, float Host, float Reach)>();
        host.Do(() => helperRadius = host.Game.World.Children.OfType<SimEnemy>()
            .Single(e => e.BNpcBaseId == FruZone.Instance.DutyInitData.HelperPool.BNpcBaseId && Vector3.Distance(e.Position, FruP1ToP5Scenario.PartyDownFrom) < 0.01f)
            .HitboxRadius);
        foreach (var client in clients)
        {
            var (own, reach) = (0f, 0f);
            client.Do(() => (own, reach) = (Apart(client.Game.Player!.Position, FruP1ToP5Scenario.PartyDownFrom), client.Game.Player!.HitboxRadius + helperRadius));
            host.Do(() => seen[client.Seat] = (own, Apart(host.Game.World.Party.Get(client.Seat)!.Position, FruP1ToP5Scenario.PartyDownFrom), reach));
        }
        Assert.Multiple(() =>
        {
            Assert.That(drawIn.Effect.Targets!.Select(t => t.Effects).ToList(), Has.Count.EqualTo(8).And.All.EqualTo(new[]
            {
                ActionEffectEntry.Attract(FruP1ToP5Scenario.PartyDownAttract),
                ActionEffectEntry.StatusGain(FruP1ToP5Scenario.DownForTheCount, param2: 0xC7),
                ActionEffectEntry.ActionMarker(FruP1ToP5Scenario.PartyDownId),
            }));
            // Each client's own game confirms Down for the Count on its own sequence, index by index, writing the
            // host's slot from its own helper, its status list showing it first; its own player and the others alike.
            var hostSlots = host.Fake.BattleCharas.FullStatuses.Where(f => f.Status.StatusId == FruP1ToP5Scenario.DownForTheCount)
                .ToDictionary(f => f.TargetIndex, f => f.Slot);
            Assert.That(hostSlots.Keys.Select(i => (int)i), Is.EquivalentTo(Enumerable.Range(0, 8)), "the host's own");
            var helpers = new List<uint>();
            foreach (var c in clients)
            {
                var ability = c.Fake.Timeline.Rows.Single(row => row["kind"] == "ability" && row["id"] == FruP1ToP5Scenario.PartyDownId.ToString());
                var effectAt = float.Parse(ability["t"], System.Globalization.CultureInfo.InvariantCulture);
                var helperId = uint.Parse(ability["actor"], System.Globalization.NumberStyles.HexNumber);
                helpers.Add(helperId);
                var gains = c.Fake.BattleCharas.FullStatuses.Where(f => f.Status.StatusId == FruP1ToP5Scenario.DownForTheCount).ToList();
                var shown = c.Fake.Timeline.Rows.Where(row => row["kind"] == "status_gain" && row["id"] == FruP1ToP5Scenario.DownForTheCount.ToString()).ToList();
                Assert.That(gains.ToDictionary(f => f.TargetIndex, f => f.Slot), Is.EquivalentTo(hostSlots), $"{c.Seat}: each index once, in the host's slot");
                Assert.That(gains.Select(f => f.Sequence).Distinct().Count(), Is.EqualTo(1), $"{c.Seat}: one sequence");
                Assert.That(gains.Select(f => f.Character), Does.Contain(c.Fake.BattleCharas.Player.EntityId).And.Some.Not.EqualTo(c.Fake.BattleCharas.Player.EntityId),
                    $"{c.Seat}: its own player and the others");
                Assert.That(gains.Select(f => f.Status), Is.All.EqualTo(new StatusSlot(FruP1ToP5Scenario.DownForTheCount, FruP1ToP5Scenario.DownForTheCountParam, 0f, helperId)),
                    $"{c.Seat}: from its own helper");
                Assert.That(gains.Select(f => f.At - effectAt - FruP1ToP5ScenarioTests.DownForTheCountConfirms[f.TargetIndex]), Is.All.EqualTo(0f).Within(2 / 60f + 0.001f),
                    $"{c.Seat}: by its index after its own effect");
                foreach (var f in gains)
                    Assert.That(shown.Where(row => row["actor"] == f.Character.ToString("X8") && row["target"] == helperId.ToString("X8")
                            && row["detail"].Contains($"param={FruP1ToP5Scenario.DownForTheCountParam}")
                            && float.Parse(row["t"], System.Globalization.CultureInfo.InvariantCulture) <= f.At).ToList(),
                        Has.Count.EqualTo(1), $"{c.Seat}: {f.Character:X8} listed it first");
            }
            Assert.That(helpers.Distinct().Count(), Is.GreaterThan(1), "the clients' helpers go by their own numbers");
            Assert.That(clients.Select(c => c.Fake.Timeline.Rows.Count(row => row["kind"] == "ability" && row["id"] == FruP1ToP5Scenario.PartyDownId.ToString())),
                Is.All.EqualTo(1), "every client's own game plays 40232");
            Assert.That(clients.Select(c => c.Fake.Timeline.Rows.Count(row => row["kind"] == "ability" && row["id"] == FruP1ToP5Scenario.UsurperLeavesId.ToString())),
                Is.All.EqualTo(1), "and the Usurper's 40231");
            Assert.That(host.StreamSent.Where(s => s.Message.Seq > drawIn.Seq).Select(s => s.Message).Where(m => m is PushMessage or KnockbackMessage),
                Is.Empty, "no forced move on top of the entry");
            foreach (var (seat, (own, onHost, reach)) in seen)
            {
                Assert.That(own, Is.EqualTo(reach).Within(0.05f), $"{seat} drawn in once");
                Assert.That(onHost, Is.EqualTo(reach).Within(0.1f), $"the host's {seat}");
            }
        });
        // Every client's one copy of each P4 boss hides, is placed, shows and leaves just after Pandora
        // turns selectable.
        Until(() => clients.All(c => !c.Game.World.Children.OfType<SimEnemy>().Any(e => e.IsActive && e.BNpcBaseId is BNpcBaseId.UsurperP4 or BNpcBaseId.OracleP4)),
            "both P4 bosses left every client", 2);
        Assert.Multiple(() =>
        {
            foreach (var client in clients)
            foreach (var (baseId, hide, show, x) in new[]
                     {
                         (BNpcBaseId.UsurperP4, TimelineId.UsurperHide, ActionTimelineId.WarpEnd, 94.5f),
                         (BNpcBaseId.OracleP4, TimelineId.OracleHide, TimelineId.OracleShow, 105.5f),
                     })
            {
                var spawns = client.Fake.Timeline.Rows.Where(row => row["kind"] == "spawn" && row["id"] == baseId.ToString()).ToList();
                Assert.That(spawns, Has.Count.EqualTo(1), $"{client.Seat} {baseId}");
                var steps = client.Fake.Timeline.Rows.Where(row => row["actor"] == spawns.FirstOrDefault()?["actor"]
                                                                   && (row["kind"] is "set_pos" or "despawn" || row["kind"] == "ac" && row["id"] == "0x197"))
                    .Select(row => row["kind"] == "set_pos" ? $"set_pos {row["x"]} {row["z"]} {row["rot"]}" : row["kind"] == "ac" ? row["p"] : row["kind"]).TakeLast(4).ToList();
                Assert.That(steps, Is.EqualTo(new[] { $"0x{hide:X}", $"set_pos {SimTimeline.F(x)} {SimTimeline.F(100f)} {SimTimeline.F(0f)}", $"0x{show:X}", "despawn" }),
                    $"{client.Seat} {baseId}");
            }
        });
        if (enrage)
        {
            // The off-tank's limit break 3 covers the Box: the host's +300s at its ActionEffect, reason 3,
            // reach each seat's own gauge as the same writes. The host's mitigation checks are on, so the Box
            // lands its hit under that limit break rather than a harmless one; the rest of the run keeps the
            // setting it had.
            var hostActionsWere = host.Fake.UserActions.Enabled;
            host.Do(() => host.Fake.UserActions.Enabled = true);
            Until(() => host.Fake.Timeline.Rows.Any(row => row["kind"] == "cast" && row["id"] == FruP5PandoraScenario.PandorasBoxId.ToString()),
                "Pandora began the Box", 110);
            var pressAt = frame + 8 * 60;
            Until(() => frame >= pressAt, "the limit break's moment ahead of the Box", 9);
            offTank.Do(() =>
            {
                var id = LimitBreakHandler.ActionId(offTank.Fake.BattleCharas.Player.ClassJob, 3);
                Assert.That(offTank.Game.World.Party.LimitBreak.FilledBars, Is.EqualTo(3));
                offTank.Fake.UserActions.Act(new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, id, (ulong)offTank.Game.Player!.GameObjectId)
                    { SourceSequence = 102 });
                EnabledJobActionHandler.OnAction(ActionType.Action, id, (ulong)offTank.Game.Player!.GameObjectId);
            });
            // Full HP going in, so each seat's own game can show the Box taking it down.
            host.Do(() =>
            {
                var hostLedger = host.Game.World.Combat!;
                foreach (var member in host.Game.World.Party.AllMembers()) hostLedger.SetHp(member, hostLedger.MaxHp(member)!.Value);
            });
            List<string> BoxGains(TestClient client) => client.Fake.Timeline.Rows
                .Where(row => row["kind"] == "ac_self" && row["id"] == "0x1F9" && row["p"].Split(',') is [_, _, _, "0x3", ..]).Select(row => row["p"]).ToList();
            Until(() => BoxGains(host).Count > 0 && clients.All(c => BoxGains(c).SequenceEqual(BoxGains(host)) && c.Game.World.Party.LimitBreak.Units == host.Game.World.Party.LimitBreak.Units),
                "every seat's gauge took the Box's gains", 10);
            // The host's HP confirmations follow its ActionEffect by 2.485s, one per seat on its sequence,
            // the gains already sent with the ActionEffect.
            List<(double At, GamePacket Packet)> Timed() => host.StreamSent.Where(s => s.Message is GamePacketsMessage)
                .SelectMany(s => ((GamePacketsMessage)s.Message).Packets.Select(p => (s.At, p))).ToList();
            var (effectAt, effectPacket) = Timed().Single(p => p.Packet is EffectPacket { ActionId: FruP5PandoraScenario.PandorasBoxId });
            var boxSequence = ((EffectPacket)effectPacket).Sequence;
            List<(double At, EffectResultPacket Result)> Confirms() => Timed().Where(p => p.Packet is EffectResultPacket r && r.Sequence == boxSequence)
                .Select(p => (p.At, (EffectResultPacket)p.Packet)).ToList();
            // Each client's own game, the host's included: one result per seat on the sequence its own Box
            // ActionEffect took, found in the frame its first one maps to that ActionEffect, each taking that seat
            // below the HP it showed as the ActionEffect came in.
            const int fakeSlots = 100;
            var shownAtEffect = clients.ToDictionary(c => c, c => Enumerable.Range(-1, fakeSlots + 1).Select(c.Fake.BattleCharas.ActorAt)
                .OfType<FakeCharacter>().ToDictionary(a => a.EntityId, a => a.Health));
            int BoxImpacts(TestClient c) => c.Fake.Timeline.Rows.Count(row => row["kind"] == "impact" && row["id"] == FruP5PandoraScenario.PandorasBoxId.ToString());
            var frameFrom = clients.ToDictionary(c => c, c => c.Fake.BattleCharas.EffectResults.Count);
            var applied = new Dictionary<TestClient, List<(uint Character, uint Sequence, byte TargetIndex, uint Health, uint Entity, byte? ClearedSlot)>>();
            Until(() =>
            {
                foreach (var c in clients.Where(c => !applied.ContainsKey(c)))
                {
                    var results = c.Fake.BattleCharas.EffectResults;
                    if (BoxImpacts(c) > 0)
                        applied[c] = results.Skip(frameFrom[c]).GroupBy(r => r.Sequence).Single(g => g.Select(r => r.TargetIndex).Distinct().Count() == 8).ToList();
                    else frameFrom[c] = results.Count;
                }
                return applied.Count == clients.Count();
            }, "every client applied the Box's results", 4);
            float RowAt(TestClient c, string kind) => float.Parse(c.Fake.Timeline.Rows.Single(row => row["kind"] == kind
                && row["id"] == FruP5PandoraScenario.PandorasBoxId.ToString())["t"], System.Globalization.CultureInfo.InvariantCulture);
            Assert.Multiple(() =>
            {
                foreach (var c in clients)
                {
                    Assert.That(applied[c].Select(r => (int)r.TargetIndex), Is.EquivalentTo(Enumerable.Range(0, 8)), $"{c.Seat}: each seat once");
                    Assert.That(applied[c].Where(r => r.Health >= shownAtEffect[c].GetValueOrDefault(r.Character)), Is.Empty, $"{c.Seat}: old HP to new");
                    Assert.That(RowAt(c, "impact") - RowAt(c, "ability"), Is.EqualTo(FruP5PandoraScenario.BoxConfirmsAfterEffect).Within(2 / 60f + 0.001f),
                        $"{c.Seat}: its own game's ActionEffect to its result");
                }
            });
            Until(() => Confirms().Count >= 8, "the host confirmed the Box's HP", 4);
            Assert.Multiple(() =>
            {
                Assert.That(Confirms().Select(c => (int)c.Result.TargetIndex), Is.EquivalentTo(Enumerable.Range(0, 8)), "each seat once");
                Assert.That(Confirms().Select(c => c.At - effectAt), Is.All.GreaterThan(2.234)
                    .And.All.EqualTo(FruP5PandoraScenario.BoxConfirmsAfterEffect).Within(1 / 60d + 0.001));
                Assert.That(Timed().Where(p => p.Packet is ControlPacket { Category: 0x1F9, Args: [_, _, _, 3, ..] }).Select(p => p.At),
                    Is.All.EqualTo(effectAt), "the gains went out with the ActionEffect");
            });
            var hostPackets = host.StreamSent.Select(s => s.Message).OfType<GamePacketsMessage>().SelectMany(m => m.Packets).ToList();
            var boxEffect = hostPackets.FindIndex(p => p is EffectPacket { ActionId: FruP5PandoraScenario.PandorasBoxId });
            Assert.Multiple(() =>
            {
                Assert.That(BoxGains(host), Has.Count.EqualTo(8));
                Assert.That(hostPackets.Skip(boxEffect - 8).Take(8), Is.All.Matches<GamePacket>(p => p is ControlPacket { Category: 0x1F9, Args: [_, _, _, 3, ..] }),
                    "the eight writes go out right before the Box's ActionEffect");
                Assert.That(clients.Select(c => c.Fake.Timeline.Rows.Count(row => row["kind"] == "ability" && row["id"] == FruP5PandoraScenario.PandorasBoxId.ToString())),
                    Is.All.EqualTo(1), "every client's own game plays the Box");
            });
            host.Do(() => host.Fake.UserActions.Enabled = hostActionsWere);
            Until(() => clients.All(c => c.Game.Status == SessionStatus.Frozen), "all the clients saw Pandora's failure", 285);
            Assert.That(Confirms(), Has.Count.EqualTo(8), "the Box's HP confirmed once, to the run's end");
            Assert.That(clients.Select(c => c.Fake.BattleCharas.EffectResults.Count(r => r.Sequence == applied[c][0].Sequence)), Is.All.EqualTo(8),
                "each client applied it once, to the run's end");
            Assert.That(host.Game.LastRun!.Issues.Any(i => i.Description.Contains("Paradise Lost")), Is.True);
            int Abilities(TestClient client, uint id) => client.Fake.Timeline.Rows.Count(row => row["kind"] == "ability" && row["id"] == id.ToString());
            Assert.That(clients.Select(c => (Abilities(c, FruP5PandoraScenario.ParadiseLostId), Abilities(c, FruP5PandoraScenario.ParadiseLostHitId))),
                Is.All.EqualTo((1, 1)), "every client's own game plays Paradise Lost's bar and its hit once");
            // Her bar marks the seats and confirms nothing; the helper's hit is typeless and lethal.
            var sent = host.StreamSent.Select(s => s.Message).OfType<GamePacketsMessage>().SelectMany(m => m.Packets).ToList();
            var bar = sent.OfType<EffectPacket>().Single(p => p.ActionId == FruP5PandoraScenario.ParadiseLostId);
            var hit = sent.OfType<EffectPacket>().Single(p => p.ActionId == FruP5PandoraScenario.ParadiseLostHitId);
            var marker = ActionEffectEntry.ActionMarker(FruP5PandoraScenario.ParadiseLostHitId);
            Assert.Multiple(() =>
            {
                Assert.That(new[] { bar.AnimationTarget, hit.AnimationTarget }, Is.EqualTo(new[] { bar.Actor, hit.Actor }), "each animates on its caster");
                Assert.That(new[] { bar.AnimationLock, hit.AnimationLock }, Is.EqualTo(new[] { 13.80f, 12.60f }).Within(0.001f));
                Assert.That(bar.Targets!.Select(t => t.Effects), Is.Not.Empty.And.All.EqualTo(new[] { ActionEffectEntry.ActionMarker(FruP5PandoraScenario.ParadiseLostId) }));
                Assert.That(sent.OfType<EffectResultPacket>().Where(r => r.Sequence == bar.Sequence), Is.Empty);
                Assert.That(hit.Targets!.Select(t => t.Effects!.Select(e => (e.Type, e.Param1, e.Param4)).ToList()),
                    Is.Not.Empty.And.All.EqualTo(new[] { ((byte)0x03, (byte)0, (byte)0x40), (marker.Type, marker.Param1, marker.Param4) }));
                Assert.That(sent.OfType<EffectResultPacket>().Count(r => r.Sequence == hit.Sequence), Is.EqualTo(hit.Targets!.Count));
                Assert.That(clients.Select(c => c.Fake.Timeline.Rows.Count(row => row["kind"] == "impact" && row["id"] == FruP5PandoraScenario.ParadiseLostId.ToString())),
                    Is.All.Zero, "no client applies a result for her bar");
            });
        }
        else
        {
            host.Do(() => ledger.DealBossDamage(ledger.BossHp));
            Assert.That(ledger.BossHp, Is.EqualTo(1));
            Until(() => ledger.Boss?.CastActionId == FruP5PandoraScenario.ParadiseLostId, "Pandora began Paradise Lost", 255);
            host.Do(() => ledger.DealBossDamage(ledger.BossHp));
            Until(() => clients.All(c => c.Game.Status is SessionStatus.Succeeded or SessionStatus.CompletedWithMistake),
                "all the clients saw the Pandora clear");
        }
        // Each client's own track changes after the run's silent start, as its own setting has them.
        var stageTracks = new[] { FruZone.P2.Bgm, FruZone.P3.Bgm, FruZone.P4Opening.Bgm, FruP1ToP5Scenario.Silence, FruZone.P5.Bgm }.Select(id => id.ToString()).ToList();
        List<string> Tracks(TestClient client) => client.Fake.Timeline.Rows.Where(row => row["kind"] == "bgm").Select(row => row["id"]).ToList();
        Assert.Multiple(() =>
        {
            foreach (var client in clients)
                Assert.That(Tracks(client), Is.EqualTo(client.Config.SuppressBgm ? [] : stageTracks), $"{client.Seat}'s music");
            Assert.That(clients.Select(c => c.Game.Status).Distinct().Count(), Is.EqualTo(1));
            if (!enrage) Assert.That(ledger.Closed, Is.True);
            Assert.That(host.Game.World.Party.AllMembers().OfType<SimNetworkPuppet>().Count(), Is.EqualTo(players - 1));
            Assert.That(clients.Skip(1).All(c => c.Game.World.Combat is null), Is.True);
            Assert.That(host.StreamSent.Select(s => s.Message).OfType<StartMessage>().Count(), Is.EqualTo(1));
        });
    }

    // The shared multiplayer suites play peers as debug bots, which needs the AI replay. Every
    // released multiplayer scenario has it; the whole duty, without it, is not released.
    [Test]
    public void EveryReleasedMultiplayerScenarioReplaysOnPeers()
    {
        var multiplayer = ScenarioCatalog.Create().Scenarios.Where(s => s.SupportsMultiplayer).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(multiplayer.Where(s => !MultiplayerManager.ReplaysOnPeers(s)).Select(s => s.GetType()), Is.Empty);
            Assert.That(multiplayer, Has.Count.EqualTo(17), "the scenarios the shared suites cover with bot peers");
        });
    }

    // A peer's own debug bot needs the AI replay the whole duty doesn't have, so the host refuses
    // it rather than run a seat that stands idle yet counts as a bot. The host's own bot plays.
    [Test]
    public void TheWholeFruDutyRefusesAPeersDebugBotButNotTheHosts()
    {
        var relay = new TestRelay(19, _ => TestRelay.Perfect);
        var clients = new[] { PartyRole.MainTank, PartyRole.OffTank, PartyRole.RegenHealer }.Select((role, i) => new TestClient(role.ToString(),
            role, 13, relay, i == 0, 17 * i, i == 0 ? (0, 0) : (2, 6), new ScenarioCatalog([new FruP1ToP5Scenario(supportsMultiplayer: true)]))).ToArray();
        var (host, botPeer) = (clients[0], clients[1]);
        var frame = 0;
        void Until(Func<bool> condition, string description)
        {
            var deadline = frame + 20 * 60;
            while (!condition() && frame < deadline)
            {
                relay.AdvanceTo(++frame / 60d);
                foreach (var client in clients) client.Frame(1f / 60f);
            }
            Assert.That(condition(), Is.True, () => description + "\n" + string.Join("\n", host.Log.Lines.TakeLast(18)));
        }

        host.Do(() =>
        {
            host.Multiplayer.HostSession(TestRelay.Address);
            host.Multiplayer.ClaimRole(host.Seat);
        });
        foreach (var peer in clients.Skip(1))
            peer.Do(() => peer.Multiplayer.JoinSession(TestRelay.Address, host.Multiplayer.SessionCode!));
        Until(() => clients.All(c => c.Multiplayer.Session.Names.Count == clients.Length), "all the clients reached the lobby");
        foreach (var peer in clients.Skip(1)) peer.Do(() => peer.Multiplayer.ClaimRole(peer.Seat));
        Until(() => clients.All(c => c.Multiplayer.Session.ClaimedBy.Count == clients.Length), "every player claimed a seat");
        botPeer.Do(() => botPeer.Multiplayer.SetDebugBotControlled(true));
        Until(() => host.Multiplayer.Session.DebugBots.Contains(botPeer.PeerId), "the host saw the peer's debug bot");

        var selection = new AnoMech.ScenarioSelection(host.Game.Catalog.Scenarios.OfType<FruP1ToP5Scenario>().Single(), 0, 0, 13, null);
        host.Do(() => host.Multiplayer.StartScenario(selection));
        Assert.That(host.Multiplayer.StartCheckFailureReason, Does.Contain(botPeer.Name).And.Contain("Debug AI bot"));
        Assert.That(host.StreamSent.Any(s => s.Message is StartCheckMessage or EnterMessage), Is.False);

        botPeer.Do(() => botPeer.Multiplayer.SetDebugBotControlled(false));
        host.Do(() => host.Multiplayer.SetDebugBotControlled(true));
        Until(() => clients.All(c => !c.Multiplayer.Session.DebugBots.Contains(botPeer.PeerId) && c.Multiplayer.Session.DebugBots.Contains(host.PeerId)),
            "every client saw only the host's debug bot");
        host.Do(() => host.Multiplayer.StartScenario(selection));
        Until(() => clients.All(c => c.Game.ActiveScenario is FruP1ToP5Scenario), "the run started with the host's own debug bot");
        bool? hostBot = null, peerSeatBot = null;
        host.Do(() =>
        {
            hostBot = host.Game.World.Party.IsBotDriven(host.Game.Player!);
            peerSeatBot = host.Game.World.Party.IsBotDriven(host.Game.World.Party.Get(botPeer.Seat)!);
        });
        Assert.Multiple(() =>
        {
            Assert.That(hostBot, Is.True);
            Assert.That(peerSeatBot, Is.False, "a human peer's seat takes no bot's exemptions");
            Assert.That(host.Game.World.Party.AllMembers().OfType<SimPartyNpc>().Count(), Is.EqualTo(8 - clients.Length), "the host's AI still fills the empty seats");
        });
    }

    // Host + two peers on SmallDuty: the second client to connect is the one whose link is cut.
    private sealed class SmallParty
    {
        public readonly TestRelay Relay;
        public readonly TestClient Host, Lost, Witness;
        public readonly TestClient[] Clients;
        private int frame;

        public SmallParty(int seed, JobId? witnessJob = null, PartyRole witnessSeat = PartyRole.RegenHealer, JobId? lostJob = null)
        {
            Relay = new TestRelay(seed, _ => TestRelay.Perfect);
            TestClient Create(PartyRole seat, bool host = false)
                => new(seat.ToString(), seat, 7, Relay, host, (int)seat * 13, (0, 0), new ScenarioCatalog([new SmallDuty()]));
            Host = Create(PartyRole.MainTank, true);
            Lost = Create(PartyRole.MeleeDpsB);
            Witness = Create(witnessSeat);
            if (witnessJob is { } job) Witness.Fake.BattleCharas.Player.ClassJob = (byte)job;
            if (lostJob is { } lost) Lost.Fake.BattleCharas.Player.ClassJob = (byte)lost;
            Clients = [Host, Lost, Witness];
            Host.Do(() =>
            {
                Host.Multiplayer.HostSession(TestRelay.Address);
                Host.Multiplayer.ClaimRole(Host.Seat);
            });
            foreach (var peer in Clients.Skip(1))
                peer.Do(() => peer.Multiplayer.JoinSession(TestRelay.Address, Host.Multiplayer.SessionCode!));
            Until(() => Clients.All(c => c.Multiplayer.Session.Names.Count == 3), "the peers joined");
            foreach (var peer in Clients.Skip(1)) peer.Do(() => peer.Multiplayer.ClaimRole(peer.Seat));
            Until(() => Clients.All(c => c.Multiplayer.Session.ClaimedBy.Count == 3), "the seats were claimed");
        }

        public StartMessage[] Starts() => Host.StreamSent.Select(s => s.Message).OfType<StartMessage>().ToArray();
        public T[] HostSent<T>() => Host.StreamSent.Select(s => s.Message).OfType<T>().ToArray();

        public long StartRun()
        {
            var count = Starts().Length + 1;
            Host.Do(() => Host.Multiplayer.StartScenario(new AnoMech.ScenarioSelection(Host.Game.Catalog.Scenarios[0], 0, 0, 23, null)));
            Until(() => Starts().Length == count && Clients.All(c => c.Game.ActiveScenario != null
                && c.Game.World.Children.OfType<SimEnemy>().Any(e => e.Targetable)), $"run {count} started on every client");
            return Starts()[^1].Clock!.RunId;
        }

        public void Advance(int frames)
        {
            for (var i = 0; i < frames; i++)
            {
                Relay.AdvanceTo(++frame / 60d);
                foreach (var client in Clients) client.Frame(1f / 60f);
            }
        }

        public void Until(Func<bool> ready, string description, int seconds = 20)
        {
            var deadline = frame + seconds * 60;
            while (!ready() && frame < deadline) Advance(1);
            Assert.That(ready(), Is.True, () => description + "\n" + string.Join("\n", Host.Log.Lines.TakeLast(18)));
        }
    }

    [Test]
    public void RemoteSuperbolideSettlesStatusAndHpOnTheHost()
    {
        var party = new SmallParty(23, JobId.Gunbreaker, PartyRole.OffTank);
        party.StartRun();
        var host = party.Host;
        var gunbreaker = party.Witness;
        var tank = host.Game.World.Party.Get(gunbreaker.Seat)!;
        var combat = host.Game.World.Combat!;
        var after = combat.MaxHp(tank)!.Value / 2;
        gunbreaker.Do(() =>
        {
            var target = (ulong)gunbreaker.Game.Player!.GameObjectId;
            var press = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, DutyActions.Superbolide, target)
                { SourceSequence = 93 };
            gunbreaker.Fake.UserActions.Act(press);
            EnabledJobActionHandler.OnAction(ActionType.Action, DutyActions.Superbolide, target);
            new ActionEffectHandler().OnAction(press);
        });
        party.Until(() => combat.Hp(tank) == after && tank.HasStatus(1836),
            "the host applied the HP ceiling and the immunity together");
        var seat = PacketActor.Seat(gunbreaker.Seat);
        party.Until(() =>
        {
            var packets = gunbreaker.StreamTaken.Select(s => s.Message).OfType<GamePacketsMessage>().SelectMany(m => m.Packets).ToList();
            var action = packets.OfType<EffectPacket>().LastOrDefault(p => p.ActionId == DutyActions.Superbolide && p.Actor == seat);
            return action is not null && packets.OfType<EffectResultPacket>().Any(p => p.Actor == seat && p.Sequence == action.Sequence
                && p.TargetIndex == 0 && p.Health == p.MaxHealth / 2);
        }, "the gunbreaker received the HP confirmation for the accepted action");
    }

    [Test]
    public void RemoteLivingDeadIsGrantedByTheHostLedger()
    {
        var party = new SmallParty(23, JobId.DarkKnight, PartyRole.OffTank);
        party.StartRun();
        var host = party.Host;
        var darkKnight = party.Witness;
        var tank = host.Game.World.Party.Get(darkKnight.Seat)!;
        var combat = host.Game.World.Combat!;
        darkKnight.Do(() =>
        {
            var target = (ulong)darkKnight.Game.Player!.GameObjectId;
            var press = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, DutyActions.LivingDead, target)
                { SourceSequence = 94 };
            darkKnight.Fake.UserActions.Act(press);
            EnabledJobActionHandler.OnAction(ActionType.Action, DutyActions.LivingDead, target);
            new ActionEffectHandler().OnAction(press);
        });
        party.Until(() => tank.HasStatus(810) && combat.Recasting(tank, DutyActions.LivingDead),
            "the host granted Living Dead from the accepted press");
    }

    // A remote Dark Knight's Living Shadow is the host's: the accepted press deals nothing itself, and from about 7s on the
    // shadow's five hits each land once on the boss under the seat, rolled from its stats. Each is confirmed once under its own
    // sequence and shown once on every client. A second press after its first hit, within the recast, summons no second shadow.
    // No seat may press the shadow's actions: the owner sending one itself settles nothing and only has its request answered.
    [Test]
    public void ARemoteLivingShadowHitsOnceEachUnderItsSeatOnEveryClient()
    {
        uint[] shadowHits = [17904, 25881, 17908, 17909, 36933];
        var party = new SmallParty(23, JobId.DarkKnight, PartyRole.OffTank);
        party.StartRun();
        var host = party.Host;
        var darkKnight = party.Witness;
        var tank = host.Game.World.Party.Get(darkKnight.Seat)!;
        var combat = host.Game.World.Combat!;
        void Summon(ushort sequence) => darkKnight.Do(() =>
        {
            var target = (ulong)darkKnight.Game.Player!.GameObjectId;
            var press = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, 16472, target) { SourceSequence = sequence };
            darkKnight.Fake.UserActions.Act(press);
            EnabledJobActionHandler.OnAction(ActionType.Action, 16472, target);
            new ActionEffectHandler().OnAction(press);
        });
        GamePacket[] Sent() => party.HostSent<GamePacketsMessage>().SelectMany(m => m.Packets).ToArray();
        EffectPacket[] Shadow() => Sent().OfType<EffectPacket>().Where(p => shadowHits.Contains(p.ActionId)).ToArray();
        Summon(96);
        party.Until(() => combat.Recasting(tank, 16472), "the host took the summon");
        var before = combat.BossHp;
        party.Advance(6 * 60);
        Assert.That((Shadow(), combat.BossHp), Is.EqualTo((Array.Empty<EffectPacket>(), before)), "nothing before its first hit");
        party.Advance(60);
        Summon(97);
        party.Advance(12 * 60);

        var hits = Shadow();
        var damage = hits.Select(p => p.Targets!.Single().Effects!.Single(e => e.Type == 0x03)).ToArray();
        uint[] amounts = [];
        var pressable = true;
        host.Do(() =>
        {
            amounts = hits.Select(p => DutyActions.PlayerHit(Natives.Data.Action(p.ActionId)!)).ToArray();
            pressable = shadowHits.Any(id => SimAssets.AllowAction(id, "test", JobId.DarkKnight));
        });
        GamePacket[] Taken(TestClient client) => client.StreamTaken.Select(s => s.Message).OfType<GamePacketsMessage>().SelectMany(m => m.Packets).ToArray();
        int Shown(TestClient client, uint actionId) => client.Fake.Timeline.Rows.Count(r => r["kind"] == "ability" && r["id"] == actionId.ToString()
            && r["damage_type"] != "");
        Assert.Multiple(() =>
        {
            Assert.That(hits.Select(p => (p.ActionId, p.Actor, p.SourceSequence)),
                Is.EqualTo(shadowHits.Select(id => (id, PacketActor.Seat(darkKnight.Seat), (ushort)0))), "the five in order, once each, the seat's");
            Assert.That(combat.BossHp, Is.EqualTo(before - (uint)damage.Sum(e => (long)e.Value)));
            Assert.That(damage.Select((e, i) => CombatStatsTests.RollsTo(e.Value, amounts[i], e.Param0, CombatStats.Baseline)),
                Is.All.True, "each one roll of its amount");
            Assert.That(hits.Select(p => Sent().OfType<EffectResultPacket>().Count(r => r.Sequence == p.Sequence && r.TargetIndex == 0)),
                Is.All.EqualTo(1), "each confirmed once under its sequence");
            Assert.That(party.Clients.SelectMany(client => shadowHits.Select(id => Shown(client, id))), Is.All.EqualTo(1), "each client shows each once");
            foreach (var peer in new[] { darkKnight, party.Lost })
            {
                var taken = Taken(peer);
                Assert.That(hits.Select(p => taken.OfType<EffectPacket>().Single(e => e.Sequence == p.Sequence).Targets!.Single().Effects!.Single(e => e.Type == 0x03)),
                    Is.EqualTo(damage), $"{peer.Seat} takes the host's damage");
                Assert.That(hits.Select(p => taken.OfType<EffectResultPacket>().Count(r => r.Sequence == p.Sequence && r.TargetIndex == 0)),
                    Is.All.EqualTo(1), $"{peer.Seat} takes each one confirmation");
            }
            Assert.That(pressable, Is.False, "not a seat's action");
        });

        var settled = combat.BossHp;
        darkKnight.Do(() =>
        {
            var target = darkKnight.Game.World.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.Targetable);
            var press = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, shadowHits[0], (ulong)target.GameObjectId) { SourceSequence = 98 };
            darkKnight.Fake.UserActions.Act(press);
            new ActionEffectHandler().OnAction(press);
        });
        party.Advance(120);
        var answers = Shadow().Skip(shadowHits.Length).ToArray();
        Assert.Multiple(() =>
        {
            Assert.That(combat.BossHp, Is.EqualTo(settled), "the owner's own Abyssal Drain settles nothing");
            Assert.That(answers.Select(p => (p.AnswerOnly, p.SourceSequence)), Is.EqualTo(new[] { (true, (ushort)98) }), "only its request answered");
            Assert.That(answers.SelectMany(p => p.Targets ?? []).SelectMany(t => t.Effects ?? []).Where(e => e.Type == 0x03), Is.Empty);
        });
    }

    // A remote Ninja's Bunshin is the host's: its stacks are granted on the accepted press, and the Spinning Edge after it spends
    // one and is copied once by the clone, as Phantom Kamaitachi is, which deals nothing of its own and spends no stack. Each
    // copy goes out under the seat, rolled from its stats, and the owner and the onlooker each take its damage and its one
    // confirmation under its sequence. Phantom Kamaitachi's copy also hits an enemy within 5y of the boss, the boss last, and
    // none past it. The owner's own press of a copy settles nothing.
    [Test]
    public void ARemoteBunshinsCopiesAreTheHostsAndEveryClientTakesEachOnce()
    {
        uint[] copies = [17413, 25775];
        var party = new SmallParty(23, JobId.Ninja, PartyRole.MeleeDpsA);
        var host = party.Host;
        var owner = party.Witness;
        party.StartRun();
        var ledger = host.Game.World.Combat!;
        var boss = ledger.Boss!;
        var ninja = host.Game.World.Party.Get(owner.Seat)!;
        owner.Do(() => owner.Game.Player!.SetPosition(boss.Position + Vector3.UnitZ));
        party.Until(() => Vector3.Distance(ninja.Position, boss.Position) < 2f, "the host has the seat in reach");
        var local = (FakeBattleChara)owner.Fake.BattleCharas.LocalPlayer;
        void Press(uint actionId, ushort sequence, bool atBoss = true)
        {
            owner.Do(() =>
            {
                var target = atBoss ? owner.Game.World.Children.OfType<SimEnemy>().Where(e => e.IsActive && e.Targetable)
                        .MinBy(e => Vector3.Distance(e.Position, owner.Game.Player!.Position))!.GameObjectId
                    : owner.Game.Player!.GameObjectId;
                var press = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, actionId, (ulong)target) { SourceSequence = sequence };
                owner.Fake.UserActions.Act(press);
                new ActionEffectHandler().OnAction(press);
            });
            party.Until(() => local.LastLocalActionEffect?.SourceSequence == sequence, $"the owner's {actionId} was answered");
            party.Advance(160);
        }
        var before = ledger.BossHp;
        Press(16493, 81, atBoss: false);
        Assert.That(ninja.FindStatus(1954)?.Stacks, Is.EqualTo((ushort?)5), "the host granted Bunshin");
        Press(2240, 82);
        SimEnemy beside = null!, past = null!;
        host.Do(() =>
        {
            SimEnemy Spawn(float x)
            {
                var enemy = host.Game.World.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.CrystalOfLight, BNpcNameId.CrystalOfLight,
                    Targetable: true, Placement: new Placement(boss.Position + x * Vector3.UnitX, 0f)))!;
                ledger.AddTarget(enemy, 100_000);
                return enemy;
            }
            (beside, past) = (Spawn(3f), Spawn(8f));
        });
        party.Until(() => party.Clients.All(c => c.Game.World.Children.OfType<SimEnemy>().Count(e => e.IsActive && e.Targetable) == 3),
            "every client has both crystals");
        Press(25774, 83);

        GamePacket[] Sent() => party.HostSent<GamePacketsMessage>().SelectMany(m => m.Packets).ToArray();
        GamePacket[] Taken(TestClient client) => client.StreamTaken.Select(s => s.Message).OfType<GamePacketsMessage>().SelectMany(m => m.Packets).ToArray();
        static ActionEffectEntry? Damage(EffectTargetPacket t) => (t.Effects ?? []).Where(e => e.Type == 0x03).Cast<ActionEffectEntry?>().SingleOrDefault();
        static ActionEffectEntry?[] Damages(EffectPacket p) => (p.Targets ?? []).Select(Damage).ToArray();
        var effects = Sent().OfType<EffectPacket>().ToArray();
        var hits = copies.Select(id => effects.Single(p => p.ActionId == id)).ToArray();
        var edge = effects.Single(p => p.ActionId == 2240 && p.SourceSequence == 82);
        var phantom = effects.Single(p => p.ActionId == 25774 && p.SourceSequence == 83);
        var struck = hits.SelectMany(p => p.Targets!.Select((t, i) => (Hit: p, t.Target, Index: (byte)i, Damage: Damage(t)!.Value))).ToArray();
        uint[] amounts = [];
        uint bossActor = 0, besideActor = 0;
        (uint Boss, uint Beside) healths = default;
        host.Do(() =>
        {
            amounts = copies.Select(id => DutyActions.PlayerHit(Natives.Data.Action(id)!)).ToArray();
            (bossActor, besideActor) = (boss.Proxy!.EntityId, beside.Proxy!.EntityId);
            healths = (boss.Proxy!.Health, beside.Proxy!.Health);
        });
        int Shown(TestClient client, uint actionId) => client.Fake.Timeline.Rows.Count(r => r["kind"] == "ability" && r["id"] == actionId.ToString()
            && r["damage_type"] != "");
        Assert.Multiple(() =>
        {
            Assert.That(hits.Select(p => (p.Actor, p.SourceSequence)), Is.All.EqualTo((PacketActor.Seat(owner.Seat), (ushort)0)), "the seat's, no press's");
            Assert.That(phantom.Targets?.SelectMany(t => t.Effects ?? []).Where(e => e.Type == 0x03), Is.Empty, "Phantom Kamaitachi deals nothing of its own");
            Assert.That(hits.Select(p => p.Targets!.Select(t => t.Target)), Is.EqualTo(new[] { new[] { bossActor }, new[] { besideActor, bossActor } }),
                "Spinning Edge's copy on its aim alone; Phantom Kamaitachi's on the crystal within 5y, the boss last, not the one past it");
            Assert.That(ledger.BossHp, Is.EqualTo(before - Damages(edge).Single()!.Value.Value
                - (uint)struck.Where(s => s.Target == bossActor).Sum(s => (long)s.Damage.Value)));
            Assert.That((ledger.TargetHp(beside), ledger.TargetHp(past)),
                Is.EqualTo(((uint?)(100_000 - struck.Single(s => s.Target == besideActor).Damage.Value), (uint?)100_000)));
            Assert.That(struck.Select(s => CombatStatsTests.RollsTo(s.Damage.Value, amounts[Array.IndexOf(copies, s.Hit.ActionId)], s.Damage.Param0,
                CombatStats.Baseline)), Is.All.True, "each target one roll of its amount");
            Assert.That((ninja.FindStatus(1954)?.Stacks, ninja.HasStatus(2723)), Is.EqualTo(((ushort?)4, false)), "one stack spent, and the Ready");
            Assert.That(struck.Select(s => Sent().OfType<EffectResultPacket>().Count(r => r.Sequence == s.Hit.Sequence && r.TargetIndex == s.Index)),
                Is.All.EqualTo(1), "one confirmation each, under its own index");
            Assert.That(Sent().OfType<EffectResultPacket>().Where(r => r.Sequence == hits[1].Sequence).Select(r => (r.TargetIndex, r.Actor, r.Health)),
                Is.EqualTo(new[] { ((byte)0, besideActor, healths.Beside), ((byte)1, bossActor, healths.Boss) }), "Phantom Kamaitachi's, at each one's HP after");
            foreach (var peer in new[] { owner, party.Lost })
            {
                var taken = Taken(peer);
                Assert.That(hits.Select(p => Damages(taken.OfType<EffectPacket>().Single(e => e.Sequence == p.Sequence))), Is.EqualTo(hits.Select(Damages)),
                    $"{peer.Seat} takes the host's damage");
                Assert.That(struck.Select(s => taken.OfType<EffectResultPacket>().Count(r => r.Sequence == s.Hit.Sequence && r.TargetIndex == s.Index)),
                    Is.All.EqualTo(1), $"{peer.Seat} takes each one confirmation");
            }
            Assert.That(party.Clients.SelectMany(client => copies.Select(id => Shown(client, id))), Is.All.EqualTo(1), "each client shows each once");
        });

        var settled = (ledger.BossHp, ledger.TargetHp(beside));
        owner.Do(() =>
        {
            var target = owner.Game.World.Children.OfType<SimEnemy>().Where(e => e.IsActive && e.Targetable)
                .MinBy(e => Vector3.Distance(e.Position, owner.Game.Player!.Position))!;
            var press = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, copies[1], (ulong)target.GameObjectId) { SourceSequence = 84 };
            owner.Fake.UserActions.Act(press);
            new ActionEffectHandler().OnAction(press);
        });
        party.Advance(120);
        var answers = Sent().OfType<EffectPacket>().Where(p => p.ActionId == copies[1]).Skip(1).ToArray();
        Assert.Multiple(() =>
        {
            Assert.That((ledger.BossHp, ledger.TargetHp(beside)), Is.EqualTo(settled), "the owner's own copy settles nothing");
            Assert.That(answers.Select(p => (p.AnswerOnly, p.SourceSequence)), Is.EqualTo(new[] { (true, (ushort)84) }), "only its request answered");
            Assert.That(answers.SelectMany(p => p.Targets ?? []).SelectMany(t => t.Effects ?? []).Where(e => e.Type == 0x03), Is.Empty);
        });
    }

    // A remote Summoner's Phoenix is the host's: neither Summon Phoenix nor Enkindle Phoenix, which the sheet doesn't mark player
    // actions, deals anything of its own, yet both pass the host's gates for the seat's job. The demi swings at the enemy the
    // owner's Fountain of Fire landed on, Revelation follows the Enkindle, each once under the seat, and the owner and the onlooker each
    // take its damage and its one confirmation. Neither pet's id is a press: the owner's own settles nothing. The owner's
    // client waits on its summons: an Ifrit II before any demi is answered to it alone and changes nothing, the Phoenix the
    // host took applies once, and none once the duty's ledger ended.
    [Test]
    public void ARemoteSummonersPetsHitForItsCommandsOnceOnEveryClient()
    {
        uint[] pets = [16519, 16518];
        var party = new SmallParty(23, JobId.Summoner, PartyRole.MeleeDpsA);
        var host = party.Host;
        var owner = party.Witness;
        party.StartRun();
        var ledger = host.Game.World.Combat!;
        var boss = ledger.Boss!;
        var summoner = host.Game.World.Party.Get(owner.Seat)!;
        owner.Do(() => owner.Game.Player!.SetPosition(boss.Position + Vector3.UnitZ));
        party.Until(() => Vector3.Distance(summoner.Position, boss.Position) < 2f, "the host has the seat in reach");
        var local = (FakeBattleChara)owner.Fake.BattleCharas.LocalPlayer;
        var waited = new List<uint>();
        void Act(uint actionId, ushort sequence)
        {
            owner.Do(() =>
            {
                var target = owner.Game.World.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.Targetable).GameObjectId;
                var press = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, actionId, (ulong)target) { SourceSequence = sequence };
                owner.Fake.UserActions.Act(press);
                new ActionEffectHandler().OnAction(press);
                if (JobActionHandler.AwaitsTheLedger(press)) waited.Add(actionId);
            });
        }
        void Press(uint actionId, ushort sequence)
        {
            Act(actionId, sequence);
            party.Until(() => local.LastLocalActionEffect?.SourceSequence == sequence, $"the owner's {actionId} was answered");
            party.Advance(160);
        }
        GamePacket[] Sent() => party.HostSent<GamePacketsMessage>().SelectMany(m => m.Packets).ToArray();
        GamePacket[] Taken(TestClient client) => client.StreamTaken.Select(s => s.Message).OfType<GamePacketsMessage>().SelectMany(m => m.Packets).ToArray();
        static ActionEffectEntry[] Damage(EffectPacket p) => (p.Targets ?? []).SelectMany(t => t.Effects ?? []).Where(e => e.Type == 0x03).ToArray();
        EffectPacket[] Pet(uint actionId) => Sent().OfType<EffectPacket>().Where(p => p.ActionId == actionId).ToArray();

        Act(25838, 80);
        party.Advance(160);
        var refused = Sent().OfType<EffectPacket>().Where(p => p.ActionId == 25838).ToArray();
        Assert.Multiple(() =>
        {
            Assert.That(refused.Select(p => (p.SourceSequence, p.AnswerOnly, p.ShownBy)), Is.EqualTo(new[] { ((ushort)80, true, (PartyRole?)owner.Seat) }),
                "an Ifrit II before any demi answered to its owner alone");
            Assert.That(party.Lost.Fake.Timeline.Rows.Count(r => r["kind"] == "ability" && r["id"] == "25838"), Is.Zero, "and shown no one else");
            Assert.That(owner.Fake.UserActions.AcceptedSummons, Is.Empty, "it changes nothing");
        });

        var before = ledger.BossHp;
        Press(25831, 81);
        Assert.That(ledger.BossHp, Is.EqualTo(before), "the summon deals nothing of its own");
        Press(16514, 82);
        party.Until(() => Pet(pets[0]).Length == 1, "the demi swung");
        Press(16516, 83);
        party.Until(() => Pet(pets[1]).Length == 1, "Revelation went out");
        party.Advance(160);

        var effects = Sent().OfType<EffectPacket>().ToArray();
        var commands = new[] { (25831u, (ushort)81), (16516u, (ushort)83) }.Select(c => effects.Single(p => p.ActionId == c.Item1 && p.SourceSequence == c.Item2)).ToArray();
        var fountain = effects.Single(p => p.ActionId == 16514 && p.SourceSequence == 82);
        var hits = pets.Select(id => Pet(id).First()).ToArray();
        uint[] amounts = [];
        uint bossActor = 0;
        host.Do(() =>
        {
            amounts = pets.Select(id => DutyActions.PlayerHit(Natives.Data.Action(id)!)).ToArray();
            bossActor = boss.Proxy!.EntityId;
        });
        int Shown(TestClient client, uint actionId) => client.Fake.Timeline.Rows.Count(r => r["kind"] == "ability" && r["id"] == actionId.ToString()
            && r["damage_type"] != "");
        Assert.Multiple(() =>
        {
            Assert.That(new uint[] { 25831, 16516, 36992, 36998 }.Select(id => SimAssets.AllowAction(id, "test", JobId.Summoner)), Is.All.True,
                "the commands the sheet doesn't mark player actions pass for the seat's job");
            Assert.That(pets.Select(id => SimAssets.AllowAction(id, "test", JobId.Summoner)), Is.All.False, "no pet's id is a press");
            Assert.That(commands.Select(Damage), Is.All.Empty, "neither command deals anything of its own");
            Assert.That(hits.Select(p => (p.Actor, p.SourceSequence)), Is.All.EqualTo((PacketActor.Seat(owner.Seat), (ushort)0)), "the seat's, no press's");
            Assert.That(hits.Select(p => p.Targets!.Select(t => t.Target)), Is.All.EqualTo(new[] { bossActor }), "on the enemy the owner hit");
            Assert.That(ledger.BossHp, Is.EqualTo(before - Damage(fountain).Single().Value - (uint)effects.Where(p => pets.Contains(p.ActionId))
                .Sum(p => (long)Damage(p).Single().Value)));
            Assert.That(hits.Select((p, i) => CombatStatsTests.RollsTo(Damage(p).Single().Value, amounts[i], Damage(p).Single().Param0, CombatStats.Baseline)),
                Is.All.True, "each one roll of its amount");
            Assert.That(hits.Select(p => Sent().OfType<EffectResultPacket>().Count(r => r.Sequence == p.Sequence && r.TargetIndex == 0)), Is.All.EqualTo(1));
            foreach (var peer in new[] { owner, party.Lost })
            {
                var taken = Taken(peer);
                Assert.That(hits.Select(p => Damage(taken.OfType<EffectPacket>().Single(e => e.Sequence == p.Sequence)).Single()),
                    Is.EqualTo(hits.Select(p => Damage(p).Single())), $"{peer.Seat} takes the host's damage");
                Assert.That(hits.Select(p => taken.OfType<EffectResultPacket>().Count(r => r.Sequence == p.Sequence && r.TargetIndex == 0)),
                    Is.All.EqualTo(1), $"{peer.Seat} takes each one confirmation");
            }
            Assert.That(party.Clients.Select(client => Shown(client, pets[1])), Is.All.EqualTo(1), "each client shows Revelation once");
            Assert.That(party.Clients.Select(client => Shown(client, pets[0])), Is.All.EqualTo(Pet(pets[0]).Length), "and each swing once");
            Assert.That(waited, Is.EqualTo(new uint[] { 25838, 25831 }), "the owner's client waited on both summons, and on nothing else");
            Assert.That(owner.Fake.UserActions.AcceptedSummons.Select(a => a.ActionId), Is.EqualTo(new uint[] { 25831 }), "the Phoenix taken, once");
        });

        var settled = ledger.BossHp;
        var answered = Pet(pets[0]).Length;
        Act(pets[0], 84);
        party.Advance(120);
        var answers = Sent().OfType<EffectPacket>().Where(p => p.ActionId == pets[0] && p.SourceSequence == 84).ToArray();
        Assert.Multiple(() =>
        {
            Assert.That(ledger.BossHp, Is.EqualTo(settled - (uint)Pet(pets[0]).Skip(answered).Where(p => p.SourceSequence == 0).Sum(p => (long)Damage(p).Single().Value)),
                "the owner's own Scarlet Flame settles nothing");
            Assert.That(answers.Select(p => p.AnswerOnly), Is.EqualTo(new[] { true }), "only its request answered");
            Assert.That(answers.SelectMany(Damage), Is.Empty);
        });

        host.Do(() =>
        {
            ledger.Dispose();
            host.Game.World.Combat = null;
        });
        Act(25838, 85);
        party.Advance(160);
        var unsettled = Sent().OfType<EffectPacket>().Where(p => p.ActionId == 25838 && p.SourceSequence == 85).ToArray();
        host.Do(() => host.Game.World.Combat = ledger);
        Assert.Multiple(() =>
        {
            Assert.That(unsettled.Select(p => p.AnswerOnly), Is.EqualTo(new[] { true }), "an Ifrit II with the duty's ledger ended answered alone");
            Assert.That(waited, Is.EqualTo(new uint[] { 25838, 25831, 25838 }), "and waited on");
            Assert.That(owner.Fake.UserActions.AcceptedSummons.Select(a => a.ActionId), Is.EqualTo(new uint[] { 25831 }), "it changes nothing");
        });
    }

    // Each played seat's damage stats on the host are its own client's: the host's from its stage, a peer's from the
    // Entered it sent for the run. A peer that sent none or an unusable one, and every AI seat, get the baseline. The
    // wipe's fresh run takes them afresh; an Entered for the last run, a second one, or one in another peer's name
    // changes nothing. Output stats go with their own seat's snapshot, the host's to no other.
    [Test]
    public void TheHostSeatsEachPlayersOwnDamageStatsForTheRun()
    {
        var party = new SmallParty(23);
        var (host, lost, witness) = (party.Host, party.Lost, party.Witness);
        static CombatStats Synced(int criticalHit, int directHit) => new(CombatStats.SupportedLevel, criticalHit, directHit, CombatStatsSource.Synced);
        var hostFirst = new CombatStats(CombatStats.SupportedLevel, 2_514, 1_380, CombatStatsSource.PlayerState, CombatStatsTests.Output);
        host.Fake.Zone.CombatStats = hostFirst;
        lost.Fake.Zone.CombatStats = Synced(int.MaxValue, 1_000);
        witness.Fake.Zone.CombatStats = null;
        var firstRun = party.StartRun();
        CombatStats[] Seated() => party.Clients.Select(c => host.Game.World.Party.CombatStatsOf(host.Game.World.Party.Get(c.Seat)!)).ToArray();
        Assert.Multiple(() =>
        {
            Assert.That(Seated(), Is.EqualTo(new[] { hostFirst, CombatStats.Baseline, CombatStats.Baseline }));
            Assert.That(host.Game.World.Party.AllMembers().OfType<SimPartyNpc>().Select(host.Game.World.Party.CombatStatsOf).ToList(),
                Has.Count.EqualTo(5).And.All.EqualTo(CombatStats.Baseline));
        });

        var lostSecond = new CombatStats(CombatStats.SupportedLevel, 1_900, 2_100, CombatStatsSource.PlayerState,
            CombatStatsTests.Output with { Strength = 240, Intelligence = 5_300, Determination = 2_100, PhysicalDamage = 141, MagicDamage = 141, DelayMs = 3_280 });
        var (hostSecond, witnessSecond, bogus) = (Synced(2_200, 1_700), Synced(1_100, 600), Synced(3_333, 3_333));
        host.Fake.Zone.CombatStats = hostSecond;
        lost.Fake.Zone.CombatStats = lostSecond;
        witness.Fake.Zone.CombatStats = witnessSecond;
        var starts = party.Starts().Length;
        host.Do(() => host.Game.World.Party.WipeAllPlayers(SimCharacterDeathExtensions.Environment, "test party wipe"));
        party.Until(() => party.HostSent<EnterMessage>().Length == 2, "the host called the fresh run in");
        var secondRun = party.HostSent<EnterMessage>()[^1].RunId;
        Assert.That(secondRun, Is.Not.EqualTo(firstRun));
        party.Relay.SendFrom(lost.PeerId, new EnteredMessage(lost.PeerId, firstRun, bogus));
        party.Relay.SendFrom(witness.PeerId, new EnteredMessage(lost.PeerId, secondRun, bogus));
        var entered = $"{lost.Name} is in the zone";
        party.Until(() => host.Log.Lines.Count(line => line.Contains(entered)) == 2, "the peer's own Entered for the fresh run");
        party.Relay.SendFrom(lost.PeerId, new EnteredMessage(lost.PeerId, secondRun, bogus));
        party.Until(() => party.Starts().Length == starts + 1 && party.Clients.All(c => c.Game.ActiveScenario != null
            && c.Game.World.Children.OfType<SimEnemy>().Any(e => e.Targetable)), "the fresh run started on every client");
        party.Advance(30);
        Assert.Multiple(() =>
        {
            Assert.That(Seated(), Is.EqualTo(new[] { hostSecond, lostSecond, witnessSecond }));
            Assert.That(party.Relay.Rejected.Where(line => line.StartsWith(nameof(EnteredMessage))).ToList(), Has.Count.EqualTo(1), "the one in another peer's name");
            Assert.That(host.Log.Lines.Count(line => line.Contains(entered)), Is.EqualTo(2), "the stale and the second one were not taken");
        });
    }

    // Each peer's hit is rolled once, by the host, from that seat's own stats: the host's ledger, the presser's answer and
    // the other peer's copy carry its one amount and flags. The seats' rolls of a critical Kaeshi: Setsugekka don't meet:
    // the Lost's ×1.434 is always direct too (1,702-1,881), the Witness's ×1.657 never (1,574-1,739). Each presses once the
    // host holds its move (its puppet where the seat stands), either seat first.
    [TestCase(true)]
    [TestCase(false)]
    public void EachPeersHitIsRolledOnceByTheHostFromItsOwnSeatsStats(bool lostFirst)
    {
        const uint kaeshi = 16486;
        var (party, direct, keen) = TwoSamurai();
        var host = party.Host;
        var ledger = host.Game.World.Combat!;
        var boss = ledger.Boss!;
        static ActionEffectEntry Damage(IEnumerable<ActionEffectEntry>? effects) => effects!.Single(e => e.Type == 0x03);
        GamePacket[] Taken(TestClient client) => client.StreamTaken.Select(s => s.Message).OfType<GamePacketsMessage>().SelectMany(m => m.Packets).ToArray();

        var seats = new[]
        {
            (Owner: party.Lost, Other: party.Witness, Stats: direct, OtherStats: keen, Sequence: (ushort)91),
            (Owner: party.Witness, Other: party.Lost, Stats: keen, OtherStats: direct, Sequence: (ushort)92),
        };
        foreach (var (owner, other, stats, otherStats, sequence) in lostFirst ? seats : seats.Reverse())
        {
            var caster = host.Game.World.Party.Get(owner.Seat)!;
            var reach = boss.Position + Vector3.UnitZ;
            owner.Do(() => owner.Game.Player!.SetPosition(reach));
            party.Until(() => Vector3.Distance(caster.Position, reach) < 0.01f, "the host has the seat's move");
            var before = ledger.BossHp;
            PressKaeshi(owner, sequence);
            var local = (FakeBattleChara)owner.Fake.BattleCharas.LocalPlayer;
            party.Until(() => local.LastLocalActionEffect is { SourceSequence: var answered } && answered == sequence, "the owner received the host's release");
            party.Advance(60);

            var releases = party.HostSent<GamePacketsMessage>().SelectMany(m => m.Packets).OfType<EffectPacket>()
                .Where(p => p.Actor == PacketActor.Seat(owner.Seat) && p.ActionId == kaeshi).ToList();
            var release = releases.Single();
            var hit = Damage(release.Targets!.Single().Effects);
            var seen = Taken(other).OfType<EffectPacket>().Single(p => p.Sequence == release.Sequence);
            Assert.Multiple(() =>
            {
                Assert.That(ledger.BossHp, Is.EqualTo(before - hit.Value), $"{owner.Name}: the host's ledger took it once");
                Assert.That((hit.Param0 & ActionEffectEntry.CriticalHit, release.SourceSequence), Is.EqualTo((ActionEffectEntry.CriticalHit, sequence)));
                Assert.That(CombatStatsTests.RollsTo(hit.Value, 1_000u, hit.Param0, stats), Is.True, $"{owner.Name}: one roll at its own seat's stats");
                Assert.That(CombatStatsTests.RollsTo(hit.Value, 1_000u, hit.Param0, otherStats), Is.False, $"{owner.Name}: not the other seat's");
                var answer = local.LastLocalActionEffect!.Value.Targets!.Single().Effects;
                Assert.That((Damage(answer).Value, Damage(answer).Param0), Is.EqualTo((hit.Value, hit.Param0)), $"{owner.Name}'s answer");
                Assert.That((Damage(seen.Targets!.Single().Effects).Value, Damage(seen.Targets!.Single().Effects).Param0), Is.EqualTo((hit.Value, hit.Param0)),
                    $"{other.Name}'s copy");
            });
        }
    }

    // The host judges reach from the last pose it holds for a seat. A press sent with the move that brought the seat
    // into reach, before that move's pose, finds it where it stood: out of reach, so no hit and nothing dealt.
    [Test]
    public void APeersPressTheHostStillHoldsOutOfReachDealsNothing()
    {
        const ushort sequence = 93;
        var (party, _, _) = TwoSamurai();
        var host = party.Host;
        var ledger = host.Game.World.Combat!;
        var boss = ledger.Boss!;
        var owner = party.Lost;
        var caster = host.Game.World.Party.Get(owner.Seat)!;
        var stood = owner.Game.Player!.Position;
        party.Until(() => Vector3.Distance(caster.Position, stood) < 0.01f, "the host has the seat where it stands");
        Assert.That(Vector3.Distance(caster.Position, boss.Position), Is.GreaterThan(6f + caster.HitboxRadius + boss.HitboxRadius), "out of Kaeshi's reach");
        var before = ledger.BossHp;
        owner.Do(() => owner.Game.Player!.SetPosition(boss.Position + Vector3.UnitZ));
        PressKaeshi(owner, sequence);
        var local = (FakeBattleChara)owner.Fake.BattleCharas.LocalPlayer;
        party.Until(() => local.LastLocalActionEffect is { SourceSequence: sequence }, "the owner received the host's release");
        party.Advance(60);

        var release = party.HostSent<GamePacketsMessage>().SelectMany(m => m.Packets).OfType<EffectPacket>()
            .Single(p => p.Actor == PacketActor.Seat(owner.Seat) && p.SourceSequence == sequence);
        Assert.Multiple(() =>
        {
            Assert.That(ledger.BossHp, Is.EqualTo(before), "nothing dealt");
            Assert.That(release.Targets!.SelectMany(t => t.Effects ?? []).Any(e => e.Type == 0x03), Is.False, "the host's release lists no hit");
            Assert.That(local.LastLocalActionEffect!.Value.Targets!.SelectMany(t => t.Effects ?? []).Any(e => e.Type == 0x03), Is.False, "nor the owner's answer");
        });
    }

    // Both peers Samurai, the Lost's announced before the run, each with stats of its own and the host with others.
    private static (SmallParty Party, CombatStats Direct, CombatStats Keen) TwoSamurai()
    {
        var party = new SmallParty(23, JobId.Samurai, PartyRole.MeleeDpsA);
        party.Lost.Fake.BattleCharas.Player.ClassJob = (byte)JobId.Samurai;
        var direct = new CombatStats(CombatStats.SupportedLevel, 900, 10_000, CombatStatsSource.Synced);
        var keen = new CombatStats(CombatStats.SupportedLevel, 4_000, 420, CombatStatsSource.Synced);
        party.Host.Fake.Zone.CombatStats = new CombatStats(CombatStats.SupportedLevel, 2_000, 2_000, CombatStatsSource.PlayerState);
        party.Lost.Fake.Zone.CombatStats = direct;
        party.Witness.Fake.Zone.CombatStats = keen;
        party.Until(() => party.Clients.All(c => c.Multiplayer.Session.JobOf(party.Lost.Multiplayer.MyPeerId) == (byte)JobId.Samurai), "the Lost's Samurai announced");
        party.StartRun();
        return (party, direct, keen);
    }

    private static void PressKaeshi(TestClient owner, ushort sequence) => owner.Do(() =>
    {
        var target = owner.Game.World.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.Targetable);
        var press = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, 16486, (ulong)target.GameObjectId) { SourceSequence = sequence };
        owner.Fake.UserActions.Act(press);
        new ActionEffectHandler().OnAction(press);
    });

    // Replacements the ledger takes from the seat's job though their rows have no ClassJob and no player
    // flag: a guaranteed-critical weaponskill (Kaeshi: Setsugekka), an ability (Lemure's Slice) and a
    // spell (Hammer Brush).
    [TestCase(JobId.Samurai, 16486u, ActionEffectEntry.CriticalHit)]
    [TestCase(JobId.Reaper, 24399u, (byte)0)]
    [TestCase(JobId.Pictomancer, 34679u, (byte)0)]
    public void ARemoteReplacementOfTheSeatsJobDealsOneHostHitThatEveryClientShowsOnce(JobId job, uint actionId, byte flags)
    {
        var party = new SmallParty(23, job, PartyRole.MeleeDpsA);
        var host = party.Host;
        var owner = party.Witness;
        party.StartRun();
        var ledger = host.Game.World.Combat!;
        var boss = ledger.Boss!;
        var caster = host.Game.World.Party.Get(owner.Seat)!;
        ActionRow row = null!;
        host.Do(() =>
        {
            row = Natives.Data.Action(actionId)!;
            Assert.That((row.ClassJobId, row.IsPlayerAction, SimAssets.AllowAction(actionId, "test", JobId.Paladin)), Is.EqualTo((0u, false, false)));
        });
        owner.Do(() => owner.Game.Player!.SetPosition(boss.Position + Vector3.UnitZ));
        party.Until(() => Vector3.Distance(caster.Position, boss.Position) < 2f, "the host has the seat in reach");
        uint BossHealth(TestClient client) => client.Fake.BattleCharas.Find(client.Game.World.Children.OfType<SimEnemy>()
            .Single(e => e.IsActive && e.Targetable).EntityId)!.Health;
        var before = ledger.BossHp;
        var shownBefore = party.Clients.Select(BossHealth).ToArray();

        const ushort sourceSequence = 95;
        owner.Do(() =>
        {
            var target = owner.Game.World.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.Targetable);
            var press = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, actionId, (ulong)target.GameObjectId)
                { SourceSequence = sourceSequence };
            owner.Fake.UserActions.Act(press);
            new ActionEffectHandler().OnAction(press);
        });
        var local = (FakeBattleChara)owner.Fake.BattleCharas.LocalPlayer;
        party.Until(() => local.LastLocalActionEffect is { SourceSequence: sourceSequence }, "the owner received the host's release");
        party.Advance(60);

        var release = party.HostSent<GamePacketsMessage>().SelectMany(m => m.Packets).OfType<EffectPacket>()
            .Single(p => p.Actor == PacketActor.Seat(owner.Seat) && p.ActionId == actionId);
        var damage = release.Targets!.Single().Effects!.Single(e => e.Type == 0x03);
        int Shown(TestClient client) => client.Fake.Timeline.Rows.Count(r => r["kind"] == "ability" && r["id"] == actionId.ToString()
            && r["damage_type"] != "");
        Assert.Multiple(() =>
        {
            Assert.That(ledger.BossHp, Is.EqualTo(before - damage.Value));
            Assert.That((damage.Param0 & flags, release.SourceSequence), Is.EqualTo((flags, sourceSequence)), "its forced flags");
            Assert.That(CombatStatsTests.RollsTo(damage.Value, DutyActions.PlayerHit(row), damage.Param0, CombatStats.Baseline), Is.True, "one roll of the flags it lists");
            Assert.That(party.HostSent<GamePacketsMessage>().SelectMany(m => m.Packets).OfType<EffectResultPacket>()
                .Count(p => p.Sequence == release.Sequence), Is.EqualTo(1));
            Assert.That(party.Clients.Select(Shown), Is.All.EqualTo(1), "each client shows the hit once");
            Assert.That(party.Clients.Select(BossHealth).Zip(shownBefore, (after, was) => after < was), Is.All.True,
                "each client applies the host's result to its boss");
        });
    }

    // The host holds a remote Monk's Formless Fist from the press it accepted; the Bootshine after it is critical
    // on the host's ledger, the owner's answer and the other client's copy, all for the one release.
    [Test]
    public void ARemoteMonksFormBonusIsTheHostsAndEveryClientGetsItsCriticalHit()
    {
        const uint formShift = 4262;
        const ushort sourceSequence = 98;
        var party = new SmallParty(23, JobId.Monk, PartyRole.MeleeDpsA);
        var host = party.Host;
        var owner = party.Witness;
        party.StartRun();
        var ledger = host.Game.World.Combat!;
        var boss = ledger.Boss!;
        var caster = host.Game.World.Party.Get(owner.Seat)!;
        owner.Do(() => owner.Game.Player!.SetPosition(boss.Position + Vector3.UnitZ));
        party.Until(() => Vector3.Distance(caster.Position, boss.Position) < 2f, "the host has the seat in reach");
        // The seat's status as each client shows it: its stacks, or null.
        int?[] Shown(ushort statusId) => party.Clients.Select(client =>
        {
            var chara = client == owner ? client.Fake.BattleCharas.Player
                : client.Fake.BattleCharas.Find(client.Game.World.Party.Get(owner.Seat)!.EntityId)!;
            return chara.Statuses.Values.Where(s => s.StatusId == statusId).Select(s => (int?)s.Param).FirstOrDefault();
        }).ToArray();
        void Press(uint actionId, ushort sequence = 0)
        {
            owner.Do(() =>
            {
                var target = actionId == DutyActions.Bootshine
                    ? owner.Game.World.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.Targetable).GameObjectId
                    : owner.Game.Player!.GameObjectId;
                var press = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, actionId, (ulong)target)
                    { SourceSequence = sequence == 0 ? null : sequence };
                owner.Fake.UserActions.Act(press);
                EnabledJobActionHandler.OnAction(ActionType.Action, actionId, (ulong)target);
                if (sequence != 0) new ActionEffectHandler().OnAction(press);
            });
        }
        Press(formShift);
        party.Until(() => host.StreamTaken.Any(s => s.Message is ActedMessage { ActionId: formShift }), "the host took Form Shift");
        party.Advance(150);
        Assert.That((caster.FindStatus(2513)?.Stacks, Shown(2513)), Is.EqualTo(((ushort?)0, new int?[] { 0, 0, 0 })), "Formless Fist on every client");
        var before = ledger.BossHp;
        Press(DutyActions.Bootshine, sourceSequence);
        var local = (FakeBattleChara)owner.Fake.BattleCharas.LocalPlayer;
        party.Until(() => local.LastLocalActionEffect is { SourceSequence: sourceSequence }, "the owner received the host's release");
        party.Advance(60);

        static ActionEffectEntry Damage(IEnumerable<ActionEffectEntry>? effects) => effects!.Single(e => e.Type == 0x03);
        GamePacket[] Taken(TestClient client) => client.StreamTaken.Select(s => s.Message).OfType<GamePacketsMessage>().SelectMany(m => m.Packets).ToArray();
        var release = party.HostSent<GamePacketsMessage>().SelectMany(m => m.Packets).OfType<EffectPacket>()
            .Single(p => p.Actor == PacketActor.Seat(owner.Seat) && p.ActionId == DutyActions.Bootshine);
        var seen = Taken(party.Lost).OfType<EffectPacket>().Single(p => p.Sequence == release.Sequence);
        var critical = Damage(release.Targets!.Single().Effects);
        Assert.Multiple(() =>
        {
            Assert.That(ledger.BossHp, Is.EqualTo(before - critical.Value));
            Assert.That((critical.Param0 & ActionEffectEntry.CriticalHit, release.SourceSequence), Is.EqualTo((ActionEffectEntry.CriticalHit, sourceSequence)));
            Assert.That(CombatStatsTests.RollsTo(critical.Value, 1_000u, critical.Param0, CombatStats.Baseline), Is.True, "one roll of the flags it lists");
            var answer = local.LastLocalActionEffect!.Value.Targets!.Single().Effects;
            Assert.That((Damage(answer).Value, Damage(answer).Param0), Is.EqualTo((critical.Value, critical.Param0)), "the owner's answer");
            Assert.That((Damage(seen.Targets!.Single().Effects).Value, Damage(seen.Targets!.Single().Effects).Param0), Is.EqualTo((critical.Value, critical.Param0)), "the other client's copy");
            Assert.That(new[] { owner, party.Lost }.Select(c => Taken(c).OfType<EffectResultPacket>().Count(p => p.Sequence == release.Sequence)),
                Is.All.EqualTo(1), "each client confirms the one release");
            Assert.That((Shown(2513), Shown(108)), Is.EqualTo((new int?[] { null, null, null }, new int?[] { 0, 0, 0 })),
                "Bootshine spent Formless Fist and gave Raptor Form on every client");
        });

        // Perfect Balance's stacks, one spent per weaponskill, on the host's seat and every client.
        party.Advance(120);
        Press(69);
        party.Until(() => host.StreamTaken.Any(s => s.Message is ActedMessage { ActionId: 69 }), "the host took Perfect Balance");
        party.Advance(30);
        var balanced = Shown(110);
        Press(DutyActions.Bootshine, sourceSequence + 1);
        party.Until(() => local.LastLocalActionEffect is { SourceSequence: sourceSequence + 1 }, "the owner received the second release");
        party.Advance(60);
        Assert.Multiple(() =>
        {
            Assert.That(balanced, Is.EqualTo(new int?[] { 3, 3, 3 }));
            Assert.That((caster.FindStatus(110)?.Stacks, Shown(110)), Is.EqualTo(((ushort?)2, new int?[] { 2, 2, 2 })));
        });
    }

    // A remote Dragoon's Life Surge is the host's: the True Thrust after it is critical and heals the seat at source.
    // The one release lists the heal on the boss's entry (Heal, Param4 0x80) and no target of its own; on every client
    // the seat's EffectResult carries the seat's HP yet names that client's boss, by the sequence and index of the
    // boss's own result.
    [Test]
    public void ARemoteLifeSurgeHealsItsSeatAtSourceUnderTheBossesEntryOnEveryClient()
    {
        const uint lifeSurge = 83, trueThrust = 75;
        const ushort lifeSurged = 116, sourceSequence = 61;
        var party = new SmallParty(23, JobId.Dragoon, PartyRole.MeleeDpsA);
        var host = party.Host;
        var owner = party.Witness;
        party.StartRun();
        var ledger = host.Game.World.Combat!;
        var boss = ledger.Boss!;
        var caster = host.Game.World.Party.Get(owner.Seat)!;
        owner.Do(() => owner.Game.Player!.SetPosition(boss.Position + Vector3.UnitZ));
        party.Until(() => Vector3.Distance(caster.Position, boss.Position) < 2f, "the host has the seat in reach");
        host.Do(() => ledger.SetHp(caster, 100_000));
        bool[] Shown(ushort statusId) => party.Clients.Select(client =>
        {
            var chara = client == owner ? client.Fake.BattleCharas.Player
                : client.Fake.BattleCharas.Find(client.Game.World.Party.Get(owner.Seat)!.EntityId)!;
            return chara.Statuses.Keys.Any(key => key.StatusId == statusId);
        }).ToArray();
        void Press(uint actionId, ushort sequence = 0) => owner.Do(() =>
        {
            var target = actionId == trueThrust
                ? owner.Game.World.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.Targetable).GameObjectId
                : owner.Game.Player!.GameObjectId;
            var press = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, actionId, (ulong)target)
                { SourceSequence = sequence == 0 ? null : sequence };
            owner.Fake.UserActions.Act(press);
            EnabledJobActionHandler.OnAction(ActionType.Action, actionId, (ulong)target);
            if (sequence != 0) new ActionEffectHandler().OnAction(press);
        });

        Press(lifeSurge);
        party.Until(() => host.StreamTaken.Any(s => s.Message is ActedMessage { ActionId: lifeSurge }), "the host took Life Surge");
        party.Advance(30);
        var surged = (caster.HasStatus(lifeSurged), Shown(lifeSurged), owner.Game.Player!.HasStatus(lifeSurged));
        var before = ledger.BossHp;
        Press(trueThrust, sourceSequence);
        var local = (FakeBattleChara)owner.Fake.BattleCharas.LocalPlayer;
        party.Until(() => local.LastLocalActionEffect is { SourceSequence: sourceSequence }, "the owner received the host's release");
        party.Advance(60);

        var bossActor = boss.EntityId;
        var release = party.HostSent<GamePacketsMessage>().SelectMany(m => m.Packets).OfType<EffectPacket>()
            .Single(p => p.Actor == PacketActor.Seat(owner.Seat) && p.ActionId == trueThrust);
        var results = party.HostSent<GamePacketsMessage>().SelectMany(m => m.Packets).OfType<EffectResultPacket>()
            .Where(p => p.Sequence == release.Sequence).Select(p => (p.Actor, p.TargetIndex, p.Target)).ToArray();
        static IEnumerable<(byte, byte, byte, ushort)> Entries(IEnumerable<ActionEffectEntry>? effects)
            => effects!.Take(2).Select(e => (e.Type, e.Param0, e.Param4, e.Value));
        (byte, byte, byte, ushort)[] dealt = [(0x03, 0x20, 0, 1_400), (0x04, 0, 0x80, 265)];
        // Each client's own natives: the seat's results that name another entity, and whether each names this
        // client's boss with the seat's HP as this client now has it, beside the boss's own result.
        (int, (byte, bool, bool, bool)) AtSource(TestClient client)
        {
            var seat = client == owner ? client.Fake.BattleCharas.Player
                : client.Fake.BattleCharas.Find(client.Game.World.Party.Get(owner.Seat)!.EntityId)!;
            var bossEntity = client.Game.World.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.Targetable).EntityId;
            var taken = client.Fake.BattleCharas.EffectResults;
            var atSource = taken.Where(r => r.Character == seat.EntityId && r.Entity != r.Character).ToList();
            return (atSource.Count, atSource.Select(r => (r.TargetIndex, r.Entity == bossEntity, r.Health == seat.Health,
                taken.Any(b => b.Character == bossEntity && b.Entity == bossEntity && b.Sequence == r.Sequence && b.TargetIndex == r.TargetIndex)))
                .FirstOrDefault());
        }
        Assert.Multiple(() =>
        {
            Assert.That(surged, Is.EqualTo((true, new[] { true, true, true }, false)),
                "Life Surge on the host and every client, none of it from the owner's own client");
            Assert.That((before - ledger.BossHp, ledger.Hp(caster)), Is.EqualTo((1_400u, (uint?)100_265u)), "critical, and 265 back");
            Assert.That((release.Targets!.Single().Target, Entries(release.Targets!.Single().Effects)), Is.EqualTo((bossActor, dealt)));
            Assert.That(Entries(local.LastLocalActionEffect!.Value.Targets!.Single().Effects), Is.EqualTo(dealt), "the owner's answer");
            Assert.That(results, Is.EquivalentTo(new[] { (PacketActor.Seat(owner.Seat), (byte)0, bossActor), (bossActor, (byte)0, PacketActor.None) }));
            Assert.That(party.Clients.Select(AtSource), Is.All.EqualTo((1, ((byte)0, true, true, true))));
            Assert.That(party.Clients.Select(c => c.Game.World.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.Targetable).EntityId).Distinct().Count(),
                Is.EqualTo(3), "each client has its own entity for the boss");
            Assert.That((caster.HasStatus(lifeSurged), Shown(lifeSurged)), Is.EqualTo((false, new[] { false, false, false })), "spent");
        });
    }

    // Two remote healers' Esunas on the host's tank before either result: both releases list 0x10 4162 on the tank, but
    // only the first one's Full EffectResult, about 1.11s later at index 0, clears the slot the host's ledger held it in,
    // once, on every client. The second Quadruple Slap reads 4162 as it snapshots: cleared before, the tank takes the
    // hit's numbers; cleared only after, it dies of the vuln all the same.
    [TestCase(true)]
    [TestCase(false)]
    public void TwoEsunasOnTheHostsTankClearItsSlotOnceEverywhereAndOnlyBeforeTheSnapshotSpareIt(bool beforeSnapshot)
    {
        const ushort vuln = StatusId.PhysicalVulnerabilityUpDispellable, sourceSequence = 71;
        var party = new SmallParty(23, JobId.WhiteMage);
        var host = party.Host;
        var lost = party.Lost;
        lost.Fake.BattleCharas.Player.ClassJob = (byte)JobId.Scholar;
        party.Until(() => host.Multiplayer.Session.Jobs.Values.Contains((byte)JobId.Scholar), "the host knows the second healer");
        party.StartRun();
        var ledger = host.Game.World.Combat!;
        var tank = host.Game.Player!;
        TestClient[] healers = [party.Witness, lost];
        host.Do(() =>
        {
            host.Fake.UserActions.Enabled = true;
            tank.SetPosition(Vector3.Zero);
        });
        foreach (var healer in healers)
            healer.Do(() => healer.Game.Player!.SetPosition((healer == lost ? -10f : 10f) * Vector3.UnitX));
        bool InReach()
        {
            var near = false;
            host.Do(() => near = healers.All(h => Vector3.Distance(host.Game.World.Party.Get(h.Seat)!.Position, tank.Position) < 11f));
            return near;
        }
        party.Until(InReach, "the host has both healers in reach");
        var slot = -1;
        host.Do(() => slot = tank.AddStatus(vuln, 30f)!.Slot);
        SimCharacter TankOn(TestClient client) => client.Game.World.Party.Get(host.Seat)!;
        FakeCharacter ShownTank(TestClient client) => client == host ? client.Fake.BattleCharas.Player
            : client.Fake.BattleCharas.Find(TankOn(client).EntityId)!;
        bool Shows(TestClient client) => ShownTank(client).Statuses.Keys.Any(key => key.StatusId == vuln);
        party.Until(() => party.Clients.All(Shows), "every client shows the tank's 4162");

        void Esuna()
        {
            foreach (var healer in healers)
                healer.Do(() =>
                {
                    var press = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, DutyActions.Esuna, (ulong)TankOn(healer).GameObjectId)
                        { SourceSequence = sourceSequence };
                    healer.Fake.UserActions.Act(press);
                    new ActionEffectHandler().OnAction(press);
                });
        }
        void Slap() => host.Do(() => ledger.Boss!.CastFromHelper(FruActions.QuadrupleSlapSecond, tank, at: tank.Placement()));
        if (beforeSnapshot)
        {
            Esuna();
            party.Until(() => !tank.HasStatus(vuln), "Esuna took 4162 off");
            Slap();
        }
        else
        {
            Slap();
            SimEnemy? Slapper() => host.Game.World.Children.OfType<SimEnemy>()
                .FirstOrDefault(e => e.Casting.IsCasting && e.Casting.ActionId == ActionId.QuadrupleSlapSecond);
            party.Until(() => Slapper() is not null, "the second slap's bar");
            party.Advance((int)((Slapper()!.Casting.Total - 0.6f) * 60));
            Esuna();
        }
        party.Until(() => host.Fake.Timeline.Rows.Any(row => row["kind"] == "ability" && row["id"] == ActionId.QuadrupleSlapSecond.ToString()),
            "the second slap went out");
        party.Advance(180);

        var sent = party.Host.StreamSent.Where(s => s.Message is GamePacketsMessage)
            .SelectMany(s => ((GamePacketsMessage)s.Message).Packets.Select(packet => (s.At, Packet: packet))).ToList();
        var releases = sent.Where(s => s.Packet is EffectPacket { ActionId: DutyActions.Esuna }).Select(s => (s.At, Effect: (EffectPacket)s.Packet)).ToList();
        var fulls = sent.Where(s => s.Packet is EffectResultPacket { ClearedSlot: not null }).Select(s => (s.At, Result: (EffectResultPacket)s.Packet)).ToList();
        var slapAt = sent.First(s => s.Packet is EffectPacket { ActionId: ActionId.QuadrupleSlapSecond }).At;
        var tankActor = PacketActor.Seat(host.Seat);
        IEnumerable<(byte, byte, byte, ushort)> Entries(EffectPacket release)
            => release.Targets!.Single().Effects!.Select(e => (e.Type, e.Param0, e.Param4, e.Value));
        (byte, byte, byte, ushort)[] listed = [(0x10, 0, 0, vuln), (0x1B, 0, 0x80, (ushort)DutyActions.Esuna)];
        (int, byte?, byte, bool) Cleared(TestClient client)
        {
            var entity = client == host ? host.Fake.BattleCharas.Player.EntityId : TankOn(client).EntityId;
            var taken = client.Fake.BattleCharas.EffectResults.Where(r => r.ClearedSlot is not null).ToList();
            return (taken.Count, taken.FirstOrDefault().ClearedSlot, taken.FirstOrDefault().TargetIndex,
                taken.All(r => r.Character == entity && r.Entity == entity));
        }
        Assert.Multiple(() =>
        {
            Assert.That(releases.Select(r => r.Effect.Actor), Is.EquivalentTo(healers.Select(h => PacketActor.Seat(h.Seat))));
            Assert.That(releases.Select(r => (r.Effect.AnimationTarget, r.Effect.Targets!.Single().Target, Entries(r.Effect).ToArray())),
                Is.All.EqualTo((tankActor, tankActor, listed)), "both releases list 4162 on the tank");
            Assert.That(fulls.Select(f => (f.Result.Actor, f.Result.Sequence, f.Result.TargetIndex, f.Result.Target, f.Result.ClearedSlot)),
                Is.EqualTo(new[] { (tankActor, releases[0].Effect.Sequence, (byte)0, PacketActor.None, (byte?)slot) }), "one Full result, the first release's");
            Assert.That(fulls.Single().At - releases[0].At, Is.InRange(1.09, 1.14));
            Assert.That(party.Clients.Select(Cleared), Is.All.EqualTo((1, (byte?)slot, (byte)0, true)), "every client cleared the same slot once");
            Assert.That(party.Clients.Select(Shows), Is.All.False);
            Assert.That(tank.HasStatus(vuln), Is.False);
            Assert.That(fulls.Single().At < slapAt, Is.EqualTo(beforeSnapshot));
            Assert.That((tank.Dead, ledger.Hp(tank)), Is.EqualTo(beforeSnapshot ? (false, (uint?)240_000u) : (true, (uint?)0u)));
        });
    }

    // A weaponskill pressed too soon after the press before it is one the host's pacing refuses: the owner's client ran
    // its job actions for it, yet neither the host's copy of the seat nor the owner's own status list loses Reassembled
    // or Formless Fist, or gains the form.
    [TestCase(JobId.Machinist, 2876u, 16498u, (ushort)851, (ushort)0)]
    [TestCase(JobId.Monk, 4262u, DutyActions.Bootshine, (ushort)2513, (ushort)108)]
    [TestCase(JobId.Dragoon, 83u, 75u, (ushort)116, (ushort)0)]
    public void AWeaponskillTheHostsPacingRefusesLeavesTheSeatsStatusesOnBothEnds(JobId job, uint first, uint refused, ushort kept, ushort form)
    {
        var party = new SmallParty(23, job, PartyRole.MeleeDpsA);
        var host = party.Host;
        var owner = party.Witness;
        party.StartRun();
        var caster = host.Game.World.Party.Get(owner.Seat)!;
        owner.Do(() =>
        {
            var boss = (ulong)owner.Game.World.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.Targetable).GameObjectId;
            foreach (var (actionId, target) in new[] { (first, (ulong)owner.Game.Player!.GameObjectId), (refused, boss) })
            {
                owner.Fake.UserActions.Act(new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, actionId, target));
                EnabledJobActionHandler.OnAction(ActionType.Action, actionId, target);
            }
        });
        party.Until(() => host.StreamTaken.Any(s => s.Message is ActedMessage a && a.ActionId == refused), "the host took both presses");
        party.Advance(60);

        bool OwnerShows(ushort statusId) => owner.Fake.BattleCharas.Player.Statuses.Keys.Any(key => key.StatusId == statusId);
        Assert.Multiple(() =>
        {
            Assert.That(host.Log.Lines.Any(line => line.Contains($"action {refused} came too soon")), Is.True, "the host's pacing refused it");
            Assert.That((caster.HasStatus(kept), OwnerShows(kept)), Is.EqualTo((true, true)), "kept on the host and the owner");
            Assert.That((caster.HasStatus(form), OwnerShows(form)), Is.EqualTo((false, false)), "no form from the refused press");
        });
    }

    // A job switched mid-run reaches the roster but not the seat its run started with: the host lands
    // nothing either way, and answers only the owner's request.
    [Test]
    public void AReplacementOutsideTheSeatsJobDealsNothingAndOnlyAnswersItsOwner()
    {
        const uint lemuresSlice = 24399;
        var party = new SmallParty(23, JobId.Samurai, PartyRole.MeleeDpsA);
        var host = party.Host;
        var owner = party.Witness;
        party.StartRun();
        var ledger = host.Game.World.Combat!;
        var boss = ledger.Boss!;
        var caster = host.Game.World.Party.Get(owner.Seat)!;
        owner.Do(() => owner.Game.Player!.SetPosition(boss.Position + Vector3.UnitZ));
        party.Until(() => Vector3.Distance(caster.Position, boss.Position) < 2f, "the host has the seat in reach");
        var before = ledger.BossHp;
        var local = (FakeBattleChara)owner.Fake.BattleCharas.LocalPlayer;
        void Press(ushort request)
        {
            owner.Do(() =>
            {
                owner.Fake.BattleCharas.Player.ClassJob = (byte)JobId.Reaper;
                var target = owner.Game.World.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.Targetable);
                var press = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, lemuresSlice, (ulong)target.GameObjectId)
                    { SourceSequence = request };
                owner.Fake.UserActions.Act(press);
                new ActionEffectHandler().OnAction(press);
            });
            party.Until(() => local.LastLocalActionEffect?.SourceSequence == request, $"the owner's request {request} was answered");
        }
        // Pressed with the switch, before the roster has it.
        Press(96);
        party.Until(() => host.Multiplayer.Session.JobOf(owner.PeerId) == (byte)JobId.Reaper, "the host's roster has the switch");
        Press(97);
        party.Advance(60);

        var answers = party.HostSent<GamePacketsMessage>().SelectMany(m => m.Packets).OfType<EffectPacket>()
            .Where(p => p.ActionId == lemuresSlice).ToList();
        int Shown(TestClient client) => client.Fake.Timeline.Rows.Count(r => r["kind"] == "ability" && r["id"] == lemuresSlice.ToString());
        Assert.Multiple(() =>
        {
            Assert.That(ledger.BossHp, Is.EqualTo(before));
            Assert.That(answers.Select(p => (p.AnswerOnly, p.SourceSequence)), Is.EqualTo(new[] { (true, (ushort)96), (true, (ushort)97) }));
            Assert.That(answers.SelectMany(p => p.Targets ?? []).SelectMany(t => t.Effects ?? []).Where(e => e.Type == 0x03), Is.Empty);
            Assert.That(party.Clients.Select(Shown), Is.EqualTo(new[] { 0, 0, 2 }), "only the owner's game plays its answers");
        });
    }

    [TestCase(JobId.Scholar, 37013u, (ushort)297, true)]
    [TestCase(JobId.Astrologian, 37030u, (ushort)3894, false)]
    public void ARemoteHighLevelHealUsesTheHostLedgerAndReplaysToEveryClient(JobId job, uint actionId, ushort status, bool barrier)
    {
        var party = new SmallParty(23, job);
        var host = party.Host;
        var healer = party.Witness;
        party.StartRun();
        var ledger = host.Game.World.Combat!;
        var tank = host.Game.Player!;
        var healerSeat = host.Game.World.Party.Get(healer.Seat)!;
        var distant = host.Game.World.Party.Get(party.Lost.Seat)!;
        var healsFrom = -14f * Vector3.UnitX;
        host.Do(() => tank.SetPosition(healsFrom + Vector3.UnitZ));
        healer.Do(() => healer.Game.Player!.SetPosition(healsFrom));
        party.Lost.Do(() => party.Lost.Game.Player!.SetPosition(-healsFrom));
        party.Until(() => Vector3.Distance(tank.Position, healerSeat.Position) < 2f
            && Vector3.Distance(distant.Position, healerSeat.Position) > 26f, "the host received near and distant seat positions");
        host.Do(() =>
        {
            ledger.SetHp(tank, 1_000);
            ledger.SetHp(distant, 1_000);
            ledger.SetHp(healerSeat, 1_000);
        });

        const ushort sourceSequence = 93;
        healer.Do(() =>
        {
            var id = (ulong)healer.Game.Player!.GameObjectId;
            healer.Fake.UserActions.Act(new PlayerAction(PlayerActionStep.CastStarted, ActionType.Action, actionId, id, 2f));
        });
        party.Advance(120);
        healer.Do(() =>
        {
            var press = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, actionId, (ulong)healer.Game.Player!.GameObjectId, 2f)
            {
                SourceSequence = sourceSequence,
            };
            healer.Fake.UserActions.Act(press);
            new ActionEffectHandler().OnAction(press);
        });
        var owner = (FakeBattleChara)healer.Fake.BattleCharas.LocalPlayer;
        party.Until(() => owner.LastLocalActionEffect is { SourceSequence: sourceSequence }, "the healer received the host's release");
        var release = party.HostSent<GamePacketsMessage>().SelectMany(m => m.Packets).OfType<EffectPacket>()
            .Single(p => p.Actor == PacketActor.Seat(healer.Seat) && p.ActionId == actionId);
        var targets = release.Targets ?? [];
        var tankIndex = targets.FindIndex(target => target.Target == PacketActor.Seat(host.Seat));
        var tankEntries = tankIndex >= 0 ? targets[tankIndex].Effects ?? [] : [];
        var hpAfterRelease = ledger.Hp(tank)!.Value;
        var statusSource = barrier ? default : healerSeat.GameObjectId;

        Assert.Multiple(() =>
        {
            Assert.That(hpAfterRelease, Is.GreaterThan(1_000u));
            Assert.That(ledger.Hp(distant), Is.EqualTo(1_000u));
            Assert.That(tank.FindStatus(status, statusSource), Is.Not.Null);
            Assert.That(distant.FindStatus(status, statusSource), Is.Null);
            Assert.That(ledger.Shield(tank) > 0, Is.EqualTo(barrier));
            Assert.That(tankEntries.Any(e => e.Type == 0x04 && e.Value > 0), Is.True);
            Assert.That(tankEntries.Any(e => e.Type == 0x0E && e.Value == status), Is.True);
            Assert.That(targets.Any(t => t.Target == PacketActor.Seat(party.Lost.Seat)), Is.False);
        });

        var releaseTime = party.Host.StreamSent.First(sent => sent.Message is GamePacketsMessage message && message.Packets.Contains(release)).At;
        party.Until(() => party.Clients.All(client => client.Fake.Timeline.Rows.Any(row => row["kind"] == "status_gain"
            && row["id"] == status.ToString()
            && client.NameAt(Convert.ToUInt32(row["actor"], 16), releaseTime) == host.Seat.ToString())),
            "the same shield or regen reached the tank on every client");
        Assert.That(party.HostSent<GamePacketsMessage>().SelectMany(m => m.Packets).OfType<EffectResultPacket>()
            .Any(p => p.Actor == PacketActor.Seat(host.Seat) && p.Sequence == release.Sequence && p.TargetIndex == tankIndex), Is.True);
        if (!barrier)
            party.Until(() => ledger.Hp(tank) > hpAfterRelease, "Helios Conjunction ticks on the host", seconds: 4);
    }

    // A peer healer's heal on the host's tank is rolled once, by the host, from that seat's own stats: the host's ledger,
    // the healer's answer and the other peer's copy carry its one amount, critical and shields, its result confirmed.
    // The Scholar's Recitation, granted by the host from its accepted press, makes its Adloquium critical and free. The
    // Scholar's Concitation after it, its Galvanize weaker than the one held, heals the tank and lists 0x14 for its
    // refused Galvanize, which every client confirms and shows so: the shields held, no new one.
    [TestCase(JobId.Scholar)]
    [TestCase(JobId.Sage)]
    public void APeerHealersHealIsRolledOnceByTheHostFromItsOwnSeatsStats(JobId job)
    {
        const ushort sequence = 91;
        var scholar = job == JobId.Scholar;
        var (actionId, shield, criticalShield) = scholar ? (DutyActions.Adloquium, (ushort)297, (ushort)1918) : (DutyActions.EukrasianDiagnosis, (ushort)2607, (ushort)2608);
        var party = new SmallParty(23, job, PartyRole.ShieldHealer);
        var host = party.Host;
        var healer = party.Witness;
        var even = new CombatStats(CombatStats.SupportedLevel, 6_675, 420, CombatStatsSource.Synced);
        healer.Fake.Zone.CombatStats = even;
        party.StartRun();
        var ledger = host.Game.World.Combat!;
        var tank = host.Game.Player!;
        var seat = host.Game.World.Party.Get(healer.Seat)!;
        GamePacket[] Taken(TestClient client) => client.StreamTaken.Select(s => s.Message).OfType<GamePacketsMessage>().SelectMany(m => m.Packets).ToArray();
        void Act(uint id, Func<SimCharacter> at, ushort source, float castSeconds = 0f) => healer.Do(() =>
        {
            var target = (ulong)at().GameObjectId;
            var press = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, id, target, castSeconds) { SourceSequence = source };
            healer.Fake.UserActions.Act(press);
            new JobActionHandler().OnAction(ActionType.Action, id, target);
            new ActionEffectHandler().OnAction(press);
        });

        var spot = tank.Position + Vector3.UnitZ;
        healer.Do(() => healer.Game.Player!.SetPosition(spot));
        party.Until(() => Vector3.Distance(seat.Position, spot) < 0.01f, "the host has the healer's move");
        var owner = (FakeBattleChara)healer.Fake.BattleCharas.LocalPlayer;
        Act(scholar ? 16542u : DutyActions.Eukrasia, () => healer.Game.Player!, 90);
        party.Until(() => owner.LastLocalActionEffect is { SourceSequence: 90 }, "the healer received the host's answer to its status press");
        Assert.That(seat.HasStatus(scholar ? (ushort)1896 : DutyActions.EukrasiaStatus), Is.True, "the host granted the seat's status from its press");
        // Past that press's animation lock, which the host's pacing holds the next press to.
        party.Advance(30);
        host.Do(() =>
        {
            ledger.SetHp(tank, 1_000);
            ledger.SetMp(seat, 5_000);
        });
        var castSeconds = scholar ? 2f : 0f;
        if (scholar)
        {
            healer.Do(() => healer.Fake.UserActions.Act(new PlayerAction(PlayerActionStep.CastStarted, ActionType.Action, actionId,
                (ulong)healer.Game.World.Party.Get(host.Seat)!.GameObjectId, castSeconds)));
            party.Advance(120);
        }
        // Each client's own: the release its copy of the healer applied, by this client's sequence, and its results.
        (uint Caster, uint Sequence, ActionEffectData Effect)[] Applied(TestClient client, uint id)
            => client.Fake.BattleCharas.ActionEffects.Where(e => e.Effect.ActionId == id
                && e.Caster == (client == healer ? client.Fake.BattleCharas.Player : client.Fake.BattleCharas.Find(client.Game.World.Party.Get(healer.Seat)!.EntityId)!).EntityId).ToArray();
        IEnumerable<(uint Character, uint Sequence, byte TargetIndex, uint Health, uint Entity, byte? ClearedSlot)> Results(TestClient client, uint id)
            => Applied(client, id) is [var applied] ? client.Fake.BattleCharas.EffectResults.Where(r => r.Sequence == applied.Sequence) : [];
        Act(actionId, () => healer.Game.World.Party.Get(host.Seat)!, sequence, castSeconds);
        party.Until(() => owner.LastLocalActionEffect is { SourceSequence: sequence }, "the healer received the host's release");
        party.Until(() => party.Clients.All(client => Results(client, actionId).Any()), "every client confirmed the heal it applied");

        var release = party.HostSent<GamePacketsMessage>().SelectMany(m => m.Packets).OfType<EffectPacket>()
            .Single(p => p.Actor == PacketActor.Seat(healer.Seat) && p.SourceSequence == sequence);
        var index = release.Targets!.FindIndex(target => target.Target == PacketActor.Seat(host.Seat));
        var entries = release.Targets[index].Effects!;
        var heal = entries[0];
        var amount = (uint)(heal.Value | heal.Param3 << 16);
        var critical = heal.Param1 == 0x20;
        var seen = Taken(party.Lost).OfType<EffectPacket>().Single(p => p.Sequence == release.Sequence);
        FakeCharacter TankShownOn(TestClient client)
            => client == host ? client.Fake.BattleCharas.Player : client.Fake.BattleCharas.Find(client.Game.World.Party.Get(host.Seat)!.EntityId)!;
        // On each client: the tank's index in what it applied, and the one result by that sequence, on its tank, at that
        // index, with the ledger's HP as the ledger maps it onto that tank's bar, which the tank now shows.
        (int, int, bool, byte, bool) Confirmed(TestClient client, uint id, uint hp)
        {
            var tankOn = client == host ? tank : client.Game.World.Party.Get(host.Seat)!;
            var chara = TankShownOn(client);
            var results = Results(client, id).Where(r => r.Character == chara.EntityId).ToArray();
            var mapped = (uint)Math.Ceiling((double)hp / ledger.MaxHp(tank)!.Value * chara.MaxHealth);
            return (Applied(client, id).Single().Effect.Targets!.ToList().FindIndex(target => target.Id == tankOn.GameObjectId), results.Length,
                results.All(r => r.Entity == chara.EntityId), results.FirstOrDefault().TargetIndex,
                results.FirstOrDefault().Health == mapped && chara.Health == mapped);
        }
        Assert.Multiple(() =>
        {
            Assert.That(ledger.Hp(tank), Is.EqualTo(1_000 + amount), "the host's ledger took it once");
            Assert.That((heal.Type, heal.Param0, heal.Param1 is 0 or 0x20), Is.EqualTo(((byte)0x04, (byte)0, true)));
            Assert.That(DutyHealRollTests.HealsTo(amount, 40_000, critical, even), Is.True, "one roll at the seat's own stats");
            if (critical) Assert.That(DutyHealRollTests.HealsTo(amount, 40_000, critical, CombatStats.Baseline), Is.False, "not the baseline's");
            if (scholar) Assert.That((critical, seat.HasStatus(1896), ledger.Mp(seat) >= 5_000), Is.EqualTo((true, false, true)), "Recitation: critical, spent, free");
            else Assert.That((seat.HasStatus(DutyActions.EukrasiaStatus), ledger.Mp(seat) < 5_000), Is.EqualTo((false, true)));
            ushort[] shields = critical ? [shield, criticalShield] : [shield];
            Assert.That(entries.Skip(1), Is.EqualTo(shields.Select(id => ActionEffectEntry.StatusGain(id))));
            Assert.That(ledger.Shield(tank), Is.EqualTo(shields.Length * (amount * 180 / 100)));
            Assert.That(owner.LastLocalActionEffect!.Value.Targets!.SelectMany(t => t.Effects ?? []), Is.EqualTo(entries), "the healer's answer");
            Assert.That(seen.Targets!.SelectMany(t => t.Effects ?? []), Is.EqualTo(entries), "the other peer's copy");
            Assert.That(party.HostSent<GamePacketsMessage>().SelectMany(m => m.Packets).OfType<EffectResultPacket>()
                .Count(p => p.Actor == PacketActor.Seat(host.Seat) && p.Sequence == release.Sequence && p.TargetIndex == index), Is.EqualTo(1), "its result");
            Assert.That(party.Clients.Select(client => Confirmed(client, actionId, 1_000 + amount)), Is.All.EqualTo((index, 1, true, (byte)index, true)),
                "each client confirmed the tank once, at its index, by the sequence it applied");
        });
        if (!scholar) return;

        const ushort weakerSequence = 92;
        var hp = ledger.Hp(tank)!.Value;
        var held = ledger.Shield(tank);
        var timers = (tank.FindStatus(shield)!.RemainingTime, tank.FindStatus(criticalShield)!.RemainingTime);
        ushort[] Shown(TestClient client) => TankShownOn(client).Statuses.Keys.Select(key => key.StatusId).Order().ToArray();
        var shown = party.Clients.Select(Shown).ToArray();
        party.Until(() => ledger.Cooldown(seat, DutyActions.Find(JobId.Scholar, DutyActions.Concitation)!) <= 0f, "the healer's global cooldown ended");
        healer.Do(() => healer.Fake.UserActions.Act(new PlayerAction(PlayerActionStep.CastStarted, ActionType.Action, DutyActions.Concitation,
            (ulong)healer.Game.Player!.GameObjectId, castSeconds)));
        party.Advance(120);
        Act(DutyActions.Concitation, () => healer.Game.Player!, weakerSequence, castSeconds);
        party.Until(() => owner.LastLocalActionEffect is { SourceSequence: weakerSequence }, "the healer received the host's Concitation");
        party.Until(() => party.Clients.All(client => Results(client, DutyActions.Concitation).Any()), "every client confirmed the Concitation it applied");

        var weaker = party.HostSent<GamePacketsMessage>().SelectMany(m => m.Packets).OfType<EffectPacket>()
            .Single(p => p.Actor == PacketActor.Seat(healer.Seat) && p.SourceSequence == weakerSequence);
        var weakerIndex = weaker.Targets!.FindIndex(target => target.Target == PacketActor.Seat(host.Seat));
        var weakerEntries = weaker.Targets[weakerIndex].Effects!;
        var weakerAmount = (uint)(weakerEntries[0].Value | weakerEntries[0].Param3 << 16);
        var weakerSeen = Taken(party.Lost).OfType<EffectPacket>().Single(p => p.Sequence == weaker.Sequence);
        Assert.Multiple(() =>
        {
            Assert.That(weakerAmount * 180 / 100, Is.LessThan(held / 2), "weaker than the Galvanize held");
            Assert.That(ledger.Hp(tank), Is.EqualTo(hp + weakerAmount), "healed once all the same");
            Assert.That(weakerEntries.Skip(1), Is.EqualTo(new[] { new ActionEffectEntry(0x14, 0, 0, 0, 0, 0, shield) }));
            Assert.That(ledger.Shield(tank), Is.EqualTo(held), "the shields held");
            Assert.That((tank.FindStatus(shield)!.RemainingTime < timers.Item1, tank.FindStatus(criticalShield)!.RemainingTime < timers.Item2),
                Is.EqualTo((true, true)), "neither refreshed");
            Assert.That(owner.LastLocalActionEffect!.Value.Targets!.SelectMany(t => t.Effects ?? []), Is.EqualTo(weaker.Targets.SelectMany(t => t.Effects ?? [])),
                "the healer's answer");
            Assert.That(weakerSeen.Targets!.SelectMany(t => t.Effects ?? []), Is.EqualTo(weaker.Targets.SelectMany(t => t.Effects ?? [])), "the other peer's copy");
            Assert.That(party.Clients.Select(client => Confirmed(client, DutyActions.Concitation, hp + weakerAmount)),
                Is.All.EqualTo((weakerIndex, 1, true, (byte)weakerIndex, true)), "each client confirmed the heal once, at its index, by the sequence it applied");
            Assert.That(party.Clients.Select(Shown), Is.EqualTo(shown), "every client shows the shields it did, and no new one");
        });
    }

    // A Sage peer's stronger Eukrasian Diagnosis on the host's tank, over a Scholar peer's critical Galvanize the host left
    // less of, takes its place: the host's ledger and each client's last status list drop Galvanize for 2607, Catalyze
    // stays, and each client confirms the heal once, by the sequence it applied, at the tank's index, with the ledger's HP.
    [Test]
    public void APeerSagesStrongerShieldReplacesAPeerScholarsGalvanizeOnEveryClient()
    {
        const ushort galvanize = 297, catalyze = 1918, diagnosisShield = 2607, differentialDiagnosis = 2608, sequence = 93;
        var party = new SmallParty(23, JobId.Scholar, PartyRole.ShieldHealer);
        var host = party.Host;
        var scholar = party.Witness;
        var sage = party.Lost;
        sage.Fake.BattleCharas.Player.ClassJob = (byte)JobId.Sage;
        party.Until(() => host.Multiplayer.Session.Jobs.Values.Contains((byte)JobId.Sage), "the host's roster has the seat's job change");
        party.StartRun();
        var ledger = host.Game.World.Combat!;
        var tank = host.Game.Player!;
        void Press(TestClient peer, uint id, ushort source, float castSeconds = 0f)
        {
            ulong Target() => (ulong)(id is 16542 or DutyActions.Eukrasia ? peer.Game.Player! : peer.Game.World.Party.Get(host.Seat)!).GameObjectId;
            if (castSeconds > 0f)
            {
                peer.Do(() => peer.Fake.UserActions.Act(new PlayerAction(PlayerActionStep.CastStarted, ActionType.Action, id, Target(), castSeconds)));
                party.Advance(120);
            }
            peer.Do(() =>
            {
                var press = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, id, Target(), castSeconds) { SourceSequence = source };
                peer.Fake.UserActions.Act(press);
                new JobActionHandler().OnAction(ActionType.Action, id, Target());
                new ActionEffectHandler().OnAction(press);
            });
            var local = (FakeBattleChara)peer.Fake.BattleCharas.LocalPlayer;
            party.Until(() => local.LastLocalActionEffect?.SourceSequence == source, $"{peer.Seat} received the host's answer to {id}");
            // Past that press's animation lock, which the host's pacing holds the next press to.
            party.Advance(30);
        }
        foreach (var (peer, offset) in new[] { (scholar, Vector3.UnitZ), (sage, -Vector3.UnitZ) })
        {
            var spot = tank.Position + offset;
            peer.Do(() => peer.Game.Player!.SetPosition(spot));
            party.Until(() => Vector3.Distance(host.Game.World.Party.Get(peer.Seat)!.Position, spot) < 0.01f, $"the host has {peer.Seat}'s move");
        }

        Press(scholar, 16542, 90);
        Press(scholar, DutyActions.Adloquium, 91, 2f);
        var layer = ledger.Shield(tank) / 2;
        Assert.That((tank.HasStatus(galvanize), tank.HasStatus(catalyze), ledger.Shield(tank) == 2 * layer), Is.EqualTo((true, true, true)),
            "Recitation's critical Adloquium: Galvanize and Catalyze, as much each");
        FakeCharacter TankOn(TestClient client)
            => client == host ? client.Fake.BattleCharas.Player : client.Fake.BattleCharas.Find(client.Game.World.Party.Get(host.Seat)!.EntityId)!;
        ushort[] Shields(TestClient client) => TankOn(client).Statuses.Keys.Select(key => key.StatusId)
            .Where(id => id is galvanize or catalyze or diagnosisShield or differentialDiagnosis).Order().ToArray();
        party.Until(() => party.Clients.All(client => Shields(client).SequenceEqual(new[] { galvanize, catalyze })),
            "every client lists Galvanize and Catalyze on the tank");
        host.Do(() => ledger.Commit(tank, layer - 10_000));
        Press(sage, DutyActions.Eukrasia, 92);
        host.Do(() => ledger.SetHp(tank, 1_000));
        Press(sage, DutyActions.EukrasianDiagnosis, sequence);

        uint SageOn(TestClient client)
            => (client == sage ? client.Fake.BattleCharas.Player : client.Fake.BattleCharas.Find(client.Game.World.Party.Get(sage.Seat)!.EntityId)!).EntityId;
        // Each client's own: the Diagnosis its copy of the Sage applied, by this client's sequence, and the tank's results.
        (uint Caster, uint Sequence, ActionEffectData Effect)[] Applied(TestClient client) => client.Fake.BattleCharas.ActionEffects
            .Where(e => e.Caster == SageOn(client) && e.Effect.ActionId == DutyActions.EukrasianDiagnosis).ToArray();
        (uint Character, uint Sequence, byte TargetIndex, uint Health, uint Entity, byte? ClearedSlot)[] Results(TestClient client)
            => Applied(client) is [var applied]
                ? client.Fake.BattleCharas.EffectResults.Where(r => r.Sequence == applied.Sequence && r.Character == TankOn(client).EntityId).ToArray()
                : [];
        party.Until(() => party.Clients.All(client => Results(client).Length > 0 && Shields(client).Contains(diagnosisShield)),
            "every client confirmed the Diagnosis it applied and lists 2607");

        var release = party.HostSent<GamePacketsMessage>().SelectMany(m => m.Packets).OfType<EffectPacket>()
            .Single(p => p.Actor == PacketActor.Seat(sage.Seat) && p.SourceSequence == sequence);
        var index = release.Targets!.FindIndex(target => target.Target == PacketActor.Seat(host.Seat));
        var entries = release.Targets[index].Effects!;
        var amount = (uint)(entries[0].Value | entries[0].Param3 << 16);
        ushort[] gained = entries[0].Param1 == 0x20 ? [diagnosisShield, differentialDiagnosis] : [diagnosisShield];
        var answer = ((FakeBattleChara)sage.Fake.BattleCharas.LocalPlayer).LastLocalActionEffect!.Value;
        var seen = scholar.StreamTaken.Select(s => s.Message).OfType<GamePacketsMessage>().SelectMany(m => m.Packets).OfType<EffectPacket>()
            .Single(p => p.Sequence == release.Sequence);
        (int, int, byte, bool, bool) Confirmed(TestClient client)
        {
            var chara = TankOn(client);
            var results = Results(client);
            var mapped = (uint)Math.Ceiling((double)(1_000 + amount) / ledger.MaxHp(tank)!.Value * chara.MaxHealth);
            var tankOn = client == host ? tank : client.Game.World.Party.Get(host.Seat)!;
            return (Applied(client).Single().Effect.Targets!.ToList().FindIndex(target => target.Id == tankOn.GameObjectId), results.Length,
                results.FirstOrDefault().TargetIndex, results.All(r => r.Entity == chara.EntityId), results.FirstOrDefault().Health == mapped && chara.Health == mapped);
        }
        Assert.Multiple(() =>
        {
            Assert.That(amount * 180 / 100, Is.GreaterThan(10_000u), "stronger than the Galvanize left");
            Assert.That(entries.Skip(1), Is.EqualTo(gained.Select(id => ActionEffectEntry.StatusGain(id))));
            Assert.That(ledger.Hp(tank), Is.EqualTo(1_000 + amount), "healed once");
            Assert.That((tank.HasStatus(galvanize), tank.HasStatus(diagnosisShield), tank.HasStatus(catalyze)), Is.EqualTo((false, true, true)), "the host's ledger");
            Assert.That(ledger.Shield(tank), Is.EqualTo(gained.Length * (amount * 180 / 100) + layer), "the Diagnosis's, and Catalyze as it was");
            Assert.That(answer.Targets!.SelectMany(t => t.Effects ?? []), Is.EqualTo(release.Targets.SelectMany(t => t.Effects ?? [])), "the Sage's answer");
            Assert.That(seen.Targets!.SelectMany(t => t.Effects ?? []), Is.EqualTo(release.Targets.SelectMany(t => t.Effects ?? [])), "the Scholar's copy");
            Assert.That(party.HostSent<GamePacketsMessage>().SelectMany(m => m.Packets).OfType<EffectResultPacket>()
                .Count(p => p.Actor == PacketActor.Seat(host.Seat) && p.Sequence == release.Sequence && p.TargetIndex == index), Is.EqualTo(1), "the host's one result");
            Assert.That(party.Clients.Select(Confirmed), Is.All.EqualTo((index, 1, (byte)index, true, true)),
                "each client confirmed the tank once, at its index, by the sequence it applied");
            Assert.That(party.Clients.Select(Shields), Is.All.EqualTo(gained.Append(catalyze).Order().ToArray()),
                "each client's last status list: Galvanize gone, the Diagnosis's, Catalyze kept");
        });
    }

    // A peer Dragoon's Battle Litany is the host's: its ledger gives 786 under the Dragoon to the members it reached, whose
    // release lists them with the replays' one entry, and every client's status lists show it on those seats alone. The
    // Dragoon's answer and the other peer's copy are that release. Each seat then gets one Full result on itself by its index,
    // later for a later index, which every client applies once by its own sequence for that release, writing the slot with the
    // Dragoon as its source. Its recast refuses a second press, which lists and confirms nothing.
    [Test]
    public void APeerDragoonsBattleLitanyIsTheHostsOnEveryClientAndItsRecastRefusesTheNext()
    {
        const ushort litany = 786;
        var party = new SmallParty(23, JobId.Dragoon, PartyRole.MeleeDpsA);
        party.StartRun();
        var host = party.Host;
        var dragoon = party.Witness;
        var seat = host.Game.World.Party.Get(dragoon.Seat)!;
        var answered = (FakeBattleChara)dragoon.Fake.BattleCharas.LocalPlayer;
        void Press(ushort source)
        {
            dragoon.Do(() =>
            {
                var target = (ulong)dragoon.Game.Player!.GameObjectId;
                var press = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, DutyActions.BattleLitany, target) { SourceSequence = source };
                dragoon.Fake.UserActions.Act(press);
                EnabledJobActionHandler.OnAction(ActionType.Action, DutyActions.BattleLitany, target);
                new ActionEffectHandler().OnAction(press);
            });
            party.Until(() => answered.LastLocalActionEffect?.SourceSequence == source, $"the Dragoon received the host's answer to {source}");
            party.Advance(30);
        }
        var roles = Enum.GetValues<PartyRole>().Where(role => host.Game.World.Party.Get(role) is not null).ToArray();
        bool Granted(PartyRole role) => host.Game.World.Party.Get(role)!.FindStatus(litany, seat.GameObjectId) is not null;
        FakeCharacter On(TestClient client, PartyRole role) => role == client.Seat ? client.Fake.BattleCharas.Player
            : client.Fake.BattleCharas.Find(client.Game.World.Party.Get(role)!.EntityId)!;
        int Shown(TestClient client, PartyRole role) => On(client, role).Statuses.Keys.Count(key => key.StatusId == litany);
        // Each client's own sequence for the release that listed the seats, and the Full results it applied for 786.
        uint Applied(TestClient client) => client.Fake.BattleCharas.ActionEffects.Single(e => e.Caster == On(client, dragoon.Seat).EntityId
            && e.Effect.ActionId == DutyActions.BattleLitany && e.Effect.Targets!.Any(t => t.Effects is { Count: > 0 })).Sequence;
        List<(uint Character, uint Sequence, byte TargetIndex, byte Slot, StatusSlot Status, float At)> Fulls(TestClient client)
            => client.Fake.BattleCharas.FullStatuses.Where(full => full.Status.StatusId == litany).ToList();

        Press(91);
        var reached = roles.Where(Granted).ToArray();
        party.Until(() => party.Clients.All(client => roles.All(role => Shown(client, role) == (reached.Contains(role) ? 1 : 0))),
            "every client lists 786 on the seats the host gave it to, and on no other");
        var release = party.HostSent<GamePacketsMessage>().SelectMany(m => m.Packets).OfType<EffectPacket>()
            .Single(p => p.Actor == PacketActor.Seat(dragoon.Seat) && p.SourceSequence == 91);
        var answer = answered.LastLocalActionEffect!.Value;
        var seen = party.Lost.StreamTaken.Select(s => s.Message).OfType<GamePacketsMessage>().SelectMany(m => m.Packets).OfType<EffectPacket>()
            .Single(p => p.Sequence == release.Sequence);
        party.Until(() => party.Clients.All(client => Fulls(client).Count >= reached.Length), "every client applied a Full result for each seat");
        party.Advance(60);
        var sent = host.StreamSent.Where(s => s.Message is GamePacketsMessage)
            .SelectMany(s => ((GamePacketsMessage)s.Message).Packets.Select(packet => (s.At, Packet: packet))).ToList();
        var releasedAt = sent.Single(s => s.Packet is EffectPacket p && p.Sequence == release.Sequence).At;
        var fulls = sent.Where(s => s.Packet is EffectResultPacket { Status.StatusId: litany }).Select(s => (s.At, Result: (EffectResultPacket)s.Packet)).ToList();
        int IndexOf(PartyRole role) => release.Targets!.FindIndex(target => target.Target == PacketActor.Seat(role));
        int HostSlot(PartyRole role) => host.Game.World.Party.Get(role)!.FindStatus(litany, seat.GameObjectId)!.Slot;
        var applied = party.Clients.Select(Fulls).ToList();
        Press(92);
        var refused = party.HostSent<GamePacketsMessage>().SelectMany(m => m.Packets).OfType<EffectPacket>()
            .Single(p => p.Actor == PacketActor.Seat(dragoon.Seat) && p.SourceSequence == 92);
        party.Advance(60);
        Assert.Multiple(() =>
        {
            Assert.That(reached, Does.Contain(dragoon.Seat));
            Assert.That(release.Targets!.Select(target => target.Target), Is.EquivalentTo(reached.Select(PacketActor.Seat)));
            Assert.That(release.Targets!.Select(target => target.Effects), Is.All.EqualTo(new[] { ActionEffectEntry.StatusGain(litany, 10) }));
            Assert.That(answer.Targets!.SelectMany(t => t.Effects ?? []), Is.EqualTo(release.Targets!.SelectMany(t => t.Effects ?? [])), "the Dragoon's answer");
            Assert.That(seen.Targets!.SelectMany(t => t.Effects ?? []), Is.EqualTo(release.Targets!.SelectMany(t => t.Effects ?? [])), "the other peer's copy");
            Assert.That(host.Game.World.Combat!.Recasting(seat, DutyActions.BattleLitany), Is.True);
            Assert.That(refused.Targets?.SelectMany(t => t.Effects ?? []) ?? [], Is.Empty, "the recast's refusal lists nothing");
            Assert.That(party.Clients.Select(client => roles.Select(role => Shown(client, role))),
                Is.All.EqualTo(roles.Select(role => reached.Contains(role) ? 1 : 0)), "and adds nothing on any client");
            Assert.That(fulls.Select(f => (f.Result.Actor, f.Result.Sequence, (int)f.Result.TargetIndex, f.Result.Target, (int?)f.Result.ClearedSlot,
                    (int)f.Result.Status!.Slot, f.Result.Status.Param, f.Result.Status.Source)),
                Is.EquivalentTo(reached.Select(role => (PacketActor.Seat(role), release.Sequence, IndexOf(role), PacketActor.None, (int?)HostSlot(role),
                    HostSlot(role), (ushort)0, PacketActor.Seat(dragoon.Seat)))),
                "the host's one Full result for each seat, on itself, by its index, writing its slot under the Dragoon");
            Assert.That(fulls.Select(f => f.At - releasedAt - (0.625 + 0.135 * f.Result.TargetIndex)), Is.All.InRange(-0.05, 0.1),
                "about 625 ms after the release, 135 ms later for each later index");
            Assert.That(party.Clients.Select((client, i) => applied[i].Select(full => (full.Character, full.Sequence, (int)full.TargetIndex, (int)full.Slot,
                    full.Status.SourceEntityId)).OrderBy(full => full.Item3)),
                Is.EqualTo(party.Clients.Select(client => reached.Select(role => (On(client, role).EntityId, Applied(client), IndexOf(role), HostSlot(role),
                    On(client, dragoon.Seat).EntityId)).OrderBy(full => full.Item3))),
                "each client applied each seat's once, by its own sequence, writing the same slot under its Dragoon");
            Assert.That(party.Clients.Select(client => Fulls(client).Count), Is.EqualTo(applied.Select(fulls => fulls.Count)), "and the refusal none");
        });
    }

    // A peer Pictomancer's Starry Muse needs a Landscape the host saw it paint: unpainted, the host refuses it and starts no
    // recast. Its Starry Sky Motif passes the host's checks onto the ledger, and the Starry Muse after it is accepted, giving
    // 3685 under the Pictomancer to the seats it reached.
    [Test]
    public void APeerPictomancersStarryMuseNeedsALandscapeTheHostSawItPaint()
    {
        const ushort muse = 3685;
        var party = new SmallParty(23, JobId.Pictomancer, PartyRole.CasterDps);
        party.StartRun();
        var host = party.Host;
        var painter = party.Witness;
        var combat = host.Game.World.Combat!;
        var seat = host.Game.World.Party.Get(painter.Seat)!;
        var answered = (FakeBattleChara)painter.Fake.BattleCharas.LocalPlayer;
        void Press(uint actionId, ushort source)
        {
            painter.Do(() =>
            {
                var target = (ulong)painter.Game.Player!.GameObjectId;
                var press = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, actionId, target) { SourceSequence = source };
                painter.Fake.UserActions.Act(press);
                EnabledJobActionHandler.OnAction(ActionType.Action, actionId, target);
                new ActionEffectHandler().OnAction(press);
            });
            if (actionId == DutyActions.StarryMuse)
                party.Until(() => answered.LastLocalActionEffect?.SourceSequence == source, $"the Pictomancer received the host's answer to {source}");
            party.Advance(30);
        }
        var roles = Enum.GetValues<PartyRole>().Where(role => host.Game.World.Party.Get(role) is not null).ToArray();
        PartyRole[] Granted() => roles.Where(role => host.Game.World.Party.Get(role)!.FindStatus(muse, seat.GameObjectId) is not null).ToArray();

        Press(DutyActions.StarryMuse, 91);
        var unpainted = (Granted(), combat.Recasting(seat, DutyActions.StarryMuse));
        Press(DutyActions.StarrySkyMotifActionId, 92);
        Press(DutyActions.StarryMuse, 93);
        var release = party.HostSent<GamePacketsMessage>().SelectMany(m => m.Packets).OfType<EffectPacket>()
            .Single(p => p.Actor == PacketActor.Seat(painter.Seat) && p.SourceSequence == 93);
        Assert.Multiple(() =>
        {
            Assert.That(unpainted, Is.EqualTo((Array.Empty<PartyRole>(), false)), "unpainted: refused, no recast");
            Assert.That(Granted(), Does.Contain(painter.Seat));
            Assert.That(release.Targets!.Select(target => target.Target), Is.EquivalentTo(Granted().Select(PacketActor.Seat)));
            Assert.That(release.Targets!.Select(target => target.Effects), Is.All.EqualTo(new[] { ActionEffectEntry.StatusGain(muse, 5) }));
            Assert.That(combat.Recasting(seat, DutyActions.StarryMuse), Is.True);
        });
    }

    // A peer Pictomancer's own Starry Muse effects (its Landscape, 3690, 3689, 3688 and 3681) wait for the host: none on the
    // press or on the host's refusal. Two presses close together each wait for their own answer: replies under the first's
    // sequence that aren't its own seat's Starry Muse spend nothing, the first's acceptance applies once, the second's refusal
    // nothing, and neither again when delivered twice. The other clients apply none. The fake stands for the client's
    // handlers, which the native gauge keeps out of tests.
    [Test]
    public void APeerStarryMuseAppliesItsOwnEffectsOnlyOnceTheHostAcceptsIt()
    {
        ushort[] own = [3690, 3689, 3688, 3681];
        var party = new SmallParty(23, JobId.Pictomancer, PartyRole.CasterDps);
        party.StartRun();
        var painter = party.Witness;
        var answered = (FakeBattleChara)painter.Fake.BattleCharas.LocalPlayer;
        var target = 0UL;
        painter.Do(() => target = (ulong)painter.Game.Player!.GameObjectId);
        var receive = typeof(MultiplayerManager).GetMethod("OnGamePacketsReceived", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        void Deliver(params GamePacket[] packets) => painter.Do(() => receive.Invoke(painter.Multiplayer, [new GamePacketsMessage([.. packets])]));
        void Pressed(uint actionId, ushort source)
        {
            var press = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, actionId, target) { SourceSequence = source };
            painter.Fake.UserActions.Act(press);
            EnabledJobActionHandler.OnAction(press);
            new ActionEffectHandler().OnAction(press);
        }
        void Answered(ushort source)
        {
            party.Until(() => answered.LastLocalActionEffect?.SourceSequence == source, $"the Pictomancer received the host's answer to {source}");
            party.Advance(30);
        }
        EffectPacket Answer(ushort source) => party.HostSent<GamePacketsMessage>().SelectMany(m => m.Packets).OfType<EffectPacket>()
            .Single(p => p.Actor == PacketActor.Seat(painter.Seat) && p.SourceSequence == source);
        EffectPacket Mismatched(PartyRole actor, uint actionId, uint sequence) => new(PacketActor.Seat(actor), sequence, actionId, ActionType.Action,
            0f, (ushort)actionId, 0, 0, 0f, 0f, 0f, 0f, PacketActor.Seat(painter.Seat),
            [new EffectTargetPacket(PacketActor.Seat(painter.Seat), [ActionEffectEntry.StatusGain(DutyActions.StarryMuseStatus, 5)])], 0, 93)
            { ShownBy = painter.Seat, ReleasedToSeat = true };
        int OwnHeld()
        {
            var held = 0;
            painter.Do(() => held = painter.Game.Player!.ActiveStatuses.Count(status => own.Contains(status.StatusId)));
            return held;
        }

        painter.Do(() => Pressed(DutyActions.StarryMuse, 91));
        Answered(91);
        var refused = painter.Fake.UserActions.AcceptedStarryMuses.Count;
        painter.Do(() => Pressed(DutyActions.StarrySkyMotifActionId, 92));
        party.Advance(30);
        painter.Do(() =>
        {
            Pressed(DutyActions.StarryMuse, 93);
            Pressed(DutyActions.StarryMuse, 94);
        });
        Deliver(Mismatched(party.Host.Seat, DutyActions.StarryMuse, 900_001), Mismatched(painter.Seat, DutyActions.StarrySkyMotifActionId, 900_002));
        var mismatched = painter.Fake.UserActions.AcceptedStarryMuses.Count;
        Answered(94);
        var accepted = painter.Fake.UserActions.AcceptedStarryMuses.ToList();
        var (first, second) = (Answer(93), Answer(94));
        Deliver(first, second);
        Assert.Multiple(() =>
        {
            Assert.That(refused, Is.Zero, "the host's refusal applies nothing");
            Assert.That(mismatched, Is.Zero, "nor a reply under its sequence that isn't its own seat's Starry Muse");
            Assert.That(second.Targets!.SelectMany(t => t.Effects ?? []).Any(e => e.Value == DutyActions.StarryMuseStatus), Is.False, "the second is refused");
            Assert.That(accepted, Is.EqualTo(new[] { target }), "the first's acceptance, once, after the mismatched replies and the second's press");
            Assert.That(painter.Fake.UserActions.AcceptedStarryMuses, Is.EqualTo(accepted), "and not again for the answers delivered twice");
            Assert.That(OwnHeld(), Is.Zero, "nothing of its own from the presses themselves");
            Assert.That(new[] { party.Host, party.Lost }.Select(client => client.Fake.UserActions.AcceptedStarryMuses.Count), Is.All.Zero, "the other clients apply none");
        });
    }

    // A peer Scholar's Chain Stratagem on the boss is the host's: 1221 under the Scholar on the host's boss, the release listing
    // it with Param0 246 on the boss alone. Every client lists it on its own boss under its own Scholar and applies the boss's
    // one Full result by its own sequence for that release, at index 0, writing the host's slot under the Scholar.
    [Test]
    public void APeerScholarsChainStratagemIsTheHostsOnTheBossOnEveryClient()
    {
        const ushort chain = 1221;
        var party = new SmallParty(23, JobId.Scholar, PartyRole.ShieldHealer);
        party.StartRun();
        var host = party.Host;
        var scholar = party.Witness;
        var seat = host.Game.World.Party.Get(scholar.Seat)!;
        var hostBoss = host.Game.World.Combat!.Boss!;
        var answered = (FakeBattleChara)scholar.Fake.BattleCharas.LocalPlayer;
        SimEnemy BossOn(TestClient client) => client.Game.World.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.Targetable);
        FakeCharacter Boss(TestClient client) => client.Fake.BattleCharas.Find(BossOn(client).EntityId)!;
        FakeCharacter Scholar(TestClient client) => client == scholar ? client.Fake.BattleCharas.Player
            : client.Fake.BattleCharas.Find(client.Game.World.Party.Get(scholar.Seat)!.EntityId)!;
        List<(uint Character, uint Sequence, byte TargetIndex, byte Slot, StatusSlot Status, float At)> Fulls(TestClient client)
            => client.Fake.BattleCharas.FullStatuses.Where(full => full.Status.StatusId == chain).ToList();
        uint Applied(TestClient client) => client.Fake.BattleCharas.ActionEffects.Single(e => e.Caster == Scholar(client).EntityId
            && e.Effect.ActionId == DutyActions.ChainStratagem && e.Effect.Targets!.Any(t => t.Effects is { Count: > 0 })).Sequence;

        scholar.Do(() =>
        {
            var target = (ulong)BossOn(scholar).GameObjectId;
            var press = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, DutyActions.ChainStratagem, target) { SourceSequence = 91 };
            scholar.Fake.UserActions.Act(press);
            EnabledJobActionHandler.OnAction(ActionType.Action, DutyActions.ChainStratagem, target);
            new ActionEffectHandler().OnAction(press);
        });
        party.Until(() => answered.LastLocalActionEffect?.SourceSequence == 91, "the Scholar received the host's answer");
        party.Until(() => party.Clients.All(client => Fulls(client).Count == 1 && Boss(client).Statuses.Keys.Any(key => key.StatusId == chain)),
            "every client lists 1221 on its boss and applied its Full result");
        party.Advance(60);
        var release = party.HostSent<GamePacketsMessage>().SelectMany(m => m.Packets).OfType<EffectPacket>()
            .Single(p => p.Actor == PacketActor.Seat(scholar.Seat) && p.SourceSequence == 91);
        var hostSlot = hostBoss.FindStatus(chain, seat.GameObjectId)?.Slot;
        Assert.Multiple(() =>
        {
            Assert.That(release.Targets!.Select(target => (target.Target, target.Effects)),
                Is.EqualTo(new[] { (hostBoss.EntityId, (List<ActionEffectEntry>?)[ActionEffectEntry.StatusGain(chain, 246)]) }));
            Assert.That(hostSlot, Is.Not.Null, "the host's boss holds it under the Scholar");
            Assert.That(party.Clients.Select(client => Boss(client).Statuses.Keys.Where(key => key.StatusId == chain).Select(key => key.Source).ToList()),
                Is.EqualTo(party.Clients.Select(client => new List<uint> { Scholar(client).EntityId })), "each client lists it once, under its own Scholar");
            Assert.That(party.Clients.Select(client => Fulls(client).Select(full => (full.Character, full.Sequence, full.TargetIndex, (int)full.Slot,
                    full.Status.Param, full.Status.SourceEntityId)).Single()),
                Is.EqualTo(party.Clients.Select(client => (Boss(client).EntityId, Applied(client), (byte)0, hostSlot!.Value, (ushort)0, Scholar(client).EntityId))),
                "each client applied its one Full result on its boss, at index 0 of its own release, writing the host's slot under its Scholar");
            Assert.That(host.Game.World.Combat!.Recasting(seat, DutyActions.ChainStratagem), Is.True);
        });
    }

    // Two peer Dancers each take the host's Warrior as partner: the host lists 1824 alone on the Warrior, and every client
    // shows each Dancer's 1823 and the Warrior's 1824 under each, with one Full result for each 1824. One Dancer's Devilment
    // gives 1825 under it to itself and the Warrior and to no other seat, listed on the Dancer alone, its client keeping its
    // own Flourishing Starfall and none of 1825. Its Ending, listed as 0x10 1823 on itself, takes its own pair from every
    // client and leaves the other Dancer's.
    [Test]
    public void PeerDancersPartnersAndDevilmentAreTheHostsOnEveryClientAndEndingPartsOnlyItsOwn()
    {
        const ushort closed = 1823, partnered = 1824, devilment = 1825, starfall = 2700;
        var party = new SmallParty(29, JobId.Dancer, PartyRole.PhysRangedDps, lostJob: JobId.Dancer);
        party.StartRun();
        var host = party.Host;
        var (dancer, other) = (party.Witness, party.Lost);
        var roles = Enum.GetValues<PartyRole>().Where(role => host.Game.World.Party.Get(role) is not null).ToArray();
        FakeCharacter On(TestClient client, PartyRole role) => role == client.Seat ? client.Fake.BattleCharas.Player
            : client.Fake.BattleCharas.Find(client.Game.World.Party.Get(role)!.EntityId)!;
        // What each client lists of the three on every seat, as seat, status and the seat of its source.
        List<string> Shown(TestClient client) => roles.SelectMany(role => On(client, role).Statuses.Keys
            .Where(key => key.StatusId is closed or partnered or devilment)
            .Select(key => $"{role}:{key.StatusId}<{roles.Single(source => On(client, source).EntityId == key.Source)}")).Order().ToList();
        List<(uint Character, byte TargetIndex, ushort StatusId, uint Source)> Fulls(TestClient client)
            => client.Fake.BattleCharas.FullStatuses.Where(full => full.Status.StatusId is partnered or devilment)
                .Select(full => (full.Character, full.TargetIndex, full.Status.StatusId, full.Status.SourceEntityId)).ToList();
        EffectPacket Release(TestClient seat, ushort source) => party.HostSent<GamePacketsMessage>().SelectMany(m => m.Packets).OfType<EffectPacket>()
            .Single(p => p.Actor == PacketActor.Seat(seat.Seat) && p.SourceSequence == source);
        IEnumerable<(uint, List<ActionEffectEntry>)> Listed(EffectPacket release) => release.Targets!.Select(target => (target.Target, target.Effects));
        void Press(TestClient seat, uint actionId, PartyRole target, ushort source)
        {
            var answered = (FakeBattleChara)seat.Fake.BattleCharas.LocalPlayer;
            seat.Do(() =>
            {
                var id = (ulong)seat.Game.World.Party.Get(target)!.GameObjectId;
                var press = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, actionId, id) { SourceSequence = source };
                seat.Fake.UserActions.Act(press);
                EnabledJobActionHandler.OnAction(ActionType.Action, actionId, id);
                new ActionEffectHandler().OnAction(press);
            });
            party.Until(() => answered.LastLocalActionEffect?.SourceSequence == source, $"{seat.Seat} received the host's answer to {source}");
            party.Advance(30);
        }
        string[] pairs = ["MainTank:1824<MeleeDpsB", "MainTank:1824<PhysRangedDps", "MeleeDpsB:1823<MeleeDpsB", "PhysRangedDps:1823<PhysRangedDps"];
        string[] devil = ["MainTank:1825<PhysRangedDps", "PhysRangedDps:1825<PhysRangedDps"];

        Press(dancer, DutyActions.ClosedPosition, PartyRole.MainTank, 91);
        Press(other, DutyActions.ClosedPosition, PartyRole.MainTank, 92);
        party.Until(() => party.Clients.All(client => Shown(client).SequenceEqual(pairs) && Fulls(client).Count == 2),
            "every client lists both pairs and confirmed each 1824");
        Press(dancer, DutyActions.Devilment, dancer.Seat, 93);
        party.Until(() => party.Clients.All(client => Shown(client).SequenceEqual(pairs.Concat(devil).Order()) && Fulls(client).Count == 3),
            "every client lists 1825 on the Dancer and its partner and confirmed the Dancer's");
        var fulls = party.Clients.Select(Fulls).ToList();
        var dancerOwn = dancer.Game.Player!.ActiveStatuses.Select(status => status.StatusId).Where(id => id is devilment or starfall).ToList();
        Press(dancer, DutyActions.EndingActionId, dancer.Seat, 94);
        string[] left = ["MainTank:1824<MeleeDpsB", "MeleeDpsB:1823<MeleeDpsB", .. devil];
        party.Until(() => party.Clients.All(client => Shown(client).SequenceEqual(left.Order())), "every client dropped the Dancer's pair alone");
        party.Advance(60);
        var hostWorld = host.Game.World.Party;
        Assert.Multiple(() =>
        {
            Assert.That(Listed(Release(dancer, 91)), Is.EqualTo(new[] { (PacketActor.Seat(PartyRole.MainTank), (List<ActionEffectEntry>?)[ActionEffectEntry.StatusGain(partnered)]) }));
            Assert.That(Listed(Release(other, 92)), Is.EqualTo(new[] { (PacketActor.Seat(PartyRole.MainTank), (List<ActionEffectEntry>?)[ActionEffectEntry.StatusGain(partnered)]) }));
            Assert.That(Listed(Release(dancer, 93)), Is.EqualTo(new[] { (PacketActor.Seat(dancer.Seat), (List<ActionEffectEntry>?)[ActionEffectEntry.StatusGain(devilment, 20)]) }));
            Assert.That(Listed(Release(dancer, 94)), Is.EqualTo(new[] { (PacketActor.Seat(dancer.Seat), (List<ActionEffectEntry>?)[ActionEffectEntry.StatusLoss(closed)]) }));
            Assert.That(party.Clients.Select((client, i) => fulls[i].OrderBy(full => full.StatusId).ThenBy(full => full.Source)),
                Is.EqualTo(party.Clients.Select(client => new[]
                {
                    (On(client, PartyRole.MainTank).EntityId, (byte)0, partnered, On(client, other.Seat).EntityId),
                    (On(client, PartyRole.MainTank).EntityId, (byte)0, partnered, On(client, dancer.Seat).EntityId),
                    (On(client, dancer.Seat).EntityId, (byte)0, devilment, On(client, dancer.Seat).EntityId),
                }.OrderBy(full => full.Item3).ThenBy(full => full.Item4))), "each client confirmed each 1824 on the Warrior and the Dancer's own 1825, at index 0");
            Assert.That(dancerOwn, Is.EqualTo(new[] { starfall }), "the Dancer's client keeps its own 2700 and adds no 1825");
            Assert.That(hostWorld.Get(PartyRole.MainTank)!.FindStatus(partnered, hostWorld.Get(other.Seat)!.GameObjectId), Is.Not.Null);
        });
    }

    [Test]
    public void ARemoteEukrasiaShowsItsRetailEntryAndOnlyAnAcceptedEukrasianHealSpendsIt()
    {
        var party = new SmallParty(23, JobId.Sage);
        var host = party.Host;
        var sage = party.Witness;
        party.StartRun();
        sage.Fake.UserActions.Enabled = true;
        var tank = host.Game.Player!;
        var sageSeat = host.Game.World.Party.Get(sage.Seat)!;
        var eukrasia = new ActionEffectEntry(0x3E, 0, 0, 0, 0, 0x80, 262);
        void Press(uint actionId, ulong target, ushort sequence)
        {
            sage.Do(() =>
            {
                var press = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, actionId, target)
                {
                    SourceSequence = sequence,
                    Combo = ComboRole.None,
                };
                sage.Fake.UserActions.Act(press);
                if (actionId == DutyActions.Eukrasia)
                    EnabledJobActionHandler.OnAction(ActionType.Action, actionId, target);
                new ActionEffectHandler().OnAction(press);
            });
            var owner = (FakeBattleChara)sage.Fake.BattleCharas.LocalPlayer;
            party.Until(() => owner.LastLocalActionEffect is { } effect && effect.SourceSequence == sequence, $"the Sage received the host's answer to {actionId}");
            party.Advance(30);
        }
        Press(DutyActions.Eukrasia, (ulong)sage.Game.Player!.GameObjectId, 94);
        var release = party.HostSent<GamePacketsMessage>().SelectMany(m => m.Packets).OfType<EffectPacket>()
            .Single(p => p.Actor == PacketActor.Seat(sage.Seat) && p.ActionId == DutyActions.Eukrasia);
        IEnumerable<EffectPacket> Taken(TestClient client) => client.StreamTaken.Select(s => s.Message).OfType<GamePacketsMessage>()
            .SelectMany(m => m.Packets).OfType<EffectPacket>();
        Assert.Multiple(() =>
        {
            Assert.That(sageSeat.HasStatus(DutyActions.EukrasiaStatus), Is.True);
            Assert.That(release.Targets?.Select(t => t.Target), Is.EqualTo(new[] { PacketActor.Seat(sage.Seat) }));
            Assert.That(release.Targets?[0].Effects, Is.EqualTo(new[] { eukrasia }));
            Assert.That(((FakeBattleChara)sage.Fake.BattleCharas.LocalPlayer).LastLocalActionEffect?.Targets?[0].Effects, Is.EqualTo(new[] { eukrasia }));
            Assert.That(Taken(party.Lost).Any(p => p.Sequence == release.Sequence && p.Targets?[0].Effects is [var entry] && entry == eukrasia), Is.True);
        });

        var ledger = host.Game.World.Combat!;
        var tankOnSage = (ulong)sage.Game.World.Party.Get(host.Seat)!.GameObjectId;
        host.Do(() => ledger.SetMp(sageSeat, 0));
        Press(DutyActions.EukrasianDiagnosis, tankOnSage, 95);
        Assert.Multiple(() =>
        {
            Assert.That(sageSeat.HasStatus(DutyActions.EukrasiaStatus), Is.True, "a press the host refuses spends nothing");
            Assert.That(sage.Fake.BattleCharas.Player.Statuses.Values.Any(slot => slot.StatusId == DutyActions.EukrasiaStatus), Is.True);
            Assert.That(tank.HasStatus(2607), Is.False);
        });

        host.Do(() => ledger.SetMp(sageSeat, 10_000));
        Press(DutyActions.EukrasianDiagnosis, tankOnSage, 96);
        Assert.Multiple(() =>
        {
            Assert.That(sageSeat.HasStatus(DutyActions.EukrasiaStatus), Is.False);
            Assert.That(sage.Fake.BattleCharas.Player.Statuses.Values.Any(slot => slot.StatusId == DutyActions.EukrasiaStatus), Is.False,
                "the peer must not keep a second, locally applied Eukrasia");
            Assert.That(tank.HasStatus(2607), Is.True);
        });
    }

    [TestCase(true, false)]
    [TestCase(true, true)]
    [TestCase(false, false)]
    public void AStreamGapNeitherEndCanFillEndsTheRunForEveryoneAndTheNextRunStarts(bool hostMessagesLost, bool resultInAbortFrame)
    {
        var party = new SmallParty(23);
        var (host, lost) = (party.Host, party.Lost);
        var exits = 0;
        lost.Game.InstanceExited += () => exits++;
        var firstRunId = party.StartRun();

        if (hostMessagesLost)
        {
            // The host's log moves past what the peer missed while its link was down.
            party.Relay.Schedule(1, party.Relay.Now, new LinkDrops(1));
            party.Until(() => !lost.Multiplayer.IsConnected, "the peer's link dropped");
            host.Do(() =>
            {
                for (var i = 0; i <= SessionStream.MaxLogged; i++) host.Game.World.Announce("filler");
            });
        }
        else
        {
            // The peer's log moves past what its dead uploads never delivered.
            party.Relay.Schedule(1, party.Relay.Now, new UploadsDie(0.2, 1));
            party.Advance(1);
            lost.Do(() =>
            {
                for (var i = 0; i <= SessionStream.MaxLogged; i++)
                    lost.Multiplayer.ReportAppliedRoleStatus([lost.Seat], JobActions.SprintStatus, 1f, 0);
            });
        }
        if (resultInAbortFrame)
        {
            // The peer's request reaches the host in the frame its boss falls.
            party.Until(() => lost.StreamSent.Any(s => s.Message is StartAbortMessage), "the peer left and asked the host to end the run");
            var ledger = host.Game.World.Combat!;
            host.Do(() => ledger.DealBossDamage(ledger.BossHp));
        }
        party.Until(() => lost.Multiplayer.IsConnected && host.Multiplayer.RunEndReason is { } reason
            && party.Clients.All(c => c.Game.ActiveScenario is null && c.Multiplayer.RunEndReason == reason),
            "every client ended the run with the host's reason", 30);
        party.Advance(120);

        var lostFrom = hostMessagesLost ? 0 : 1;
        Assert.Multiple(() =>
        {
            Assert.That(party.Relay.Sends.Any(c => c.From == lostFrom && c.Message is StreamLostMessage m && m.PeerId == lost.PeerId), Is.True,
                "the stream really could not be refilled");
            Assert.That(host.Multiplayer.RunEndReason, Does.Contain(lost.Name).And.Not.Contain("couldn't start"));
            Assert.That(party.Clients.All(c => c.Multiplayer.RunEndReason == host.Multiplayer.RunEndReason), Is.True);
            Assert.That(party.HostSent<EndMessage>(), Has.Length.EqualTo(1));
            Assert.That(party.HostSent<DutyResultMessage>().Select(r => (r.RunId, r.Status)),
                Is.EqualTo(resultInAbortFrame ? new[] { (firstRunId, SessionStatus.Succeeded) } : []));
            if (resultInAbortFrame)
            {
                var sent = host.StreamSent;
                var result = sent.FindIndex(s => s.Message is DutyResultMessage);
                var end = sent.FindIndex(s => s.Message is EndMessage);
                Assert.That(end, Is.GreaterThan(result), "the result goes out before the end");
                Assert.That(sent[end].At, Is.EqualTo(sent[result].At), "both in the abort's frame");
                Assert.That(party.Clients.Select(c => c.Game.LastRun?.Status), Is.All.EqualTo(SessionStatus.Succeeded),
                    "every client, the one that already left included, kept the host's result");
                if (hostMessagesLost)
                {
                    // The peer that left logs the host's result once, on that run, after its end, at the
                    // run's last known time rather than the emptied clock.
                    var run = lost.Log.Lines.Single(l => l.Contains($"(host run {firstRunId}, run #")).Split("run #")[1].Split(')')[0];
                    var lines = lost.Log.Lines.ToList();
                    var ended = lines.FindIndex(l => l.Contains($"[Run #{run}] end at "));
                    var results = lines.Where(l => l.Contains($"[Run #{run}] result at ")).ToList();
                    float At(string line) => float.Parse(line.Split("at t=")[1].Split(' ', ':')[0], System.Globalization.CultureInfo.InvariantCulture);
                    Assert.That(lines.Count(l => l.Contains($"[Run #{run}] end at ")), Is.EqualTo(1));
                    Assert.That(results, Has.Count.EqualTo(1).And.All.Contains("(after the run ended, at its last known time): the host's Succeeded"));
                    Assert.That(lines.IndexOf(results[0]), Is.GreaterThan(ended));
                    Assert.That(At(results[0]), Is.EqualTo(At(lines[ended])).And.GreaterThan(0f));
                }
            }
            Assert.That(host.StreamTaken.Any(s => s.Message is StartAbortMessage { RunId: var runId } && runId == firstRunId),
                Is.EqualTo(hostMessagesLost), "only the peer that lost the host's stream asks for the end");
            Assert.That(exits, Is.EqualTo(1), "the peer left its zone once");
            Assert.That(lost.Log.Lines.Count(l => l.Contains("Peer received EndMessage")), Is.EqualTo(1), "the host's end changed nothing more");
        });

        var secondRunId = party.StartRun();
        Assert.That(secondRunId, Is.Not.EqualTo(firstRunId));
        const string staleReason = "a request from the earlier run";
        party.Relay.SendFrom(lost.PeerId, new StartAbortMessage(lost.PeerId, staleReason, firstRunId));
        party.Until(() => party.Relay.Delivered.Any(d => d.Carried.Message is StartAbortMessage { Reason: staleReason }),
            "the earlier run's request reached the host");
        party.Advance(30);
        Assert.Multiple(() =>
        {
            Assert.That(party.Clients.All(c => c.Game.ActiveScenario != null), Is.True, "the new run went on");
            Assert.That(party.HostSent<EndMessage>(), Has.Length.EqualTo(1));
            Assert.That(lost.Multiplayer.RunEndReason, Is.Null);
        });
    }

    [Test]
    public void AResultReachedInTheFrameOfAnAbortGoesOutBeforeTheEnd()
    {
        var party = new SmallParty(29);
        var (host, peer) = (party.Host, party.Lost);
        var runId = party.StartRun();
        var ledger = host.Game.World.Combat!;
        host.Do(() => ledger.DealBossDamage(ledger.BossHp));
        party.Relay.SendFrom(peer.PeerId, new StartAbortMessage(peer.PeerId, "aborted in the result's frame", runId));
        party.Advance(1);

        var sent = host.StreamSent;
        var result = sent.FindIndex(s => s.Message is DutyResultMessage);
        var end = sent.FindIndex(s => s.Message is EndMessage);
        Assert.That(result, Is.GreaterThan(-1), "the host published the result");
        Assert.Multiple(() =>
        {
            Assert.That(end, Is.GreaterThan(result), "the result goes out before the end");
            Assert.That(sent[end].At, Is.EqualTo(sent[result].At), "both in the abort's frame");
            Assert.That(sent[result].Message, Is.InstanceOf<DutyResultMessage>()
                .With.Property(nameof(DutyResultMessage.RunId)).EqualTo(runId)
                .And.Property(nameof(DutyResultMessage.Status)).EqualTo(SessionStatus.Succeeded));
        });
        party.Until(() => party.Clients.All(c => c.Game.ActiveScenario is null
            && c.Game.LastRun?.Status == SessionStatus.Succeeded), "every client kept the host's result");

        // A later run that ends without a result of its own sends none: the earlier one stays
        // where it was.
        var nextRunId = party.StartRun();
        // The first run's result again, late: the next run takes nothing from it.
        party.Relay.SendFrom(host.PeerId, new DutyResultMessage(runId, SessionStatus.CompletedFailed));
        party.Until(() => party.Relay.Delivered.Any(d => d.Carried.Message is DutyResultMessage { Status: SessionStatus.CompletedFailed }),
            "the late result reached the peers");
        party.Advance(30);
        party.Relay.SendFrom(peer.PeerId, new StartAbortMessage(peer.PeerId, "aborted mid-run", nextRunId));
        party.Until(() => party.Clients.All(c => c.Game.ActiveScenario is null), "the next run ended");
        Assert.Multiple(() =>
        {
            Assert.That(party.HostSent<DutyResultMessage>(), Has.Length.EqualTo(1));
            Assert.That(party.HostSent<EndMessage>(), Has.Length.EqualTo(2));
        });

        // Each client's run lines: the host's one clear, sent under its run id; each peer's one result,
        // the host's, on the run that id started; the next run ends with none.
        List<string> RunLines(TestClient client, string text) => client.Log.Lines.Where(line => line.Contains(text)).ToList();
        string RunOf(TestClient client, string line) => client.Log.Lines.Single(l => l.Contains(line)).Split("run #")[1].Split(')', '.')[0];
        var hostRun = RunOf(host, $"Host run {runId} is run #");
        Assert.Multiple(() =>
        {
            Assert.That(RunLines(host, "] result at "), Has.Count.EqualTo(1).And.All.Contains($"[Run #{hostRun}] result at").And.All.Contains(": cleared"));
            Assert.That(RunLines(host, $"Host: sent run {runId}'s duty result, Succeeded."), Has.Count.EqualTo(1));
            foreach (var client in party.Clients.Skip(1))
            {
                var peerRun = RunOf(client, $"(host run {runId}, run #");
                Assert.That(RunLines(client, "] result at "), Has.Count.EqualTo(1)
                    .And.All.Contains($"[Run #{peerRun}] result at").And.All.Contains(": the host's Succeeded"), client.Name);
                var nextRun = RunOf(client, $"(host run {nextRunId}, run #");
                Assert.That(RunLines(client, $"[Run #{nextRun}] end at"), Has.Count.EqualTo(1).And.All.Contains(": no result."), client.Name);
                Assert.That(client.Game.LastRun!.Result, Is.Null, client.Name);
            }
        });
    }

    // Uses the normal lobby and duty lifecycle. Only the fight itself is short and inert so that an
    // action or death in the test has no competing source.
    private sealed class SmallDuty(string name = "Duty restart test") : IDutyScenario
    {
        private SimWorld world = null!;
        private DutyCombat? ledger;
        public string Name => name;
        public IPhase Phase => FruZone.P1;
        public bool SupportsMultiplayer => true;
        public IReadOnlyList<IScenarioAi> AiStrats => [new FruP1FatebreakerScenario().AiStrats[0]];
        public bool VictoryReached => ledger is { BossDefeated: true };

        public void Run(SimWorld sim, int? selectedAi)
        {
            world = sim;
            world.Combat = ledger = new DutyCombat(world, new DutyTuning { BossMaxHp = 10_000 });
            ReplaceBoss();
        }

        public void ReplaceBoss()
        {
            ledger!.Boss?.Despawn();
            var monk = world.Party.Get(PartyRole.MeleeDpsB)!;
            var boss = world.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.CrystalOfLight, BNpcNameId.CrystalOfLight,
                Targetable: true, Placement: new Placement(monk.Position + Vector3.UnitZ, 0f)))!;
            ledger.BindBoss(boss);
        }

        public void Tick(float delta, float elapsed) => ledger?.Tick(delta, runBots: false);
        public void OnVictory() { }

        public void OnRunEnded()
        {
            if (ledger is null) return;
            ledger.Dispose();
            ledger = null;
            world.Combat = null;
        }
    }
}
