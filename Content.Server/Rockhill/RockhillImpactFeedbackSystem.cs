using System.Numerics;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Mobs.Systems;
using Content.Shared.Rockhill;
using Robust.Shared.Player;

namespace Content.Server.Rockhill;

public sealed class RockhillImpactFeedbackSystem : EntitySystem
{
    [Dependency] private ISharedPlayerManager _players = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private SharedTransformSystem _xform = default!;

    public override void Initialize()
    {
#pragma warning disable CS0618 // DamageChanged carries the applied delta, not just the attempted damage request.
        SubscribeLocalEvent<RockhillVitalityComponent, DamageChangedEvent>(OnPhysicalDamage);
#pragma warning restore CS0618
    }

#pragma warning disable CS0618
    private void OnPhysicalDamage(EntityUid uid, RockhillVitalityComponent comp, DamageChangedEvent args)
#pragma warning restore CS0618
    {
        if (!args.DamageIncreased || args.DamageDelta is not { } delta || _mobState.IsDead(uid) ||
            !_players.TryGetSessionByEntity(uid, out var owner))
            return;

        var trauma = Positive(delta, "Blunt") + Positive(delta, "Slash") + Positive(delta, "Piercing");
        var burn = Positive(delta, "Heat") + Positive(delta, "Shock") + Positive(delta, "Cold") + Positive(delta, "Caustic");
        var constitution = TryComp<RockhillCharacterStatsComponent>(uid, out var stats) ? stats.EffectiveConstitution : 10;
        var (flash, shake) = Classify(trauma, burn, constitution);
        if (flash == 0)
            return;

        var direction = Vector2.UnitY;
        if (shake > 0 && TryComp<TransformComponent>(args.Origin, out var source) &&
            TryComp<TransformComponent>(uid, out var target) && source.MapID == target.MapID)
        {
            var offset = _xform.GetWorldPosition(target) - _xform.GetWorldPosition(source);
            if (offset.LengthSquared() > 0.0001f)
                direction = Vector2.Normalize(offset);
        }

        RaiseNetworkEvent(new RockhillImpactFeedbackEvent(GetNetEntity(uid), flash, shake, direction), owner);
    }

    internal void ShowArterialTrauma(EntityUid uid)
    {
        if (!_mobState.IsDead(uid) && _players.TryGetSessionByEntity(uid, out var owner))
            RaiseNetworkEvent(new RockhillImpactFeedbackEvent(GetNetEntity(uid), 0, 2, Vector2.UnitY), owner);
    }

    internal static (byte Flash, byte Shake) Classify(float trauma, float burn, int constitution)
    {
        // Redmoon handles brute and burn separately. Mixed hits use the greater flash, not a summed super-flash.
        var hit = MathF.Max(trauma, burn);
        var flash = hit switch { >= 20f => (byte) 3, >= 10f => (byte) 2, > 0f => (byte) 1, _ => (byte) 0 };
        var shake = trauma > Math.Max(1, constitution) * (10f / 3f) ? (byte) 2 : trauma > 10f ? (byte) 1 : (byte) 0;
        return (flash, shake);
    }

    private static float Positive(DamageSpecifier delta, string kind) =>
        delta.DamageDict.TryGetValue(kind, out FixedPoint2 amount) ? MathF.Max(0f, amount.Float()) : 0f;
}
