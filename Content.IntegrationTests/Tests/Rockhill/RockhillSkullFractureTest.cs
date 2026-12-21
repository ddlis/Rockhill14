using System.Collections.Generic;
using System.Linq;
using Content.Client.UserInterface.Systems.Chat;
using Content.Client.UserInterface.Systems.Rockhill;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.Rockhill;
using Content.Shared.Chat;
using Content.Shared.CombatMode;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Rockhill;
using Content.Shared.Weapons.Melee;
using Robust.Client.UserInterface;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Maths;
using Robust.Shared.Random;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillSkullFractureTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [Test]
    public async Task NativeUpperTargetUsesSharedHeadAndActualNewFractureReportsOnce()
    {
        await AddAtmosphere();
        await SpawnTarget("MobHuman");
        var messages = new List<ChatMessage>();
        var ui = Client.ResolveDependency<IUserInterfaceManager>().GetUIController<ChatUIController>();
        void Receive(ChatMessage msg)
        {
            if (msg.Channel == ChatChannel.Visual)
                messages.Add(msg);
        }

        await Client.WaitPost(() => ui.MessageAdded += Receive);
        try
        {
            var plainHead = RockhillHitZone.Head;
            var skull = RockhillHitZone.Skull;
            await Server.WaitAssertion(() =>
            {
                var body = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
                var previous = body.ScopedMeleeZone;
                body.ScopedMeleeZone = plainHead;
                Server.System<DamageableSystem>().ChangeDamage(SPlayer, Blunt(150), ignoreResistances: true, ignoreGlobalModifiers: true);
                body.ScopedMeleeZone = previous;
                Assert.That(body.HeadTraumaKnockoutEnds, Is.GreaterThan(TimeSpan.Zero));
                Assert.That(body.HasFracture(plainHead), Is.False, "Concussion is not sufficient to report a fracture.");
                Assert.That(SEntMan.GetComponent<MobStateComponent>(SPlayer).CurrentState, Is.EqualTo(MobState.Critical));

                Strike(plainHead, 15, 100);
                Assert.That(RockhillVitalitySystem.TotalPhysical(body, plainHead), Is.EqualTo(165f).Within(0.01));
                Assert.That(body.HasFracture(plainHead), Is.False, "Ordinary head aim still requires the native 90 percent.");
            });
            await RunTicks(8);
            await Client.WaitAssertion(() => Assert.That(messages.Any(IsSkullMessage), Is.False));
            await RunSeconds(1.15f);
            var happened = false;
            for (var i = 0; i < 32 && !happened; i++)
            {
                var seed = 111 + i;
                await Server.WaitAssertion(() =>
                {
                    var body = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
                    var damage = Server.System<DamageableSystem>();
                    damage.ChangeDamage(SPlayer, Blunt(-5), ignoreResistances: true, ignoreGlobalModifiers: true);
                    Strike(skull, 5, seed);
                    Assert.That(RockhillVitalitySystem.TotalPhysical(body, plainHead), Is.InRange(159f, 179f));
                    Assert.That(body.LocalDamage.ContainsKey(skull), Is.False);
                    Assert.That(body.BoneInjuries.ContainsKey(skull), Is.False);
                    happened = body.HasFracture(plainHead);
                });
                if (!happened)
                    await RunSeconds(1.15f);
            }

            Assert.That(happened, Is.True, "Exact SKULL at roughly 82.5 percent can really fracture the shared Head.");
            await RunTicks(10);
            await Client.WaitAssertion(() =>
            {
                Assert.That(messages.Count(IsSkullMessage), Is.EqualTo(1));
                var clientBody = CEntMan.GetComponent<RockhillVitalityComponent>(CPlayer);
                var report = RockhillRail.BuildSelfInjuryReport(clientBody, skull);
                Assert.That(report.ToMarkup(), Does.Contain("[bold]" + Loc.GetString("rockhill-self-skullcrack") + "[/bold]"));
            });

            await RunSeconds(1.15f);
            await Server.WaitAssertion(() => Strike(skull, 5, 114));
            await RunTicks(10);
            await Client.WaitAssertion(() => Assert.That(messages.Count(IsSkullMessage), Is.EqualTo(1),
                "Hitting an existing skull fracture does not report a new one."));
        }
        finally
        {
            await Client.WaitPost(() => ui.MessageAdded -= Receive);
        }
    }

    [Test]
    public async Task ActualArmFractureStillUsesTheOrdinaryWoundLabels()
    {
        await AddAtmosphere();
        await SpawnTarget("MobHuman");
        var messages = new List<ChatMessage>();
        var ui = Client.ResolveDependency<IUserInterfaceManager>().GetUIController<ChatUIController>();
        void Receive(ChatMessage msg)
        {
            if (msg.Channel == ChatChannel.Visual)
                messages.Add(msg);
        }

        await Client.WaitPost(() => ui.MessageAdded += Receive);
        try
        {
            var found = false;
            for (var i = 0; i < 32 && !found; i++)
            {
                var seed = 100 + i;
                await Server.WaitAssertion(() =>
                {
                    Strike(RockhillHitZone.LeftArm, 32, seed);
                    found = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer).HasFracture(RockhillHitZone.LeftArm);
                });
                if (!found)
                    await RunSeconds(1.15f);
            }

            Assert.That(found, Is.True);
            await RunTicks(10);
            await Client.WaitAssertion(() =>
            {
                Assert.That(messages.Any(IsSkullMessage), Is.False);
                Assert.That(messages.Any(m => m.Message.Contains(Loc.GetString("rockhill-combat-wound-fracture"))), Is.True);
                var body = CEntMan.GetComponent<RockhillVitalityComponent>(CPlayer);
                var report = RockhillRail.BuildSelfInjuryReport(body, RockhillHitZone.LeftArm).ToString();
                Assert.That(report, Does.Contain(Loc.GetString("rockhill-self-fracture")));
                Assert.That(report, Does.Not.Contain(Loc.GetString("rockhill-self-skullcrack")));
            });
        }
        finally
        {
            await Client.WaitPost(() => ui.MessageAdded -= Receive);
        }
    }

    [Test]
    public void NativeSelectorsAndBonusMatchExactSource()
    {
        Assert.That(RockhillRail.SkullZoneBounds(false), Is.EqualTo(UIBox2.FromDimensions(new(28, 9), new(9, 3))));
        Assert.That(RockhillRail.SkullZoneBounds(true), Is.EqualTo(UIBox2.FromDimensions(new(29, 12), new(7, 3))));
        Assert.That(RockhillRail.BodyTargetFor("skull"), Is.EqualTo(RockhillHitZone.Skull));
        Assert.That(RockhillRail.BodyTargetFor("head"), Is.EqualTo(RockhillHitZone.Head));
        Assert.That((byte) RockhillHitZone.Skull, Is.EqualTo(15));
        Assert.That(SharedMeleeWeaponSystem.CanReachRockhillZone(RockhillHitZone.Skull, false, true, RockhillWeaponLength.Normal), Is.True);
        Assert.That(SharedMeleeWeaponSystem.CanReachRockhillZone(RockhillHitZone.Skull, true, false, RockhillWeaponLength.Normal), Is.False);
        var ordinary = RockhillVitalitySystem.BoneCriticalChance(0.9f, 15, false, true);
        var precise = RockhillVitalitySystem.BoneCriticalChance(0.9f, 15, false, true, preciseSkull: true);
        Assert.That(precise - ordinary, Is.EqualTo(0.05f).Within(0.0001f));
    }

    private static bool IsSkullMessage(ChatMessage msg) =>
        Enumerable.Range(1, 4).Any(i => msg.Message.Contains(Loc.GetString($"rockhill-combat-skull-fracture-{i}")));

    private static DamageSpecifier Blunt(float damage) =>
        new() { DamageDict = { ["Blunt"] = FixedPoint2.New(damage) } };

    private void Strike(RockhillHitZone aim, int amount, int seed)
    {
        var attacker = STarget!.Value;
        SEntMan.GetComponent<RockhillVitalityComponent>(attacker).Aim = aim;
        Server.System<SharedCombatModeSystem>().SetInCombatMode(attacker, true);
        Assert.That(Server.System<RockhillHandIntentSystem>().TrySelect(attacker, RockhillHandIntent.Punch), Is.True);
        var melee = Server.System<SharedMeleeWeaponSystem>();
        Assert.That(melee.TryGetWeapon(attacker, out var weapon, out var attack), Is.True);
        SEntMan.EnsureComponent<RockhillBoneStrikeComponent>(weapon).Class = RockhillBoneAttack.Blunt;
        var previous = attack!.Damage;
        var stamina = attack.BluntStaminaDamageFactor;
        try
        {
            attack.Damage = Blunt(amount);
            attack.BluntStaminaDamageFactor = FixedPoint2.Zero;
            Server.ResolveDependency<IRobustRandom>().SetSeed(seed);
            Assert.That(melee.AttemptLightAttack(attacker, weapon, attack, SPlayer), Is.True);
        }
        finally
        {
            attack.Damage = previous;
            attack.BluntStaminaDamageFactor = stamina;
        }
    }
}
