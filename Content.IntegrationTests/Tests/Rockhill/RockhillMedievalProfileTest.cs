using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using Content.Client.Lobby.UI.ProfileEditorControls;
using Robust.Shared.Input;
using Robust.Shared.Map;
using Content.Client.Lobby.UI;
using Content.Client.Lobby;
using Content.Client.Humanoid;
using Content.Client.Lobby.UI.Roles;
using Content.Shared.Body;
using Robust.Shared.Localization;
using Content.Client.UserInterface.Controls;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Shared.Graphics.RSI;
using Robust.Client.GameObjects;
using Robust.Client.Input;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Maths;
using Content.IntegrationTests.Fixtures;
using Content.Client.GameTicking;
using Content.Server.GameTicking;
using Content.Shared.CCVar;
using Content.Shared.GameTicking;
using Content.Shared.GameTicking.Prototypes;
using Content.Shared.Humanoid;
using Content.Shared.Maps;
using Content.Shared.Preferences;
using Content.Shared.Rockhill;
using Content.Shared.Roles;
using Content.Shared.Spawners.Components;
using Content.Shared.Station.Systems;
using Robust.Shared.ContentPack;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillMedievalProfileTest : GameTest
{
    public override PoolSettings PoolSettings => new()
    {
        DummyTicker = false,
        InLobby = true,
        Connected = true,
        Map = string.Empty, // No synthetic test map override; round selection uses the configured pool.
        Dirty = true,
    };

    [Test]
    public async Task MarkingGridKeepsAColumnWhenNarrow()
    {
        await Client.WaitAssertion(() =>
        {
            foreach (var compact in new[] { false, true })
            {
                var picker = new LayerMarkingPicker(new MarkingsViewModel(), "Head", HumanoidVisualLayers.Hair,
                    new Dictionary<string, Content.Shared.Humanoid.Markings.MarkingPrototype>(), compact);
                var grid = picker.FindControl<GridContainer>("Items");
                foreach (var width in new[] { 1100, 240, 1, 1100 })
                {
                    var size = new Vector2(width, 360);
                    picker.Measure(size);
                    picker.Arrange(UIBox2.FromDimensions(Vector2.Zero, size));
                    Assert.That(grid.Columns, Is.EqualTo(width == 1100 ? (compact ? 3 : 2) : 1));
                }
            }
        });
    }

    [Test]
    public void PrivateProfileFailsClosed()
    {
        var value = new RockhillPrivateProfile(4, 3, 1, 2, 5, 3);
        Assert.That(value.Contour, Is.EqualTo("331"));
        Assert.That(RockhillPrivateProfile.Parse("1\nAda\n23125", "Ada", 18).Contour, Is.EqualTo("321"));
        Assert.That(RockhillPrivateProfile.Parse("2\nAda\n231259", "Ada", 18), Is.EqualTo(default(RockhillPrivateProfile)));
        Assert.That(RockhillPrivateProfile.Parse(value.Encode("Ada"), "Ada", 18), Is.EqualTo(value));
        foreach (var data in new[] { null, "", "1\nAda\n43128", "1\nAda\n59123", "1\nAda\n4312", "2\nAda\n43125", "1\nAda\n4312X" })
            Assert.That(RockhillPrivateProfile.Parse(data, "Ada", 18), Is.EqualTo(default(RockhillPrivateProfile)));
    }

    [Test]
    public async Task LocalPresetStartsOnlyRoguestestAndSpawnsTheReadyHuman()
    {
        var ticker = Server.System<ServerGameTicker>();
        await Server.WaitAssertion(() =>
        {
            var resources = Server.ResolveDependency<IResourceManager>();
            using var profile = resources.ContentFileRead("/ConfigPresets/rockhill-medieval.toml");
            var cfg = Server.CfgMan;
            // Validate known keys, then check the real effective values (the engine returns an empty touched set).
            var keys = cfg.ValidateTomlStream(profile);
            Assert.That(keys, Does.Contain(RockhillGameplayCVars.MedievalMode.Name));
            Assert.That(keys.All(cfg.IsCVarRegistered), Is.True);
            // The fixture connects before loading the preset; explicitly replicate this runtime change.
            cfg.SetCVar(RockhillGameplayCVars.MedievalMode, true);
            profile.Position = 0;
            cfg.LoadDefaultsFromTomlStream(profile);
            Assert.That(cfg.GetCVar(RockhillGameplayCVars.MedievalMode), Is.True);
            Assert.That(cfg.GetCVar(CCVars.GameLobbyDefaultPreset), Is.EqualTo("RockhillMedieval"));
            Assert.That(cfg.GetCVar(CCVars.GameMapPool), Is.EqualTo("RockhillMedievalMapPool"));
            Assert.That(cfg.GetCVar(CCVars.GameLobbyFallbackEnabled), Is.False);
            Assert.That(cfg.GetCVar(CCVars.EventsEnabled), Is.False);
            Assert.That(cfg.GetCVar(CCVars.EmergencyShuttleEnabled), Is.False);
            Assert.That(cfg.GetCVar(CCVars.EmergencyShuttleAutoCallTime), Is.Zero);
            Assert.That(SProtoMan.Index<GameMapPoolPrototype>("RockhillMedievalMapPool").Maps
                .Select(map => map.Id), Is.EqualTo(new[] { "RockhillRogueTest" }));

            // Reset through the production round flow, which reselects the configured default preset.
            ticker.SetGamePreset((GamePresetPrototype?) null, resetDelay: 0);
            ticker.RestartRound();
            Assert.That(ticker.Preset!.ID, Is.EqualTo("RockhillMedieval"));
            Assert.That(ticker.Preset!.Rules, Is.Empty);
            Assert.That(ticker.IsMapEligible(SProtoMan.Index<GameMapPrototype>("Dev")), Is.False);
        });

        await RunTicksSync(10);
        await Client.WaitAssertion(() =>
        {
            var ui = Client.ResolveDependency<IUserInterfaceManager>();
            var lobby = (LobbyGui) ui.ActiveScreen!;
            Assert.That(lobby.ReadyButton.Parent?.Name, Is.EqualTo("MedievalReadyDock"));
            var input = Client.ResolveDependency<IInputManager>();
            var previousInputEnabled = input.Enabled;
            var chatKey = new KeyEventArgs(Keyboard.Key.T, false, false, false, false, false, 23);
            try
            {
                input.Enabled = true;
                input.KeyDown(chatKey);
                input.KeyUp(chatKey);
            }
            finally
            {
                input.Enabled = previousInputEnabled;
            }
            var liveChat = lobby.Chat;
            var chatDock = lobby.FindControl<BoxContainer>("MedievalChatDock");
            Assert.That(chatDock.Visible, Is.True);
            Assert.That(ui.KeyboardFocused, Is.SameAs(liveChat.ChatInput.Input));
            liveChat.ChatInput.Input.ReleaseKeyboardFocus();

            // Open the real news window while the persistent lobby chat stays docked.
            var projectNews = lobby.OpenProjectNews();
            Assert.That(projectNews.IsOpen, Is.True);
            Assert.That(projectNews.Contents.Children.OfType<ScrollContainer>().Single().Children
                .OfType<BoxContainer>().Single().ChildCount, Is.EqualTo(4));
            Assert.That(lobby.Chat, Is.SameAs(liveChat));
            Assert.That(liveChat.Parent, Is.SameAs(chatDock));
            Assert.That(chatDock.Visible, Is.True);
            projectNews.Close();
            liveChat.Focus();
            Assert.That(ui.KeyboardFocused, Is.SameAs(liveChat.ChatInput.Input));
            liveChat.ChatInput.Input.ReleaseKeyboardFocus();
            lobby.SwitchState(LobbyGui.LobbyGuiState.CharacterSetup);
            var editor = lobby.CharacterSetupState.Children.OfType<CharacterSetupGui>().Single();
            var actions = (StripeBack) lobby.ReadyButton.Parent!.Parent!;
            Assert.That(actions.HasTopEdge, Is.False);
            Assert.That(actions.HasBottomEdge, Is.False);
            actions.ForceRunStyleUpdate();
            Assert.That(actions.TryGetStyleProperty<StyleBox>(StripeBack.StylePropertyBackground, out var strip), Is.True);
            Assert.That(strip, Is.TypeOf<StyleBoxFlat>());
            var profile = editor.FindControl<BoxContainer>("CharEditor").Children.OfType<HumanoidProfileEditor>().Single();
            var tabs = profile.FindControl<TabContainer>("TabContainer");
            var portrait = profile.FindControl<PanelContainer>("PortraitFrame");
            var matte = profile.FindControl<RockhillPortraitMatte>("PortraitMatte");
            var preview = profile.FindControl<ProfilePreviewSpriteView>("SpriteView");
            var left = profile.FindControl<RockhillPortraitRotateButton>("SpriteRotateLeft");
            var right = profile.FindControl<RockhillPortraitRotateButton>("SpriteRotateRight");
            Assert.That(matte.Visible, Is.True);
            Assert.That(portrait.MinSize.Y, Is.EqualTo(218));
            Assert.That(preview.Scale.X, Is.GreaterThanOrEqualTo(5));
            Assert.That(left.StyleClasses, Does.Not.Contain("OpenRight"));
            Assert.That(right.StyleClasses, Does.Not.Contain("OpenLeft"));
            AssertArrowColor(left, "#29201D");
            AssertArrowColor(right, "#29201D");
            var close = editor.FindControl<Button>("CloseButton");
            Assert.That(tabs.VisibleInTree, Is.False);
            var navigation = Find<BoxContainer>(profile, "RockhillEditorNavigation");
            var fields = Find<BoxContainer>(profile, "RockhillEditorFields");
            var footer = Find<BoxContainer>(profile, "RockhillEditorFooter");
            var saveBack = Find<Button>(footer, "RockhillSaveBack");
            var navigationButtons = navigation.Children.OfType<Button>().ToArray();
            Assert.That(navigationButtons.Length, Is.EqualTo(9));
            var navigationIcons = navigationButtons.Select(button => Find<TextureRect>(button, "RockhillNavIcon")).ToArray();
            Assert.That(navigationIcons.All(icon => icon.Texture is { Size: { X: 16, Y: 16 } }), Is.True);
            Assert.That(navigationIcons.Select(icon => icon.Texture).Distinct().Count(), Is.EqualTo(9));
            Assert.That(navigationButtons.All(button => !string.IsNullOrWhiteSpace(button.Text)), Is.True);
            Assert.That(navigationIcons.All(icon => icon.MouseFilter == Control.MouseFilterMode.Ignore), Is.True);
            Assert.That(Find<PanelContainer>(Find<Button>(navigation, "RockhillNavGeneral"), "RockhillNavSelection").Modulate.A,
                Is.EqualTo(1f));
            Assert.That(Descendants(profile).OfType<ProfilePreviewSpriteView>().Count(), Is.EqualTo(1));
            var roster = editor.FindControl<ScrollContainer>("CharacterRoster");
            Assert.That(roster.Visible, Is.False);

            foreach (var size in new[] { new Vector2(1024, 640), new Vector2(1280, 720), new Vector2(1920, 1080) })
            {
                lobby.Measure(size);
                lobby.Arrange(UIBox2.FromDimensions(Vector2.Zero, size));
                foreach (var control in new Control[] { navigation, fields, footer, saveBack, close, portrait, left, right, lobby.ReadyButton, lobby.ObserveButton }.Concat(navigationIcons))
                {
                    Assert.That(control.Width, Is.GreaterThan(0), control.Name);
                    Assert.That(control.GlobalPosition.X, Is.InRange(0, size.X - control.Width), control.Name);
                    Assert.That(control.GlobalPosition.Y, Is.InRange(0, size.Y - control.Height), control.Name);
                }
            }

            typeof(BaseButton).GetMethod("MouseEntered", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(left, null);
            AssertArrowColor(left, "#433029");
            typeof(BaseButton).GetMethod("MouseExited", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(left, null);
            left.GrabKeyboardFocus();
            Assert.That(left.StyleClasses, Does.Contain(RockhillPortraitRotateButton.Focused));
            AssertArrowColor(left, "#382923");
            var original = preview.OverrideDirection;
            typeof(BaseButton).GetMethod("MouseEntered", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(left, null);
            SendClick(left, "KeyBindDown", BoundKeyState.Down);
            AssertArrowColor(left, "#4F2E26");
            SendClick(left, "KeyBindUp", BoundKeyState.Up);
            typeof(BaseButton).GetMethod("MouseExited", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(left, null);
            var turned = preview.OverrideDirection;
            Assert.That(turned, Is.Not.EqualTo(original));
            SendClick(right, "KeyBindDown", BoundKeyState.Down);
            SendClick(right, "KeyBindUp", BoundKeyState.Up);
            Assert.That(preview.OverrideDirection, Is.Not.EqualTo(turned));
            left.Disabled = true;
            AssertArrowColor(left, "#211B18");
            left.Disabled = false;
            left.ReleaseKeyboardFocus();

            Click(editor.FindControl<Button>("RosterButton"));
            Assert.That(roster.Visible, Is.True);
            Click(editor.FindControl<Button>("RosterButton"));
            Assert.That(roster.Visible, Is.False);

            Click(Find<Button>(navigation, "RockhillNavHair"));
            Assert.That(Find<ScrollContainer>(fields, "RockhillPageHair").Visible, Is.True);
            var hairMarks = profile.FindControl<Control>("Markings");
            Assert.That(hairMarks.Parent!.Name, Is.EqualTo("RockhillFieldsHair"));
            var hairLayers = Descendants(hairMarks).OfType<LayerMarkingPicker>().Single();
            // OrderingItems also contains a duplicate of the randomly selected hairstyle.
            var hairOptions = Descendants(hairLayers.FindControl<ScrollContainer>("SelectionItems")).OfType<LayerMarkingItem>().ToArray();
            Assert.That(hairOptions.Length, Is.EqualTo(263));
            Assert.That(hairOptions.All(item => RockhillMedievalHair.IsNative(item.MarkingId.Id)), Is.True);
            var afro = hairOptions.Single(item => item.MarkingId.Id == "RockhillRedmoonHair_afro").FindControl<Button>("SelectButton");
            hairLayers.FindControl<LineEdit>("SearchBar").SetText(afro.Text!, invokeEvent: true);
            // Reproduce the next UI frame after changing both page and the search's visible items.
            for (Control? control = afro; control != null; control = control.Parent)
            {
                control.InvalidateMeasure();
                if (control == lobby)
                    break;
            }
            var hairLayoutSize = new Vector2(1280, 720);
            lobby.Measure(hairLayoutSize);
            lobby.Arrange(UIBox2.FromDimensions(Vector2.Zero, hairLayoutSize));
            Assert.That(afro.VisibleInTree && afro.Width > 0 && afro.Height > 0, Is.True);
            if (!afro.Pressed)
                Click(afro);
            Assert.That(afro.Pressed, Is.True);
            var bald = Descendants(hairLayers).OfType<Button>().Single(button => button.Name == "RockhillNativeBald");
            Click(bald);
            Assert.That(profile.Profile!.Appearance.Markings.Values
                .All(layers => !layers.TryGetValue(HumanoidVisualLayers.Hair, out var styles) || styles.Count == 0), Is.True);
            var beardButton = Find<Button>(navigation, "RockhillNavBeard");
            Click(beardButton);
            Assert.That(profile.FindControl<Control>("Markings").Parent!.Name, Is.EqualTo("RockhillFieldsBeard"));
            Assert.That(Find<PanelContainer>(beardButton, "RockhillNavSelection").Modulate.A, Is.EqualTo(1f));
            Assert.That(Find<PanelContainer>(Find<Button>(navigation, "RockhillNavHair"), "RockhillNavSelection").Modulate.A, Is.Zero);
            Click(Find<Button>(navigation, "RockhillNavFeatures"));
            var markingView = Find<BoxContainer>(fields, "RockhillFeaturesMarkingView");
            var traitView = Find<ScrollContainer>(fields, "RockhillFeaturesTraitsView");
            var featureMarks = Find<MarkingPicker>(markingView, "RockhillFeaturesMarkingPicker");
            var area = featureMarks.FindControl<OptionButton>("CompactArea");
            var areaTabs = featureMarks.FindControl<TabContainer>("OrganTabs");
            Assert.That(markingView.VisibleInTree, Is.True);
            Assert.That(traitView.VisibleInTree, Is.False);
            Assert.That(area.ItemCount, Is.GreaterThan(2));
            Assert.That(areaTabs.TabsVisible, Is.False);

            var torsoIndex = Enumerable.Range(0, area.ItemCount).Single(i =>
                area.GetItemMetadata(i) is ValueTuple<ProtoId<OrganCategoryPrototype>, HumanoidVisualLayers> pair &&
                pair.Item1.Id == "Torso" && pair.Item2 == HumanoidVisualLayers.Chest);
            // Give both the newly shown pane and its modal popup a layout pass before clicking.
            var editorSize = new Vector2(1280, 720);
            for (Control? control = area; control != null; control = control.Parent)
            {
                control.InvalidateMeasure();
                if (control == lobby)
                    break;
            }
            lobby.Measure(editorSize);
            lobby.Arrange(UIBox2.FromDimensions(Vector2.Zero, editorSize));
            Assert.That(area.Width, Is.GreaterThan(0));
            Click(area);
            var modalRoot = area.Root!.ModalRoot;
            modalRoot.Measure(editorSize);
            modalRoot.Arrange(UIBox2.FromDimensions(Vector2.Zero, editorSize));
            var areaOption = Descendants(area.OptionsScroll).OfType<Button>().ElementAt(torsoIndex);
            Assert.That(areaOption.VisibleInTree, Is.True);
            Assert.That(areaOption.Height, Is.GreaterThan(0));
            Click(areaOption);
            Assert.That(area.SelectedId, Is.EqualTo(area.GetItemId(torsoIndex)));
            var torso = (LayerMarkingPicker) areaTabs.GetChild(areaTabs.CurrentTab);
            var markingScroll = torso.FindControl<ScrollContainer>("SelectionItems");
            foreach (var size in new[] { new Vector2(1024, 640), new Vector2(1280, 720), new Vector2(1920, 1080) })
            {
                // The selected tab has just entered the layout tree; force the same
                // ancestor invalidation the UI layout queue applies on the next frame.
                var layoutPath = new List<Control>();
                for (Control? control = markingScroll; control != null; control = control.Parent)
                {
                    layoutPath.Add(control);
                    control.InvalidateMeasure();
                    if (control == lobby)
                        break;
                }

                lobby.Measure(size);
                lobby.Arrange(UIBox2.FromDimensions(Vector2.Zero, size));
                Assert.That(markingScroll.Height, Is.GreaterThan(250f),
                    string.Join(" > ", layoutPath.Select(control => $"{control.Name ?? control.GetType().Name}:{control.Size}/{control.VisibleInTree}")));
                Assert.That(markingScroll.Height / markingView.Height, Is.GreaterThan(0.62f));
                Assert.That(markingScroll.HScrollEnabled, Is.False);
                Assert.That(area.GlobalPosition.X + area.Width, Is.LessThanOrEqualTo(fields.GlobalPosition.X + fields.Width));
            }

            var tattoo = Descendants(torso).OfType<LayerMarkingItem>().Single(item => item.MarkingId.Id == "TattooHiveChest");
            var chooseTattoo = tattoo.FindControl<Button>("SelectButton");
            var search = torso.FindControl<LineEdit>("SearchBar");
            search.SetText(chooseTattoo.Text!, invokeEvent: true);
            if (!chooseTattoo.Pressed)
                Click(chooseTattoo);
            Assert.That(profile.Profile!.Appearance.Markings.Values.SelectMany(layers => layers.Values).SelectMany(items => items)
                .Any(mark => mark.MarkingId.Id == "TattooHiveChest"), Is.True);
            var reorder = torso.FindControl<Button>("ReorderButton");
            Click(reorder);
            Assert.That(torso.FindControl<ScrollContainer>("OrderingItems").Visible, Is.True);

            Click(Find<Button>(fields, "RockhillFeaturesTraits"));
            for (Control? control = traitView; control != null; control = control.Parent)
            {
                control.InvalidateMeasure();
                if (control == lobby)
                    break;
            }
            Assert.That(markingView.VisibleInTree, Is.False);
            Assert.That(traitView.VisibleInTree, Is.True);
            lobby.Measure(editorSize);
            lobby.Arrange(UIBox2.FromDimensions(Vector2.Zero, editorSize));
            var snoring = Descendants(traitView).OfType<TraitPreferenceSelector>()
                .Select(trait => trait.FindControl<CheckBox>("Checkbox"))
                .Single(checkbox => checkbox.Text?.Contains(Loc.GetString("trait-snoring-name")) == true);
            if (!snoring.Pressed)
                Click(snoring);
            Assert.That(profile.Profile!.TraitPreferences.Select(trait => trait.Id), Does.Contain("Snoring"));

            Click(Find<Button>(fields, "RockhillFeaturesMarkings"));
            Assert.That(traitView.VisibleInTree, Is.False);
            Assert.That(areaTabs.GetChild(areaTabs.CurrentTab), Is.SameAs(torso));
            Assert.That(area.SelectedId, Is.EqualTo(area.GetItemId(torsoIndex)));
            Assert.That(torso.FindControl<ScrollContainer>("OrderingItems").Visible, Is.True);
            Click(reorder);
            Assert.That(search.Text, Is.EqualTo(chooseTattoo.Text));
            Assert.That(chooseTattoo.Pressed, Is.True);
            Click(Find<Button>(navigation, "RockhillNavClothing"));
            Assert.That(profile.FindControl<Button>("ShowClothes").VisibleInTree, Is.True);
            Click(Find<Button>(navigation, "RockhillNavBiography"));
            Assert.That(Find<ScrollContainer>(fields, "RockhillPageBiography").Visible, Is.True);
            var preferences = Client.ResolveDependency<IClientPreferencesManager>();
            var slot = preferences.Preferences.SelectedCharacterIndex;
            var saved = preferences.Preferences.SelectedCharacter;
            Assert.That(preferences.PrivateProfiles.Read(slot, saved), Is.EqualTo(default(RockhillPrivateProfile)));
            Click(Find<Button>(navigation, "RockhillNavBody"));
            var body = Find<ScrollContainer>(fields, "RockhillPageBody");
            Assert.That(body.VisibleInTree, Is.True);
            Assert.That(Descendants(body).OfType<OptionButton>().Count(), Is.EqualTo(5));
            var build = Find<OptionButton>(body, "RockhillBodybuild");
            Assert.That(build.SelectedId, Is.Zero);
            var pelvic = Find<OptionButton>(body, "RockhillBodypelvis");
            for (Control control = pelvic; control != null; control = control.Parent)
                control.InvalidateMeasure();
            lobby.Measure(editorSize);
            lobby.Arrange(UIBox2.FromDimensions(Vector2.Zero, editorSize));
            Click(pelvic);
            modalRoot.Measure(editorSize);
            modalRoot.Arrange(UIBox2.FromDimensions(Vector2.Zero, editorSize));
            Click(Descendants(pelvic.OptionsScroll).OfType<Button>().ElementAt(3));
            Assert.That(pelvic.SelectedId, Is.EqualTo(3));
            var atlas = Client.ResolveDependency<IResourceCache>()
                .GetResource<RSIResource>("/Textures/Rockhill/Mobs/Species/RedmoonHuman/silhouettes.rsi").RSI;
            foreach (var basis in new[] { "torso-m", "torso-f", "tunic-m", "tunic-f" })
            foreach (var chest in Enumerable.Range(1, 3))
            foreach (var waist in Enumerable.Range(1, 3))
            foreach (var hip in Enumerable.Range(1, 3))
            {
                if (chest == 2 && waist == 2 && hip == 2)
                    continue;
                var id = $"{basis}-{chest}{waist}{hip}";
                Assert.That(atlas.TryGetState(new RSI.StateId(id), out var state), Is.True, id);
                Assert.That(state!.RsiDirections, Is.EqualTo(RsiDirectionType.Dir4), id);
            }
            var sprites = Client.System<SpriteSystem>();
            var outfit = "rockhill-civilian-outfit";
            Assert.That(sprites.LayerGetRsiState(preview.PreviewDummy, outfit, default).Name, Does.EndWith("-232"));
            Assert.That(sprites.LayerGetRsiState(preview.PreviewDummy, HumanoidVisualLayers.Chest, default).Name, Does.EndWith("-232"));
            Click(Find<Button>(navigation, "RockhillNavPrivacy"));
            var privacy = Find<ScrollContainer>(fields, "RockhillPagePrivacy");
            var contact = Find<Button>(privacy, "RockhillAllowContact");
            var revoke = Find<Button>(privacy, "RockhillRevoke");
            for (Control control = contact; control != null; control = control.Parent)
                control.InvalidateMeasure();
            lobby.Measure(editorSize);
            lobby.Arrange(UIBox2.FromDimensions(Vector2.Zero, editorSize));
            Assert.That(contact.Width, Is.GreaterThan(0));
            Assert.That(contact.VisibleInTree, Is.True);
            Assert.That(contact.Pressed, Is.False);
            Assert.That(revoke.Disabled, Is.True);
            Click(contact);
            Assert.That(contact.Pressed, Is.True);
            Assert.That(preferences.PrivateProfiles.Read(slot, saved).Allows(RockhillScene.Contact), Is.True);
            Assert.That(preferences.PrivateProfiles.Read(slot, saved).Allows(RockhillScene.Romance), Is.False);
            Assert.That(preferences.PrivateProfiles.Read(slot + 1, saved), Is.EqualTo(default(RockhillPrivateProfile)));
            Assert.That(preferences.PrivateProfiles.Read(slot, saved.WithAge(17)), Is.EqualTo(default(RockhillPrivateProfile)));
            Assert.That(preferences.PrivateProfiles.Read(slot, saved.WithName("Different")), Is.EqualTo(default(RockhillPrivateProfile)));
            Click(revoke);
            Assert.That(contact.Pressed, Is.False);
            Assert.That(preferences.PrivateProfiles.Read(slot, saved).Invitations, Is.Zero);
            Click(Find<Button>(navigation, "RockhillNavGeneral"));

            var name = profile.FindControl<LineEdit>("NameEdit");
            name.SetText("Eirik Thorn", invokeEvent: true);
            Assert.That(profile.IsDirty, Is.True);
            Click(close);
            var guard = ui.WindowRoot.Children.OfType<CharacterSetupGuiSavePanel>().Single();
            Click(guard.CancelButton);
            Assert.That(profile.IsDirty, Is.True);
            Click(saveBack);
            var returned = lobby.CharacterPreview.ProfilePreviewSpriteView.PreviewDummy;
            Assert.That(returned, Is.Not.EqualTo(EntityUid.Invalid));
            Assert.That(sprites.LayerGetRsiState(returned, outfit, default).Name, Does.EndWith("-232"));
            Assert.That(lobby.ReadyButton.Parent?.Name, Is.EqualTo("MedievalReadyDock"));
            Assert.That(lobby.Chat.Parent?.Name, Is.EqualTo("MedievalChatDock"));

            static IEnumerable<Control> Descendants(Control control)
            {
                foreach (var child in control.Children)
                {
                    yield return child;
                    foreach (var inner in Descendants(child))
                        yield return inner;
                }
            }

            static T Find<T>(Control root, string name) where T : Control =>
                Descendants(root).OfType<T>().Single(c => c.Name == name);

            static void Click(BaseButton button)
            {
                typeof(BaseButton).GetMethod("MouseEntered", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(button, null);
                SendClick(button, "KeyBindDown", BoundKeyState.Down);
                SendClick(button, "KeyBindUp", BoundKeyState.Up);
                typeof(BaseButton).GetMethod("MouseExited", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(button, null);
            }

            static void AssertArrowColor(Button button, string hex)
            {
                button.ForceRunStyleUpdate();
                Assert.That(button.TryGetStyleProperty<StyleBox>(ContainerButton.StylePropertyStyleBox, out var box), Is.True);
                Assert.That(box, Is.TypeOf<StyleBoxFlat>());
                Assert.That(((StyleBoxFlat) box!).BackgroundColor, Is.EqualTo(Color.FromHex(hex)));
            }

            static void SendClick(BaseButton button, string method, BoundKeyState state)
            {
                var point = new ScreenCoordinates(button.GlobalPixelPosition + Vector2.One, button.ScreenCoordinates.Window);
                var args = new GUIBoundKeyEventArgs(EngineKeyFunctions.UIClick, state, point, true, Vector2.One, Vector2.One);
                typeof(BaseButton).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(button, new object[] { args });
            }
        });
        await Pair.WaitClientCommand("toggleready True");
        await RunTicksSync(8);
        await Client.WaitAssertion(() =>
        {
            var lobby = Client.System<ClientGameTicker>();
            Assert.That(lobby.LobbyPlayerCount, Is.EqualTo(1));
            Assert.That(lobby.LobbyReadyCount, Is.EqualTo(1));
        });
        await Pair.WaitCommand("startround");
        await RunTicksSync(24);
        await Pair.RunUntilSynced();

        await Client.WaitAssertion(() =>
        {
            var local = Client.ResolveDependency<Robust.Client.Player.IPlayerManager>().LocalEntity!.Value;
            var sprites = Client.System<SpriteSystem>();
            Assert.That(sprites.LayerGetRsiState(local, HumanoidVisualLayers.Chest, default).Name, Does.EndWith("-232"));
            Assert.That(sprites.LayerGetRsiState(local, "rockhill-civilian-outfit", default).Name, Does.EndWith("-232"));
        });

        await Server.WaitAssertion(() =>
        {
            Assert.That(ticker.RunLevel, Is.EqualTo(GameRunLevel.InRound));
            Assert.That(ticker.CurrentPreset?.ID, Is.EqualTo("RockhillMedieval"));
            Assert.That(ticker.PlayersJoinedRoundNormally, Is.EqualTo(1));
            var controlled = ServerSession!.AttachedEntity!.Value;
            Assert.That(SEntMan.GetComponent<HumanoidProfileComponent>(controlled).Species.Id, Is.EqualTo("Human"));
            Assert.That(SEntMan.HasComponent<RockhillVitalityComponent>(controlled), Is.True);
            Assert.That(SEntMan.GetComponent<MetaDataComponent>(controlled).EntityName, Is.EqualTo("Eirik Thorn"),
                "The actual saved and closed slot must be used at spawn.");
            var station = Server.System<StationSystem>().GetOwningStation(controlled);
            Assert.That(station, Is.Not.Null);
            Assert.That(SEntMan.GetComponent<MetaDataComponent>(station!.Value).EntityName, Is.EqualTo("Redmoon Roguetest"));
            var transform = SEntMan.GetComponent<TransformComponent>(controlled);
            var spawn = SEntMan.EntityQuery<SpawnPointComponent, TransformComponent>()
                .Any(p => p.Item2.GridUid == transform.GridUid && p.Item2.Coordinates.TryDistance(SEntMan, transform.Coordinates, out var distance)
                    && distance < 0.25f);
            Assert.That(spawn, Is.True, "The normal play join must use one of the existing Roguetest spawn points.");
        });
    }

    [Test]
    public async Task MedievalSpawnPreservesHumanProfileAndMapsForeignRolesOnlyForTheRound() =>
        await Server.WaitAssertion(() =>
    {
        var character = HumanoidCharacterProfile.DefaultWithSpecies().WithName("Eirik").WithJobPriorities(
            new Dictionary<ProtoId<JobPrototype>, JobPriority> { ["Captain"] = JobPriority.High });
        var human = ServerGameTicker.PrepareRockhillMedievalProfile(character);
        Assert.That(human.Name, Is.EqualTo("Eirik"));
        Assert.That(human.Appearance, Is.EqualTo(character.Appearance));
        Assert.That(human.JobPriorities.Keys.Select(job => job.Id), Is.EqualTo(new[] { "Passenger" }));
        Assert.That(character.JobPriorities.Keys.Select(job => job.Id), Is.EqualTo(new[] { "Captain" }));
        var dwarf = character.WithSpecies("Dwarf");
        var converted = ServerGameTicker.PrepareRockhillMedievalProfile(dwarf);
        Assert.That(converted.Species, Is.EqualTo(HumanoidCharacterProfile.DefaultSpecies));
        Assert.That(converted.Name, Is.EqualTo(dwarf.Name));
        Assert.That(dwarf.Species.Id, Is.EqualTo("Dwarf"));
    });
}
