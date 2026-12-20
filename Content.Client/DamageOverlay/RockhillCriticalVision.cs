using Content.Shared.Damage.Systems;
using Content.Shared.Mobs;
using Content.Shared.Rockhill;

namespace Content.Client.DamageOverlay;

/// <summary>Separates the authored HP passage from circulation-driven loss of peripheral vision.</summary>
internal readonly record struct RockhillCriticalVision(float Strength, float AperturePressure, float Passage, float Unconscious)
{
    public static RockhillCriticalVision Describe(MobState state, RockhillVitalityComponent body, bool sleeping = false)
    {
        if (state != MobState.Critical || body.Health > 0 && !body.BloodAtSurvivalLimit)
            return default;

        // Based on Redmoon carbon.dm 811-853. Blend the original HP bands continuously instead
        // of switching frames or borrowing the white passage overlay for a high-HP blood collapse.
        var hp = -body.Health.Float();
        var passage = hp switch
        {
            <= 0f => 0f,
            <= 30f => hp / 10f,
            <= 40f => 3f + (hp - 30f) * 0.2f,
            <= 70f => 5f + (hp - 40f) * 0.1f,
            <= 90f => 8f + (hp - 70f) * 0.05f,
            _ => Math.Min(10f, 9f + (hp - 90f) * 0.2f),
        };
        var vitality = 0.20f + 0.76f * passage / 10f;
        var circulation = body.BloodAtSurvivalLimit ? 0.43f + 0.57f * (22f - Math.Min(body.BloodPercent, (byte) 22)) / 22f : 0f;
        return new(1f, Math.Max(vitality, circulation), passage, !body.SoftCritical || sleeping ? 1f : 0f);
    }

    internal static float OwnerAirloss(DamageableSystem damage, EntityUid owner) =>
        damage.GetDamagePerGroup(owner).TryGetValue("Airloss", out var oxygen) ? oxygen.Float() : 0f;

    internal static int OxygenStage(float airloss) => airloss switch
    {
        >= 45f => 7,
        >= 40f => 6,
        >= 35f => 5,
        >= 30f => 4,
        >= 25f => 3,
        >= 20f => 2,
        >= 10f => 1,
        _ => 0,
    };

    internal static bool ShouldBlackOut(MobState state, bool softCritical, bool sleeping = false) =>
        state == MobState.Critical && (!softCritical || sleeping);

    internal static float AdvanceBlackout(float current, bool blackOut, float frameSeconds)
    {
        var elapsed = Math.Clamp(frameSeconds, 0f, 0.15f);
        return blackOut ? Math.Min(1f, current + elapsed / 0.65f) : Math.Max(0f, current - elapsed / 0.85f);
    }

    public RockhillCriticalVision Approach(RockhillCriticalVision target, float frameSeconds)
    {
        var weight = 1f - MathF.Exp(-Math.Clamp(frameSeconds, 0f, 0.15f) * 4f);
        return new(
            MathHelper.Lerp(Strength, target.Strength, weight),
            MathHelper.Lerp(AperturePressure, target.AperturePressure, weight),
            MathHelper.Lerp(Passage, target.Passage, weight),
            MathHelper.Lerp(Unconscious, target.Unconscious, weight));
    }
}
