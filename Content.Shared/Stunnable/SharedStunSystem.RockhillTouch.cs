namespace Content.Shared.Stunnable;

public abstract partial class SharedStunSystem
{
    /// <summary>Reduce an existing timed knockdown without bypassing the native rising checks.</summary>
    public bool TryRockhillHelpStand(EntityUid target, TimeSpan recovery)
    {
        if (!TryComp<KnockedDownComponent>(target, out var prone))
            return false;
        if (prone.NextUpdate > GameTiming.CurTime)
        {
            var shortened = prone.NextUpdate - recovery;
            SetKnockdownNextUpdate((target, prone), shortened > GameTiming.CurTime ? shortened : GameTiming.CurTime);
        }

        return TryStanding((target, prone));
    }
}
