using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using Content.Client.Lobby;
using Content.Client.Lobby.UI;
using Content.Client.Lobby.UI.ProfileEditorControls;
using Content.IntegrationTests.Fixtures;
using Content.Shared.Humanoid;
using Content.Shared.Rockhill;
using Robust.Client.GameObjects;
using Robust.Client.Input;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Enums;
using Robust.Shared.GameObjects;
using Robust.Shared.Graphics.RSI;
using Robust.Shared.Input;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.IntegrationTests.Tests.Rockhill;

/// <summary>Regression for a missing/clipped female side silhouette in the real fitting view.</summary>
public sealed class RockhillFemaleTorsoPreviewTest : GameTest
{
    public override PoolSettings PoolSettings => new()
    {
        DummyTicker = false,
        InLobby = true,
        Connected = true,
        Map = string.Empty,
        Dirty = true,
    };

    private const string NativeParts = "/Textures/Rockhill/Mobs/Species/RedmoonHuman/parts.rsi";
    private const string NativeOutfit = "/Textures/Rockhill/Clothing/Civilian/tunic-trousers.rsi";
    private const string Silhouettes = "/Textures/Rockhill/Mobs/Species/RedmoonHuman/silhouettes.rsi";
    private const string OutfitLayer = "rockhill-civilian-outfit";

    [Test]
    public async Task FemaleFittingPreviewRetainsBothProfileViewsAndLayerAnchors()
    {
        await Server.WaitAssertion(() => Server.CfgMan.SetCVar(RockhillGameplayCVars.MedievalMode, true));
        await RunTicksSync(10);
        await Client.WaitAssertion(() =>
        {
            var ui = Client.ResolveDependency<IUserInterfaceManager>();
            var lobby = (LobbyGui) ui.ActiveScreen!;
            lobby.SwitchState(LobbyGui.LobbyGuiState.CharacterSetup);
            var editor = lobby.CharacterSetupState.Children.OfType<CharacterSetupGui>().Single();
            var profile = editor.FindControl<BoxContainer>("CharEditor").Children.OfType<HumanoidProfileEditor>().Single();
            profile.SetProfile(profile.Profile!.WithSex(Sex.Female), profile.CharacterSlot);
            var preview = profile.FindControl<ProfilePreviewSpriteView>("SpriteView");
            var nav = Descendants(profile).OfType<Button>().Single(c => c.Name == "RockhillNavBody");

            lobby.Measure(new Vector2(1280, 720));
            lobby.Arrange(UIBox2.FromDimensions(Vector2.Zero, new Vector2(1280, 720)));
            Click(nav);
            Assert.That(Descendants(profile).Single(c => c.Name == "RockhillPageBody").VisibleInTree, Is.True);
            Assert.That(preview.PreviewDummy, Is.Not.EqualTo(EntityUid.Invalid));

            var sprites = Client.System<SpriteSystem>();
            var cache = Client.ResolveDependency<IResourceCache>();
            var turn = profile.FindControl<Button>("SpriteRotateRight");

            var baselineAnchor = (Vector2.Zero, Vector2.Zero);
            var sideCoverage = new Dictionary<string, int>();
            foreach (var (shape, setting) in new[]
                     {
                         ("222", default(RockhillPrivateProfile)),
                         ("111", new RockhillPrivateProfile(0, 1, 1, 0, 0, 1)),
                         ("333", new RockhillPrivateProfile(0, 3, 3, 0, 0, 3)),
                         ("222", default(RockhillPrivateProfile)),
                     })
            {
                Assert.That(setting.Contour, Is.EqualTo(shape));
                preview.ApplySilhouette(setting);
                var uid = preview.PreviewDummy;
                var sprite = CEntMan.GetComponent<SpriteComponent>(uid);
                Assert.That(sprites.TryGetLayer((uid, sprite), HumanoidVisualLayers.Chest, out var chest, false), Is.True);
                Assert.That(sprites.TryGetLayer((uid, sprite), OutfitLayer, out var clothes, false), Is.True);
                Assert.That(clothes!.Visible, Is.True, "The fitting preview must remain clothed.");
                Assert.That(sprites.LayerGetDirections((uid, sprite), HumanoidVisualLayers.Chest), Is.EqualTo(RsiDirectionType.Dir4));
                Assert.That(sprites.LayerGetDirections((uid, sprite), OutfitLayer), Is.EqualTo(RsiDirectionType.Dir4));

                var bodyState = $"torso-f-{shape}";
                var outfitState = $"tunic-f-{shape}";
                var bodyPath = Silhouettes;
                var outfitPath = Silhouettes;
                Assert.That(sprites.LayerGetRsiState(uid, HumanoidVisualLayers.Chest, default).Name, Is.EqualTo(bodyState));
                Assert.That(sprites.LayerGetRsiState(uid, OutfitLayer, default).Name, Is.EqualTo(outfitState));
                Assert.That(chest!.ActualRsi, Is.SameAs(cache.GetResource<RSIResource>(bodyPath).RSI));
                Assert.That(clothes.ActualRsi, Is.SameAs(cache.GetResource<RSIResource>(outfitPath).RSI));

                if (shape == "222" && !sideCoverage.ContainsKey(shape))
                    baselineAnchor = (chest.Offset, clothes.Offset);
                Assert.That((chest.Offset, clothes.Offset), Is.EqualTo(baselineAnchor),
                    "Contour replacement must not move either anchor.");

                // Use the actual portrait rotation control rather than assigning a direction in the test.
                var directions = new HashSet<Direction>();
                for (var step = 0; step < 4; step++)
                {
                    Click(turn);
                    if (preview.OverrideDirection is { } direction)
                        directions.Add(direction);
                }
                Assert.That(directions, Is.EquivalentTo(new[] { Direction.North, Direction.South, Direction.East, Direction.West }));

                // Native RSI sheets use South/North/East/West row-major order and 32x32 anchors.
                // Inspect the exact currently selected source artwork in both profiles.
                using var bodyStream = cache.ContentFileRead($"{bodyPath}/{bodyState}.png");
                using var outfitStream = cache.ContentFileRead($"{outfitPath}/{outfitState}.png");
                using var body = Image.Load<Rgba32>(bodyStream);
                using var outfit = Image.Load<Rgba32>(outfitStream);
                AssertSheet(body);
                AssertSheet(outfit);
                if (shape == "222")
                    AssertNeutralKeepsNativeAnchors(cache, body, outfit);
                var totalSidePixels = 0;
                foreach (var frame in new[] { 2, 3 })
                {
                    var bodyPixels = 0;
                    var overlap = 0;
                    for (var y = 11; y < 24; y++)
                    {
                        var garmentRow = 0;
                        for (var x = 0; x < 32; x++)
                        {
                            var bodyOpaque = Alpha(body, frame, x, y) != 0;
                            var clothingOpaque = Alpha(outfit, frame, x, y) != 0;
                            if (bodyOpaque)
                                bodyPixels++;
                            if (clothingOpaque)
                                garmentRow++;
                            if (bodyOpaque && clothingOpaque)
                                overlap++;
                        }
                        Assert.That(garmentRow, Is.GreaterThanOrEqualTo(3),
                            $"{shape}: side {frame} has a visible gap through the clothed torso on row {y}.");
                    }
                    Assert.That(bodyPixels, Is.GreaterThan(35), $"{shape}: side {frame} torso is missing.");
                    Assert.That(overlap, Is.GreaterThan(bodyPixels * 0.7f),
                        $"{shape}: side {frame} tunic disconnected from native torso.");
                    totalSidePixels += bodyPixels;
                }
                if (sideCoverage.TryGetValue(shape, out var initial))
                    Assert.That(totalSidePixels, Is.EqualTo(initial));
                else
                    sideCoverage.Add(shape, totalSidePixels);
            }

            // A similarly named slot containing foreign clothing must not be overwritten.
            var dummy = preview.PreviewDummy;
            var spriteFinal = CEntMan.GetComponent<SpriteComponent>(dummy);
            Assert.That(sprites.LayerMapTryGet((dummy, spriteFinal), OutfitLayer, out var foreign, false), Is.True);
            const string foreignRsi = "/Textures/Rockhill/Clothing/Armor/steel-halfplate.rsi";
            sprites.LayerSetRsi((dummy, spriteFinal), foreign, new Robust.Shared.Utility.ResPath("Rockhill/Clothing/Armor/steel-halfplate.rsi"),
                "equipped-female-Human");
            preview.ApplySilhouette(new RockhillPrivateProfile(0, 3, 3, 0, 0, 3));
            Assert.That(sprites.LayerGetEffectiveRsi((dummy, spriteFinal), foreign),
                Is.SameAs(cache.GetResource<RSIResource>(foreignRsi).RSI));
            Assert.That(sprites.LayerGetRsiState(dummy, OutfitLayer, default).Name, Is.EqualTo("equipped-female-Human"));

            Assert.That(sideCoverage["111"], Is.LessThan(sideCoverage["222"]));
            Assert.That(sideCoverage["333"], Is.GreaterThan(sideCoverage["222"]));
        });
    }

    private static void AssertNeutralKeepsNativeAnchors(IResourceCache cache, Image<Rgba32> body, Image<Rgba32> outfit)
    {
        using var nativeBodyStream = cache.ContentFileRead($"{NativeParts}/torso_f.png");
        using var nativeOutfitStream = cache.ContentFileRead($"{NativeOutfit}/equipped-female-Human.png");
        using var nativeBody = Image.Load<Rgba32>(nativeBodyStream);
        using var nativeOutfit = Image.Load<Rgba32>(nativeOutfitStream);
        AssertSheet(nativeBody);
        AssertSheet(nativeOutfit);
        foreach (var (original, corrected) in new[] { (nativeBody, body), (nativeOutfit, outfit) })
        {
            for (var f = 0; f < 2; f++)
            for (var y = 0; y < 32; y++)
            for (var x = 0; x < 32; x++)
                Assert.That(Alpha(corrected, f, x, y), Is.EqualTo(Alpha(original, f, x, y)),
                    "Neutral correction must retain native front/back anchors.");

            foreach (var frame in new[] { 2, 3 })
            {
                var rowsChanged = 0;
                for (var y = 14; y <= 17; y++)
                {
                    var oldXs = Enumerable.Range(0, 32).Where(x => Alpha(original, frame, x, y) != 0).ToArray();
                    var newXs = Enumerable.Range(0, 32).Where(x => Alpha(corrected, frame, x, y) != 0).ToArray();
                    Assert.That(newXs, Is.Not.Empty);
                    Assert.That(frame == 2 ? newXs.First() : newXs.Last(),
                        Is.EqualTo(frame == 2 ? oldXs.First() : oldXs.Last()), "Rear side anchor moved.");
                    if (frame == 2 ? newXs.Last() != oldXs.Last() : newXs.First() != oldXs.First())
                        rowsChanged++;
                }
                Assert.That(rowsChanged, Is.GreaterThan(0), "Neutral profile needs a visible corrected front edge on both sides.");
            }
        }
    }

    private static void AssertSheet(Image<Rgba32> image)
    {
        Assert.That(image.Width % 32, Is.Zero);
        Assert.That(image.Height % 32, Is.Zero);
        Assert.That(image.Width / 32 * (image.Height / 32), Is.EqualTo(4));
    }

    private static byte Alpha(Image<Rgba32> image, int frame, int x, int y)
    {
        var columns = image.Width / 32;
        return image[frame % columns * 32 + x, frame / columns * 32 + y].A;
    }

    private static IEnumerable<Control> Descendants(Control parent)
    {
        foreach (var child in parent.Children)
        {
            yield return child;
            foreach (var nested in Descendants(child))
                yield return nested;
        }
    }

    private static void Click(BaseButton button)
    {
        typeof(BaseButton).GetMethod("MouseEntered", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(button, null);
        Send("KeyBindDown", BoundKeyState.Down);
        Send("KeyBindUp", BoundKeyState.Up);
        typeof(BaseButton).GetMethod("MouseExited", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(button, null);

        void Send(string method, BoundKeyState state)
        {
            var point = new ScreenCoordinates(button.GlobalPixelPosition + Vector2.One, button.ScreenCoordinates.Window);
            var args = new GUIBoundKeyEventArgs(EngineKeyFunctions.UIClick, state, point, true, Vector2.One, Vector2.One);
            typeof(BaseButton).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(button, new object[] { args });
        }
    }
}
