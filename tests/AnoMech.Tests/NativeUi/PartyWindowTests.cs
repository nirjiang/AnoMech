using AnoMech.Core.Game.Party;
using AnoMech.Multiplayer;
using AnoMech.NativeUi;

namespace AnoMech.Tests.NativeUi;

public class PartyWindowTests
{
    private const string BotSwitch = "由 AI 操作自己的角色（除錯）";
    private SessionHarness session = null!;

    private NativeUiHarness Ui => session.Ui;
    private MultiplayerManager Mine => session.Mine;
    private Guid Other => session.Other.PeerId;

    [TearDown]
    public void TearDown() => session.Dispose();

    private void Join(bool hosting, PartyRole? otherSeat = PartyRole.OffTank)
    {
        session = SessionHarness.Joined(hosting, windows => windows.Party);
        if (otherSeat is { } seat) session.Do(other => other.ClaimRole(seat));
        session.Settle();
    }

    private bool Offers(string label) => Ui.Form().Items.Any(item => item.Label == label);

    [Test]
    public void ASeatIsTakenAndGivenBack([Values] bool hosting)
    {
        Join(hosting);
        Ui.Click($"選位##{(int)PartyRole.MainTank}");
        session.Settle();
        Assert.That(Mine.MyClaimedRole, Is.EqualTo(PartyRole.MainTank));
        Assert.That(Ui.Texts(), Has.Some.EndsWith("（你）"));
        Ui.Click($"離座##{(int)PartyRole.MainTank}");
        session.Settle();
        Assert.That(Mine.MyClaimedRole, Is.Null);
    }

    [Test]
    public void TheHostMovesAndUnseatsAPlayer()
    {
        Join(hosting: true);
        Ui.ClickOn("…");
        Ui.Click("##move");
        Ui.Click($"option:{(int)PartyRole.CasterDps}");
        session.Settle();
        Assert.That(Mine.Session.RoleOf(Other), Is.EqualTo(PartyRole.CasterDps));
        Assert.That(Offers("移到位置"), Is.False, "the menu closes once used");
        Ui.ClickOn("…");
        Ui.ClickOn("取消座位");
        session.Settle();
        Assert.That(Mine.Session.RoleOf(Other), Is.Null);
        Assert.That(Ui.Texts(), Does.Contain("還沒選位"));
        Ui.ClickOn("…");
        Assert.That((Offers("移到位置"), Offers("取消座位")), Is.EqualTo((true, false)));
    }

    [Test]
    public void KickingAndBanningAskFirst([Values] bool ban)
    {
        Join(hosting: true);
        Ui.ClickOn("…");
        Ui.ClickOn(ban ? "封鎖…" : "踢出…");
        Assert.That(Ui.Texts(), Does.Contain(ban ? "要封鎖 Other Player 嗎？" : "要踢出 Other Player 嗎？"));
        Ui.ClickOn("取消");
        session.Settle();
        Assert.That(Mine.Session.Names, Does.ContainKey(Other));

        Ui.ClickOn("…");
        Ui.ClickOn(ban ? "封鎖…" : "踢出…");
        Ui.ClickOn(ban ? "確定封鎖" : "確定踢出");
        session.Settle();
        Assert.That(Mine.Session.Names, Does.Not.ContainKey(Other));
        Assert.That(Mine.BannedPeers.Count, Is.EqualTo(ban ? 1 : 0));
        if (!ban) return;
        Ui.ClickOn("已封鎖（1）");
        Ui.ClickOn("解除封鎖");
        Assert.That(Mine.BannedPeers.Count, Is.Zero);
    }

    [Test]
    public void AGuestSeesTheHostAndHasNoMenuOverThem()
    {
        Join(hosting: false);
        Assert.That(Ui.Texts(), Does.Contain("Other Player（主持人）"));
        Assert.That(Offers("…"), Is.False);
        Assert.That(Ui.TooltipOf("●"), Does.StartWith("主持人，"));
    }

    [Test]
    public void AnotherBuildIsMarkedAndExplained()
    {
        Join(hosting: true);
        Mine.Session.Builds[Other] = new PeerBuildInfo("0.0.0.1", "ABCDEF0123456789");
        Ui.Settle();
        Assert.That(Ui.TooltipOf("Other Player（版本不同）"), Does.Contain("對方：0.0.0.1（ABCDEF）"));
    }

    [Test]
    public void TheDebugBotSwitchFollowsTheSessionAndLocksInAFight()
    {
        Join(hosting: true);
        Ui.ClickOn(BotSwitch);
        Assert.That(Mine.DebugBotControlled, Is.True);
        typeof(MultiplayerSession).GetProperty(nameof(MultiplayerSession.Started))!.SetValue(Mine.Session, true);
        Ui.Settle();
        Ui.ClickOn(BotSwitch);
        Assert.That(Mine.DebugBotControlled, Is.True);
        Assert.That(Ui.Form().Items.Where(item => item.Label is "選位" or "離座").Select(item => item.Enabled), Has.All.False);
    }
}
