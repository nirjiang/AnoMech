using System;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using Dalamud.Bindings.ImGui;

namespace AnoMech.Scenarios.Fru;

public sealed class FruPracticeResources
{
    public float StartingHpPercent { get; set; } = 100;
    public float StartingMpPercent { get; set; } = 100;
    public float? StartingLimitBreakBars { get; set; }
    public float? StartingJobResourcesPercent { get; set; }
    public float RampartCooldownSeconds { get; set; }
    public float RampartRemainingSeconds { get; set; }

    internal void DrawSettings(bool offersBoxRefill = false)
    {
        var hp = StartingHpPercent;
        var mp = StartingMpPercent;
        var limitBreak = StartingLimitBreakBars.GetValueOrDefault();
        var jobResources = StartingJobResourcesPercent.GetValueOrDefault();
        var rampartCooldown = RampartCooldownSeconds;
        var rampartRemaining = RampartRemainingSeconds;
        if (ImGui.SliderFloat("Starting player HP (%)", ref hp, 1f, 100f, "%.0f")) StartingHpPercent = hp;
        if (ImGui.SliderFloat("Starting player MP (%)", ref mp, 0f, 100f, "%.0f")) StartingMpPercent = mp;
        var useStartingLimitBreak = StartingLimitBreakBars.HasValue;
        if (offersBoxRefill && ImGui.Checkbox("Set starting LB instead of refilling at Pandora's Box", ref useStartingLimitBreak))
            StartingLimitBreakBars = useStartingLimitBreak ? limitBreak : null;
        if ((!offersBoxRefill || useStartingLimitBreak)
            && ImGui.SliderFloat("Starting party LB (bars)", ref limitBreak, 0f, 3f, "%.1f")) StartingLimitBreakBars = limitBreak;
        var useStartingJobResources = StartingJobResourcesPercent.HasValue;
        if (ImGui.Checkbox("Set starting job gauges", ref useStartingJobResources)) StartingJobResourcesPercent = useStartingJobResources ? jobResources : null;
        if (useStartingJobResources && ImGui.SliderFloat("Supported job gauges (%)", ref jobResources, 0f, 100f, "%.0f"))
            StartingJobResourcesPercent = jobResources;
        ImGui.TextDisabled("Tank player");
        if (ImGui.SliderFloat("Rampart cooldown (s)", ref rampartCooldown, 0f, 90f, "%.0f")) RampartCooldownSeconds = rampartCooldown;
        if (ImGui.SliderFloat("Rampart remaining (s)", ref rampartRemaining, 0f, 20f, "%.0f")) RampartRemainingSeconds = rampartRemaining;
    }

    internal void Apply(SimWorld world, DutyCombat ledger)
    {
        if (StartingLimitBreakBars is { } limitBreak && limitBreak > 0) world.Party.LimitBreak.Set(Bounded(limitBreak, 0, 3));
        if (world.Party.Player is not { } player || ledger.MaxHp(player) is not { } maxHp) return;
        if (StartingHpPercent < 100) ledger.SetHp(player, Math.Max(1u, Percent(maxHp, Bounded(StartingHpPercent, 1, 100))));
        if (StartingMpPercent < 100) ledger.SetMp(player, Percent(ledger.Tuning.MaxMp, Bounded(StartingMpPercent, 0, 100)));
        if (StartingJobResourcesPercent is { } resources)
            world.Events.Add(0f, () => Natives.UserActions.SetPracticeJobResources(Bounded(resources, 0f, 100f)));
        if (!player.Role.IsTank()) return;
        if (RampartCooldownSeconds > 0)
        {
            var cooldown = Bounded(RampartCooldownSeconds, 0, 90);
            ledger.StartRecast(player, DutyActions.Rampart, cooldown);
            // Apply to the HUD on the first frame, after the normal scenario-start recast reset.
            world.Events.Add(0f, () => Natives.UserActions.SetRecast(DutyActions.Rampart, cooldown));
        }
        var duration = Bounded(RampartRemainingSeconds, 0, 20);
        if (duration > 0) player.AddStatus(1191, duration);
    }

    private static float Bounded(float value, float minimum, float maximum)
        => float.IsFinite(value) ? Math.Clamp(value, minimum, maximum) : minimum;

    private static uint Percent(uint maximum, float percent) => (uint)Math.Round(maximum * (double)percent / 100d);
}
