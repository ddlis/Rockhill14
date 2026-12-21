using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client.DamageOverlay;
using Content.IntegrationTests.Tests.Helpers;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.Chat.Systems;
using Content.Shared.ActionBlocker;
using Content.Shared.Alert;
using Content.Shared.Bed.Sleep;
using Content.Shared.Body.Systems;
using Content.Shared.Chat;
using Content.Shared.CCVar;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Components;
using Content.Shared.Rockhill;
using Content.Shared.Standing;
using Content.Shared.StatusEffectNew;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Robust.Shared.Audio.Components;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillSoftCriticalTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    private static DamageSpecifier Damage(string type, float value) => new()
    {
        DamageDict = { [type] = FixedPoint2.New(value) }
    };

    private void Apply(EntityUid entity, string type, float value)
    {
        // These cases intentionally exercise the opt-in exception. RockhillBoneTest
        // covers the pinned default, which goes to full critical at zero HP.
        if (SEntMan.TryGetComponent<RockhillVitalityComponent>(entity, out var anatomy))
            anatomy.AllowSoftCriticalHealth = true;
        Server.System<DamageableSystem>().ChangeDamage(entity, Damage(type, value),
            ignoreResistances: true, ignoreGlobalModifiers: true);
    }

    [Test]
    public async Task CriticalPresentationKeepsOriginalDyingAndSeparatesWhisperAndUnconscious()
    {
        await AddAtmosphere();
        await Client.WaitPost(() =>
        {
            var cfg = Client.ResolveDependency<IConfigurationManager>();
            cfg.SetCVar(CCVars.ReducedMotion, true);
            cfg.SetCVar(CCVars.DisableFlashEffect, true);
        });
        await Server.WaitAssertion(() => Apply(SPlayer, "Poison", 110));
        await RunTicks(8);
        await Client.WaitAssertion(() =>
        {
            var body = CEntMan.GetComponent<RockhillVitalityComponent>(CPlayer);
            var state = CEntMan.GetComponent<MobStateComponent>(CPlayer).CurrentState;
            Assert.That(body.BloodPercent, Is.EqualTo(100));
            Assert.That(body.SoftCritical, Is.True);
            var view = RockhillCriticalOverlay.Describe(state, body);
            Assert.That(view.Mask, Is.EqualTo(6));
            Assert.That(view.Dying, Is.True);
            Assert.That(view.Opacity, Is.LessThan(1f));
            Assert.That(view.Hint, Is.EqualTo("rockhill-critical-crawl-and-whisper"));
            Assert.That(Client.ResolveDependency<IOverlayManager>().HasOverlay<RockhillCriticalOverlay>(), Is.True);
        });

        await Server.WaitAssertion(() =>
        {
            Server.System<BloodstreamSystem>().TryRegulateBloodLevel(SPlayer, 600, referenceFactor: 0.15f);
            Server.System<Content.Shared.Mobs.Systems.MobThresholdSystem>().VerifyThresholds(SPlayer);
            var blocker = Server.System<ActionBlockerSystem>();
            Assert.That(blocker.CanMove(SPlayer), Is.False);
            Assert.That(blocker.CanSpeak(SPlayer, localWhisper: true), Is.False);
        });
        await RunTicks(8);
        await Client.WaitAssertion(() =>
        {
            var body = CEntMan.GetComponent<RockhillVitalityComponent>(CPlayer);
            var state = CEntMan.GetComponent<MobStateComponent>(CPlayer).CurrentState;
            Assert.That(body.SoftCritical, Is.False);
            var view = RockhillCriticalOverlay.Describe(state, body);
            Assert.That(view.Mask, Is.EqualTo(10));
            Assert.That(view.Dying, Is.True);
            Assert.That(view.Opacity, Is.InRange(0.75f, 0.95f));
            Assert.That(view.Hint, Is.EqualTo("rockhill-critical-unconscious"));
        });

        await Server.WaitAssertion(() =>
        {
            Server.System<BloodstreamSystem>().TryRegulateBloodLevel(SPlayer, 600);
            Apply(SPlayer, "Poison", -110);
            Apply(SPlayer, "Asphyxiation", 80);
        });
        await RunTicks(8);
        await Client.WaitAssertion(() =>
        {
            var body = CEntMan.GetComponent<RockhillVitalityComponent>(CPlayer);
            var state = CEntMan.GetComponent<MobStateComponent>(CPlayer).CurrentState;
            var view = RockhillCriticalOverlay.Describe(state, body);
            Assert.That(view.Dying, Is.False, "A high-vitality knockout has the pinned Unconscious art.");
            Assert.That(view.Hint, Is.EqualTo("rockhill-critical-unconscious"));
        });

        await Server.WaitAssertion(() =>
        {
            Server.System<BloodstreamSystem>().TryRegulateBloodLevel(SPlayer, 600);
            Apply(SPlayer, "Asphyxiation", -80);
        });
        await RunTicks(8);
        await Client.WaitAssertion(() =>
        {
            var body = CEntMan.GetComponent<RockhillVitalityComponent>(CPlayer);
            var state = CEntMan.GetComponent<MobStateComponent>(CPlayer).CurrentState;
            Assert.That(RockhillCriticalOverlay.Describe(state, body).Mask, Is.Zero);
            var cfg = Client.ResolveDependency<IConfigurationManager>();
            cfg.SetCVar(CCVars.ReducedMotion, false);
            cfg.SetCVar(CCVars.DisableFlashEffect, false);
        });
    }

    [Test]
    public async Task CriticalLabelsUseExactBloodThresholdAndKeepUnrelatedFaintAndSleepSeparate()
    {
        await AddAtmosphere();
        var survival = BloodstreamSystem.RockhillSurvivalFraction;
        await Server.WaitAssertion(() =>
        {
            var blood = Server.System<BloodstreamSystem>();
            Assert.That(blood.TryRegulateBloodLevel(SPlayer, 600, referenceFactor: survival + 0.0017f), Is.True);
            var anatomy = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
            Server.System<Content.Server.Rockhill.RockhillVitalitySystem>().FaintFromBloodLoss(
                SPlayer, anatomy, blood.GetRockhillBloodFraction(SPlayer), 5);
            Assert.That(anatomy.BloodAtSurvivalLimit, Is.False);
            Assert.That(SEntMan.GetComponent<MobStateComponent>(SPlayer).CurrentState, Is.EqualTo(MobState.Critical));
        });
        await RunTicks(8);
        await Client.WaitAssertion(() =>
        {
            var body = CEntMan.GetComponent<RockhillVitalityComponent>(CPlayer);
            var state = CEntMan.GetComponent<MobStateComponent>(CPlayer).CurrentState;
            Assert.That(body.BloodPercent, Is.EqualTo(21));
            Assert.That(RockhillCriticalOverlay.Describe(state, body).Dying, Is.False);
        });

        await Server.WaitAssertion(() =>
        {
            var blood = Server.System<BloodstreamSystem>();
            Assert.That(blood.TryRegulateBloodLevel(SPlayer, 600, referenceFactor: survival - 0.003f), Is.True);
            Server.System<Content.Shared.Mobs.Systems.MobThresholdSystem>().VerifyThresholds(SPlayer);
            Assert.That(SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer).BloodAtSurvivalLimit, Is.True);
        });
        await RunTicks(8);
        await Client.WaitAssertion(() =>
        {
            var body = CEntMan.GetComponent<RockhillVitalityComponent>(CPlayer);
            var state = CEntMan.GetComponent<MobStateComponent>(CPlayer).CurrentState;
            Assert.That(body.BloodPercent, Is.EqualTo(21), "The two sides of the real cutoff have the same displayed percent.");
            Assert.That(RockhillCriticalOverlay.Describe(state, body).Dying, Is.True);
        });

        await Server.WaitAssertion(() => Server.System<BloodstreamSystem>().TryRegulateBloodLevel(SPlayer, 600));
        await RunSeconds(5.7f);
        await Client.WaitAssertion(() =>
        {
            var body = CEntMan.GetComponent<RockhillVitalityComponent>(CPlayer);
            var state = CEntMan.GetComponent<MobStateComponent>(CPlayer).CurrentState;
            Assert.That(state, Is.EqualTo(MobState.Alive));
            Assert.That(RockhillCriticalOverlay.Describe(state, body).Mask, Is.Zero);
            Assert.That(Client.System<DamageOverlaySystem>().RockhillGameOverIsShowing, Is.False);
        });

        // Exercise real sleep with no player attached, in one server tick. Removing the stock
        // sleeping status from a pooled client fixture causes unrelated prediction teardown warnings.
        await Server.WaitAssertion(() =>
        {
            var sleeper = SEntMan.SpawnAttachedTo("MobHuman", SEntMan.GetCoordinates(TargetCoords));
            var sleeping = Server.System<SleepingSystem>();
            Assert.That(sleeping.TrySleeping(sleeper), Is.True);
            var body = SEntMan.GetComponent<RockhillVitalityComponent>(sleeper);
            var state = SEntMan.GetComponent<MobStateComponent>(sleeper).CurrentState;
            Assert.That(RockhillCriticalOverlay.Describe(state, body,
                SEntMan.HasComponent<SleepingComponent>(sleeper)).Mask, Is.Zero);
            Assert.That(Server.System<ActionBlockerSystem>().CanSpeak(sleeper, localWhisper: true), Is.False);
            Assert.That(sleeping.TryWaking(sleeper, force: true), Is.True);
        });
    }

    private static List<EntityUid> DeathSounds(IEntityManager entMan)
    {
        var playing = new List<EntityUid>();
        var query = entMan.AllEntityQueryEnumerator<AudioComponent>();
        while (query.MoveNext(out var uid, out var sound))
        {
            if (sound.FileName == DamageOverlaySystem.DeathSoundPath)
                playing.Add(uid);
        }

        return playing;
    }

    [Test]
    public async Task NativeOxygenAndVitalityBoundariesOnlyTrueDeathShowsGameOver()
    {
        await AddAtmosphere();
        await Client.WaitPost(() =>
        {
            var config = Client.ResolveDependency<IConfigurationManager>();
            config.SetCVar(CCVars.ReducedMotion, true);
            config.SetCVar(CCVars.DisableFlashEffect, true);
        });
        var cue = EntityUid.Invalid;
        await Server.WaitAssertion(() =>
        {
            var bystander = SEntMan.SpawnAttachedTo("MobHuman", SEntMan.GetCoordinates(TargetCoords));
            Apply(bystander, "Poison", 200);
            Assert.That(SEntMan.GetComponent<MobStateComponent>(bystander).CurrentState, Is.EqualTo(MobState.Dead));
            var body = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
            var state = SEntMan.GetComponent<MobStateComponent>(SPlayer);
            var blocker = Server.System<ActionBlockerSystem>();

            Apply(SPlayer, "Asphyxiation", 75);
            Assert.That(state.CurrentState, Is.EqualTo(MobState.Alive));
            Apply(SPlayer, "Asphyxiation", 1);
            Assert.That(state.CurrentState, Is.EqualTo(MobState.Critical));
            Assert.That(body.SoftCritical, Is.False);
            Assert.That(blocker.CanMove(SPlayer), Is.False);
            Apply(SPlayer, "Asphyxiation", -76);
            Assert.That(state.CurrentState, Is.EqualTo(MobState.Alive));

            Apply(SPlayer, "Poison", 99);
            Assert.That(state.CurrentState, Is.EqualTo(MobState.Alive));
            Apply(SPlayer, "Poison", 1);
            Assert.That(body.SoftCritical, Is.True);
            Assert.That(blocker.CanMove(SPlayer), Is.True);
            Assert.That(blocker.CanSpeak(SPlayer, localWhisper: true), Is.True);
            Apply(SPlayer, "Poison", 49);
            Assert.That(body.Health.Float(), Is.EqualTo(-49f));
            Assert.That(body.SoftCritical, Is.True);
            Apply(SPlayer, "Poison", 1);
            Assert.That(body.Health.Float(), Is.EqualTo(-50f));
            Assert.That(body.SoftCritical, Is.False);
            Assert.That(blocker.CanMove(SPlayer), Is.False);
            Assert.That(blocker.CanSpeak(SPlayer, localWhisper: true), Is.False);

            Apply(SPlayer, "Poison", 49);
            Assert.That(body.Health.Float(), Is.EqualTo(-99f));
            Assert.That(state.CurrentState, Is.EqualTo(MobState.Critical));
        });
        await RunTicks(8);
        await Client.WaitAssertion(() =>
        {
            var body = CEntMan.GetComponent<RockhillVitalityComponent>(CPlayer);
            var state = CEntMan.GetComponent<MobStateComponent>(CPlayer).CurrentState;
            Assert.That(RockhillCriticalOverlay.Describe(state, body).Dying, Is.True);
            Assert.That(Client.System<DamageOverlaySystem>().RockhillGameOverIsShowing, Is.False);
            Assert.That(DeathSounds(CEntMan), Is.Empty, "Critical and another Human's actual death make no cue.");
        });

        await Server.WaitAssertion(() =>
        {
            Apply(SPlayer, "Poison", 1);
            Assert.That(SEntMan.GetComponent<MobStateComponent>(SPlayer).CurrentState, Is.EqualTo(MobState.Dead));
        });
        await RunTicks(8);
        await Client.WaitAssertion(() =>
        {
            var body = CEntMan.GetComponent<RockhillVitalityComponent>(CPlayer);
            var state = CEntMan.GetComponent<MobStateComponent>(CPlayer).CurrentState;
            Assert.That(state, Is.EqualTo(MobState.Dead));
            Assert.That(RockhillCriticalOverlay.Describe(state, body).Mask, Is.Zero, "The death card is distinct from Dying.");
            var cues = DeathSounds(CEntMan);
            Assert.That(cues, Has.Count.EqualTo(1), "The audio starts independently of drawing.");
            cue = cues[0];
            Assert.That(CEntMan.IsClientSide(cue), Is.True);
            var overlays = Client.System<DamageOverlaySystem>();
            overlays.FrameUpdate(0f);
            Assert.That(overlays.RockhillGameOverIsShowing, Is.True);
            Assert.That(overlays.RockhillGameOverUsesReducedFade, Is.True);
        });
        await RunTicks(16);
        await Client.WaitAssertion(() => Assert.That(DeathSounds(CEntMan), Is.EqualTo(new[] { cue })));

        await Server.WaitAssertion(() =>
        {
            Assert.That(DeathSounds(SEntMan), Is.Empty, "Death audio never replicates to other players.");
            Server.System<Content.Shared.Mobs.Systems.MobThresholdSystem>().SetAllowRevives(SPlayer, true);
            Apply(SPlayer, "Poison", -200);
            Assert.That(SEntMan.GetComponent<MobStateComponent>(SPlayer).CurrentState, Is.EqualTo(MobState.Alive));
        });
        await RunTicks(8);
        await Client.WaitAssertion(() =>
        {
            Assert.That(Client.System<DamageOverlaySystem>().RockhillGameOverIsShowing, Is.False);
            Assert.That(DeathSounds(CEntMan), Is.Empty, "Reviving stops the first cue.");
        });

        await Server.WaitAssertion(() => Apply(SPlayer, "Poison", 200));
        await RunTicks(8);
        await Client.WaitAssertion(() =>
        {
            var sounds = DeathSounds(CEntMan);
            Assert.That(sounds, Has.Count.EqualTo(1));
            Assert.That(sounds[0], Is.Not.EqualTo(cue), "A new genuine death rearms the local cue.");
            var config = Client.ResolveDependency<IConfigurationManager>();
            config.SetCVar(CCVars.ReducedMotion, false);
            config.SetCVar(CCVars.DisableFlashEffect, false);
        });
    }

    [Test]
    public void DyingAndStandaloneUnconsciousHideOnlyTheUnconsciousSubtitle()
    {
        var anatomy = new RockhillVitalityComponent();
        var unconscious = RockhillCriticalOverlay.Describe(MobState.Critical, anatomy);
        Assert.That(unconscious.Dying, Is.False);
        Assert.That(RockhillCriticalOverlay.ShouldShowHint(unconscious.Hint), Is.False);

        anatomy.Health = FixedPoint2.Zero;
        var dying = RockhillCriticalOverlay.Describe(MobState.Critical, anatomy);
        Assert.That(dying.Dying, Is.True);
        Assert.That(RockhillCriticalOverlay.ShouldShowHint(dying.Hint), Is.False);

        Assert.That(RockhillCriticalOverlay.ShouldShowHint("rockhill-critical-crawl-and-whisper"), Is.True);
        Assert.That(RockhillCriticalOverlay.ShouldShowHint("rockhill-critical-whisper-only"), Is.True);
    }

    [Test]
    public void SurrenderDialogCentersInGameplayNotInTheHudAndClampsOnResize()
    {
        var screen = new Vector2(1080, 720);
        var pixelOrigin = new Vector2(16, 24);
        var panel = new Vector2(240, 120);
        var viewport = new UIBox2i(16, 24, 1216, 824);
        var position = DamageOverlaySystem.SurrenderDialogPosition(screen, pixelOrigin, 1.25f, viewport, panel);
        Assert.That(position.X + panel.X / 2f, Is.EqualTo(480f));
        Assert.That(position.Y, Is.GreaterThan(320f));

        var clamped = DamageOverlaySystem.SurrenderDialogPosition(new Vector2(250, 160),
            pixelOrigin, 1.25f, viewport, panel);
        Assert.That(clamped, Is.EqualTo(new Vector2(10, 40)));
    }

    [Test]
    public async Task SurrenderDialogDoesNothingUntilConfirmed()
    {
        await Server.WaitAssertion(() => Apply(SPlayer, "Poison", 100));
        await RunTicks(8);

        await Client.WaitAssertion(() => OpenAndClickSurrender("RockhillSurrenderStay"));
        await RunTicks(8);
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.GetComponent<MobStateComponent>(SPlayer).CurrentState, Is.EqualTo(MobState.Critical)));

        await Client.WaitAssertion(() => OpenAndClickSurrender("RockhillSurrenderConfirm"));
        await RunTicks(8);
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.GetComponent<MobStateComponent>(SPlayer).CurrentState, Is.EqualTo(MobState.Dead)));
    }

    private void OpenAndClickSurrender(string name)
    {
        var overlays = Client.System<DamageOverlaySystem>();
        typeof(DamageOverlaySystem).GetMethod("OpenSurrenderDialog", System.Reflection.BindingFlags.NonPublic |
            System.Reflection.BindingFlags.Instance)!.Invoke(overlays, null);
        var ui = Client.ResolveDependency<Robust.Client.UserInterface.IUserInterfaceManager>();
        var modal = ui.RootControl.ModalRoot.Children.Single(c => c.Name == "RockhillSurrenderDialog");
        Assert.That(modal.DesiredSize.X, Is.GreaterThan(0f), "The opened popup must be measured before positioning.");
        var origin = Robust.Client.UserInterface.Controls.PopupContainer.GetPopupOrigin(modal);
        Assert.That(origin.X, Is.EqualTo(Math.Max(0f, ui.RootControl.ModalRoot.Size.X - modal.DesiredSize.X) / 2f));
        var button = modal.Children.Single().Children.Single().Children.Last().Children
            .OfType<Robust.Client.UserInterface.Controls.Button>().Single(c => c.Name == name);
        button.Measure(new Vector2(120, 40));
        button.Arrange(UIBox2.FromDimensions(button.Position, new Vector2(120, 40)));
        var pos = new Robust.Shared.Map.ScreenCoordinates(button.GlobalPixelPosition + Vector2.One, button.ScreenCoordinates.Window);
        foreach (var (method, state) in new[]
                 {
                     ("KeyBindDown", Robust.Shared.Input.BoundKeyState.Down),
                     ("KeyBindUp", Robust.Shared.Input.BoundKeyState.Up),
                 })
        {
            var input = new Robust.Client.UserInterface.GUIBoundKeyEventArgs(Robust.Shared.Input.EngineKeyFunctions.UIClick,
                state, pos, true, Vector2.One, Vector2.One);
            typeof(Robust.Client.UserInterface.Controls.BaseButton).GetMethod(method, System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Instance)!.Invoke(button, new object[] { input });
        }

        Assert.That(modal.Parent, Is.Null);
    }

    [Test]
    public async Task SurrenderRejectsNotDyingWrongOwnerAndStaleEpisode()
    {
        await Server.WaitAssertion(() =>
        {
            var owner = SEntMan.GetComponent<Robust.Shared.Player.ActorComponent>(SPlayer).PlayerSession;
            var system = Server.System<Content.Server.Rockhill.RockhillSurrenderSystem>();
            var anatomy = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);

            Assert.That(system.TrySurrender(owner, SPlayer, anatomy.SurrenderEpisode), Is.False);
            Apply(SPlayer, "Asphyxiation", 76);
            Assert.That(SEntMan.GetComponent<MobStateComponent>(SPlayer).CurrentState, Is.EqualTo(MobState.Critical));
            Assert.That(anatomy.IsDying, Is.False);
            Assert.That(system.TrySurrender(owner, SPlayer, anatomy.SurrenderEpisode), Is.False);

            Apply(SPlayer, "Poison", 100);
            var first = anatomy.SurrenderEpisode;
            Assert.That(first, Is.Not.Zero);
            var other = SEntMan.SpawnAttachedTo("MobHuman", SEntMan.GetCoordinates(TargetCoords));
            Apply(other, "Poison", 100);
            var otherEpisode = SEntMan.GetComponent<RockhillVitalityComponent>(other).SurrenderEpisode;
            Assert.That(otherEpisode, Is.Not.Zero);
            Assert.That(system.TrySurrender(owner, other, otherEpisode), Is.False);

            Apply(SPlayer, "Poison", -100);
            Assert.That(anatomy.SurrenderEpisode, Is.Zero, "Losing the Dying marker invalidates the dialog while still critical.");
            Apply(SPlayer, "Poison", 100);
            var current = anatomy.SurrenderEpisode;
            Assert.That(current, Is.Not.Zero.And.Not.EqualTo(first));
            Assert.That(system.TrySurrender(owner, SPlayer, first), Is.False);
            Assert.That(SEntMan.GetComponent<MobStateComponent>(SPlayer).CurrentState, Is.EqualTo(MobState.Critical));
            Assert.That(system.TrySurrender(owner, SPlayer, current), Is.True);
            Assert.That(SEntMan.GetComponent<MobStateComponent>(SPlayer).CurrentState, Is.EqualTo(MobState.Dead));
            Assert.That(system.TrySurrender(owner, SPlayer, current), Is.False);
        });
    }

    [Test]
    public void DeathCardKeepsOriginalTimingAndAspectRatio()
    {
        Assert.That(RockhillGameOverScreen.FrameAt(0d, false).Opacity, Is.Zero);
        Assert.That(RockhillGameOverScreen.FrameAt(1.5d, false).Opacity, Is.EqualTo(0.5f));
        Assert.That(RockhillGameOverScreen.FrameAt(3d, false).Opacity, Is.EqualTo(1f));
        Assert.That(RockhillGameOverScreen.FrameAt(10d, false).Opacity, Is.EqualTo(1f));
        Assert.That(RockhillGameOverScreen.FrameAt(11.5d, false).Opacity, Is.EqualTo(0.5f));
        Assert.That(RockhillGameOverScreen.FrameAt(13d, false).Opacity, Is.Zero);
        Assert.That(RockhillGameOverScreen.FrameAt(0.06d, false).Frame, Is.EqualTo(1));
        Assert.That(RockhillGameOverScreen.FrameAt(0.06d, true), Is.EqualTo((0.06f, 1)));
        Assert.That(RockhillGameOverScreen.FrameAt(0.11d, true), Is.EqualTo((0.11f, 0)));
        Assert.That(RockhillGameOverScreen.FrameAt(0d, true), Is.EqualTo((0f, 0)));
        Assert.That(RockhillGameOverScreen.FrameAt(0.5d, true), Is.EqualTo((0.5f, 0)));
        Assert.That(RockhillGameOverScreen.FrameAt(1d, true), Is.EqualTo((1f, 0)));
        Assert.That(RockhillGameOverScreen.FrameAt(10d, true), Is.EqualTo((1f, 0)));
        Assert.That(RockhillGameOverScreen.FrameAt(10.5d, true), Is.EqualTo((0.5f, 0)));
        Assert.That(RockhillGameOverScreen.FrameAt(11d, true), Is.EqualTo((0f, 0)));
        Assert.That(RockhillGameOverScreen.ArtBounds(new Vector2(1920, 1080)),
            Is.EqualTo(new UIBox2(240, 0, 1680, 1080)));
        Assert.That(RockhillGameOverScreen.ArtBounds(new Vector2(640, 960)),
            Is.EqualTo(new UIBox2(0, 240, 640, 720)));
        var viewport = new UIBox2i(80, 20, 800, 500);
        var dying = RockhillCriticalOverlay.ArtBounds(viewport, dying: true);
        var unconscious = RockhillCriticalOverlay.ArtBounds(viewport, dying: false);
        Assert.That(dying.Width, Is.EqualTo(unconscious.Width * 1.2f).Within(0.001f));
        Assert.That(dying.Center, Is.EqualTo(unconscious.Center));
    }

    [Test]
    public async Task DyingAssetsKeepTheirNativeColorPulseAndNecraBobsInTheRaster()
    {
        await Client.WaitAssertion(() =>
        {
            var resources = Client.ResolveDependency<IResourceCache>();
            Image<Rgba32> ReadArt(string name)
            {
                using var file = resources.ContentFileRead(RockhillCriticalOverlay.ArtPath + name + ".png");
                return Image.Load<Rgba32>(file);
            }

            static int VisibleTop(Image<Rgba32> frame)
            {
                for (var y = 0; y < frame.Height; y++)
                for (var x = 0; x < frame.Width; x++)
                    if (frame[x, y].A > 0)
                        return y;
                return -1;
            }

            using var white = ReadArt("dying-0");
            using var red = ReadArt("dying-3");
            using var low = ReadArt("zeth-0");
            using var high = ReadArt("zeth-2");
            var p = Enumerable.Range(0, white.Width).First(x => white[x, 235].A > 0);
            Assert.That(white[p, 235], Is.EqualTo(new Rgba32(255, 255, 255, 255)));
            Assert.That(red[p, 235], Is.EqualTo(new Rgba32(255, 0, 0, 255)));
            Assert.That(VisibleTop(low), Is.EqualTo(189));
            Assert.That(VisibleTop(high), Is.EqualTo(187));
        });
    }

    [Test]
    public void DyingCyclesRestartAndWhiteRedPulseIsContinuous()
    {
        var clock = new RockhillDyingClock();
        var actor = new EntityUid(17);
        static TimeSpan Sec(double n) => TimeSpan.FromSeconds(n);
        Assert.That(clock.Advance(actor, Sec(42.15)), Is.EqualTo(TimeSpan.Zero));
        var viewport = new UIBox2i(260, 32, 1100, 512);
        var box = RockhillCriticalOverlay.ArtBounds(viewport, dying: true);
        Robust.Shared.Maths.Color Pulse(double seconds) =>
            RockhillCriticalOverlay.SampleDyingArt(viewport, box, Sec(seconds)).TitleColor;
        Assert.That(Pulse(0), Is.EqualTo(Robust.Shared.Maths.Color.White));
        Assert.That(Pulse(.45).G, Is.EqualTo(.5f).Within(.0001f));
        Assert.That(Pulse(.9), Is.EqualTo(Robust.Shared.Maths.Color.Red));
        Assert.That(Pulse(1.35).B, Is.EqualTo(.5f).Within(.0001f));
        Assert.That(Pulse(1.8), Is.EqualTo(Pulse(0)));
        Assert.That(Pulse(.201).G, Is.LessThan(Pulse(.200).G).And.GreaterThan(Pulse(.200).G - .01f));
        Assert.That(Pulse(1.799).G, Is.EqualTo(Pulse(1.801).G).Within(.0001f));
        Assert.That(clock.Advance(actor, Sec(42.85)).TotalSeconds, Is.EqualTo(.7).Within(.000001));
        clock.Advance(null, Sec(43));
        Assert.That(clock.Advance(actor, Sec(47)), Is.EqualTo(TimeSpan.Zero));
        Assert.That(clock.Advance(new EntityUid(18), Sec(48)), Is.EqualTo(TimeSpan.Zero));
    }

    [Test]
    public async Task DyingDrawSampleStillAnimatesWithBothClientAccessibilityOptionsOn()
    {
        await Client.WaitAssertion(() =>
        {
            var config = Client.ResolveDependency<IConfigurationManager>();
            var reduced = config.GetCVar(CCVars.ReducedMotion);
            var noFlash = config.GetCVar(CCVars.DisableFlashEffect);
            try
            {
                config.SetCVar(CCVars.ReducedMotion, true);
                config.SetCVar(CCVars.DisableFlashEffect, true);
                Assert.That(config.GetCVar(CCVars.ReducedMotion), Is.True);
                Assert.That(config.GetCVar(CCVars.DisableFlashEffect), Is.True);
                var viewport = new UIBox2i(260, 32, 1100, 512);
                var box = RockhillCriticalOverlay.ArtBounds(viewport, dying: true);
                var first = RockhillCriticalOverlay.SampleDyingArt(viewport, box, TimeSpan.Zero);
                var later = RockhillCriticalOverlay.SampleDyingArt(viewport, box, TimeSpan.FromSeconds(.75));
                Assert.That(first.TitleColor.G, Is.EqualTo(1f));
                Assert.That(later.TitleColor.G, Is.GreaterThan(0f).And.LessThan(.1f));
                Assert.That(later.TitleColor.A, Is.EqualTo(1f));
                Assert.That(later.IconBounds.Top, Is.LessThan(first.IconBounds.Top - 5f));
            }
            finally
            {
                config.SetCVar(CCVars.ReducedMotion, reduced);
                config.SetCVar(CCVars.DisableFlashEffect, noFlash);
            }
        });
    }

    [Test]
    public void NecraFloatsVisiblyAboveTitleAndReservesOnlyTheArtRegionFromFloatingChat()
    {
        var bounds = new UIBox2i(260, 32, 1100, 512);
        var title = RockhillCriticalOverlay.ArtBounds(bounds, dying: true);
        UIBox2 Bob(double seconds) =>
            RockhillCriticalOverlay.FloatingNecraArtBounds(bounds, title, TimeSpan.FromSeconds(seconds));
        var low = Bob(0);
        var mid = Bob(.4);
        var high = Bob(.8);
        Assert.That(low.Top - high.Top, Is.GreaterThanOrEqualTo(7.9f));
        Assert.That(mid.Top, Is.LessThan(low.Top).And.GreaterThan(high.Top));
        Assert.That(Bob(1.6), Is.EqualTo(low));
        Assert.That(Bob(.401).Top, Is.LessThan(Bob(.400).Top).And.GreaterThan(Bob(.400).Top - .1f));
        Assert.That(Bob(1.2).Top, Is.EqualTo(mid.Top).Within(.001f));
        Assert.That(Bob(1.201).Top, Is.GreaterThan(Bob(1.200).Top).And.LessThan(Bob(1.200).Top + .1f));
        Assert.That(Bob(1.599).Top, Is.EqualTo(Bob(1.601).Top).Within(.001f));
        Assert.That(low.Top + low.Height * (221f / 480f), Is.LessThan(title.Top + title.Height * (235f / 480f)));

        static UIBox2 Near(Vector2 point) => UIBox2.FromDimensions(point - new Vector2(25, 5), new Vector2(50, 10));
        var necra = high.TopLeft + high.Size * new Vector2(239f / 480f, 200f / 480f);
        var dying = title.TopLeft + title.Size * new Vector2(242f / 480f, 244f / 480f);
        Assert.That(RockhillCriticalOverlay.BubbleOverlapsDyingArt(bounds, Near(necra)), Is.True);
        Assert.That(RockhillCriticalOverlay.BubbleOverlapsDyingArt(bounds, Near(dying)), Is.True);
        Assert.That(RockhillCriticalOverlay.BubbleOverlapsDyingArt(bounds, Near(necra + new Vector2(200, 0))), Is.False);

        var tiny = new UIBox2i(20, 15, 500, 105);
        var tinyTitle = RockhillCriticalOverlay.ArtBounds(tiny, dying: true);
        var tinyHigh = RockhillCriticalOverlay.FloatingNecraArtBounds(tiny, tinyTitle, TimeSpan.FromSeconds(.8));
        Assert.That(tinyHigh.Top + tinyHigh.Height * (187f / 480f), Is.GreaterThanOrEqualTo(tiny.Top + 3.99f));
    }

    [Test]
    public void NecraGrowsUpFromItsExistingFootWithoutMovingTheDyingTitle()
    {
        const float foot = 221f / 480f;
        const float head = 187f / 480f;
        const float titleTop = 235f / 480f;
        foreach (var viewport in new[] { new UIBox2i(80, 20, 800, 500), new UIBox2i(0, 0, 480, 277) })
        {
            var title = RockhillCriticalOverlay.ArtBounds(viewport, dying: true);
            var icon = RockhillCriticalOverlay.NecraArtBounds(viewport, title);
            Assert.That(icon.Width, Is.EqualTo(title.Width * 1.7f).Within(0.001f));
            Assert.That(icon.Top + icon.Height * foot, Is.EqualTo(title.Top + title.Height * foot).Within(0.001f));
            Assert.That(icon.Top + icon.Height * foot, Is.LessThan(title.Top + title.Height * titleTop));
            Assert.That(icon.Top + icon.Height * head, Is.GreaterThanOrEqualTo(viewport.Top + 4f));
        }

        var shortViewport = new UIBox2i(0, 0, 480, 90);
        var shortTitle = RockhillCriticalOverlay.ArtBounds(shortViewport, dying: true);
        var reducedIcon = RockhillCriticalOverlay.NecraArtBounds(shortViewport, shortTitle);
        Assert.That(reducedIcon.Width, Is.LessThan(shortTitle.Width * 1.7f));
        Assert.That(reducedIcon.Top + reducedIcon.Height * head, Is.EqualTo(4f).Within(0.001f));
    }

    [Test]
    public async Task SoftCriticalCrawlsAndCanWhisperButCannotStandAttackOrSpeakNormally()
    {
        await AddAtmosphere();
        Vector2 start = default;
        await Server.WaitAssertion(() =>
        {
            Apply(SPlayer, "Poison", 110);
            var body = SEntMan.GetComponent<MobStateComponent>(SPlayer);
            var vitality = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
            var blocker = Server.System<ActionBlockerSystem>();
            var standing = Server.System<StandingStateSystem>();
            Assert.That(body.CurrentState, Is.EqualTo(MobState.Critical));
            Assert.That(vitality.SoftCritical, Is.True);
            Assert.That(blocker.CanMove(SPlayer), Is.True);
            Assert.That(standing.IsDown(SPlayer), Is.True);
            Assert.That(standing.Stand(SPlayer), Is.False);
            Assert.That(blocker.CanAttack(SPlayer), Is.False);
            Assert.That(blocker.CanSpeak(SPlayer), Is.False);
            Assert.That(blocker.CanSpeak(SPlayer, localWhisper: true), Is.True);

            SEntMan.EnsureComponent<TestListenerComponent>(SPlayer);
            var chat = Server.System<ChatSystem>();
            chat.TrySendInGameICMessage(SPlayer, "ordinary-voice", InGameICChatType.Speak, hideChat: false);
            chat.TrySendInGameICMessage(SPlayer, ";radio-voice", InGameICChatType.Speak, hideChat: false);
            chat.TrySendInGameICMessage(SPlayer, ": invalid-radio-prefix", InGameICChatType.Speak, hideChat: false);
            chat.TrySendInGameICMessage(SPlayer, "soft-whisper", InGameICChatType.Whisper, hideChat: false);
            var messages = GetEvents<EntitySpokeEvent>(SPlayer).Select(ev => ev.Message.ToLowerInvariant()).ToArray();
            Assert.That(messages, Has.Length.EqualTo(1));
            Assert.That(messages[0], Does.Contain("soft-whisper"));

            var speed = SEntMan.GetComponent<MovementSpeedModifierComponent>(SPlayer);
            Assert.That(speed.CurrentWalkSpeed, Is.LessThan(speed.BaseWalkSpeed / 2));
            start = SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates.Position;
        });

        await RunTicks(8);
        await Client.WaitAssertion(() =>
            Assert.That(CEntMan.GetComponent<RockhillVitalityComponent>(CPlayer).SoftCritical, Is.True));
        await Move(DirectionFlag.East, 0.8f);
        await Server.WaitAssertion(() =>
        {
            var end = SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates.Position;
            Assert.That(Vector2.Distance(start, end), Is.GreaterThan(0.08f), "Real movement input crawls while lying down.");
            Assert.That(Server.System<StandingStateSystem>().IsDown(SPlayer), Is.True);
        });
    }

    [Test]
    public async Task DeepCriticalAndIndependentCollapseStayUnconsciousWhileTreatmentRestoresCrawling()
    {
        await AddAtmosphere();
        await Server.WaitAssertion(() =>
        {
            var state = SEntMan.GetComponent<MobStateComponent>(SPlayer);
            var vitality = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
            var blocker = Server.System<ActionBlockerSystem>();

            Apply(SPlayer, "Poison", 110);
            Assert.That(vitality.SoftCritical, Is.True);
            Apply(SPlayer, "Poison", 40);
            Assert.That(state.CurrentState, Is.EqualTo(MobState.Critical));
            Assert.That(vitality.SoftCritical, Is.False);
            Assert.That(blocker.CanMove(SPlayer), Is.False);
            Assert.That(blocker.CanSpeak(SPlayer, localWhisper: true), Is.False);

            Apply(SPlayer, "Poison", -40);
            Assert.That(vitality.SoftCritical, Is.True);
            Assert.That(blocker.CanMove(SPlayer), Is.True);
            Apply(SPlayer, "Asphyxiation", 80);
            Assert.That(vitality.SoftCritical, Is.False);
            Assert.That(blocker.CanSpeak(SPlayer, localWhisper: true), Is.False);
            Apply(SPlayer, "Asphyxiation", -80);
            Assert.That(vitality.SoftCritical, Is.True);

            var blood = Server.System<BloodstreamSystem>();
            blood.TryRegulateBloodLevel(SPlayer, 500, referenceFactor: 0.10f);
            Server.System<Content.Shared.Mobs.Systems.MobThresholdSystem>().VerifyThresholds(SPlayer);
            Assert.That(vitality.SoftCritical, Is.False);
            Assert.That(blocker.CanMove(SPlayer), Is.False);
            blood.TryRegulateBloodLevel(SPlayer, 500, referenceFactor: 1f);
            Server.System<Content.Shared.Mobs.Systems.MobThresholdSystem>().VerifyThresholds(SPlayer);
            Assert.That(vitality.SoftCritical, Is.True);

            Apply(SPlayer, "Poison", 90);
            Assert.That(state.CurrentState, Is.EqualTo(MobState.Dead));
            Assert.That(vitality.SoftCritical, Is.False);
            Assert.That(blocker.CanMove(SPlayer), Is.False);
            Assert.That(blocker.CanSpeak(SPlayer, localWhisper: true), Is.False);

            var dwarf = SEntMan.SpawnAttachedTo("MobDwarf", SEntMan.GetCoordinates(TargetCoords));
            Apply(dwarf, "Blunt", 110);
            Assert.That(SEntMan.HasComponent<RockhillVitalityComponent>(dwarf), Is.False);
            Assert.That(blocker.CanMove(dwarf), Is.False);
            Assert.That(blocker.CanSpeak(dwarf, localWhisper: true), Is.False);
        });
    }

    [Test]
    public async Task AHeavyOrdinaryImpactDoesNotGrantAdrenaline()
    {
        await Server.WaitAssertion(() =>
        {
            var anatomy = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
            anatomy.ScopedMeleeZone = RockhillHitZone.Head;
            Apply(SPlayer, "Blunt", 145);
            anatomy.ScopedMeleeZone = null;
            Assert.That(SEntMan.GetComponent<MobStateComponent>(SPlayer).CurrentState, Is.EqualTo(MobState.Critical));
            Assert.That(anatomy.SoftCritical, Is.False);
            Assert.That(Server.System<StatusEffectsSystem>().TryGetStatusEffect(SPlayer, "StatusEffectAdrenaline", out _),
                Is.False);
            var alerts = Server.System<AlertsSystem>();
            Assert.That(alerts.IsShowingAlert(SPlayer, "Adrenaline"), Is.False);
            Assert.That(alerts.IsShowingAlert(SPlayer, "HumanCrit"), Is.True, "The genuine critical warning is not suppressed.");
        });
    }
}
