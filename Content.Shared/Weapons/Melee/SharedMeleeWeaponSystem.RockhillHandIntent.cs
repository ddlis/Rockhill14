using Content.Shared.Rockhill;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.Map;

namespace Content.Shared.Weapons.Melee;

public abstract partial class SharedMeleeWeaponSystem
{
    [Dependency] private RockhillHandIntentSystem _rockhillHandIntents = default!;

    protected bool HasRockhillActiveGrip(EntityUid actor) =>
        _rockhillHandIntents.TryGetActiveGripAction(actor, out _, out _);

    private bool UsesRockhillBareHandModes(EntityUid actor, EntityUid weapon) =>
        weapon == actor && HasComp<RockhillHandIntentStateComponent>(actor) &&
        _hands.GetActiveHand(actor) != null && _hands.GetActiveItem(actor) == null;

    protected bool SuppressRockhillBareSecondary(EntityUid actor, EntityUid weapon) =>
        UsesRockhillBareHandModes(actor, weapon);

    protected bool SuppressRockhillBareFallbackLight(EntityUid actor, EntityUid weapon) =>
        UsesRockhillBareHandModes(actor, weapon) &&
        _rockhillHandIntents.Selected(actor) != RockhillHandIntent.Punch;

    private void InitializeRockhillHandIntents()
    {
        SubscribeLocalEvent<RockhillHandIntentStateComponent, RockhillBarePunchActionEvent>(OnRockhillBarePunch);
    }

    /// <summary>Visual only; the server calls this after validating a bare shove.</summary>
    public void PlayRockhillShoveAnimation(EntityUid user, MapCoordinates target)
    {
        if (_netMan.IsServer)
            DoLungeAnimation(user, user, Angle.Zero, target, 1.5f, "WeaponArcDisarm", predicted: false);
    }

    private void OnRockhillBarePunch(EntityUid user, RockhillHandIntentStateComponent state, RockhillBarePunchActionEvent action)
    {
        if (!_netMan.IsServer || state.Selected != RockhillHandIntent.Punch || action.Intent != state.Selected ||
            !TryGetWeapon(user, out var weapon, out var melee) ||
            !TryComp<TransformComponent>(action.Target, out var target) ||
            !InRange(user, action.Target, melee.Range, null))
            return;

        AttemptAttack(user, weapon, melee,
            new LightAttackEvent(GetNetEntity(action.Target), GetNetEntity(weapon), GetNetCoordinates(target.Coordinates)),
            null, rockhillBareIntent: true);
    }
}
