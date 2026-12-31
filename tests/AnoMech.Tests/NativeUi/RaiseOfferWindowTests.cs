using System.Reflection;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.NativeUi;

namespace AnoMech.Tests.NativeUi;

public class RaiseOfferWindowTests
{
    private NativeUiHarness ui = null!;

    [SetUp]
    public void SetUp()
    {
        ui = new NativeUiHarness();
        var scenario = Plugin.Game.Catalog.Scenarios.First(s => s.GetType().Name == "FruP2UsurperScenario");
        Plugin.Game.ZoneIn(scenario.Phase.Zone, SessionMode.Local);
        Plugin.Game.StartScenario(new RunScenarioParams(scenario, new LocalPartyProvider(), 0, 0, 1));
        ui.Fake.Frame(1f / 60f, Plugin.Game.Tick);
        ui.Target = ui.Windows.RaiseOffer;
    }

    [TearDown]
    public void TearDown() => ui.Dispose();

    private static void Offer()
    {
        var player = Plugin.Game.Player!;
        Plugin.Game.Kill((ISimPartyMember)player, "test KO");
        var healer = Plugin.Game.World.Party.Get(PartyRole.RegenHealer) is { } first && !ReferenceEquals(first, player) ? first : Plugin.Game.World.Party.Get(PartyRole.ShieldHealer)!;
        typeof(DutyCombat).GetMethod("OfferRaise", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(Plugin.Game.World.Combat, [healer, player]);
    }

    [Test]
    public void ItComesWithTheOfferAndAnswersIt([Values] bool accept)
    {
        ui.Settle();
        Assert.That(ui.Target.IsOpen, Is.False);
        Offer();
        ui.Settle();
        Assert.That(ui.Texts(), Has.Some.EndsWith(" 想要復活你。"));
        Assert.That((ui.Target.Panel!.AreaOf("close"), ui.Target.Panel.AreaOf("collapse")), Is.EqualTo(((System.Drawing.RectangleF?)null, (System.Drawing.RectangleF?)null)));
        ui.ClickOn(accept ? "接受" : "拒絕");
        // The answer waits for the framework thread.
        ui.Fake.Frame(1f / 60f, _ => { });
        ui.Settle();
        Assert.That((ui.Target.IsOpen, Plugin.Game.Player!.Dead), Is.EqualTo((false, !accept)));
    }

    [Test]
    public void OnlyTheWindowItselfTakesTheMouse()
    {
        Offer();
        ui.Settle();
        ui.MoveTo("header");
        ui.Press();
        ui.Release();
        Assert.That(ui.GameMouse, Is.Empty);
        ui.MoveTo(ui.Target.Position + new System.Numerics.Vector2(-30f, 20f));
        ui.Frame();
        ui.Press();
        ui.Release();
        Assert.That(ui.GameMouse, Is.EqualTo(new[] { "down", "up" }));
    }
}
