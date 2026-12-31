using AnoMech.Core.Game.Party;
using AnoMech.Multiplayer;
using AnoMech.NativeUi;
using AnoMech.Windows;
using Dalamud.Bindings.ImGui;

namespace AnoMech.Tests.NativeUi;

public class MultiplayerWindowTests
{
    private SessionHarness session = null!;

    private NativeUiHarness Ui => session.Ui;
    private MultiplayerManager Mine => session.Mine;

    [TearDown]
    public void TearDown() => session.Dispose();

    private void OpenSetup(bool someoneHosts = false)
    {
        session = new SessionHarness(hosting: !someoneHosts);
        Ui.Open();
        ((IPracticeView)Ui.Main).ToggleMultiplayer();
        Ui.Target = Ui.Windows.Multiplayer;
        Ui.Settle();
    }

    private void TypeCode(string code)
    {
        Ui.Click("##joincode");
        Ui.Type(code);
    }

    [Test]
    public void HostingShowsTheCodeCopiesItAndLeavingShowsTheSetupAgain()
    {
        OpenSetup();
        Ui.ClickOn("建立房間");
        session.Settle();
        Assert.That((Mine.IsHost, Mine.SessionCode), Is.EqualTo((true, "TESTRM")));
        Assert.That(Ui.Texts(), Does.Contain("TESTRM"));
        Ui.ClickOn("複製");
        Assert.That(Ui.Clipboard, Is.EqualTo("TESTRM"));
        Ui.ClickOn("中斷連線");
        Assert.That((Mine.InSession, Ui.Target.IsOpen), Is.EqualTo((false, true)));
        Assert.That(Ui.Form().Items.Select(item => item.Label), Does.Contain("建立房間"));
    }

    [Test]
    public void ACodeIsTypedInCapitalsAndEnterJoins()
    {
        OpenSetup(someoneHosts: true);
        TypeCode("testrm");
        Assert.That(Ui.Form().Items.Single(item => item.Kind == SettingKind.TextBox).Text, Is.EqualTo("TESTRM"));
        Assert.That(Mine.InSession, Is.False);
        Ui.Key(ImGuiKey.Enter);
        session.Settle();
        Assert.That((Mine.SessionCode, Mine.IsHost, Mine.EverHeardFromHost), Is.EqualTo(("TESTRM", false, true)));
        Assert.That(Ui.GameKeys, Is.Empty);
        Assert.That(Ui.Texts(), Has.Some.StartsWith("已加入 TESTRM · 主持人"));
    }

    [Test]
    public void TheJoinButtonJoinsWithAPastedCode()
    {
        OpenSetup(someoneHosts: true);
        Ui.Clipboard = "testrm";
        Ui.Click("##joincode");
        Ui.Key(ImGuiKey.V, control: true);
        Ui.ClickOn("加入房間");
        session.Settle();
        Assert.That(Mine.SessionCode, Is.EqualTo("TESTRM"));
    }

    [Test]
    public void ACodeThatCannotBeOneSaysWhyUntilItIsEdited()
    {
        OpenSetup();
        Assert.That(Ui.TooltipOf("加入房間"), Is.EqualTo("請先輸入房間代碼。"));
        TypeCode("ABC");
        Assert.That(Ui.TooltipOf("加入房間"), Is.EqualTo("房間代碼是 6 個字元。"));
        Ui.ClickOn("加入房間");
        Assert.That((Mine.InSession, Ui.Texts().Contains("房間代碼是 6 個字元。")), Is.EqualTo((false, false)), "the button is off");
        Ui.Click("##joincode");
        Ui.Key(ImGuiKey.Enter);
        Assert.That(Ui.Texts(), Does.Contain("房間代碼是 6 個字元。"));
        TypeCode("DE0");
        Assert.That(Ui.Texts(), Does.Not.Contain("房間代碼是 6 個字元。"));
        Assert.That(Ui.TooltipOf("加入房間"), Is.EqualTo("房間代碼不會有 0、O、1、I，請檢查是否打錯。"));
        Assert.That(Mine.InSession, Is.False);
    }

    [Test]
    public void WithoutAUsableAddressNothingConnectsAndNoSettingIsPromised()
    {
        OpenSetup();
        Plugin.Config.RelayServerUrl = " ";
        Ui.Settle();
        Assert.That((Ui.Item("建立房間").Enabled, Ui.Item("加入房間").Enabled, Ui.Item("").Enabled), Is.EqualTo((false, false, false)));
        Assert.That(Ui.TooltipOf("建立房間"), Is.EqualTo("目前沒有可用的伺服器位址，無法連線。"));
        Ui.ClickOn("設定…");
        Assert.That(Ui.Windows.Settings.IsOpen, Is.True);
        Ui.ClickOn("建立房間");
        Assert.That(Mine.InSession, Is.False);
    }

    [Test]
    public void ASessionTheHostEndedBringsTheReasonUpAndTheWindowBack()
    {
        session = SessionHarness.Joined(hosting: false, windows => windows.Multiplayer);
        Ui.Click("close");
        Assert.That(Ui.Target.IsOpen, Is.False);
        session.Do(other => other.LeaveSession());
        session.Settle();
        Assert.That((Mine.InSession, Ui.Target.IsOpen), Is.EqualTo((false, true)));
        Assert.That(Ui.Texts(), Has.Some.Contains("Other Player"));
    }

    [Test]
    public void TheWindowShowsOnlyBesideTheUnfoldedPracticeWindow()
    {
        session = SessionHarness.Joined(hosting: true, windows => windows.Multiplayer);
        Assert.That(Ui.Target.IsOpen, Is.True, "a session opens it");
        Ui.Target = Ui.Window;
        Ui.Click("collapse");
        Assert.That((Ui.Windows.Multiplayer.IsOpen, Ui.Windows.Party.IsOpen), Is.EqualTo((false, false)));
        Ui.Click("collapse");
        Assert.That((Ui.Windows.Multiplayer.IsOpen, Ui.Windows.Party.IsOpen), Is.EqualTo((true, true)));
        Ui.Windows.CloseWithPractice();
        Ui.Settle();
        Assert.That((Ui.Windows.Multiplayer.IsOpen, Ui.Windows.Party.IsOpen), Is.EqualTo((false, false)));
    }

    [Test]
    public void TheHostReadsWhatStillKeepsTheRunFromStarting()
    {
        session = SessionHarness.Joined(hosting: true, windows => windows.Multiplayer);
        var view = (IPracticeView)Ui.Main;
        Assert.That(Ui.Texts(), Does.Contain("請選擇支援多人連線的練習項目。"));
        view.Select(view.Read().Zones.SelectMany(z => z.Groups).SelectMany(g => g.Items).First(item => item.Scenario.GetType().Name == "UmadP2ForsakenScenario"));
        Ui.Settle();
        Assert.That(Ui.Texts(), Does.Contain("請先在隊伍面板選位。"));
        Mine.ClaimRole(PartyRole.MainTank);
        Ui.Settle();
        Assert.That(Ui.Texts(), Does.Contain("Other Player 尚未選擇位置。"));
        session.Do(other => other.ClaimRole(PartyRole.OffTank));
        session.Settle();
        Assert.That(MultiplayerForm.StartBlockedReason(Ui.Main.Selection), Is.Null);
    }

    [Test]
    public void AGuestsWindowsShowWhatTheHostPicksEvenWhileClosed()
    {
        session = SessionHarness.Joined(hosting: false, windows => windows.Practice);
        session.OtherPicks("UmadP2ForsakenScenario");
        var view = (IPracticeView)Ui.Main;
        Assert.That(view.SelectedScenario!.GetType().Name, Is.EqualTo("UmadP2ForsakenScenario"));
        Assert.That((view.Read().MenuLock, view.Read().StratLock, view.Read().WaymarkLock), Is.EqualTo(("多人連線中由主持人決定。", "多人連線中由主持人決定。", "多人連線中由主持人決定。")));
        Ui.Windows.CloseWithPractice();
        session.OtherPicks("TopP5DeltaScenario");
        Assert.That(view.SelectedScenario!.GetType().Name, Is.EqualTo("TopP5DeltaScenario"));
        Assert.That(Plugin.Config.LastSelectedScenario, Is.Empty, "the guest's own pick is kept");
    }

    [Test]
    public void ThePartyButtonShowsAndHidesTheSeats()
    {
        session = SessionHarness.Joined(hosting: true, windows => windows.Multiplayer);
        Assert.That(Ui.Windows.Party.IsOpen, Is.True);
        Ui.ClickOn("隊伍 2/8");
        Assert.That(Ui.Windows.Party.IsOpen, Is.False);
        Ui.ClickOn("隊伍 2/8");
        Assert.That(Ui.Windows.Party.IsOpen, Is.True);
    }
}
