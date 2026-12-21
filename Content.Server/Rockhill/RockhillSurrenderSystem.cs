using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.Humanoid;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Rockhill;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;

namespace Content.Server.Rockhill;

public sealed class RockhillSurrenderSystem : EntitySystem
{
    [Dependency] private DamageableSystem _damage = default!;
    [Dependency] private MobStateSystem _state = default!;
    [Dependency] private IPrototypeManager _prototype = default!;

    private static readonly ProtoId<DamageTypePrototype> Oxygen = "Asphyxiation";
    private uint _nextEpisode;

    public override void Initialize()
    {
        SubscribeNetworkEvent<RockhillSurrenderEvent>(OnSurrender);
        SubscribeLocalEvent<RockhillVitalityComponent, MobStateChangedEvent>(OnStateChanged);
    }

    private void OnStateChanged(Entity<RockhillVitalityComponent> entity, ref MobStateChangedEvent args)
        => RefreshEpisode(entity.Owner, entity.Comp);

    // The marker may disappear while the base state stays Critical (e.g., oxygen recovery).
    internal void RefreshEpisode(EntityUid uid, RockhillVitalityComponent anatomy)
    {
        var eligible = CanSurrender(uid, anatomy);
        if (eligible == (anatomy.SurrenderEpisode != 0))
            return;

        if (eligible)
        {
            if (++_nextEpisode == 0)
                ++_nextEpisode;
            anatomy.SurrenderEpisode = _nextEpisode;
        }
        else
        {
            anatomy.SurrenderEpisode = 0;
        }

        Dirty(uid, anatomy);
    }

    private bool CanSurrender(EntityUid uid, RockhillVitalityComponent anatomy) =>
        _state.IsCritical(uid) && anatomy.IsDying &&
        TryComp<HumanoidProfileComponent>(uid, out var profile) && profile.Species == "Human";

    private void OnSurrender(RockhillSurrenderEvent message, EntitySessionEventArgs args)
    {
        if (TryGetEntity(message.Actor, out var uid))
            TrySurrender(args.SenderSession, uid.Value, message.Episode);
    }

    internal bool TrySurrender(ICommonSession sender, EntityUid actor, uint episode)
    {
        if (sender.AttachedEntity != actor ||
            !TryComp<ActorComponent>(actor, out var owner) || owner.PlayerSession != sender ||
            episode == 0 || !TryComp<RockhillVitalityComponent>(actor, out var anatomy) ||
            anatomy.SurrenderEpisode != episode || !CanSurrender(actor, anatomy))
            return false;

        _damage.TryChangeDamage(actor, new DamageSpecifier(_prototype.Index(Oxygen), 200), ignoreResistances: true, ignoreGlobalModifiers: true);
        return _state.IsDead(actor);
    }
}
