using System.Reflection;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.UserActions;
using LuminaClassJobCategory = Lumina.Excel.Sheets.ClassJobCategory;

namespace AnoMech.Tests;

// Against the pinned xivapi sheets, which AnoMech.Tests.csproj downloads.
public class ActionJobsTests
{
    private static ActionRow Row(uint actionId)
    {
        FakeGame.Install();
        return Natives.Data.Action(actionId)!;
    }

    private static List<JobId> UsableBy(uint actionId)
    {
        var row = Row(actionId);
        return Enum.GetValues<JobId>().Where(row.UsableBy).ToList();
    }

    // An upgrade or follow-up the client adjusts to has no ClassJob, and belongs to its category's jobs.
    [TestCase(2270u, "Doton", JobId.Ninja)]
    [TestCase(36994u, "Umbral Impulse", JobId.Summoner)]
    [TestCase(37032u, "Eukrasian Dyskrasia", JobId.Sage)]
    public void AnActionWithNoClassJobBelongsToTheJobsItsCategoryListsAndNoOtherJob(uint actionId, string name, JobId owner)
    {
        var row = Row(actionId);
        Assert.Multiple(() =>
        {
            Assert.That(row.Name, Is.EqualTo(name));
            Assert.That(row.ClassJobId, Is.Zero, "no ClassJob of its own");
            Assert.That(row.ClassJobCategoryId, Is.GreaterThan(1u), "what the check on the category's number alone lets through for any job");
            Assert.That(UsableBy(actionId), Is.EqualTo(new[] { owner }));
        });
    }

    [TestCase(9u, JobId.Gladiator, JobId.Paladin)]
    [TestCase(53u, JobId.Pugilist, JobId.Monk)]
    public void AClassActionBelongsToTheClassAndTheJobUpgradedFromIt(uint actionId, JobId baseClass, JobId job)
    {
        var row = Row(actionId);
        Assert.Multiple(() =>
        {
            Assert.That(row.ClassJobId, Is.EqualTo((uint)baseClass));
            Assert.That(UsableBy(actionId), Is.EqualTo(new[] { baseClass, job }));
        });
    }

    [Test]
    public void ABlueMageSpellBelongsToBlueMageOnly()
        => Assert.That(UsableBy(11385), Is.EqualTo(new[] { JobId.BlueMage }));

    [Test]
    public void ABeastmasterActionBelongsToBeastmasterOnly()
    {
        var row = Row(44879);
        Assert.Multiple(() =>
        {
            Assert.That(row.Name, Is.EqualTo("Smash Axe"));
            Assert.That(row.ClassJobId, Is.EqualTo((uint)JobId.Beastmaster));
            Assert.That(UsableBy(44879), Is.EqualTo(new[] { JobId.Beastmaster }));
            Assert.That(Natives.Data.ClassJob((uint)JobId.Beastmaster)?.ParentClassId, Is.EqualTo((uint)JobId.Beastmaster));
        });
    }

    // The pinned sheet's own BST column, which Lumina.Excel 7 has as Unknown0.
    [TestCase(203u, JobId.Beastmaster, true)]
    [TestCase(30u, JobId.Beastmaster, true)]
    [TestCase(31u, JobId.Beastmaster, false)]
    [TestCase(1u, JobId.Beastmaster, true)]
    [TestCase(1u, JobId.Paladin, true)]
    [TestCase(30u, JobId.BlueMage, false)]
    [TestCase(31u, JobId.BlueMage, true)]
    [TestCase(92u, JobId.Rogue, false)]
    [TestCase(92u, JobId.Adventurer, false)]
    [TestCase(999_999u, JobId.Paladin, false)]
    public void ACategoryListsAJobByItsAbbreviationsColumn(uint category, JobId job, bool listed)
    {
        FakeGame.Install();
        Assert.That(Natives.Data.ClassJobCategoryIncludes(category, (uint)job), Is.EqualTo(listed));
    }

    // GameData reads Lumina's properties by these names, which the pinned sheet's header must agree with.
    [Test]
    public void EveryClassJobsColumnIsALuminaPropertyAndBeastmastersIsUnknown0InTheSamePlace()
    {
        FakeGame.Install();
        var luminaColumns = typeof(LuminaClassJobCategory).GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(property => property.PropertyType == typeof(bool)).Select(property => property.Name).ToList();
        var pinnedColumns = File.ReadLines(Path.Combine(AppContext.BaseDirectory, "datamining", "ClassJobCategory.csv"))
            .First().Split(',').Skip(2).ToList();
        var lastNamed = pinnedColumns.IndexOf("PCT");
        Assert.Multiple(() =>
        {
            Assert.That(luminaColumns, Has.Count.EqualTo(pinnedColumns.Count));
            Assert.That(luminaColumns.Take(lastNamed + 1), Is.EqualTo(pinnedColumns.Take(lastNamed + 1)));
            Assert.That(pinnedColumns[lastNamed + 1], Is.EqualTo("BST"));
            Assert.That(luminaColumns[lastNamed + 1], Is.EqualTo("Unknown0"));
            Assert.That(ClassJobCategoryColumns.For("BST"), Is.EqualTo(new[] { "BST", "Unknown0" }));
            Assert.That(ClassJobCategoryColumns.For("PLD"), Is.EqualTo(new[] { "PLD" }));
            Assert.That(ClassJobCategoryColumns.For(""), Is.Empty);
        });
        foreach (var abbreviation in pinnedColumns.Take(lastNamed + 1).Append("BST"))
            Assert.That(ClassJobCategoryColumns.For(abbreviation).Any(name => luminaColumns.Contains(name)), Is.True, abbreviation);
    }
}
