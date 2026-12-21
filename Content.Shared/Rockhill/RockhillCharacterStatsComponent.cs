using Robust.Shared.GameStates;

namespace Content.Shared.Rockhill;

/// <summary>Base attributes for a Rockhill character. Gameplay modifiers are not applied here.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true)]
public sealed partial class RockhillCharacterStatsComponent : Component
{
    [DataField, AutoNetworkedField] public int Strength = 10;
    [DataField, AutoNetworkedField] public int Perception = 10;
    [DataField, AutoNetworkedField] public int Intelligence = 10;
    [DataField, AutoNetworkedField] public int Constitution = 10;
    [DataField, AutoNetworkedField] public int Endurance = 10;
    [DataField, AutoNetworkedField] public int Speed = 10;
    [DataField, AutoNetworkedField] public int Fortune = 10;
    [AutoNetworkedField] public int Stamina = 100;
    [AutoNetworkedField] public int MaxStamina = 100;

    [AutoNetworkedField] public int Energy = 1000;
    [AutoNetworkedField] public int MaxEnergy = 1000;

    [AutoNetworkedField] public bool DodgeSelected;
    [AutoNetworkedField] public bool StrongIntentSelected;
    [AutoNetworkedField] public bool ExhaustionMovementLocked;
    [AutoNetworkedField] public bool GripMovementLocked;
    [AutoNetworkedField] public TimeSpan ExhaustionPulseUntil;

    [AutoNetworkedField] public bool SneakConcealed;
    [AutoNetworkedField] public int SneakSkill;
    [AutoNetworkedField] public byte SneakOwnerOpacityPercent = 100;

    [AutoNetworkedField] public RockhillNutritionTier HungerTier;
    [AutoNetworkedField] public RockhillNutritionTier ThirstTier;
    [AutoNetworkedField] public bool NoFood;
    [AutoNetworkedField] public bool NoWater;

    private RockhillNutritionPenalty DietPenalty => RockhillNutritionTuning.Penalties(HungerTier, ThirstTier);
    public int EffectiveStrength => Math.Max(1, Strength + DietPenalty.Strength);
    public int EffectiveConstitution => Math.Max(1, Constitution + DietPenalty.Constitution);
    public int EffectiveEndurance => Math.Max(1, Endurance + DietPenalty.Endurance);
    public int EffectiveSpeed => Math.Max(1, Speed + DietPenalty.Speed);
    public int EffectiveIntelligence => Math.Max(1, Intelligence + DietPenalty.Intelligence);
    public int EffectivePerception => Math.Max(1, Perception + DietPenalty.Perception);

    public override bool SendOnlyToOwner => true;
}
