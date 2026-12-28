using System.Numerics;
using AnoMech.Core;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios;
using static AnoMech.Scenarios.Fru.FruConstants;

namespace AnoMech.Tests;

public class ReturnSynchronizationTests
{
    [Test]
    public void RemoteSeatReceivesRewindAndDefaultCarryWithTheHostDestinations()
    {
        const PartyRole target = PartyRole.OffTank;
        var rewindDestination = new Vector3(3, 0, -5);
        var defaultDestination = new Vector3(-4, 0, 2);
        var rewindWorld = Vector3.Zero;
        var defaultWorld = Vector3.Zero;
        var scenario = ScenarioCatalog.Create().Scenarios.First(s => s.SupportsMultiplayer);
        var run = MultiplayerRun.Play(scenario.GetType(), 0, 11,
            new PlayerSeat(PartyRole.MainTank, BotControlled: false),
            [new PlayerSeat(target, BotControlled: false), new PlayerSeat(PartyRole.CasterDps, BotControlled: false)], immortal: true,
            inputs:
            [
                (1, 0, host =>
                {
                    rewindWorld = host.Game.World.Coordinates.ToGlobal(rewindDestination);
                    host.Game.World.Party.Get(target)!.CarryTo(rewindDestination, TimelineId.Rewind);
                }),
                (3, 0, host =>
                {
                    defaultWorld = host.Game.World.Coordinates.ToGlobal(defaultDestination);
                    host.Game.World.Party.Get(target)!.CarryTo(defaultDestination);
                }),
            ]);

        Assert.That(run.Failure, Is.Null);
        Assert.That(run.InputsLeft, Is.Zero);
        var owner = run.Peers.Single(peer => peer.Seat == target);
        var observer = run.Peers.Single(peer => peer.Seat == PartyRole.CasterDps);
        static IEnumerable<uint[]> OwnWarps(TestClient client) => client.Fake.Timeline.Rows
            .Where(row => row["kind"] == "ac_self" && row["id"] == "0xF1")
            .Select(row => row["p"].Split(',').Select(value => Convert.ToUInt32(value, 16)).ToArray());

        static int CountWarps(IEnumerable<uint[]> warps, Vector3 destination, ushort timeline)
        {
            var xy = ((uint)MathUtil.QuantizePosition(destination.X) << 16) | MathUtil.QuantizePosition(destination.Y);
            var z = MathUtil.QuantizePosition(destination.Z);
            return warps.Count(p => p.Length >= 3 && p[0] == xy && p[1] >> 16 == z && p[2] == (0x10000u | timeline));
        }

        Assert.Multiple(() =>
        {
            Assert.That(CountWarps(OwnWarps(owner), rewindWorld, TimelineId.Rewind), Is.EqualTo(1), "Return keeps its native timeline for the owner");
            Assert.That(CountWarps(OwnWarps(owner), defaultWorld, 6192), Is.EqualTo(1), "ordinary forced carry still uses the native default");
            Assert.That(CountWarps(OwnWarps(observer), rewindWorld, TimelineId.Rewind), Is.Zero, "the other peer must not move its own player");
        });
    }
}
