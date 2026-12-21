using Content.Shared.Body;
using Content.Shared.Damage;
using Content.Shared.Item;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Content.Shared.Rockhill;
using Content.Shared.Stunnable;
using Robust.Shared.Containers;
using Robust.Shared.Random;

namespace Content.Server.Rockhill;

/// <summary>Persistent eye loss from native precise stab criticals and true eye organ removal.</summary>
public sealed partial class RockhillEyeLossSystem : EntitySystem
{
    [Dependency] private readonly BodySystem _body = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly OrganRelationSystem _organs = default!;
    [Dependency] private readonly MobStateSystem _mobs = default!;
    [Dependency] private readonly SharedStunSystem _stun = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly RockhillWoundAudioSystem _audio = default!;
    [Dependency] private readonly RockhillVitalitySystem _vitality = default!;
    [Dependency] private readonly IRobustRandom _random = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<RockhillVitalityComponent, OrganRemovedFromEvent>(OnOrganRemoved);
        SubscribeLocalEvent<RockhillVitalityComponent, OrganInsertedIntoEvent>(OnOrganInserted);
    }

    private void OnOrganRemoved(Entity<RockhillVitalityComponent> ent, ref OrganRemovedFromEvent args)
    {
        if (!IsEyeOrgan(args.Organ) || TerminatingOrDeleted(ent.Owner))
            return;
        var loss = EnsureComp<RockhillVisionLossComponent>(ent.Owner);
        loss.PairedOrganMissing = FindEyes(ent.Owner) == null;
        Dirty(ent.Owner, loss);
    }

    private void OnOrganInserted(Entity<RockhillVitalityComponent> ent, ref OrganInsertedIntoEvent args)
    {
        if (IsEyeOrgan(args.Organ) && TryComp<RockhillVisionLossComponent>(ent.Owner, out var loss))
        {
            // Upstream removes both wound traits when the paired eye organ is inserted.
            loss.PairedOrganMissing = false;
            loss.EyesLost = RockhillEyeLoss.None;
            Dirty(ent.Owner, loss);
        }
    }

    private bool IsEyeOrgan(EntityUid uid) =>
        TryComp<OrganComponent>(uid, out var organ) && organ.Category == "Eyes";

    private EntityUid? FindEyes(EntityUid uid)
    {
        foreach (var organ in _body.EnumerateOrgans<OrganComponent>(uid))
            if (organ.Comp1.Category == "Eyes")
                return organ.Owner;
        return null;
    }

    internal static bool RollCritical(float fraction, float actual, float roll, float multiplier) =>
        actual > 0f && roll * 100f < MathF.Round(fraction * 20f + actual / 3f, MidpointRounding.AwayFromZero) * multiplier;

    internal bool ApplyCommittedEyeInjury(EntityUid victim, EntityUid weapon, RockhillVitalityComponent anatomy,
        RockhillHitZone zone, DamageSpecifier dealt, float? roll = null, bool? pickEyeFirst = null)
    {
        var side = zone switch
        {
            RockhillHitZone.LeftEye => RockhillEyeLoss.Left,
            RockhillHitZone.RightEye => RockhillEyeLoss.Right,
            _ => RockhillEyeLoss.None,
        };

        if (side == RockhillEyeLoss.None || !_mobs.IsAlive(victim) || !HasComp<ItemComponent>(weapon) ||
            _vitality.ResolveZone(victim, zone) != zone || FindEyes(victim) is not { } pairedEye ||
            !dealt.DamageDict.TryGetValue("Piercing", out var damage) || damage <= 0)
            return false;

        var attack = TryComp<RockhillBoneStrikeComponent>(weapon, out var authored)
            ? authored.Class : RockhillBoneAttack.Stab; // Untagged stock piercing implements a stab.
        if (attack is not (RockhillBoneAttack.Stab or RockhillBoneAttack.Pick) ||
            _vitality.HasBoneCriticalGuard(victim, zone, attack))
            return false;

        var con = CompOrNull<RockhillCharacterStatsComponent>(victim)?.EffectiveConstitution ?? 10;
        var fraction = RockhillVolfBiteSystem.CommittedBodypartFraction(anatomy, zone, con);
        if (!RollCritical(fraction, damage.Float(), roll ?? _random.NextFloat(), anatomy.ScopedLocalizedCriticalMultiplier))
            return false;

        var earlierLoss = CompOrNull<RockhillVisionLossComponent>(victim)?.EyesLost ?? RockhillEyeLoss.None;
        var eyeEligible = (earlierLoss & side) == 0;
        // The native roll offers the artery and the sided wound and commits only the first applicable one.
        var arteryEligible = !anatomy.LocalArterialBleeding.ContainsKey(zone);
        if (arteryEligible && (!eyeEligible || !(pickEyeFirst ?? _random.Prob(0.5f))) &&
            _vitality.TryOpenPreciseEyeArtery(victim, anatomy, zone))
            return false;
        if (!eyeEligible)
            return false;

        var loss = EnsureComp<RockhillVisionLossComponent>(victim);
        loss.EyesLost |= side;
        if (loss.EyesLost == RockhillEyeLoss.Both && _containers.TryRemoveFromContainer(pairedEye, force: true))
        {
            _organs.Orphan(pairedEye);
            loss.PairedOrganMissing = true;
        }
        Dirty(victim, loss);
        _stun.TryAddStunDuration(victim, TimeSpan.FromSeconds(1), visualized: true);
        _audio.PlayCriticalWound(victim);
        _popup.PopupEntity(Loc.GetString(side == RockhillEyeLoss.Left
            ? "rockhill-eye-loss-left" : "rockhill-eye-loss-right"), victim, victim);
        return true;
    }
}
