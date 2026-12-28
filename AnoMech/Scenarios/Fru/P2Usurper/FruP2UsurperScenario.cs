using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Fru.P1Fatebreaker;
using AnoMech.Scenarios.Fru.P2DiamondDust;
using AnoMech.Scenarios.Fru.P2LightRampant;
using Dalamud.Bindings.ImGui;
using static AnoMech.Scenarios.Fru.FruConstants;
using static AnoMech.Scenarios.Fru.P2Usurper.FruP2UsurperState;
using Actions = AnoMech.Scenarios.Fru.FruActions;

namespace AnoMech.Scenarios.Fru.P2Usurper;

// P2 as one fight on one Usurper, with HP and resources carried through: Quadruple Slap, the Diamond
// Dust JP scenario itself, Hallowed Ray, Mirror, Mirror with Banish III, the Light Rampant JP scenario
// itself, Absolute Zero and the crystal intermission, each at its point of the replay's timeline. It
// ends as the Ice Veil falls, before P3, and the numbers are uncalibrated.
public sealed class FruP2UsurperScenario : IDutyScenario
{
    private const float HallowedRayFiresAt = 83.45f;
    // Retail puts the mirrors on the rim in one step, and shows them as map effects there.
    private const float MirrorsMoveAt = 94.61f;
    private const float ScytheKickAt = 100.74f;
    private const float RedMirrorsKickAt = 106.74f;
    private const float WhiteMirrorHiddenAt = 108.87f;
    private const float WhiteMirrorGoneAt = 111.6f;
    private const float RedMirrorsHiddenAt = 118.88f;
    private const float RedMirrorsGoneAt = 120.7f;
    private const float AbsoluteZeroCheckedAt = 190f;
    // The replays include a successful check at 19.55% and the enrage at 21.04%.
    private const float AbsoluteZeroHpFraction = 0.2f;

    // The 3.3s bars of Sinbound Blizzard and Hiemal Storm snapshot this long after they start.
    private const float TelegraphSeconds = 3f;
    private const float IcecrusherLandsAfter = 1.98f;
    private const float RayPuddleDelay = 0.7f;
    // The replay's DirectorEObjMod hides each puddle about 8.7s after it appears.
    private const float RayPuddleLifetime = 8.7f;
    // UNVERIFIED: the numeric damage and tick rate of standing in the puddle.
    private const float RayPuddleTickSeconds = 3f;
    // UNVERIFIED: where Gaia stands.
    private static readonly Vector3 GaiaSpot = new(0, 0, 12);

    // The replays' max HP at spawn, over an UNVERIFIED divisor that brings them to this prototype's
    // units: chosen for what the prototype kits put out, not measured. The Usurper's own replay HP
    // is 66 times her HP here.
    private const uint PrototypeHpDivisor = 135;
    internal const uint LightCrystalHp = 1_628_795 / PrototypeHpDivisor;
    internal const uint DarkCrystalHp = 625_156 / PrototypeHpDivisor;
    internal const uint IceVeilHp = 2_513_805 / PrototypeHpDivisor;

    // UNVERIFIED, every value. The HP leaves the JP strat's bots near 10% at Absolute Zero.
    internal static readonly DutyTuning Tuning = new()
    {
        BossMaxHp = 380_000,
        HitOverrides = new Dictionary<uint, uint>
        {
            [ActionId.HiemalRay] = 4_000,
        },
    };

    public string Name => "Usurper of Frost (JP; experimental)";
    public IPhase Phase => FruZone.P2;
    public IReadOnlyList<IScenarioAi> AiStrats => [new FruP2UsurperJpAi()];
    internal FruPracticeResources Resources { get; } = new();
    public object SettingsOverrides => Resources;

    private SimWorld world = null!;
    private FruP2UsurperState state = null!;
    private int? selectedAi;
    private FruP2DiamondDustJpScenario? diamondDust;
    private FruP2LightRampantJpScenario? lightRampant;
    private IScenario? active;
    private float activeStartedAt;
    private DutyCombat? combat;
    private FruP1Enmity? targeting;
    private SimEnemy? usurper, white, gaia;
    private readonly List<SimEnemy?> reds = [];
    private readonly List<SimEnemy?> darks = [];
    private int rayPuddleIndex;
    private bool veilSealed;
    private bool iceAgeResolved;
    private float intermissionStartAt;

    public bool VictoryReached => !iceAgeResolved && state is { IceVeil.Dead: true };

    public void DrawSettings()
    {
        ImGui.TextWrapped("Experimental P2 stage, from Quadruple Slap through the crystal intermission after Absolute Zero.");
        Resources.DrawSettings();
    }

    public void Run(SimWorld worldParam, int? selectedAiParam)
    {
        world = worldParam;
        OnRunEnded();
        var ledger = new DutyCombat(world, Tuning);
        Resources.Apply(world, ledger);
        Start(ledger, selectedAiParam);
    }

    internal void RunCrystalPractice(SimWorld worldParam, int? selectedAiParam, FruPracticeResources resources)
    {
        world = worldParam;
        OnRunEnded();
        var ledger = new DutyCombat(world, Tuning);
        resources.Apply(world, ledger);
        Start(ledger, selectedAiParam, crystalPractice: true);
    }

    // On the ledger an earlier stage of the same fight hands on, already continued with this Tuning.
    internal void RunOn(DutyCombat carried, SimWorld worldParam, int? selectedAiParam)
    {
        world = worldParam;
        OnRunEnded();
        Start(carried, selectedAiParam);
    }

    private void Start(DutyCombat ledger, int? selectedAiParam, bool crystalPractice = false)
    {
        state = new FruP2UsurperState(world.Rng);
        selectedAi = selectedAiParam;
        diamondDust = new FruP2DiamondDustJpScenario();
        lightRampant = new FruP2LightRampantJpScenario();
        active = null;
        usurper = white = gaia = null;
        reds.Clear();
        darks.Clear();
        rayPuddleIndex = 0;
        veilSealed = false;
        iceAgeResolved = false;
        combat = ledger;
        world.Combat = combat;
        targeting = new FruP1Enmity(world, ledger);
        state.Targeting = targeting;
        ledger.SeatActed += OnSeatActed;
        if (crystalPractice)
        {
            StartIntermission(CrystalsAppearAt);
            return;
        }
        if (selectedAi is { } idx && idx < AiStrats.Count)
            ((IScenarioAi<FruP2UsurperState>)AiStrats[idx]).Run(state, world);

        world.Events.Add(0f, SpawnUsurper);
        world.Events.Add(QuadrupleSlapFirstAt, () => Slap(Actions.QuadrupleSlapFirst));
        world.Events.Add(QuadrupleSlapSecondAt, () => Slap(Actions.QuadrupleSlapSecond));
        world.Events.Add(DiamondDustAt, StartDiamondDust);
        world.Events.Add(HallowedRayAt, MarkHallowedRay);
        world.Events.Add(HallowedRayFiresAt, HallowedRay);
        world.Events.Add(MirrorMirrorAt, () => usurper?.Cast(ActionId.MirrorMirror, animationLock: 2.1f));
        world.Events.Add(MirrorsShowAt, SpawnMirrors);
        world.Events.Add(MirrorsMoveAt, SendMirrorsOut);
        world.Events.Add(ScytheKickAt, () => usurper?.Cast(Actions.ScytheKick));
        world.Events.Add(RedMirrorsKickAt, () => ShowRedMirrors(MapEffect.RedMirrorKick));
        world.Events.Add(MirrorKicksAt, KickFromMirrors);
        world.Events.Add(FirstConesAt, () => { Cones(usurper); Cones(white); });
        world.Events.Add(WhiteMirrorHiddenAt, () => world.Map.AddEffect(MapEffect.MirrorHide, MirrorSlot(state.WhiteOctant)));
        world.Events.Add(WhiteMirrorGoneAt, () => white?.Despawn());
        world.Events.Add(RedMirrorsHiddenAt, () => ShowRedMirrors(MapEffect.MirrorHide));
        world.Events.Add(RedConesAt, () => reds.ForEach(Cones));
        world.Events.Add(BanishAt, () => usurper?.Cast(state.BanishPairs ? ActionId.BanishPairsCast : ActionId.BanishSpreadCast, animationLock: 3.1f));
        world.Events.Add(BanishAt, () => usurper?.VoiceLine(VoiceLineId.Banish));
        world.Events.Add(BanishLandsAt, Banish);
        world.Events.Add(RedMirrorsGoneAt, () => reds.ForEach(red => red?.Despawn()));
        world.Events.Add(LightRampantAt, StartLightRampant);
        world.Events.Add(AbsoluteZeroAt, () => usurper?.Cast(Actions.AbsoluteZero));
        world.Events.Add(AbsoluteZeroCheckedAt, CheckAbsoluteZero);
    }

    private void SpawnUsurper()
    {
        usurper = world.SpawnEnemy(new EnemySpawnConfig(
            BNpcBaseId: BNpcBaseId.UsurperP2,
            NameId: BNpcNameId.Usurper,
            Level: Level,
            Targetable: true,
            EnemyList: EnemyListMode.Manual,
            Placement: new Placement(Vector3.Zero, 0f),
            InitialModeAttributeFlags: 0xF0,
            LayoutId: LayoutId.UsurperP2));
        // The Usurper's damage check leads to the intermission even at the damage floor.
        if (usurper is not null)
        {
            usurper.SetVisibleInEnemyList(true);
            combat?.BindBoss(usurper, hpFloor: 1);
            targeting?.BindBoss(usurper);
        }
        else world.Fail("The Usurper did not spawn");
    }

    // On whoever holds the Usurper as the bar starts: the MT, or whoever a Provoke or a death gave her to.
    private void Slap(EnemyAction slap)
    {
        if (targeting?.CurrentTarget() is not { } tank) return;
        if (slap == Actions.QuadrupleSlapFirst) state.FirstSlapTarget = tank;
        usurper?.Cast(slap, tank);
    }

    private void OnSeatActed(SimCharacter player, PlayerAction acted) => targeting?.OnSeatActed(player, acted);

    private void StartDiamondDust()
    {
        if (diamondDust is null) return;
        diamondDust.ExistingUsurper = usurper;
        Start(diamondDust);
    }

    private void StartLightRampant()
    {
        if (lightRampant is null) return;
        lightRampant.ExistingUsurper = usurper;
        Start(lightRampant);
    }

    private void Start(IScenario mechanic)
    {
        activeStartedAt = world.Events.Elapsed;
        active = mechanic;
        mechanic.Run(world, selectedAi is null ? null : 0);
    }

    // UNVERIFIED: retail sends this marker from the Usurper, aimed at the target.
    private void MarkHallowedRay()
    {
        if (world.Party.Get(state.RayTarget) is { } target && target.IsAlive()) usurper?.MarkWithLockonVfx(LockonId.HallowedRay, target);
        usurper?.Cast(Actions.HallowedRayCast);
    }

    private void HallowedRay()
    {
        if (world.Party.Get(state.RayTarget) is { } target && target.IsAlive()) usurper?.Cast(Actions.HallowedRay, target);
    }

    private void SpawnMirrors()
    {
        white = SpawnMirror();
        reds.Add(SpawnMirror());
        reds.Add(SpawnMirror());
    }

    private SimEnemy? SpawnMirror() => world.SpawnEnemy(new EnemySpawnConfig(
        BNpcBaseId: BNpcBaseId.FrozenMirrorReflection,
        NameId: BNpcNameId.FrozenMirrorReflection,
        Level: Level,
        EnemyList: EnemyListMode.Never,
        Placement: new Placement(Vector3.Zero, 0f),
        ModelCharaId: ModelCharaId.FrozenMirrorReflection,
        LayoutId: LayoutId.FrozenMirrorReflection));

    // The tank holds the Usurper opposite the white mirror.
    private void SendMirrorsOut()
    {
        white?.SetPosition(new Placement(state.WhitePosition, 0f).Face(Vector3.Zero));
        reds[0]?.SetPosition(new Placement(state.MeleeRedPosition, 0f).Face(Vector3.Zero));
        reds[1]?.SetPosition(new Placement(state.RangedRedPosition, 0f).Face(Vector3.Zero));
        world.Map.AddEffect(MapEffect.WhiteMirrorShow, MirrorSlot(state.WhiteOctant));
        ShowRedMirrors(MapEffect.RedMirrorShow);
        usurper?.MoveTo(state.ScytheKickPosition);
    }

    private void ShowRedMirrors(uint packetFlags)
    {
        world.Map.AddEffect(packetFlags, MirrorSlot(state.MeleeRedOctant));
        world.Map.AddEffect(packetFlags, MirrorSlot(state.RangedRedOctant));
    }

    private static byte MirrorSlot(int octant) => (byte)(MapEffect.FirstMirror + octant);

    private void KickFromMirrors()
    {
        white?.Cast(Actions.ReflectedScytheKick);
        foreach (var red in reds) red?.Cast(Actions.ReflectedScytheKickCast);
    }

    // On the four nearest whoever it comes from.
    private void Cones(SimEnemy? from)
    {
        if (from is null) return;
        foreach (var bait in world.Party.ActiveMembers().OrderBy(m => Vector3.DistanceSquared(m.Position, from.Position)).Take(ConeBaits).ToList())
            usurper?.CastFromHelper(Actions.HouseOfLightDiamondDust, at: new Placement(from.Position, 0f).Face(bait.Position));
    }

    // Pairs go on the DPS; spreads on everyone.
    private void Banish()
    {
        var targets = (state.BanishPairs
            ? world.Party.ActiveMembers().Where(m => m is ISimPartyMember p && p.Role.IsDps())
            : world.Party.ActiveMembers()).ToList();
        foreach (var target in targets)
            usurper?.CastFromHelper(state.BanishPairs ? Actions.BanishPairs : Actions.BanishSpread, target);
    }

    private void CheckAbsoluteZero()
    {
        if (combat is not { } running) return;
        if (running.BossHp <= running.Tuning.BossMaxHp * AbsoluteZeroHpFraction)
        {
            StartIntermission();
            return;
        }
        usurper?.CastFromHelper(Actions.AbsoluteZeroEnrage);
        world.Events.Add(1f, () =>
        {
            if (world.Party.IsAlive) world.Fail($"Absolute Zero went off with the Usurper above {AbsoluteZeroHpFraction:P0} HP");
        });
    }

    // Only past Absolute Zero's check, on the same clock.
    private void StartIntermission(float from = AbsoluteZeroCheckedAt)
    {
        intermissionStartAt = from;
        if (from == AbsoluteZeroCheckedAt)
        {
            usurper?.CastFromHelper(Actions.AbsoluteZeroHit);
            At(SwellingFrostAt, SwellingFrost);
        }
        // UNVERIFIED: her model's parts and her entrance. She stays unseen; only her Icecrusher shows.
        gaia = world.SpawnEnemy(new EnemySpawnConfig(
            BNpcBaseId: BNpcBaseId.GaiaP2,
            NameId: BNpcNameId.GaiaP2,
            Level: Level,
            EnemyList: EnemyListMode.Never,
            Visibility: SpawnVisibility.HiddenUntilShown,
            Placement: new Placement(GaiaSpot, MathF.PI),
            IsHostile: false));
        At(CrystalsAppearAt, SpawnCrystals);
        At(CrystalsOpenAt, OpenCrystals);
        if (selectedAi is not null) new FruP2UsurperJpAi().RunCrystals(state, world, from);
        At(EndlessIceAgeAt, () => state.IceVeil?.Cast(Actions.EndlessIceAge));
        for (var round = 0; round < BlizzardRounds; round++)
            At(FirstBlizzardAt + round * BlizzardInterval, SinboundBlizzards);
        for (var time = FirstStormAt; time < EndlessIceAgeAt + EndlessIceAgeSeconds; time += StormInterval)
            At(time, HiemalStorms);
        for (var time = FirstRayAt; time < EndlessIceAgeAt + EndlessIceAgeSeconds; time += RayInterval)
            At(time, HiemalRays);
        for (var time = FirstRayAt + RayPuddleDelay + RayPuddleTickSeconds; time < EndlessIceAgeAt + EndlessIceAgeSeconds; time += RayPuddleTickSeconds)
            At(time, TickRayPuddles);
        At(IcecrusherAt, Icecrusher);
        At(EndlessIceAgeAt + EndlessIceAgeSeconds + 1f, FailIfEndlessIceAgeSpared);
    }

    private void At(float time, Action action, [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
        => world.Events.Add(time - intermissionStartAt, action, file, line);

    // UNVERIFIED: when the Usurper leaves the field for the Ice Veil.
    private void SwellingFrost()
    {
        usurper?.CastFromHelper(Actions.SwellingFrost);
        usurper?.SetTargetable(false);
        usurper?.SetVisibleInEnemyList(false);
        usurper?.PlayActionTimeline(TimelineId.UsurperHide);
    }

    // The Crystals of Light clockwise from north, the Crystals of Darkness between them, and the Ice
    // Veil, which takes nothing while a Crystal of Light stands.
    private void SpawnCrystals()
    {
        if (combat is not { } running) return;
        for (var i = 0; i < LightCrystals; i++)
        {
            state.LightCrystalsOnField[i] = SpawnCrystal(BNpcBaseId.CrystalOfLight, BNpcNameId.CrystalOfLight, LightCrystalPosition(i));
            darks.Add(SpawnCrystal(BNpcBaseId.CrystalOfDarkness, BNpcNameId.CrystalOfDarkness, DarkCrystalPosition(i)));
        }
        state.IceVeil = SpawnCrystal(BNpcBaseId.IceVeil, BNpcNameId.IceVeil, Vector3.Zero);
        if (state.IceVeil is not { } veil || state.LightCrystalsOnField.Contains(null) || darks.Contains(null))
        {
            world.Fail("The intermission's crystals did not all spawn");
            return;
        }
        foreach (var light in state.LightCrystalsOnField)
            if (light is not null) running.AddTarget(light, LightCrystalHp);
        running.AddTarget(veil, IceVeilHp, invulnerable: true, showImmuneHits: true);
        foreach (var dark in darks)
            if (dark is not null) running.AddTarget(dark, DarkCrystalHp);
        veilSealed = true;
    }

    private SimEnemy? SpawnCrystal(uint baseId, uint nameId, Vector3 at) => world.SpawnEnemy(new EnemySpawnConfig(
        BNpcBaseId: baseId,
        NameId: nameId,
        Level: Level,
        Placement: new Placement(at, 0f)));

    private void OpenCrystals()
    {
        foreach (var crystal in state.LightCrystalsOnField.Concat(darks).Append(state.IceVeil)) crystal?.SetTargetable(true);
        state.IceVeil?.AddStatus(StatusId.Invincibility);
    }

    private void OpenTheVeilOnceNoLightCrystalStands(DutyCombat running)
    {
        if (!veilSealed || state.LightCrystalsOnField.Any(light => light is { Dead: false })) return;
        veilSealed = false;
        if (state.IceVeil is not { } veil) return;
        veil.RemoveStatus(StatusId.Invincibility);
        running.MakeVulnerable(veil);
    }

    private static bool Stands(SimEnemy crystal) => crystal is { Dead: false, IsActive: true };

    private void Telegraph(AoeQuery area)
    {
        var now = world.Events.Elapsed;
        state.Telegraphs.RemoveAll(shown => shown.Until <= now);
        state.Telegraphs.Add((area, now + TelegraphSeconds));
    }

    // Each Crystal of Darkness aims at whoever is nearest it as the bar starts.
    private void SinboundBlizzards()
    {
        foreach (var dark in darks)
        {
            if (dark is null || !Stands(dark) || world.Party.Find.Closest(dark.Position) is not { } bait) continue;
            var from = new Placement(dark.Position, 0f).Face(bait.Position);
            dark.Cast(ActionId.SinboundBlizzardCast);
            dark.CastFromHelper(Actions.SinboundBlizzard, at: from);
            Telegraph(new AoeQuery(ActionId.SinboundBlizzard, from, size: Actions.SinboundBlizzard.Area.Size));
        }
    }

    // UNVERIFIED who each Crystal of Light aims at: whoever is nearest it, where they stand as the
    // bar starts. One already on its bar as its crystal falls still lands.
    private void HiemalStorms()
    {
        foreach (var light in state.LightCrystalsOnField)
        {
            if (light is null || !Stands(light) || world.Party.Find.Closest(light.Position) is not { } bait) continue;
            var at = new Placement(bait.Position, 0f);
            light.Cast(ActionId.HiemalStorm);
            light.CastFromHelper(Actions.HiemalStorm, at.Position, at: at);
            Telegraph(new AoeQuery(ActionId.HiemalStormHit, at));
        }
    }

    private void HiemalRays()
    {
        foreach (var light in state.LightCrystalsOnField)
            if (light is not null && Stands(light) && world.Party.Find.Closest(light.Position) is { } target)
                light.CastFromHelper(Actions.HiemalRay, target);
    }

    private void DropRayPuddle(Placement at)
    {
        if (combat is not { Closed: false }) return;
        var area = new AoeQuery(ActionId.HiemalRay, at);
        state.Telegraphs.Add((area, world.Events.Elapsed + RayPuddleLifetime));
        var puddle = world.SpawnEventObject(new EventObjectSpawnConfig
        {
            EObjId = EObjId.HiemalRayPuddle,
            Placement = at,
            EventId = DirectorEventId,
            TargetableStatus = 5,
            Arg2 = ((uint)(0x50 + rayPuddleIndex++) << 16) | 3,
            Lifetime = RayPuddleLifetime + 0.5f,
        });
        if (puddle is not null) world.Events.Add(RayPuddleLifetime, () => puddle.DirectorEObjMod(7));
    }

    private void TickRayPuddles()
    {
        if (combat is not { } running) return;
        var now = world.Events.Elapsed;
        foreach (var member in world.Party.ActiveMembers().ToList())
        {
            if (!state.Telegraphs.Any(puddle => puddle.Area.ActionId == ActionId.HiemalRay
                && puddle.Until > now && puddle.Area.SignedDistance(member.Position) <= 0f)) continue;
            running.Commit(member, running.SnapshotHit(member, Actions.HiemalRay, Severity.Normal, DamageKind.Magic));
            running.DieIfAtZero(member, Actions.HiemalRay);
        }
    }

    // Half the Ice Veil's HP, which does nothing to one still invulnerable.
    private void Icecrusher()
    {
        if (state.IceVeil is not { Dead: false } veil) return;
        gaia?.Cast(ActionId.Icecrusher, veil);
        world.Events.Add(IcecrusherLandsAfter, () => combat?.DealDamage(veil, IceVeilHp / 2));
    }

    private void FailIfEndlessIceAgeSpared()
    {
        // Godmode spares everyone, and nothing else ends the run from here.
        if (iceAgeResolved && world.Party.IsAlive) world.Fail("Endless Ice Age went off with the Ice Veil standing");
    }

    public void Tick(float delta, float elapsed)
    {
        if (combat is not { Closed: false } running) return;
        active?.Tick(delta, world.Events.Elapsed - activeStartedAt);
        running.Tick(delta);
        OpenTheVeilOnceNoLightCrystalStands(running);
    }

    public void OnActionResolved(ActionResolved resolved)
    {
        if (combat is not { Closed: false }) return;
        if (resolved.Action == Actions.HiemalRay)
            world.Events.Add(RayPuddleDelay, () => DropRayPuddle(resolved.Origin));
        else if (resolved.Action == Actions.EndlessIceAge)
        {
            iceAgeResolved = true;
            state.IceVeil?.SetTargetable(false);
        }
        else active?.OnActionResolved(resolved);
    }

    public void OnStatusAdded(StatusAdded added)
    {
        if (combat is { Closed: false }) active?.OnStatusAdded(added);
    }

    public void OnStatusLost(StatusLost lost)
    {
        if (combat is { Closed: false }) active?.OnStatusLost(lost);
    }

    public void OnTetherEnded(TetherEnded ended)
    {
        if (combat is { Closed: false }) active?.OnTetherEnded(ended);
    }

    public void OnVictory()
    {
        ClearTheField();
        OnRunEnded();
    }

    private void ClearTheField(bool phaseChange = false)
    {
        foreach (var enemy in world.Children.OfType<SimEnemy>().ToList())
        {
            if (phaseChange) enemy.CancelForPhaseChange();
            else enemy.CancelCast(CastCancelReason.Cancelled);
        }
        foreach (var tether in world.Children.OfType<SimTether>().ToList()) tether.Despawn();
        foreach (var seam in world.Children.OfType<SimEventObject>().ToList()) seam.Despawn();
        foreach (var member in world.Party.AllMembers()) member.StopMoving();
        foreach (var dark in darks)
        {
            if (dark is not null && Stands(dark)) dark.FadeOut();
            // A fallen one's own fade went with the queue.
            else if (phaseChange) dark?.Despawn();
        }
        foreach (var light in state.LightCrystalsOnField) light?.Despawn();
        state.IceVeil?.FadeOut();
        gaia?.Despawn();
        usurper?.Despawn();
    }

    // For a fight that goes on past this stage: as the Ice Veil falls, the stage's own teardown and
    // every event still queued go, and the ledger is handed on open.
    internal DutyCombat? HandOver()
    {
        if (!VictoryReached || combat is not { } carried) return null;
        world.Events.ClearPending();
        ClearTheField(phaseChange: true);
        carried.SeatActed -= OnSeatActed;
        combat = null;
        return carried;
    }

    public void OnRunEnded()
    {
        if (combat is not null) combat.SeatActed -= OnSeatActed;
        combat?.Dispose();
        if (world is not null && ReferenceEquals(world.Combat, combat)) world.Combat = null;
    }
}
