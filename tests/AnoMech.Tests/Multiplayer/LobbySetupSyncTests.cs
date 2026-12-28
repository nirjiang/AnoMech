using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Multiplayer;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.P1Fatebreaker;
using AnoMech.Scenarios.Umad.P2Forsaken;

namespace AnoMech.Tests;

public class LobbySetupSyncTests
{
    [TestCase(-1)]
    [TestCase(1)]
    public void ChangingScenariosPublishesTheirOwnSettingsAndRestoresThePreviousOnes(int nextRotation)
    {
        var relay = new TestRelay(5, _ => TestRelay.Perfect);
        var first = new SettingsScenario("First", -1);
        var next = new SettingsScenario("Next", nextRotation);
        var peerFirst = new SettingsScenario("First", 2);
        var peerNext = new SettingsScenario("Next", 3);
        var host = new TestClient("Host", PartyRole.MainTank, 5, relay, true, 0, (0, 0), new ScenarioCatalog([first, next]));
        var peer = new TestClient("Peer", PartyRole.OffTank, 6, relay, false, 37, (2, 6), new ScenarioCatalog([peerFirst, peerNext]));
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

        void Select(SettingsScenario scenario) => host.Do(() =>
        {
            host.Multiplayer.PublishSelectedScenario(new AnoMech.ScenarioSelection(scenario, 0, 0, 5, null));
            host.Multiplayer.PublishScenarioSettings(scenario);
        });

        Select(first);
        Until(() => peerFirst.Overrides.Rotation == -1, "the first scenario's settings arrived");
        var seen = new List<(int FromHost, int Applied, int Previous)>();
        peer.Multiplayer.LobbyChanged += () =>
        {
            if (peer.Multiplayer.Session.ScenarioIndex != 1) return;
            var fromHost = peer.Multiplayer.Session.ScenarioSettingsJson == ScenarioSettingsSync.Serialize(next.Overrides)
                ? nextRotation : first.Overrides.Rotation;
            seen.Add((fromHost, peerNext.Overrides.Rotation, peerFirst.Overrides.Rotation));
        };

        Select(next);
        Until(() => peer.Multiplayer.Session.ScenarioIndex == 1
            && peer.Multiplayer.Session.ScenarioSettingsJson == ScenarioSettingsSync.Serialize(next.Overrides), "the next selection arrived");
        Assert.That(seen, Is.Not.Empty);
        Assert.That(seen, Has.All.EqualTo((nextRotation, nextRotation, 2)));

        peer.Do(peer.Multiplayer.LeaveSession);
        Assert.That(peerNext.Overrides.Rotation, Is.EqualTo(3), "leaving restores the visitor's original setup");
    }

    [TestCase(false)]
    [TestCase(true)]
    public void BothPeersSeeTheHostsSetupBeforeStartAndTheStartCheckUsesTheLatest(bool onlyChangeMechanicSetting)
    {
        var relay = new TestRelay(5, _ => TestRelay.Perfect);
        var host = new TestClient("Host", PartyRole.MainTank, 5, relay, true, 0, (0, 0));
        var peers = new[] { PartyRole.OffTank, PartyRole.CasterDps }
            .Select((seat, i) => new TestClient($"Peer{i + 1}", seat, 6 + i, relay, false, 37 * (i + 1), (2, 6))).ToArray();
        var clients = peers.Prepend(host).ToArray();
        var frame = 0;
        void Step() { relay.AdvanceTo(++frame / 60d); foreach (var client in clients) client.Frame(1f / 60f); }
        void Until(Func<bool> ready, string failure)
        {
            var deadline = frame + 10 * 60;
            while (!ready() && frame < deadline) Step();
            Assert.That(ready(), Is.True, failure);
        }

        var scenario = host.Game.Catalog.Scenarios.OfType<UmadP2ForsakenScenario>().Single();
        var index = host.Game.Catalog.Scenarios.ToList().IndexOf(scenario);
        Assert.That(scenario.AiStrats, Has.Count.GreaterThan(1));
        Assert.That(scenario.Phase.Zone.WaymarkPresets, Has.Count.GreaterThan(1));
        AnoMech.ScenarioSelection Pick(int? strat, int waymark) => new(scenario, strat, waymark, 5, null);
        void Publish(int? strat, int waymark) => host.Do(() => host.Multiplayer.PublishSelectedScenario(Pick(strat, waymark)));
        bool Entered() => host.StreamSent.Any(s => s.Message is EnterMessage);
        bool AllSee(int strat, int waymark) => clients.All(c =>
            (c.Multiplayer.Session.ScenarioIndex, c.Multiplayer.Session.SelectedAi, c.Multiplayer.Session.SelectedWaymark) == (index, strat, waymark));

        host.Do(() =>
        {
            host.Multiplayer.HostSession(TestRelay.Address);
            host.Multiplayer.ClaimRole(host.Seat);
        });
        foreach (var peer in peers) peer.Do(() => peer.Multiplayer.JoinSession(TestRelay.Address, host.Multiplayer.SessionCode!));
        Until(() => peers.All(p => p.Multiplayer.Session.Names.ContainsKey(p.PeerId)), "both peers joined");
        foreach (var peer in peers) peer.Do(() => peer.Multiplayer.ClaimRole(peer.Seat));
        Until(() => peers.All(p => p.Multiplayer.MyClaimedRole == p.Seat), "both peers claimed their seats");

        Publish(1, 2);
        Until(() => AllSee(1, 2), "both peers see the host's first strat and waymarks");
        Publish(0, 1);
        Until(() => AllSee(0, 1), "both peers see the host's changed strat and waymarks");

        Publish(null, 1);
        Until(() => AllSee(-1, 1), "both peers see that the host has no strat ready");
        host.Do(() => host.Multiplayer.StartScenario(Pick(null, 1)));
        Assert.That(host.Multiplayer.IsStartCheckPending, Is.False, "no start check without a strat");

        host.Do(() =>
        {
            host.Multiplayer.PublishSelectedScenario(Pick(1, 2));
            host.Multiplayer.StartScenario(Pick(1, 2));
            Assert.That(host.Multiplayer.IsStartCheckPending, Is.True);
            if (onlyChangeMechanicSetting)
            {
                ((UmadP2ForsakenStateOverrides)scenario.SettingsOverrides).Rotation = -1;
                host.Multiplayer.PublishScenarioSettings(scenario);
            }
            else
            {
                host.Multiplayer.PublishSelectedScenario(Pick(0, 1));
            }
        });
        Assert.That(host.Multiplayer.IsStartCheckPending, Is.False, "a setup change voids the pending start check");
        Assert.That(host.Multiplayer.StartCheckFailureReason, Does.Contain("changed during the start check"));
        var (strat, waymark) = onlyChangeMechanicSetting ? (1, 2) : (0, 1);
        Until(() => AllSee(strat, waymark), "both peers see the latest strat and waymarks");
        if (onlyChangeMechanicSetting)
        {
            bool HasRotation(TestClient client) => ((UmadP2ForsakenStateOverrides)client.Game.Catalog.Scenarios
                .OfType<UmadP2ForsakenScenario>().Single().SettingsOverrides).Rotation == -1;
            Until(() => clients.All(HasRotation), "both peers see the changed mechanic setting");
        }

        for (var i = 0; i < 6 * 60; i++) Step();
        Assert.That(Entered(), Is.False, "the voided start must not go ahead on its old setup");

        host.Do(() => host.Multiplayer.StartScenario(Pick(strat, waymark)));
        Until(() => Entered() || host.Multiplayer.StartCheckFailureReason is not null, "the start check finished");
        Assert.Multiple(() =>
        {
            Assert.That(host.Multiplayer.StartCheckFailureReason, Is.Null);
            Assert.That(Entered(), Is.True);
            Assert.That(AllSee(strat, waymark), Is.True, "everyone entered on the latest setup");
        });
    }

    private sealed class SettingsScenario(string name, int rotation) : IScenario
    {
        public string Name => name;
        public IPhase Phase => FruZone.P1;
        public bool SupportsMultiplayer => true;
        public IReadOnlyList<IScenarioAi> AiStrats => new FruP1FatebreakerScenario().AiStrats;
        public Settings Overrides { get; } = new() { Rotation = rotation };
        public object SettingsOverrides => Overrides;
        public void Run(SimWorld world, int? selectedAi) { }
    }

    private sealed class Settings
    {
        public int Rotation { get; set; }
    }
}
