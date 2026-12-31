using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.NativeUi;

namespace AnoMech.Tests.NativeUi;

public class CustomSetWindowTests
{
    private NativeUiHarness ui = null!;

    private IPracticeView View => ui.Main;
    private static List<CustomSetEntry> Set => Plugin.Config.CustomSet;

    [SetUp]
    public void SetUp()
    {
        ui = new NativeUiHarness();
        ui.Open();
        View.ToggleCustomSet();
        ui.Target = ui.Windows.CustomSet;
        ui.Settle();
    }

    [TearDown]
    public void TearDown() => ui.Dispose();

    private void Pick(string zone, string label)
    {
        View.Select(View.Read().Zones.Single(z => z.Name == zone).Groups.SelectMany(g => g.Items).First(i => i.Label == label));
        ui.Settle();
    }

    [Test]
    public void PracticesAreAddedReorderedAndRemoved()
    {
        Assert.That(ui.Item("＋ 加入目前練習").Enabled, Is.False, "nothing is selected");
        Pick("The Weapon's Refrain", "P1 Garuda Complete");
        ui.ClickOn("＋ 加入目前練習");
        Pick("The Weapon's Refrain", "P2 Ifrit Complete");
        View.SelectRole(3);
        ui.ClickOn("＋ 加入目前練習");
        Assert.That(Set.Select(entry => entry.Role), Is.EqualTo(new Core.Game.Party.PartyRole?[] { null, Core.Game.Party.PartyRole.RegenHealer }));
        Assert.That(ui.Texts(), Does.Contain("播放順序（2）"));
        Assert.That((ui.Form().Items.Single(i => i.Id == "上移##0").Enabled, ui.Form().Items.Single(i => i.Id == "下移##1").Enabled), Is.EqualTo((false, false)));
        var (first, second) = (Set[0], Set[1]);
        ui.Click("下移##0");
        Assert.That(Set, Is.EqualTo(new[] { second, first }));
        ui.Click("上移##1");
        Assert.That(Set, Is.EqualTo(new[] { first, second }));
        ui.Click("移除##0");
        Assert.That(Set, Is.EqualTo(new[] { second }));
    }

    [Test]
    public void AnotherDutysPracticeAndABrokenEntryKeepTheSetFromGrowingOrStarting()
    {
        Assert.That(ui.Texts(), Does.Contain("請先加入練習。"));
        Pick("The Weapon's Refrain", "P1 Garuda Complete");
        ui.ClickOn("＋ 加入目前練習");
        Pick("The Omega Protocol", "P5 Delta");
        Assert.That(ui.Item("＋ 加入目前練習").Enabled, Is.False);
        Set.Add(Set[0] with { Scenario = "gone" });
        ui.Settle();
        Assert.That(ui.Texts(), Does.Contain("有練習或打法已失效，請移除後重新加入。").And.Contain("2. 失效：gone"));
        Assert.That(ui.Item("開始連續練習").Enabled, Is.False);
    }

    [Test]
    public void ARunningSetLocksTheListAndCanBeStopped()
    {
        Pick("The Weapon's Refrain", "P1 Garuda Complete");
        ui.ClickOn("＋ 加入目前練習");
        ui.ClickOn("＋ 加入目前練習");
        Plugin.Practice.StartSet(Set.Select(entry => entry.Resolve(Plugin.Game.Catalog)!).ToArray());
        ui.Settle();
        Assert.That(ui.Texts(), Has.Some.StartsWith("▶ 1. "));
        Assert.That(ui.Form().Items.Where(item => item.Label is "＋ 加入目前練習" or "上移" or "下移" or "移除").Select(item => item.Enabled), Has.All.False);
        ui.ClickOn("停止連續練習");
        Assert.That(Plugin.Practice.InSet, Is.False);
    }
}
