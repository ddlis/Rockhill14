using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Systems;
using Content.Shared.Nutrition.Components;
using Content.Shared.Nutrition.EntitySystems;
using Content.Shared.Nutrition.Prototypes;
using Robust.Shared.Prototypes;
using Content.Shared.Rockhill;

namespace Content.Server.Rockhill;

[RegisterComponent]
public sealed partial class RockhillNutritionTickComponent : Component
{
    public float Elapsed;
}

public sealed class RockhillNutritionSystem : EntitySystem
{
    [Dependency] private readonly SatiationSystem _satiation = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly MovementSpeedModifierSystem _movement = default!;
    [Dependency] private readonly RockhillSprintSystem _sprint = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<RockhillNutritionTickComponent, SatiationUpdateEvent>(OnSatiation);
        SubscribeLocalEvent<RockhillNutritionTickComponent, RefreshMovementSpeedModifiersEvent>(OnRefreshMovement);
    }

    // Called only by Rockhill's existing species-aware human initialization.
    internal void InitializeHuman(EntityUid uid)
    {
        if (!TryComp<SatiationComponent>(uid, out var component))
            return;

        // Remove the legacy multiplier, but keep SS14's ingestion and reagent amounts.
        RemComp<SatiationSpeedModifierComponent>(uid);
        EnsureComp<RockhillNutritionTickComponent>(uid);
        Replace((uid, component), SatiationSystem.Hunger, "RockhillHumanHunger");
        Replace((uid, component), SatiationSystem.Thirst, "RockhillHumanThirst");
        RefreshNutrition(uid, component);
    }

    private void Replace(Entity<SatiationComponent?> entity,
        ProtoId<SatiationTypePrototype> type, ProtoId<SatiationPrototype> prototype)
    {
        // If an entity has deliberately removed this need, don't recreate it.
        if (entity.Comp == null || !entity.Comp.Has(type))
            return;

        _satiation.RemoveSatiationType(entity, type);
        _satiation.AddSatiation(entity, type, prototype);
    }

    public override void Update(float frameTime)
    {
        var query = EntityQueryEnumerator<RockhillNutritionTickComponent, RockhillCharacterStatsComponent, SatiationComponent>();
        while (query.MoveNext(out var uid, out var tick, out var stats, out var component))
        {
            if (_mobState.IsDead(uid))
            {
                tick.Elapsed = 0f;
                continue;
            }

            tick.Elapsed += frameTime;
            if (tick.Elapsed < RockhillNutritionTuning.TickSeconds)
                continue;

            var steps = (int) (tick.Elapsed / RockhillNutritionTuning.TickSeconds);
            tick.Elapsed -= steps * RockhillNutritionTuning.TickSeconds;
            AdvanceNeeds((uid, component), stats, steps);
        }
    }

    internal void AdvanceNeeds(Entity<SatiationComponent> entity, RockhillCharacterStatsComponent stats, int steps = 1)
    {
        var hungerLoss = RockhillNutritionTuning.Depletion(RockhillNutritionTuning.HungerMaximum, stats.EffectiveStrength);
        var thirstLoss = RockhillNutritionTuning.Depletion(RockhillNutritionTuning.ThirstMaximum, stats.EffectiveConstitution);
        if (_satiation.GetValueOrNull(entity, SatiationSystem.Hunger) is > 0f)
            _satiation.ModifyValue(entity, SatiationSystem.Hunger, -hungerLoss * steps);
        if (_satiation.GetValueOrNull(entity, SatiationSystem.Thirst) is > 0f)
            _satiation.ModifyValue(entity, SatiationSystem.Thirst, -thirstLoss * steps);
    }

    private void OnSatiation(EntityUid uid, RockhillNutritionTickComponent tick, ref SatiationUpdateEvent ev)
    {
        if (TryComp<SatiationComponent>(uid, out var component))
            RefreshNutrition(uid, component);
    }

    private void RefreshNutrition(EntityUid uid, SatiationComponent component)
    {
        if (!TryComp<RockhillCharacterStatsComponent>(uid, out var stats))
            return;

        var hunger = _satiation.GetValueOrNull((uid, component), SatiationSystem.Hunger);
        var thirst = _satiation.GetValueOrNull((uid, component), SatiationSystem.Thirst);
        var hungerTier = RockhillNutritionTuning.HungerTier(hunger ?? RockhillNutritionTuning.HungerMaximum);
        var thirstTier = RockhillNutritionTuning.ThirstTier(thirst ?? RockhillNutritionTuning.ThirstMaximum);
        var noFood = hunger is <= 0f;
        var noWater = thirst is <= 0f;
        if (stats.HungerTier == hungerTier && stats.ThirstTier == thirstTier && stats.NoFood == noFood && stats.NoWater == noWater)
            return;

        stats.HungerTier = hungerTier;
        stats.ThirstTier = thirstTier;
        stats.NoFood = noFood;
        stats.NoWater = noWater;
        Dirty(uid, stats);
        _sprint.RefreshNutritionCapacity(uid);
        _movement.RefreshMovementSpeedModifiers(uid);
    }

    private void OnRefreshMovement(EntityUid uid, RockhillNutritionTickComponent tick,
        ref RefreshMovementSpeedModifiersEvent ev)
    {
        if (!TryComp<RockhillCharacterStatsComponent>(uid, out var stats) || stats.EffectiveSpeed == stats.Speed)
            return;

        var walk = RockhillNutritionTuning.MovementMultiplier(stats.Speed, stats.EffectiveSpeed, false);
        var sprint = TryComp<RockhillSprintComponent>(uid, out var pool) && pool.Active
            ? RockhillNutritionTuning.MovementMultiplier(stats.Speed, stats.EffectiveSpeed, true)
            : walk;
        ev.ModifySpeed(walk, sprint);
    }
}
