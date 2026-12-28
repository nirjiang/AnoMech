using System.Globalization;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Motion;
using AnoMech.Core.Game.Party;

namespace AnoMech.Tests;

public class RemoteMotionTests
{
    // Mechanics read the turn the owner reported on the frame it came; only the model eases into it.
    [Test]
    public void AReceivedTurnIsReadAtOnceWhileTheModelStillTurnsToIt()
    {
        var charas = new FakeBattleCharas();
        var proxy = charas.SpawnDoppel(PartyPresets.Standard[0], 100, new Placement(Vector3.Zero, 0f), out _);
        var motion = new RemoteMotion(() => proxy, new Coordinates(() => Vector3.Zero));
        motion.Seed(new Placement(Vector3.Zero, 0f));
        var source = new Vector3(1, 0, 10);
        Assert.That(new Placement(motion.Position, motion.Rotation).IsLookingAt(source), Is.True, "before any pose");

        motion.ApplyPose(new Vector3(1, 0, 0), MathF.PI, Vector3.Zero, jumping: false);
        Assert.That(new Placement(motion.Position, motion.Rotation).IsLookingAt(source), Is.False, "the frame the pose came");

        motion.Tick(1f / 60f, new MotionGates(Alive: true, MovementLocked: false, AnimationLocked: false));
        var shown = float.Parse(charas.Timeline.Rows.Last(row => row["kind"] == "move")["rot"], CultureInfo.InvariantCulture);
        Assert.Multiple(() =>
        {
            Assert.That(shown, Is.GreaterThan(0.1f).And.LessThan(MathF.PI - 0.1f), "the model turns over frames");
            Assert.That(motion.Rotation, Is.EqualTo(MathF.PI));
        });
    }
}
