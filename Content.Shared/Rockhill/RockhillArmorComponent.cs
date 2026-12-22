using Content.Shared.FixedPoint;
using Robust.Shared.GameStates;

namespace Content.Shared.Rockhill;

/// <summary>Native clothing armor class used by examination, not a new movement or defense modifier.</summary>
public enum RockhillArmorClass
{
    None,
    Light,
    Medium,
    Heavy,
}

/// <summary>Redmoon armor ratings are flat damage absorption points, not percentages.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class RockhillArmorComponent : Component
{
    [DataField(required: true)] public HashSet<RockhillHitZone> Zones = new();
    [DataField(required: true)] public int MaxIntegrity;
    [DataField] public RockhillArmorClass ArmorClass;
    [DataField] public int Blunt;
    [DataField] public int Slash;
    [DataField] public int Stab;
    [DataField] public HashSet<RockhillBoneAttack> CritClasses = new();
    [DataField, AutoNetworkedField] public FixedPoint2 Wear;
    // Native clothing is marked broken at <= 10% integrity; the item remains available for repair.
    public FixedPoint2 Integrity => FixedPoint2.Max(0, MaxIntegrity - Wear);
    public bool Broken => Integrity <= MaxIntegrity * 0.1;
}

/// <summary>Optional authored penetration in damage points for attacks with distinct Redmoon item modes.</summary>
[RegisterComponent]
public sealed partial class RockhillArmorPenetrationComponent : Component
{
    [DataField] public int Strike;
    [DataField] public int Smash;
}
