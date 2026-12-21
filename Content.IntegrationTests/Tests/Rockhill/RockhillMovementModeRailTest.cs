using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using Content.Client.UserInterface.Screens;
using Content.Client.UserInterface.Systems.Rockhill;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.Rockhill;
using Content.Shared.Rockhill;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Configuration;
using Robust.Shared.Input;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillMovementModeRailTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [Test]
    public async Task RailCyclesNativeRunAndSneakAndRetainsClickedModeAfterHeldAlt()
    {
        await AddAtmosphere();
        await RunSeconds(0.35f);
        var alt = new KeyEventArgs(Keyboard.Key.Alt, false, true, false, false, false, 226);
        var cfg = Client.ResolveDependency<IConfigurationManager>();
        var oldHold = false;
        var oldEnabled = false;
        await Client.WaitPost(() =>
        {
            oldHold = cfg.GetCVar(RockhillMovementCVars.HoldSprint);
            oldEnabled = InputManager.Enabled;
            cfg.SetCVar(RockhillMovementCVars.HoldSprint, true);
            InputManager.Enabled = true;
        });
        try
        {
            await CheckArt(false, false);
            await Client.WaitAssertion(() => Click(Button(Rail(), "sprint")));
            await RunSeconds(0.35f);
            await CheckModes(true, false);
            await CheckArt(true, false);

            await Client.WaitPost(() => InputManager.KeyDown(alt));
            await RunTicks(5);
            await Client.WaitPost(() => InputManager.KeyUp(alt));
            await RunTicks(5);
            await CheckModes(true, false);
            await CheckArt(true, false);

            await Client.WaitAssertion(() => Click(Button(Rail(), "sneak")));
            await RunSeconds(0.35f);
            await CheckModes(false, true);
            await CheckArt(false, true);

            await Client.WaitAssertion(() => Click(Button(Rail(), "sneak")));
            await RunSeconds(0.35f);
            await CheckModes(false, false);
            await CheckArt(false, false);
        }
        finally
        {
            await Client.WaitPost(() =>
            {
                InputManager.KeyUp(alt);
                InputManager.Enabled = oldEnabled;
                cfg.SetCVar(RockhillMovementCVars.HoldSprint, oldHold);
            });
        }
    }

    private Task CheckModes(bool run, bool sneak) => Server.WaitAssertion(() =>
    {
        Assert.That(SComp<RockhillSprintComponent>(SPlayer).Active, Is.EqualTo(run));
        Assert.That(SComp<RockhillSneakComponent>(SPlayer).Active, Is.EqualTo(sneak));
    });

    private Task CheckArt(bool run, bool sneak) => Client.WaitAssertion(() =>
    {
        var rail = Rail();
        rail.RefreshMovementModes();
        CheckButton("sprint", run, 4);
        CheckButton("sneak", sneak, 6);

        void CheckButton(string mode, bool active, int count)
        {
            var glyph = Button(rail, mode).Children.OfType<TextureRect>().Single();
            Assert.That(glyph.Texture, Is.TypeOf<AtlasTexture>());
            var atlas = (AtlasTexture) glyph.Texture!;
            Assert.That(atlas.Height, Is.EqualTo(16));
            var cache = Client.ResolveDependency<IResourceCache>();
            var idle = ReadArt($"{mode}0");
            Assert.That(idle.Red, Is.False, "The off-state crop should stay dark.");
            if (!active)
            {
                Assert.That(atlas.SourceTexture, Is.SameAs(idle.Texture));
                return;
            }

            Assert.That(ReadArt($"{mode}1-0").Red, Is.False, "The native opening frame is unsuitable for indicating active.");
            var pulse = mode == "sprint"
                ? Enumerable.Range(0, 24).Select(i => i % 8 == 0 ? $"sprint1-{i / 8 + 1}" : $"sprint-pulse/{i}")
                : Enumerable.Range(1, count - 1).Select(i => $"sneak1-{i}");
            var art = pulse.Select(ReadArt).ToArray();
            Assert.That(art.All(frame => frame.Red), Is.True);
            if (mode == "sprint")
                for (var i = 0; i < art.Length; i++)
                {
                    var step = PixelDifference(art[i].Pixels, art[(i + 1) % art.Length].Pixels);
                    var nativeIndex = i / 8 * 8;
                    var originalStep = PixelDifference(art[nativeIndex].Pixels, art[(nativeIndex + 8) % art.Length].Pixels);
                    Assert.That(step, Is.InRange(1, originalStep / 3), $"RUN abrupt at frame {i} including the loop boundary.");
                }

            var redFrames = art.Select(frame => frame.Texture).ToHashSet();
            var seen = new HashSet<Texture>();
            for (var i = 0; i <= 210; i++)
            {
                var source = ((AtlasTexture) glyph.Texture!).SourceTexture;
                Assert.That(redFrames, Does.Contain(source), $"Active {mode} was dark at step {i}.");
                seen.Add(source);
                rail.AdvanceMovementModeArt(0.01f);
            }

            Assert.That(seen, Is.EquivalentTo(redFrames), "All visible animation phases should remain in use.");

            static int PixelDifference(Rgba32[] a, Rgba32[] b) => a.Zip(b, (x, y) =>
                Math.Abs(x.R * x.A - y.R * y.A) + Math.Abs(x.G * x.A - y.G * y.A) +
                Math.Abs(x.B * x.A - y.B * y.A) + 255 * Math.Abs(x.A - y.A)).Sum();

            (Texture Texture, bool Red, Rgba32[] Pixels) ReadArt(string name)
            {
                var resource = $"/Textures/Rockhill/Hud/redmoon/{name}.png";
                var texture = cache.GetResource<TextureResource>(resource).Texture;
                using var file = cache.ContentFileRead(resource);
                using var image = Image.Load<Rgba32>(file);
                var top = mode == "sprint" ? 0 : 16;
                var pixels = new Rgba32[32 * 16];
                var red = false;
                for (var y = top; y < top + 16; y++)
                for (var x = 0; x < 32; x++)
                {
                    var pixel = pixels[(y - top) * 32 + x] = image[x, y];
                    if (pixel.A > 80 && pixel.R >= 88 && pixel.R - pixel.G >= 40 && pixel.R - pixel.B >= 40)
                        red = true;
                }

                return (texture, red, pixels);
            }
        }
    });

    private RockhillRail Rail()
    {
        var screen = (InGameScreen) Client.ResolveDependency<IUserInterfaceManager>().ActiveScreen!;
        var host = screen is SeparatedChatGameScreen ? screen.FindControl<LayoutContainer>("WorldAndRail") : screen;
        return host.Children.OfType<RockhillRail>().Single();
    }

    private static ContainerButton Button(RockhillRail rail, string id) =>
        rail.FindControl<LayoutContainer>("Modes").Children.OfType<ContainerButton>().Single(x => x.Name == $"Mode_{id}");

    private static void Click(BaseButton button)
    {
        button.Measure(new Vector2(120, 40));
        button.Arrange(UIBox2.FromDimensions(button.Position, new Vector2(120, 40)));
        var point = new ScreenCoordinates(button.GlobalPixelPosition + Vector2.One, button.ScreenCoordinates.Window);
        foreach (var (name, state) in new[] { ("KeyBindDown", BoundKeyState.Down), ("KeyBindUp", BoundKeyState.Up) })
        {
            var args = new GUIBoundKeyEventArgs(EngineKeyFunctions.UIClick, state, point, true, Vector2.One, Vector2.One);
            typeof(BaseButton).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(button, new object[] { args });
        }
    }
}
