using Robust.Shared.Configuration;

namespace Content.Shared.Rockhill;

[CVarDefs]
public sealed class RockhillGameplayCVars
{
    // Off for Tools, existing server profiles and ordinary integration fixtures.
    public static readonly CVarDef<bool> MedievalMode =
        CVarDef.Create("rockhill.medieval_mode", false, CVar.SERVER | CVar.REPLICATED);
}
