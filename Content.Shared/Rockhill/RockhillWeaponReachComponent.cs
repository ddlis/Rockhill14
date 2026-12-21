using Robust.Shared.GameStates;

namespace Content.Shared.Rockhill;

public enum RockhillWeaponLength : byte
{
    Short,
    Normal,
    Long,
    Great,
}

/// <summary>Authored reach class for Redmoon's zone eligibility, independent of tile range.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class RockhillWeaponReachComponent : Component
{
    [DataField, AutoNetworkedField]
    public RockhillWeaponLength Length = RockhillWeaponLength.Normal;
}
