using System.Linq;
using AnoMech.Core.Native.Interfaces;
using Lumina.Excel;
using LuminaAction = Lumina.Excel.Sheets.Action;
using LuminaAttract = Lumina.Excel.Sheets.Attract;
using LuminaBNpcBase = Lumina.Excel.Sheets.BNpcBase;
using LuminaBNpcName = Lumina.Excel.Sheets.BNpcName;
using LuminaClassJob = Lumina.Excel.Sheets.ClassJob;
using LuminaClassJobCategory = Lumina.Excel.Sheets.ClassJobCategory;
using LuminaKnockback = Lumina.Excel.Sheets.Knockback;
using LuminaModelChara = Lumina.Excel.Sheets.ModelChara;
using LuminaModelSkeleton = Lumina.Excel.Sheets.ModelSkeleton;
using LuminaStatus = Lumina.Excel.Sheets.Status;
using LuminaTerritoryType = Lumina.Excel.Sheets.TerritoryType;
using LuminaContentFinderCondition = Lumina.Excel.Sheets.ContentFinderCondition;
using LuminaWeather = Lumina.Excel.Sheets.Weather;

namespace AnoMech.Core.Native.Implementations;

internal sealed class GameData : IGameData
{
    public ActionRow? Action(uint actionId)
    {
        if (!Plugin.DataManager.GetExcelSheet<LuminaAction>().TryGetRow(actionId, out var row)) return null;
        return new ActionRow(
            actionId,
            row.Name.ExtractText(),
            row.Cast100ms / 10f,
            (CastType)row.CastType,
            row.EffectRange,
            row.XAxisModifier,
            row.Omen.ValueNullable is { RowId: not 0 } omen ? omen.Path.ToString() : null,
            row.OmenAlt.ValueNullable is { RowId: not 0 } omenAlt ? omenAlt.Path.ToString() : null,
            row.ActionCategory.RowId,
            row.CanTargetSelf,
            row.CanTargetParty,
            (sbyte)row.AttackType.RowId,
            row.TargetArea,
            row.IsPlayerAction,
            row.ClassJobLevel,
            row.ClassJobCategory.RowId,
            row.CanTargetHostile,
            row.Range,
            row.IsRoleAction,
            row.IsPvP,
            row.ClassJob.RowId);
    }

    public KnockbackRow? Knockback(uint knockbackId)
        => Plugin.DataManager.GetExcelSheet<LuminaKnockback>().TryGetRow(knockbackId, out var row)
            ? new KnockbackRow(knockbackId, row.Distance, row.Speed, row.Direction)
            : null;

    public AttractRow? Attract(uint attractId)
        => Plugin.DataManager.GetExcelSheet<LuminaAttract>().TryGetRow(attractId, out var row)
            ? new AttractRow(attractId, row.MaxDistance, row.Speed, row.MinRemainingDistance, row.Direction, row.UseDistanceBetweenHitboxes)
            : null;

    public ClassJobRow? ClassJob(uint classJobId)
        => Plugin.DataManager.GetExcelSheet<LuminaClassJob>().TryGetRow(classJobId, out var row)
            ? new ClassJobRow(classJobId, row.LimitBreak1.RowId, row.LimitBreak2.RowId, row.LimitBreak3.RowId, row.ClassJobParent.RowId)
            : null;

    public bool ClassJobCategoryIncludes(uint classJobCategoryId, byte classJob)
    {
        if (!Plugin.DataManager.GetExcelSheet<LuminaClassJob>().TryGetRow(classJob, out var job)
            || !Plugin.DataManager.GetExcelSheet<LuminaClassJobCategory>().TryGetRow(classJobCategoryId, out var category)) return false;
        var column = ClassJobCategoryColumns.For(job.Abbreviation.ExtractText())
            .Select(name => typeof(LuminaClassJobCategory).GetProperty(name)).FirstOrDefault(property => property is not null);
        return column?.GetValue(category) is true;
    }

    public BNpcBaseRow? BNpcBase(uint bnpcBaseId)
        => Plugin.DataManager.GetExcelSheet<LuminaBNpcBase>().TryGetRow(bnpcBaseId, out var row)
            ? new BNpcBaseRow(bnpcBaseId, row.Scale, row.ModelChara.RowId)
            : null;

    public ModelCharaRow? ModelChara(uint modelCharaId)
        => Plugin.DataManager.GetExcelSheet<LuminaModelChara>().TryGetRow(modelCharaId, out var row)
            ? new ModelCharaRow(modelCharaId, row.Type, row.Model, row.Unknown0)
            : null;

    public ModelSkeletonRow? ModelSkeleton(uint skeletonId)
        => Plugin.DataManager.GetExcelSheet<LuminaModelSkeleton>().TryGetRow(skeletonId, out var row)
            ? new ModelSkeletonRow(skeletonId, row.Radius)
            : null;

    public StatusRow? Status(ushort statusId)
        => Plugin.DataManager.GetExcelSheet<LuminaStatus>().TryGetRow(statusId, out var row)
            ? new StatusRow(statusId, row.Name.ExtractText(), row.LockMovement, row.LockActions, row.LockControl, row.MaxStacks, row.CanDispel)
            : null;

    public TerritoryTypeRow? TerritoryType(uint territoryId)
        => Plugin.DataManager.GetExcelSheet<LuminaTerritoryType>().TryGetRow(territoryId, out var row)
            ? new TerritoryTypeRow(territoryId, row.ContentFinderCondition.RowId)
            : null;

    public ContentFinderConditionRow? ContentFinderCondition(uint contentFinderConditionId)
        => Plugin.DataManager.GetExcelSheet<LuminaContentFinderCondition>().TryGetRow(contentFinderConditionId, out var row)
            ? new ContentFinderConditionRow(contentFinderConditionId, row.ClassJobLevelSync)
            : null;

    public string? BNpcName(uint nameId)
        => Plugin.DataManager.GetExcelSheet<LuminaBNpcName>().TryGetRow(nameId, out var row) ? NonEmpty(row.Singular.ExtractText()) : null;

    public bool WeatherExists(byte weatherId) => Plugin.DataManager.GetExcelSheet<LuminaWeather>().HasRow(weatherId);

    public bool FileExists(string path) => Plugin.DataManager.FileExists(path);

    private static string? NonEmpty(string text) => string.IsNullOrEmpty(text) ? null : text;
}
