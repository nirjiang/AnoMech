namespace AnoMech.Scenarios.Fru.P5ParadiseRegained;

// User-forced rolls for FruP5ParadiseRegainedState; null leaves a field randomized.
public sealed class FruP5ParadiseRegainedStateOverrides
{
    public int? Rotation { get; set; }
    public bool? EastSecond { get; set; }
    public bool? DarkFirst { get; set; }
    // Not a roll: seconds Polarizing Strikes starts sooner after the towers than the scenario's own clock.
    public float PolarizingEarlier { get; set; }
}
