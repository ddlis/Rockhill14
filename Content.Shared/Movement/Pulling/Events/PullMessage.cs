namespace Content.Shared.Movement.Pulling.Events;

public abstract class PullMessage : EntityEventArgs
{
    public readonly EntityUid PullerUid;
    public readonly EntityUid PulledUid;

    public readonly bool RockhillGrapple;

    protected PullMessage(EntityUid pullerUid, EntityUid pulledUid, bool rockhillGrapple = false)
    {
        PullerUid = pullerUid;
        PulledUid = pulledUid;
        RockhillGrapple = rockhillGrapple;
    }
}
