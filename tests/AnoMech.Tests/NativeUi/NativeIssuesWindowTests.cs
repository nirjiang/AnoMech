using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Multiplayer;
using AnoMech.NativeUi;
using AnoMech.Windows;

namespace AnoMech.Tests.NativeUi;

public class NativeIssuesWindowTests
{
    private NativeUiHarness ui = null!;

    [SetUp]
    public void SetUp()
    {
        ui = new NativeUiHarness();
        Plugin.Config.KeepGoingAfterHits = true;
        var view = (IPracticeView)ui.Main;
        view.Select(view.Read().Zones.Single(z => z.Name == "The Weapon's Refrain").Groups[0].Items[0]);
        Plugin.Game.ZoneIn(ui.Main.SelectedScenario!.Phase.Zone, SessionMode.Local);
        Start();
    }

    [TearDown]
    public void TearDown() => ui.Dispose();

    private IssuesPanel Panel => (IssuesPanel)ui.Windows.Issues.Panel!;

    private void Start()
    {
        Plugin.Game.StartScenario(new RunScenarioParams(ui.Main.SelectedScenario!, new LocalPartyProvider(), 0, 0, 1));
        ui.Fake.Frame(1f / 60f, Plugin.Game.Tick);
        ui.Settle();
    }

    private void Mistakes(int count)
    {
        for (var i = 0; i < count; i++) Plugin.Game.Kill(Plugin.Game.Player!, "test");
        ui.Settle();
    }

    [Test]
    public void OnlyTheButtonOpensItAndEitherTheButtonOrItsCrossClosesIt()
    {
        Mistakes(2);
        Assert.That(ui.Windows.Issues.IsOpen, Is.False);
        ui.Open();
        ui.Click("issues");
        Assert.That(ui.Windows.Issues.IsOpen, Is.True);
        ui.Click("issues");
        Assert.That(ui.Windows.Issues.IsOpen, Is.False);

        ui.Click("issues");
        ui.Target = ui.Windows.Issues;
        ui.Click("close");
        Assert.That((ui.Windows.Issues.IsOpen, ui.Main.ShowPracticeIssues), Is.EqualTo((false, false)));
    }

    [Test]
    public void ItStaysOpenWhileTheListEmptiesAndFills()
    {
        ui.Main.ShowPracticeIssues = true;
        ui.Settle();
        var before = ui.Uploads;
        Mistakes(1);
        Assert.That(ui.Uploads, Is.GreaterThan(before), "the new mistake is drawn");
        Start();
        Assert.That(ui.Windows.Issues.IsOpen, Is.True);
        before = ui.Uploads;
        Plugin.Config.KeepGoingAfterHits = false;
        ui.Settle();
        Assert.That(ui.Uploads, Is.GreaterThan(before), "an empty list says why");
    }

    [Test]
    public void ItFollowsTheNewestMistakeAndScrolls()
    {
        Mistakes(30);
        ui.Target = ui.Windows.Issues;
        ui.Main.ShowPracticeIssues = true;
        ui.Settle();
        var end = Panel.Scroll;
        Assert.That(end, Is.GreaterThan(0f));

        ui.MoveTo("list-bar");
        ui.Wheel(3f);
        Assert.That(Panel.Scroll, Is.LessThan(end));
        ui.MoveTo("list-bar");
        ui.Press();
        ui.MoveTo(ui.Mouse - new Vector2(0f, 900f));
        ui.Release();
        Assert.That(Panel.Scroll, Is.Zero);

        Mistakes(1);
        Assert.That(Panel.Scroll, Is.GreaterThan(end));
        ui.MoveTo("list-bar");
        ui.Wheel(100f);
        ui.Main.ShowPracticeIssues = false;
        ui.Settle();
        ui.Main.ShowPracticeIssues = true;
        ui.Settle();
        Assert.That(Panel.Scroll, Is.GreaterThan(end), "reopening shows the newest");
    }

    private static readonly (RunIssue Issue, string Text)[] Rows =
    [
        (new(1f, "x") { IsPlayer = true, Target = "You", Role = "MainTank", Reason = "Explosion", Position = "S 8.0y (X 0.3, Z 8.0)" }, "你（MT）　Explosion"),
        (new(1f, "x") { Target = "You", Role = "MainTank", Reason = "Explosion" }, "你（MT）　Explosion"),
        (new(1f, "x") { Target = "Bot 3", Role = "RegenHealer", Reason = "Fell off the arena" }, "Bot 3（H1）　掉出場地"),
        (new(1f, "x") { Target = "Bot 3", Reason = "Explosion" }, "Bot 3　Explosion"),
        (new(1f, "The whole sentence"), "The whole sentence"),
    ];

    [Test]
    public void ARowNamesWhoAndWhyAndLeavesOutWhatIsMissing([Values(0, 1, 2, 3, 4)] int index)
        => Assert.That(IssueRow.TextOf(Rows[index].Issue), Is.EqualTo(Rows[index].Text));

    [TestCase("N 1.0y (X 0.0, Z -1.0)", "北 1.0y (X 0.0, Z -1.0)")]
    [TestCase("NE 21.4y (X 15.1, Z -15.2)", "東北 21.4y (X 15.1, Z -15.2)")]
    [TestCase("E 1.0y (X 1.0, Z 0.0)", "東 1.0y (X 1.0, Z 0.0)")]
    [TestCase("SE 1.4y (X 1.0, Z 1.0)", "東南 1.4y (X 1.0, Z 1.0)")]
    [TestCase("S 8.0y (X 0.3, Z 8.0)", "南 8.0y (X 0.3, Z 8.0)")]
    [TestCase("SW 1.4y (X -1.0, Z 1.0)", "西南 1.4y (X -1.0, Z 1.0)")]
    [TestCase("W 1.0y (X -1.0, Z 0.0)", "西 1.0y (X -1.0, Z 0.0)")]
    [TestCase("NW 1.4y (X -1.0, Z -1.0)", "西北 1.4y (X -1.0, Z -1.0)")]
    [TestCase("Center 0.0y (X 0.0, Z 0.0)", "中央 0.0y (X 0.0, Z 0.0)")]
    [TestCase(null, null)]
    public void APlaceSaysItsDirectionInChinese(string? position, string? place)
    {
        using var canvas = new NativeCanvas();
        var issue = new RunIssue(1f, "x") { Position = position };
        Assert.That(IssueRow.Of(canvas, issue, 330f, "F2").Place, Is.EqualTo(place));
        Assert.That(issue.Position, Is.EqualTo(position));
    }

    [TestCase("MainTank", "MT")]
    [TestCase("OffTank", "ST")]
    [TestCase("RegenHealer", "H1")]
    [TestCase("ShieldHealer", "H2")]
    [TestCase("MeleeDpsA", "D1")]
    [TestCase("MeleeDpsB", "D2")]
    [TestCase("PhysRangedDps", "D3")]
    [TestCase("CasterDps", "D4")]
    [TestCase("Someone", "Someone")]
    public void ARoleReadsAsInThePracticeWindow(string role, string label)
        => Assert.That(IssueRow.TextOf(new RunIssue(1f, "x") { Role = role, Reason = "Explosion" }), Is.EqualTo($"{label}　Explosion"));

    [Test]
    public void ARealDeathAndARealSparedHitBothNameThePlayer()
    {
        var player = Plugin.Game.Player!;
        Plugin.Game.Kill(player, "test");
        var spared = Plugin.Game.PracticeIssues[^1];
        Assert.That((spared.IsPlayer, IssueRow.TextOf(spared), spared.Position), Is.EqualTo((true, $"你（{MainWindow.SetRoleLabel(player.Role)}）　test", spared.Position)));
        Assert.That(spared.Position, Is.Not.Null);
        Plugin.Config.KeepGoingAfterHits = false;
        Plugin.Game.Kill(player, "test");
        var death = Plugin.Game.LastRun!.Issues[^1];
        Assert.That((death.IsPlayer, IssueRow.TextOf(death), death.Position), Is.EqualTo((false, $"你（{MainWindow.SetRoleLabel(player.Role)}）　test", (string?)null)));
    }

    [Test]
    public void ALongReasonWrapsAndAPlaceAddsALine()
    {
        using var canvas = new NativeCanvas();
        var issue = new RunIssue(1f, "x") { Target = "Bot 3", Reason = "Explosion" };
        var plain = IssueRow.Of(canvas, issue, 330f, "F2");
        var longer = IssueRow.Of(canvas, issue with { Reason = new string('誤', 80) }, 330f, "F2");
        var placed = IssueRow.Of(canvas, issue with { Position = "S 8.0y (X 0.3, Z 8.0)" }, 330f, "F2");
        Assert.That(longer.Height, Is.GreaterThan(plain.Height * 2f));
        Assert.That(placed.Height, Is.GreaterThan(plain.Height));
    }

    [Test]
    public void ItFolds()
    {
        ui.Target = ui.Windows.Issues;
        ui.Main.ShowPracticeIssues = true;
        ui.Settle();
        ui.Click("collapse");
        Assert.That(Panel.VisibleHeight, Is.EqualTo(NativePanel.HeaderHeight));
        Mistakes(2);
        var settled = ui.Uploads;
        for (var i = 0; i < 50; i++) ui.Frame();
        Assert.That(ui.Uploads, Is.EqualTo(settled));
    }

    [Test]
    public void ASessionHidesItWithoutForgettingIt()
    {
        Mistakes(1);
        ui.Main.ShowPracticeIssues = true;
        ui.Settle();
        var relay = new TestRelay(11, _ => TestRelay.Perfect);
        using var manager = new MultiplayerManager { RelayFactory = relay.Connect, Time = relay.Time };
        DalamudServices.Install(nameof(Plugin.Multiplayer), manager);
        manager.JoinSession(TestRelay.Address, "TESTRM");
        ui.Settle();
        Assert.That(ui.Windows.Issues.IsOpen, Is.False);
        manager.LeaveSession();
        Assert.That(ui.Windows.Issues.IsOpen, Is.True);
    }
}
