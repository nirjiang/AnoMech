using AnoMech.Core.Game.Party;
using AnoMech.Multiplayer;
using AnoMech.NativeUi;

namespace AnoMech.Tests.NativeUi;

// The windows as one player's in a session with a second player, over a relay that is only in memory.
internal sealed class SessionHarness : IDisposable
{
    private readonly TestRelay relay = new(5, _ => TestRelay.Perfect);
    private readonly NativesState natives = new();
    private readonly Dictionary<string, object?> services = [];
    private int frame;

    public NativeUiHarness Ui { get; }
    public TestClient Other { get; }
    public MultiplayerManager Mine => Plugin.Multiplayer;

    public SessionHarness(bool hosting)
    {
        Ui = new NativeUiHarness(relay);
        // Nothing here asks a real server whether it is up.
        (Plugin.Config.UseCustomRelay, Plugin.Config.RelayServerUrl) = (true, "127.0.0.1:9");
        Keep();
        Other = new TestClient("Other Player", PartyRole.OffTank, 6, relay, !hosting, 37, (0, 0));
        GiveBack();
        // The relay knows its first client as the host.
        if (!hosting) Do(other => other.HostSession(TestRelay.Address));
    }

    public void Do(Action<MultiplayerManager> action)
    {
        Keep();
        Other.Do(() => action(Other.Multiplayer));
        GiveBack();
    }

    // The other player's pick while they host.
    public void OtherPicks(string scenario)
    {
        Do(other => other.PublishSelectedScenario(new ScenarioSelection(Plugin.Game.Catalog.Scenarios.First(s => s.GetType().Name == scenario), 0, 0, null, null)));
        Settle();
    }

    // The session as both have it after a second of traffic.
    public void Settle()
    {
        for (var i = 0; i < 60; i++)
        {
            relay.AdvanceTo(++frame / 60d);
            Keep();
            Other.Frame(1f / 60f);
            GiveBack();
            relay.RaiseDisconnects(Mine.MyPeerId);
            Ui.Fake.Frame(1f / 60f, delta =>
            {
                Plugin.Game.Tick(delta);
                Plugin.Multiplayer.Tick(delta);
            });
        }
        Ui.Settle();
    }

    // A session with both players in it, the practice window up, and `window` the one clicked in.
    public static SessionHarness Joined(bool hosting, Func<NativeWindows, NativeWindow> window)
    {
        var session = new SessionHarness(hosting);
        session.Ui.Open();
        if (hosting)
        {
            session.Mine.HostSession(TestRelay.Address);
            session.Do(other => other.JoinSession(TestRelay.Address, "TESTRM"));
        }
        else session.Mine.JoinSession(TestRelay.Address, "TESTRM");
        session.Settle();
        session.Ui.Target = window(session.Ui.Windows);
        session.Ui.Open();
        return session;
    }

    public void Dispose()
    {
        Do(other => other.Dispose());
        Ui.Dispose();
    }

    private void Keep()
    {
        natives.Capture();
        foreach (var name in Names) services[name] = DalamudServices.Installed(name);
    }

    private void GiveBack()
    {
        natives.Restore();
        foreach (var (name, service) in services) DalamudServices.Install(name, service!);
    }

    private static readonly string[] Names =
        [nameof(Plugin.Log), nameof(Plugin.Config), nameof(Plugin.ObjectTable), nameof(Plugin.Framework), nameof(Plugin.Game), nameof(Plugin.Multiplayer)];
}
