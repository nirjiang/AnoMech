using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using AnoMech.Core.Game.Party;

namespace AnoMech.Scenarios.Umad.P4KefkaSays;

// Exdeath cast 2's Real/Fake override. Unlike the other casts it can also mirror
// cast 1's resolution (OppositeTo1 => Wave2True = !Wave1True).
public enum ExdeathCast2Mode { Auto, Real, Fake, OppositeTo1 }

// One seat's debuffs from Grand Cross 1, then 2. Each group of four holds every first and every
// second once, and Cursed Shriek / Acceleration Bomb never follows itself.
public enum GrandCrossDebuffs
{
    ShriekThenLightning, ShriekThenWater,
    BombThenLightning, BombThenWater,
    LightningThenShriek, LightningThenBomb,
    WaterThenShriek, WaterThenBomb,
}

// One seat's debuffs from Grand Cross 3.
public enum FloodDebuffs { BeyondDeathWhite, BeyondDeathBlack, AllaganFieldWhite, AllaganFieldBlack }

public static class P4DebuffExtensions
{
    // Slots within a group: 0 Cursed Shriek + bomb, 1 bomb, 2 Forked Lightning, 3 Compressed Water.
    public static int FirstSlot(this GrandCrossDebuffs value) => (int)value / 2;
    public static int SecondSlot(this GrandCrossDebuffs value) => (int)value % 2 + ((int)value < 4 ? 2 : 0);
    public static bool IsBeyondDeath(this FloodDebuffs value) => value is FloodDebuffs.BeyondDeathWhite or FloodDebuffs.BeyondDeathBlack;
    public static bool IsWhiteWound(this FloodDebuffs value) => value is FloodDebuffs.BeyondDeathWhite or FloodDebuffs.AllaganFieldWhite;
}

// User-controlled overrides for UmadP4KefkaSaysState's randomized fields. Bound by
// the scenario's settings UI; null/default values leave the field randomized at
// scenario start. The state ctor consumes this directly.
// See UmadP2ForsakenStateOverrides for the canonical shape.
public sealed class UmadP4KefkaSaysStateOverrides
{
    // Kefka's five Mystery casts, by cast order. null = random.
    public bool?[] BlizzardReal { get; } = new bool?[5];
    public bool?[] LightningReal { get; } = new bool?[5];
    public int?[] BlizzardOffset { get; } = new int?[5];       // 0 or 1
    public int?[] LightningOffset { get; } = new int?[5];      // 0 or 1
    public float?[] LightningOrientation { get; } = new float?[5]; // +1 or -1

    // Neo Exdeath's four Mystery casts (3x Grand Cross + Flood of Naught), by cast order.
    // null = random; true = Real (boss tells the truth), false = Fake (boss lies).
    public bool? ExdeathCast1Real { get; set; }
    public ExdeathCast2Mode ExdeathCast2 { get; set; }   // Auto/Real/Fake, or Opposite-to-1
    public bool? ExdeathCast3Real { get; set; }
    public bool? ExdeathCast4Real { get; set; }

    // Chaos's two casts, by cast order (InfernoFirst picks the element).
    // null = random; true = Real, false = Fake.
    public bool? ChaosCast1Real { get; set; }
    public bool? ChaosCast2Real { get; set; }
    public bool? InfernoFirst { get; set; }

    public bool? Wave1First { get; set; }                 // Grand Cross 1's elements are the short set
    [JsonIgnore] public Direction? NeoExdeathDirection { get; set; }
    public bool? Antilight0White { get; set; }            // the west Antilight, facing Neo Exdeath as north

    // --- Per player ---
    public PerRoleSetting<GrandCrossDebuffs> Debuffs { get; set; } = new();
    public PerRoleSetting<FloodDebuffs> FloodDebuffs { get; set; } = new();

    // No UI: tests pin these so the AI's coordinates are fixed. The per-player requests apply on top.
    public PartyRole[]? Wave1 { get; set; }               // supports in [0..3], dps in [4..7]
    public bool?[] Wave2Swaps { get; } = new bool?[4];    // swap the pair Wave2[2i], Wave2[2i+1]
    public PartyRole[]? Wave3 { get; set; }               // supports in [0..3], dps in [4..7]
    public bool[]? Wounds { get; set; }                   // by Wave3 index; true = White

    public SettingsConflicts Validate()
    {
        var conflicts = new SettingsConflicts();
        if (!PerRole.SeatsActive) return conflicts;
        foreach (var group in PerRole.All.GroupBy(r => r.IsDps()))
        {
            for (var slot = 0; slot < 4; slot++)
            {
                conflicts.AtMost(1, Seats(group, r => Debuffs[r]?.FirstSlot() == slot), $"{SlotNames[slot]} from Grand Cross 1");
                conflicts.AtMost(1, Seats(group, r => Debuffs[r]?.SecondSlot() == slot), $"{SlotNames[slot]} from Grand Cross 2");
            }
            conflicts.AtMost(2, Seats(group, r => FloodDebuffs[r]?.IsBeyondDeath() == true), "Beyond Death");
            conflicts.AtMost(2, Seats(group, r => FloodDebuffs[r]?.IsBeyondDeath() == false), "Allagan Field");
        }
        return conflicts;
    }

    private static readonly string[] SlotNames = ["Cursed Shriek", "Acceleration Bomb alone", "Forked Lightning", "Compressed Water"];

    private static List<PartyRole> Seats(IEnumerable<PartyRole> group, System.Func<PartyRole, bool> wants) => group.Where(wants).ToList();
}
