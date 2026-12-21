using Content.Shared.Interaction.Events;
using Content.Shared.Movement.Events;

namespace Content.Shared.Rockhill;

/// <summary>Predict only movement/attack eligibility. Resource billing happens on the server.</summary>
public sealed class RockhillExertionSystem : EntitySystem
{
    public override void Initialize()
    {
        SubscribeLocalEvent<RockhillCharacterStatsComponent, UpdateCanMoveEvent>((_, stats, ev) =>
        {
            if (stats.ExhaustionMovementLocked)
                ev.Cancel();
        });
        SubscribeLocalEvent<RockhillCharacterStatsComponent, AttackAttemptEvent>((_, stats, ev) =>
        {
            if (stats.Stamina == 0 || stats.ExhaustionMovementLocked)
                ev.Cancel();
        });
    }
}

[ByRefEvent]
public readonly record struct RockhillShoveSpentEvent(bool Missed);
