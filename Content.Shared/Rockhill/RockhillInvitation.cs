using Robust.Shared.Serialization;

namespace Content.Shared.Rockhill;

// Existing category values are persistent local privacy filter bits. Additional choices
// are individually transmitted but map back to the original three private categories.
public enum RockhillScene : byte
{
    Conversation,
    Contact,
    Romance,
    Greet,
    Wave,
    Handshake,
    Hug,
    HighFive,
}

public static class RockhillScenePolicy
{
    public static bool IsSupportedScene(RockhillScene scene) => Enum.IsDefined(scene);

    public static RockhillScene FilterCategory(RockhillScene scene) => scene switch
    {
        RockhillScene.Greet or RockhillScene.Wave => RockhillScene.Conversation,
        RockhillScene.Handshake or RockhillScene.Hug or RockhillScene.HighFive => RockhillScene.Contact,
        _ => scene,
    };
}

// Only individual, short-lived invitations cross the network. Private preference bits never do.
[Serializable, NetSerializable]
public sealed class RockhillInvitation(NetEntity sender, RockhillScene scene, uint id) : EntityEventArgs
{
    public readonly NetEntity Sender = sender;
    public readonly RockhillScene Scene = scene;
    public readonly uint Id = id;
}

[Serializable, NetSerializable]
public sealed class RockhillInvitationRequest(NetEntity target, RockhillScene scene) : EntityEventArgs
{
    public readonly NetEntity Target = target;
    public readonly RockhillScene Scene = scene;
}

// This only acknowledges creation of the request, never delivery, filtering, or reading.
[Serializable, NetSerializable]
public sealed class RockhillInvitationSent(NetEntity recipient, RockhillScene scene, uint id) : EntityEventArgs
{
    public readonly NetEntity Recipient = recipient;
    public readonly RockhillScene Scene = scene;
    public readonly uint Id = id;
}

[Serializable, NetSerializable]
public sealed class RockhillInvitationAccept(uint id) : EntityEventArgs
{
    public readonly uint Id = id;
}

[Serializable, NetSerializable]
public sealed class RockhillInvitationDecline(uint id) : EntityEventArgs
{
    public readonly uint Id = id;
}

[Serializable, NetSerializable]
public sealed class RockhillInvitationCancel(uint id) : EntityEventArgs
{
    public readonly uint Id = id;
}

[Serializable, NetSerializable]
public sealed class RockhillInvitationRevokeAll : EntityEventArgs;

[Serializable, NetSerializable]
public sealed class RockhillInvitationAccepted(NetEntity other, RockhillScene scene, uint id) : EntityEventArgs
{
    public readonly NetEntity Other = other;
    public readonly RockhillScene Scene = scene;
    public readonly uint Id = id;
}
