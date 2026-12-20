using Content.Shared.Humanoid;
using Content.Shared.Rockhill;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Timing;

namespace Content.Server.Rockhill;

[RegisterComponent]
public sealed partial class RockhillWoundVoiceCooldownComponent : Component
{
    public TimeSpan NextVoice;
}

public sealed class RockhillWoundAudioSystem : EntitySystem
{
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private IGameTiming _timing = default!;

    private static readonly SoundPathSpecifier CriticalWound = new("/Audio/Rockhill/crit.ogg");
    private static readonly SoundCollectionSpecifier[] Male = [new("RockhillMalePain"), new("RockhillMalePaincrit"), new("RockhillMalePainscream")];
    private static readonly SoundCollectionSpecifier[] Female = [new("RockhillFemalePain"), new("RockhillFemalePaincrit"), new("RockhillFemalePainscream")];

    public enum VoiceCue { Pain, Critical, Scream }

    public void PlayCriticalWound(EntityUid uid)
    {
        _audio.PlayPvs(CriticalWound, uid);
        PlayVoice(uid, VoiceCue.Critical);
    }

    public void PlayVoice(EntityUid uid, VoiceCue cue)
    {
        var cooldown = EnsureComp<RockhillWoundVoiceCooldownComponent>(uid);
        if (_timing.CurTime < cooldown.NextVoice)
            return;

        cooldown.NextVoice = _timing.CurTime + TimeSpan.FromSeconds(2);
        var collection = CompOrNull<HumanoidProfileComponent>(uid)?.Sex == Sex.Female ? Female : Male;
        _audio.PlayPvs(collection[(int) cue], uid);
    }
}
