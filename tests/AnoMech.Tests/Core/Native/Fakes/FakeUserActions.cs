using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Tests;

// Off by default, as when the user hasn't enabled the module.
internal sealed class FakeUserActions : IUserActions
{
    public bool Enabled { get; set; }
    public int ScenarioStarts { get; private set; }
    public (uint ActionId, float Seconds, int ScenarioStart)? AdjustedRecast { get; private set; }
    public (float Percent, int ScenarioStart)? PracticeResources { get; private set; }
    public List<ulong> AcceptedStarryMuses { get; } = [];
    public List<(uint ActionId, ulong Target)> AcceptedSummons { get; } = [];
    public event Action<PlayerAction>? Acted;

    // The player's client playing a step of their own action.
    public void Act(PlayerAction action) => Acted?.Invoke(action);
    public void Enable() => Enabled = true;
    public void Disable() => Enabled = false;
    public void OnSessionStart() { }
    public void OnScenarioStart() => ScenarioStarts++;
    public void SetRecast(uint actionId, float seconds) => AdjustedRecast = (actionId, seconds, ScenarioStarts);
    public void SetPracticeJobResources(float percent) => PracticeResources = (percent, ScenarioStarts);
    public void OnSessionEnd() { }
    public void Tick(float deltaSeconds) { }
    public void ApplyAcceptedStarryMuse(ulong targetId) => AcceptedStarryMuses.Add(targetId);
    public void ApplyAcceptedSummon(uint actionId, ulong targetId) => AcceptedSummons.Add((actionId, targetId));

    public void Dispose() { }
}
