using Content.Shared.Body.Components;
using Content.Shared.Body.Events;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.FixedPoint;
using Robust.Shared.Prototypes;

namespace Content.Shared.Body.Systems;

public sealed partial class BloodstreamSystem
{
    private const float RedmoonNormalVolume = 560f;
    private const float MaxRockhillArterialBleeding = 200f; // five sites × 20, two × 50
    private const float RockhillDizzyFraction = 475f / RedmoonNormalVolume;
    public const float RockhillFaintFraction = 336f / RedmoonNormalVolume;
    public const float RockhillCriticalFraction = 224f / RedmoonNormalVolume;
    public const float RockhillSurvivalFraction = 122f / RedmoonNormalVolume;

    public void ConfigureRockhillBloodCycle(Entity<BloodstreamComponent?> ent)
    {
        if (!Resolve(ent, ref ent.Comp, logMissing: false))
            return;

        ent.Comp.RockhillBloodCycle = true;
        ent.Comp.UpdateInterval = TimeSpan.FromSeconds(2);
        ent.Comp.NextUpdate = _timing.CurTime + ent.Comp.AdjustedUpdateInterval;
        ent.Comp.BloodlossThreshold = RockhillDizzyFraction;
        Dirty(ent, ent.Comp);
    }

    internal static float RockhillVolumeScale(BloodstreamComponent blood) =>
        blood.BloodReferenceSolution.Volume.Float() / RedmoonNormalVolume;

    public static (float Rate, float Floor) RockhillWoundRate(float damage, bool puncture)
    {
        var rate = damage switch
        {
            >= 20f => 1f,
            >= 10f => 0.4f,
            >= 1f => 0.2f,
            _ => 0f,
        };
        return (rate, RockhillClotFloor(rate, puncture));
    }

    public static float RockhillClotFloor(float rate, bool puncture) => rate switch
    {
        >= 1f => puncture ? 0.5f : 0.4f,
        >= 0.4f => 0.2f,
        > 0f => 0.1f,
        _ => 0f,
    };

    private static void ApplyRockhillWoundRate(DamageSpecifier damage, DamageSpecifier bleed, ProtoId<DamageTypePrototype> type)
    {
        if (!damage.DamageDict.TryGetValue(type, out var amount))
            return;

        var (rate, _) = RockhillWoundRate(amount.Float(), type == "Piercing");
        if (rate > 0f)
            bleed.DamageDict[type] = FixedPoint2.New(rate);
        else
            bleed.DamageDict.Remove(type);
    }

    private void TickRockhillBlood(Entity<BloodstreamComponent> ent)
    {
        if (_mobStateSystem.IsDead(ent))
        {
            TickBleed(ent);
            return;
        }

        // Redmoon: a living Human regains 0.5 source units each Life tick, but none at zero.
        var usable = GetRockhillBloodFraction(ent.AsNullable());
        if (usable > 0f && usable < 1f)
            TryRegulateBloodLevel(ent.AsNullable(), FixedPoint2.New(0.5f * RockhillVolumeScale(ent.Comp)));

        TickBleed(ent);
        // Read the solution in source units instead of the HUD's rounded whole percentage.
        usable = GetRockhillBloodFraction(ent.AsNullable());
        if (ent.Comp.BloodlossThreshold <= 0f)
            return;

        // The pinned carbon Life() compensates 1.5 oxygen per tick above survival.
        // The critical band applies 1, so breathing still covers it; at survival
        // or below compensation stops, giving a sustained 1 + 2. Use SS14's dedicated
        // Bloodloss damage group so transfusions don't heal unrelated suffocation.
        var oxygen = usable <= RockhillSurvivalFraction ? 3f :
            usable <= RockhillCriticalFraction ? -0.5f : -1.5f;
        _damageableSystem.TryChangeDamage(ent.Owner,
            new DamageSpecifier { DamageDict = { ["Bloodloss"] = FixedPoint2.New(oxygen) } },
            ignoreResistances: oxygen < 0f, interruptsDoAfters: false);

        var symptoms = new RockhillBloodTickEvent(usable, ent.Comp.BloodlossThreshold);
        RaiseLocalEvent(ent, ref symptoms);
        if (usable <= ent.Comp.BloodlossThreshold)
            _status.TrySetStatusEffectDuration(ent, Bloodloss);
        else
            _status.TryRemoveStatusEffect(ent, Bloodloss);
    }

    /// <summary>Blood volume used by Rockhill thresholds. Do not round at 1% boundaries.</summary>
    public float GetRockhillBloodFraction(Entity<BloodstreamComponent?> ent)
    {
        if (!Resolve(ent, ref ent.Comp, logMissing: false)
            || !_solutionContainer.ResolveSolution(ent.Owner, ent.Comp.BloodSolutionName, ref ent.Comp.BloodSolution, out var bloodSolution)
            || ent.Comp.BloodReferenceSolution.Volume <= 0)
            return 0f;

        var ratio = ent.Comp.MaxVolumeModifier;
        foreach (var (reagentId, desired) in ent.Comp.BloodReferenceSolution.Contents)
        {
            if (desired > 0)
                ratio = MathF.Min(ratio, bloodSolution.GetTotalPrototypeQuantity(reagentId.Prototype).Float() / desired.Float());
        }
        return ratio;
    }
}