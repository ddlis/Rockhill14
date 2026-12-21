#if DEBUG
using System.Net;
using Content.Server.Administration;
using Content.Shared.ActionBlocker;
using Content.Shared.Administration;
using Content.Shared.Bed.Sleep;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Mobs.Systems;
using Content.Shared.Rockhill;
using Robust.Shared.Console;
using Robust.Shared.Player;

namespace Content.Server.Rockhill;

[RegisterComponent]
public sealed partial class RockhillSoftCriticalDemoComponent : Component
{
    public bool PreviousOptIn;
}

public sealed class RockhillSoftCriticalDemoSystem : EntitySystem
{
    private static readonly FixedPoint2 TestPoison = FixedPoint2.New(110);

    [Dependency] private readonly DamageableSystem _damage = default!;
    [Dependency] private readonly MobStateSystem _state = default!;
    [Dependency] private readonly MobThresholdSystem _thresholds = default!;
    [Dependency] private readonly ActionBlockerSystem _blocker = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<RockhillSoftCriticalDemoComponent, PlayerDetachedEvent>(OnDetached);
    }

    private void OnDetached(EntityUid uid, RockhillSoftCriticalDemoComponent component, PlayerDetachedEvent args)
    {
        if (!TerminatingOrDeleted(uid))
            Stop(uid);
    }

    internal enum Result : byte { Started, Stopped, RestoredOptionOnly, NoDemo, NotHealthy }

    internal Result Start(EntityUid uid)
    {
        if (!TryComp<RockhillVitalityComponent>(uid, out var body) || !_state.IsAlive(uid) ||
            HasComp<SleepingComponent>(uid) || body.BloodCollapse || body.BloodAtSurvivalLimit ||
            body.NoWorkingLimbs || body.NeckTraumaPreventsCrawl || body.BoneCrawl ||
            _damage.GetAllDamage(uid).GetTotal() != FixedPoint2.Zero)
            return Result.NotHealthy;

        var demo = EnsureComp<RockhillSoftCriticalDemoComponent>(uid);
        demo.PreviousOptIn = body.AllowSoftCriticalHealth;
        body.AllowSoftCriticalHealth = true;
        _damage.ChangeDamage(uid, Poison(TestPoison), ignoreResistances: true,
            ignoreGlobalModifiers: true, interruptsDoAfters: false);

        if (body.SoftCritical && _state.IsCritical(uid) && _blocker.CanSpeak(uid, localWhisper: true) && !_blocker.CanSpeak(uid))
            return Result.Started;

        Stop(uid);
        return Result.NotHealthy;
    }

    internal Result Stop(EntityUid uid)
    {
        if (!TryComp<RockhillSoftCriticalDemoComponent>(uid, out var demo))
            return Result.NoDemo;

        RemComp<RockhillSoftCriticalDemoComponent>(uid);
        if (!TryComp<RockhillVitalityComponent>(uid, out var body))
            return Result.NoDemo;

        body.AllowSoftCriticalHealth = demo.PreviousOptIn;
        if (_state.IsDead(uid))
            return Result.RestoredOptionOnly;

        var poison = _damage.GetAllDamage(uid).DamageDict.GetValueOrDefault("Poison");
        // If independently changed, do not guess which poison belongs to this demo.
        if (poison != TestPoison)
        {
            _thresholds.VerifyThresholds(uid);
            return Result.RestoredOptionOnly;
        }

        _damage.ChangeDamage(uid, Poison(-TestPoison), ignoreResistances: true,
            ignoreGlobalModifiers: true, interruptsDoAfters: false);
        return Result.Stopped;
    }

    private static DamageSpecifier Poison(FixedPoint2 amount) => new() { DamageDict = { ["Poison"] = amount } };
}

/// <summary>Test-only, own current character, direct local connection. Never ships in Release.</summary>
[AdminCommand(AdminFlags.Debug)]
public sealed class RockhillTestSoftCriticalCommand : LocalizedEntityCommands
{
    public override string Command => "rockhill_test_softcrit";

    internal static bool IsLoopback(IPAddress address) =>
        IPAddress.IsLoopback(address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address);

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (shell.Player is not { AttachedEntity: {} uid } player || !IsLoopback(player.Channel.RemoteEndPoint.Address))
        {
            shell.WriteError(Loc.GetString("rockhill-test-softcrit-local-only"));
            return;
        }

        if (args.Length > 1 || args.Length == 1 && args[0] != "off")
        {
            shell.WriteError(Help);
            return;
        }

        var system = EntityManager.System<RockhillSoftCriticalDemoSystem>();
        var result = args.Length == 1 || EntityManager.HasComponent<RockhillSoftCriticalDemoComponent>(uid)
            ? system.Stop(uid) : system.Start(uid);
        var message = result switch
        {
            RockhillSoftCriticalDemoSystem.Result.Started => "rockhill-test-softcrit-started",
            RockhillSoftCriticalDemoSystem.Result.Stopped => "rockhill-test-softcrit-stopped",
            RockhillSoftCriticalDemoSystem.Result.RestoredOptionOnly => "rockhill-test-softcrit-option-only",
            RockhillSoftCriticalDemoSystem.Result.NoDemo => "rockhill-test-softcrit-no-demo",
            _ => "rockhill-test-softcrit-not-healthy",
        };
        shell.WriteLine(Loc.GetString(message));
    }
}
#endif
