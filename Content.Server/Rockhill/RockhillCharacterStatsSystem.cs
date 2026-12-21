using Content.Shared.Popups;
using Content.Shared.Rockhill;
using Content.Shared.Verbs;

namespace Content.Server.Rockhill;

public sealed class RockhillCharacterStatsSystem : EntitySystem
{
    [Dependency] private readonly SharedPopupSystem _popup = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeNetworkEvent<RockhillSelectStrongIntentEvent>(OnStrongIntent);
        SubscribeLocalEvent<RockhillCharacterStatsComponent, GetVerbsEvent<Verb>>(OnGetVerbs);
    }

    private void OnStrongIntent(RockhillSelectStrongIntentEvent message, EntitySessionEventArgs args)
    {
        if (args.SenderSession.AttachedEntity is not {} actor || GetNetEntity(actor) != message.Actor ||
            !TryComp<RockhillCharacterStatsComponent>(actor, out var stats) || stats.StrongIntentSelected == message.Enabled)
            return;

        stats.StrongIntentSelected = message.Enabled;
        Dirty(actor, stats);
    }

    private void OnGetVerbs(EntityUid uid, RockhillCharacterStatsComponent stats, GetVerbsEvent<Verb> args)
    {
        if (args.User != uid)
            return;

        args.Verbs.Add(new Verb
        {
            Text = Loc.GetString("rockhill-stats-verb"),
            Act = () => _popup.PopupEntity(Loc.GetString("rockhill-stats-summary",
                ("strength", stats.Strength),
                ("perception", stats.Perception),
                ("intelligence", stats.Intelligence),
                ("constitution", stats.Constitution),
                ("endurance", stats.Endurance),
                ("speed", stats.Speed),
                ("fortune", stats.Fortune),
                ("stamina", stats.Stamina),
                ("staminaMax", stats.MaxStamina),
                ("energy", stats.Energy),
                ("energyMax", stats.MaxEnergy)), uid, uid),
        });
    }
}
