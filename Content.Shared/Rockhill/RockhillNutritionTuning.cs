using Robust.Shared.Serialization;

namespace Content.Shared.Rockhill;

[Serializable, NetSerializable]
public enum RockhillNutritionTier : byte { None, Mild, Moderate, Severe }

public readonly record struct RockhillNutritionPenalty(int Strength, int Constitution, int Endurance, int Speed, int Intelligence, int Perception)
{
    public static RockhillNutritionPenalty operator +(RockhillNutritionPenalty a, RockhillNutritionPenalty b) =>
        new(a.Strength + b.Strength, a.Constitution + b.Constitution, a.Endurance + b.Endurance,
            a.Speed + b.Speed, a.Intelligence + b.Intelligence, a.Perception + b.Perception);
}

public static class RockhillNutritionTuning
{
    public const int HungerMaximum = 200;
    public const int ThirstMaximum = 600;
    public const float TickSeconds = 2f;

    // Pinned Redmoon species.dm: inclusive ranges, first/milder case wins at shared boundaries.
    public static RockhillNutritionTier HungerTier(float value) => Tier(value, 100f, 70f, 20f);
    public static RockhillNutritionTier ThirstTier(float value) => Tier(value, 360f, 210f, 60f);

    private static RockhillNutritionTier Tier(float value, float mild, float moderate, float severe) =>
        value >= mild ? RockhillNutritionTier.None :
        value >= moderate ? RockhillNutritionTier.Mild :
        value >= severe ? RockhillNutritionTier.Moderate : RockhillNutritionTier.Severe;

    private static readonly RockhillNutritionPenalty Severe = new(-3, -3, -5, -4, -6, -3);

    public static RockhillNutritionPenalty Penalties(RockhillNutritionTier hunger, RockhillNutritionTier thirst) =>
        (hunger switch
        {
            RockhillNutritionTier.Mild => new RockhillNutritionPenalty(0, 0, -2, 0, 0, 0),
            RockhillNutritionTier.Moderate => new RockhillNutritionPenalty(-1, -1, -2, -1, -4, -1),
            RockhillNutritionTier.Severe => Severe,
            _ => default,
        }) +
        (thirst switch
        {
            RockhillNutritionTier.Mild => new RockhillNutritionPenalty(0, 0, -1, -1, 0, 0),
            RockhillNutritionTier.Moderate => new RockhillNutritionPenalty(-1, -1, -2, -1, -4, 0),
            RockhillNutritionTier.Severe => Severe,
            _ => default,
        });

    // Source spends 0.15 of 1,000 per mob tick, scaled by the relevant effective attribute.
    public static float Depletion(int max, int effectiveAttribute) => max * .00015f * ((effectiveAttribute / 10f + 1f) / 2f);

    public static float MovementMultiplier(int speed, int effectiveSpeed, bool sprint)
    {
        // Redmoon normal walking delay = 3 + 1 - 0.08*SPD; sprint delay uses 2 instead of 3.
        // Preserve Rockhill's existing baseline (including configured smooth control) at all unpenalized stats.
        var neutralDelay = Math.Max(.1f, (sprint ? 3f : 4f) - .08f * speed);
        return neutralDelay / Math.Max(.1f, (sprint ? 3f : 4f) - .08f * effectiveSpeed);
    }
}
