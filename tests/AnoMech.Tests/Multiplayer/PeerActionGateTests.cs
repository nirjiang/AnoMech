using AnoMech.Core.Native.Interfaces;
using AnoMech.Multiplayer;

namespace AnoMech.Tests;

// The host's check on a peer's reported action: this run's, once, in order, from a living seat.
public class PeerActionGateTests
{
    private const long Run = 7;
    private const uint Action = 100;
    private static readonly Guid Peer = Guid.NewGuid();

    private static PeerActionGate Gate()
    {
        var gate = new PeerActionGate();
        gate.BeginRun(Run);
        return gate;
    }

    private static ActionVerdict Check(PeerActionGate gate, uint press, PlayerActionStep step, uint action = Action,
        long run = Run, bool actionable = true, bool targetKnown = true, Guid? peer = null)
        => gate.Check(peer ?? Peer, run, press, step, action, actionable, targetKnown);

    [Test]
    public void AnInstantActionIsTakenOnce()
    {
        var gate = Gate();
        Assert.That(Check(gate, 1, PlayerActionStep.Resolved), Is.EqualTo(ActionVerdict.Accept));
        Assert.That(Check(gate, 1, PlayerActionStep.Resolved), Is.EqualTo(ActionVerdict.Replayed));
        Assert.That(Check(gate, 2, PlayerActionStep.Resolved), Is.EqualTo(ActionVerdict.Accept));
    }

    [Test]
    public void ACastIsStartedAndEndedOnceUnderOnePress()
    {
        var gate = Gate();
        Assert.That(Check(gate, 1, PlayerActionStep.CastStarted), Is.EqualTo(ActionVerdict.Accept));
        Assert.That(Check(gate, 1, PlayerActionStep.CastStarted), Is.EqualTo(ActionVerdict.Replayed));
        Assert.That(Check(gate, 1, PlayerActionStep.Resolved), Is.EqualTo(ActionVerdict.Accept));
        Assert.That(Check(gate, 1, PlayerActionStep.Resolved), Is.EqualTo(ActionVerdict.Replayed));
        Assert.That(Check(gate, 1, PlayerActionStep.CastStarted), Is.EqualTo(ActionVerdict.Replayed));
    }

    [Test]
    public void AnInterruptedCastCannotAlsoResolve()
    {
        var gate = Gate();
        Check(gate, 1, PlayerActionStep.CastStarted);
        Assert.That(Check(gate, 1, PlayerActionStep.Interrupted), Is.EqualTo(ActionVerdict.Accept));
        Assert.That(Check(gate, 1, PlayerActionStep.Resolved), Is.EqualTo(ActionVerdict.Replayed));
    }

    [Test]
    public void AnEndThatNamesNoOpenCastOrAnotherActionIsOutOfOrder()
    {
        var gate = Gate();
        Assert.That(Check(gate, 1, PlayerActionStep.Interrupted), Is.EqualTo(ActionVerdict.OutOfOrder));
        Check(gate, 2, PlayerActionStep.CastStarted);
        Assert.That(Check(gate, 2, PlayerActionStep.Resolved, action: Action + 1), Is.EqualTo(ActionVerdict.OutOfOrder));
        Assert.That(Check(gate, 2, PlayerActionStep.Interrupted, action: Action + 1), Is.EqualTo(ActionVerdict.OutOfOrder));
        Assert.That(Check(gate, 1, PlayerActionStep.Resolved), Is.EqualTo(ActionVerdict.OutOfOrder));
        Assert.That(Check(gate, 2, PlayerActionStep.Resolved), Is.EqualTo(ActionVerdict.Accept));
    }

    [Test]
    public void AnInstantActionDuringACastLeavesTheCastToEnd()
    {
        var gate = Gate();
        Check(gate, 1, PlayerActionStep.CastStarted);
        Assert.That(Check(gate, 2, PlayerActionStep.Resolved, action: Action + 1), Is.EqualTo(ActionVerdict.Accept));
        Assert.That(Check(gate, 3, PlayerActionStep.Resolved, action: Action + 2), Is.EqualTo(ActionVerdict.Accept));
        Assert.That(Check(gate, 1, PlayerActionStep.Resolved), Is.EqualTo(ActionVerdict.Accept));
        Assert.That(Check(gate, 1, PlayerActionStep.Resolved), Is.EqualTo(ActionVerdict.Replayed));
        Assert.That(Check(gate, 2, PlayerActionStep.Resolved, action: Action + 1), Is.EqualTo(ActionVerdict.Replayed));
        Assert.That(Check(gate, 4, PlayerActionStep.Resolved), Is.EqualTo(ActionVerdict.Accept));
    }

    [Test]
    public void ACastInterruptedAfterAnInstantActionEndsOnce()
    {
        var gate = Gate();
        Check(gate, 1, PlayerActionStep.CastStarted);
        Check(gate, 2, PlayerActionStep.Resolved, action: Action + 1);
        Assert.That(Check(gate, 1, PlayerActionStep.Interrupted), Is.EqualTo(ActionVerdict.Accept));
        Assert.That(Check(gate, 1, PlayerActionStep.Interrupted), Is.EqualTo(ActionVerdict.Replayed));
        Assert.That(Check(gate, 1, PlayerActionStep.CastStarted), Is.EqualTo(ActionVerdict.Replayed));
    }

    [Test]
    public void AnOlderPressThanTheLastTakenIsNeverTakenLate()
    {
        var gate = Gate();
        Check(gate, 5, PlayerActionStep.Resolved);
        Assert.That(Check(gate, 3, PlayerActionStep.Resolved), Is.EqualTo(ActionVerdict.Replayed));
        Assert.That(Check(gate, 0, PlayerActionStep.Resolved), Is.EqualTo(ActionVerdict.OutOfOrder));
    }

    [Test]
    public void ANewerCastReplacesAnUnfinishedOne()
    {
        var gate = Gate();
        Check(gate, 1, PlayerActionStep.CastStarted);
        Assert.That(Check(gate, 2, PlayerActionStep.CastStarted, action: Action + 1), Is.EqualTo(ActionVerdict.Accept));
        Assert.That(Check(gate, 1, PlayerActionStep.Resolved), Is.EqualTo(ActionVerdict.OutOfOrder));
        Assert.That(Check(gate, 2, PlayerActionStep.Resolved, action: Action + 1), Is.EqualTo(ActionVerdict.Accept));
    }

    [Test]
    public void AnOtherRunsReportIsStale()
    {
        var gate = Gate();
        Assert.That(Check(gate, 1, PlayerActionStep.Resolved, run: Run - 1), Is.EqualTo(ActionVerdict.StaleRun));
        Assert.That(Check(gate, 1, PlayerActionStep.Resolved, run: 0), Is.EqualTo(ActionVerdict.StaleRun));
        Assert.That(Check(new PeerActionGate(), 1, PlayerActionStep.Resolved, run: 0), Is.EqualTo(ActionVerdict.StaleRun));
    }

    [Test]
    public void ANewRunForgetsTheLastOnesPressesAndTakesNoneOfItsReports()
    {
        var gate = Gate();
        Check(gate, 9, PlayerActionStep.Resolved);
        gate.BeginRun(Run + 1);
        Assert.That(Check(gate, 10, PlayerActionStep.Resolved), Is.EqualTo(ActionVerdict.StaleRun));
        Assert.That(Check(gate, 1, PlayerActionStep.Resolved, run: Run + 1), Is.EqualTo(ActionVerdict.Accept));
    }

    [Test]
    public void ADeadSeatOrAnUnknownTargetIsRefusedWithoutSpendingThePress()
    {
        var gate = Gate();
        Assert.That(Check(gate, 1, PlayerActionStep.Resolved, actionable: false), Is.EqualTo(ActionVerdict.NotActionable));
        Assert.That(Check(gate, 1, PlayerActionStep.Resolved, targetKnown: false), Is.EqualTo(ActionVerdict.UnknownTarget));
        Assert.That(Check(gate, 1, PlayerActionStep.Resolved), Is.EqualTo(ActionVerdict.Accept));
    }

    [Test]
    public void PeersAreCountedApart()
    {
        var gate = Gate();
        var other = Guid.NewGuid();
        Assert.That(Check(gate, 1, PlayerActionStep.Resolved), Is.EqualTo(ActionVerdict.Accept));
        Assert.That(Check(gate, 1, PlayerActionStep.Resolved, peer: other), Is.EqualTo(ActionVerdict.Accept));
    }
}
