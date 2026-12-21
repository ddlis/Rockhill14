using Content.Shared.Rockhill;

namespace Content.Server.Rockhill;

public sealed partial class RockhillVitalitySystem
{
    internal bool TryOpenPreciseEyeArtery(EntityUid uid, RockhillVitalityComponent anatomy, RockhillHitZone zone)
    {
        if (!RockhillVitalityComponent.IsEye(zone) || anatomy.ScopedMeleeZone != zone ||
            anatomy.LocalArterialBleeding.ContainsKey(zone))
            return false;

        _blood.TryModifyBleedAmount(uid, 0f, arterialChange: 20f);
        if (!anatomy.LocalArterialBleeding.TryGetValue(zone, out var artery))
            return false;
        anatomy.LocalArterialBleeding[zone] = artery with { InjuryType = "Piercing" };
        return true;
    }
}
