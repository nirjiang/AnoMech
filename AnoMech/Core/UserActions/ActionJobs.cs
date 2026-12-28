using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Core.UserActions;

internal static class ActionJobs
{
    // Whether the job can press the row. One with a ClassJob belongs to it and to the job upgraded from
    // it. One without (an upgrade or follow-up the client adjusts to) belongs to whoever its
    // ClassJobCategory row lists by abbreviation, never by what its id happens to be. Whether it is a
    // player's action at all, or PvP, is left to the caller.
    public static bool UsableBy(this ActionRow row, JobId job)
        => row.ClassJobId != 0
            ? row.ClassJobId == (uint)job || row.ClassJobId == Natives.Data.ClassJob((uint)job)?.ParentClassId
            : Natives.Data.ClassJobCategoryIncludes(row.ClassJobCategoryId, (uint)job);
}
