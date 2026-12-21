using Content.Shared.Hands.Components;
using Content.Shared.Inventory.VirtualItem;
using Content.Shared.Rockhill;
using Content.Shared.Wieldable;

namespace Content.Server.Rockhill;

public sealed partial class RockhillVitalitySystem
{
    private bool IsArmDisabled(EntityUid uid, RockhillVitalityComponent anatomy, RockhillHitZone arm, TimeSpan now)
    {
        var constitution = CompOrNull<RockhillCharacterStatsComponent>(uid)?.EffectiveConstitution ?? 10;
        var capacity = 100f * MathF.Max(0.1f, constitution / 10f);
        return TotalPhysical(anatomy, arm) >= capacity ||
            IsBoneDisabled(anatomy, arm, now) || IsArteriallyImpaired(anatomy, arm, now);
    }

    private void RefreshArmFunction(EntityUid uid, RockhillVitalityComponent anatomy, TimeSpan now)
    {
        var left = IsArmDisabled(uid, anatomy, RockhillHitZone.LeftArm, now);
        var right = IsArmDisabled(uid, anatomy, RockhillHitZone.RightArm, now);
        if (left == anatomy.LeftHandDisabled && right == anatomy.RightHandDisabled)
            return;

        var dropLeft = left && !anatomy.LeftHandDisabled;
        var dropRight = right && !anatomy.RightHandDisabled;
        anatomy.LeftHandDisabled = left;
        anatomy.RightHandDisabled = right;
        Dirty(uid, anatomy);

        if (!dropLeft && !dropRight)
            return;

        // A hand remains installed, including whatever normal drop rules refuse to release.
        foreach (var handId in _painHands.EnumerateHands(uid))
        {
            if (!_painHands.TryGetHand(uid, handId, out var hand) ||
                !(hand.Value.Location == HandLocation.Left && dropLeft ||
                  hand.Value.Location == HandLocation.Right && dropRight) ||
                _painHands.GetHeldItem(uid, handId) is not {} held)
                continue;

            var wieldingItem = CompOrNull<VirtualItemComponent>(held)?.BlockingEntity ?? held;
            EntityManager.System<SharedWieldableSystem>().TryUnwield(wieldingItem, uid, force: true);
            _painHands.TryDrop(uid, handId);
        }

        // Continue with the other functional hand without silently moving the item.
        if (!_painHands.IsRockhillHandUsable(uid, _painHands.GetActiveHand(uid)))
        {
            foreach (var handId in _painHands.EnumerateHands(uid))
            {
                if (_painHands.IsRockhillHandUsable(uid, handId) && _painHands.TrySetActiveHand(uid, handId))
                    break;
            }
        }
    }
}
