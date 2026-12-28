using System.Numerics;
using System.Reflection;
using System.Text.RegularExpressions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Fru.P4CrystallizeTime;
using static AnoMech.Scenarios.Fru.FruConstants;

namespace AnoMech.Tests;

public class CrystallizeTimeJpAnnouncementTests
{
    private static readonly Regex Pair = new(
        @"^Crystallize Time \(JP fixed\): Blue (Fire|Ice|Dark|Water) (MT|ST|H1|H2|D1|D2|D3|D4) takes the head puddle of Red (Aero|Ice) (West|East) (MT|ST|H1|H2|D1|D2|D3|D4)$");

    // In PartyRole order.
    private static readonly string[] Labels = ["MT", "ST", "H1", "H2", "D1", "D2", "D3", "D4"];

    private static readonly FieldInfo StateField =
        typeof(FruP4CrystallizeTimeJpScenario).GetField("state", BindingFlags.NonPublic | BindingFlags.Instance)!;

    private static PartyRole Role(string label) => (PartyRole)Array.IndexOf(Labels, label);

    // Each announced pair is the puddle the blue's own bot then steps in, and names the right debuffs.
    [Test]
    public void TheAnnouncedPairsAreThePuddlesTheBlueBotsCleanseIn()
    {
        foreach (var corner in Enum.GetValues<CrystallizeCorner>())
            foreach (var slowNorthwest in new[] { false, true })
            {
                var lines = new List<string>();
                var fangs = new HashSet<PartyRole>();
                var cleansedIn = new Dictionary<PartyRole, PartyRole>();
                var puddles = new Dictionary<PartyRole, Vector3>();
                FruP4CrystallizeTimeState? state = null;
                var run = ScenarioRun.Execute(typeof(FruP4CrystallizeTimeJpScenario), 0, (int)corner * 2 + (slowNorthwest ? 1 : 0), new ScenarioRunOptions
                {
                    StopAt = 45f,
                    Overrides = o =>
                    {
                        var roll = (FruP4CrystallizeTimeStateOverrides)o;
                        roll.Corner = corner;
                        roll.SlowNorthwest = slowNorthwest;
                    },
                    Probe = p =>
                    {
                        if (state is null)
                        {
                            state = (FruP4CrystallizeTimeState?)StateField.GetValue(p.Game.ActiveScenario);
                            p.World.Announced += lines.Add;
                        }
                        foreach (var role in Enum.GetValues<PartyRole>())
                        {
                            if (p.Member(role) is not { } member) continue;
                            if (member.HasStatus(StatusId.Wyrmfang)) fangs.Add(role);
                            else if (fangs.Remove(role) && puddles.Count > 0)
                                cleansedIn[role] = puddles.MinBy(d => Vector3.Distance(d.Value, member.Position)).Key;
                        }
                        puddles = new Dictionary<PartyRole, Vector3>(state!.DragonPuddles);
                    },
                });

                var context = $"{corner}, slow NW {slowNorthwest}:\n{string.Join("\n", lines)}\n{run}";
                Assert.That(run.Passed, Is.True, context);
                var pairs = lines.Select(l => Pair.Match(l)).Where(m => m.Success).ToList();
                Assert.That(pairs, Has.Count.EqualTo(4), context);
                Assert.That(pairs.Select(m => m.Groups[1].Value), Is.EquivalentTo(new[] { "Fire", "Ice", "Dark", "Water" }), context);
                foreach (var pair in pairs)
                {
                    var blue = Role(pair.Groups[2].Value);
                    var source = Role(pair.Groups[5].Value);
                    Assert.Multiple(() =>
                    {
                        Assert.That(state!.Debuff(blue), Is.EqualTo(pair.Groups[1].Value switch
                        {
                            "Fire" => CrystallizeDebuff.BlueEruption,
                            "Ice" => CrystallizeDebuff.BlueIce,
                            "Dark" => CrystallizeDebuff.BlueDarkness,
                            _ => CrystallizeDebuff.BlueWater,
                        }), pair.Value);
                        Assert.That(state!.Debuff(source), Is.EqualTo(pair.Groups[3].Value == "Aero" ? CrystallizeDebuff.RedAero : CrystallizeDebuff.RedIce), pair.Value);
                        Assert.That(cleansedIn.GetValueOrDefault(blue, (PartyRole)(-1)), Is.EqualTo(source), $"{pair.Value}\n{context}");
                    });
                }
            }
    }

    // Only the host runs the strat; the peer hears the same pairs through the host's announcements.
    [Test]
    public void HostAndPeerHearTheSamePairs()
    {
        var relay = new TestRelay(9, _ => TestRelay.Perfect);
        var host = new TestClient("Host", PartyRole.MainTank, 9, relay, true, 0, (0, 0), new ScenarioCatalog([new SharedCrystallizeTime()]));
        var peer = new TestClient("Peer", PartyRole.CasterDps, 9, relay, false, 37, (2, 6), new ScenarioCatalog([new SharedCrystallizeTime()]));
        var hostLines = new List<string>();
        var peerLines = new List<string>();
        host.Game.World.Announced += hostLines.Add;
        peer.Game.World.Announced += peerLines.Add;
        var frame = 0;
        void Until(Func<bool> ready, string failure, int seconds = 20)
        {
            var deadline = frame + seconds * 60;
            while (!ready() && frame < deadline)
            {
                relay.AdvanceTo(++frame / 60d);
                host.Frame(1f / 60f);
                peer.Frame(1f / 60f);
            }
            Assert.That(ready(), Is.True, () => failure + "\n" + string.Join("\n", host.Log.Lines.TakeLast(18)));
        }

        host.Do(() =>
        {
            host.Game.GodMode = true;
            host.Multiplayer.HostSession(TestRelay.Address);
            host.Multiplayer.ClaimRole(host.Seat);
        });
        peer.Do(() => peer.Multiplayer.JoinSession(TestRelay.Address, host.Multiplayer.SessionCode!));
        Until(() => peer.Multiplayer.Session.Names.ContainsKey(peer.PeerId), "the peer joined");
        peer.Do(() => peer.Multiplayer.ClaimRole(peer.Seat));
        Until(() => peer.Multiplayer.MyClaimedRole == peer.Seat, "the peer claimed its seat");
        host.Do(() => host.Multiplayer.StartScenario(new AnoMech.ScenarioSelection(host.Game.Catalog.Scenarios[0], 0, 0, 9, null)));
        Until(() => peerLines.Count(line => Pair.IsMatch(line)) >= 4, "the peer heard the four pairs", 60);

        var hostPairs = hostLines.Where(line => Pair.IsMatch(line)).ToList();
        Assert.That(hostPairs, Has.Count.EqualTo(4));
        Assert.That(peerLines.Where(line => Pair.IsMatch(line)), Is.EqualTo(hostPairs));
    }

    // The JP Crystallize Time as a multiplayer scenario, for this test's own catalog only.
    private sealed class SharedCrystallizeTime : IScenario
    {
        private readonly FruP4CrystallizeTimeJpScenario inner = new();
        public string Name => inner.Name;
        public IPhase Phase => inner.Phase;
        public bool SupportsMultiplayer => true;
        public IReadOnlyList<IScenarioAi> AiStrats => inner.AiStrats;
        public object? SettingsOverrides => inner.SettingsOverrides;
        public void Run(SimWorld world, int? selectedAi) => inner.Run(world, selectedAi);
        public void Tick(float delta, float elapsed) => inner.Tick(delta, elapsed);
        public void OnActionResolved(ActionResolved resolved) => inner.OnActionResolved(resolved);
        public void OnStatusLost(StatusLost lost) => inner.OnStatusLost(lost);
    }
}
