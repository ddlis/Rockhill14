using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Rockhill;
using Content.Shared.Standing;

namespace Content.Client.Rockhill;

/// <summary>Preserves server-selected injury and crawl rates during a local movement modifier refresh.</summary>
public sealed partial class RockhillMovementPredictionSystem : EntitySystem
{
    [Dependency] private StandingStateSystem _standing = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<RockhillVitalityComponent, RefreshMovementSpeedModifiersEvent>(OnRefresh);
    }

    private void OnRefresh(EntityUid uid, RockhillVitalityComponent body, RefreshMovementSpeedModifiersEvent args)
    {
        if (body.CrawlPredictionSpeed > 0f && _standing.IsDown(uid) &&
            TryComp<MovementSpeedModifierComponent>(uid, out var movement) &&
            movement.BaseWalkSpeed > 0f && movement.BaseSprintSpeed > 0f)
        {
            args.ModifySpeed(body.CrawlPredictionSpeed / movement.BaseWalkSpeed,
                body.CrawlPredictionSpeed / movement.BaseSprintSpeed);
            return;
        }

        args.ModifySpeed(body.InjuryWalkPrediction, body.InjurySprintPrediction);
    }
}
