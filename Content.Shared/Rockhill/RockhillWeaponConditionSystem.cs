using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Examine;

namespace Content.Shared.Rockhill;

/// <summary>Native item reference data and the capacity used to display actual item damage.</summary>
[RegisterComponent]
public sealed partial class RockhillWeaponConditionComponent : Component
{
    [DataField(required: true)] public int MaxIntegrity;
    [DataField] public int NativeMinimumStrength;
    [DataField] public int NativeDefense;
    [DataField] public int NativeBalance;
}

public sealed partial class RockhillWeaponConditionSystem : EntitySystem
{
    [Dependency] private DamageableSystem _damage = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<RockhillWeaponConditionComponent, ExaminedEvent>(OnExamine);
    }

    private void OnExamine(EntityUid item, RockhillWeaponConditionComponent condition, ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        if (condition.MaxIntegrity > 0 && HasComp<DamageableComponent>(item))
        {
            var integrity = Math.Clamp(1f - _damage.GetAllDamage(item).GetTotal().Float() / condition.MaxIntegrity, 0f, 1f);
            var percentage = (int) MathF.Round(integrity * 100f, MidpointRounding.AwayFromZero);
            args.PushText(Loc.GetString("rockhill-weapon-condition", ("percent", percentage)));
        }

        if (condition.NativeBalance != 0)
            args.PushText(Loc.GetString(condition.NativeBalance < 0 ? "rockhill-weapon-balance-heavy" : "rockhill-weapon-balance-swift"));
        if (TryComp<RockhillItemModesComponent>(item, out var modes) && modes.TwoHand.Count > 0)
            args.PushText(Loc.GetString("rockhill-weapon-two-handed"));
        if (condition.NativeMinimumStrength > 0 || condition.NativeDefense > 0)
            args.PushText(Loc.GetString("rockhill-weapon-native-reference",
                ("strength", condition.NativeMinimumStrength), ("defense", condition.NativeDefense)));
    }
}
