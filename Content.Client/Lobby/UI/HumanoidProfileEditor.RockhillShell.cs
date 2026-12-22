using System.Numerics;
using Content.Client.Humanoid;
using Content.Client.Resources;
using Content.Shared.Humanoid;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace Content.Client.Lobby.UI;

public sealed partial class HumanoidProfileEditor
{
    internal event Action? RockhillSaveAndBack;

    private BoxContainer? _rockhillShell;
    private readonly List<(Control Control, Control Parent, int Position)> _rockhillMoved = new();
    private readonly Dictionary<RockhillSection, (Button Button, Control Page, BoxContainer Content, TextureRect Icon, PanelContainer Marker)> _rockhillPages = new();
    private Label? _rockhillSectionHeading;
    private Label? _rockhillSaveStatus;
    private Label? _rockhillName;
    private Button? _rockhillSaveBack;
    private RichTextLabel? _rockhillNoMarks;
    private RichTextLabel? _rockhillNoBiography;
    private BoxContainer? RockhillBiographyHost { get; set; }
    private RockhillSection _rockhillSection;

    private enum RockhillSection
    {
        General, Appearance, Hair, Beard, Features, Clothing, Biography, Body, Privacy
    }

    // Reparent the live controls, not their settings. Undo moves in reverse order so
    // the stock XAML tree and all existing event bindings survive a profile change.
    private void SetRockhillEditorEnabled(bool enabled)
    {
        if (enabled == (_rockhillShell is not null))
            return;

        if (!enabled)
        {
            Markings.OptionsUpdated -= RefreshRockhillMarkings;
            Markings.SetLayerFilter(null);
            for (var i = _rockhillMoved.Count - 1; i >= 0; i--)
            {
                var (control, parent, position) = _rockhillMoved[i];
                control.Orphan();
                parent.AddChild(control);
                control.SetPositionInParent(position);
            }

            _rockhillMoved.Clear();
            AttachStockBiography();
            RockhillBiographyHost = null;
            _rockhillShell!.Orphan();
            _rockhillShell = null;
            _rockhillPages.Clear();
            _refreshPrivate = null;
            _privateAppearance = default;
            _rockhillSectionHeading = null;
            _rockhillSaveStatus = null;
            _rockhillName = null;
            NameEdit.MinWidth = 270;
            NameEdit.HorizontalExpand = false;
            WarningLabel.Visible = true;
            ResetButton.MinHeight = SaveButton.MinHeight = 0;
            ResetButton.MinWidth = SaveButton.MinWidth = 0;
            _rockhillSaveBack = null;
            _rockhillNoMarks = null;
            _rockhillNoBiography = null;
            LegacyWorkspace.Visible = true;
            PortraitColumn.VerticalAlignment = VAlignment.Center;
            PortraitColumn.VerticalExpand = true;
            PortraitColumn.HorizontalExpand = false;
            PortraitFrame.VerticalExpand = false;
            return;
        }

        var shell = _rockhillShell = new BoxContainer
        {
            Name = "RockhillEditorShell",
            Orientation = LayoutOrientation.Vertical,
            HorizontalExpand = true,
            VerticalExpand = true,
            Margin = new Thickness(10, 8),
            SeparationOverride = 8,
        };

        var body = new BoxContainer
        {
            Name = "RockhillEditorColumns",
            HorizontalExpand = true,
            VerticalExpand = true,
            SeparationOverride = 8,
        };
        shell.AddChild(body);

        var nav = Column("RockhillEditorNavigation", 5);
        nav.AddChild(Heading("rockhill-editor-menu", "RockhillEditorNavigationHeading"));
        var navScroll = new ScrollContainer { HScrollEnabled = false, VerticalExpand = true };
        navScroll.AddChild(nav);
        body.AddChild(Framed(navScroll, "#171114", 208));

        var preview = Column("RockhillEditorPreview", 6);
        preview.HorizontalExpand = true;
        _rockhillName = Heading("rockhill-editor-preview", "RockhillEditorPreviewHeading");
        _rockhillName.ClipText = true;
        _rockhillName.Align = Label.AlignMode.Center;
        preview.AddChild(_rockhillName);
        body.AddChild(Framed(preview, "#100D0E", 206, 0.9f));
        MoveTo(PortraitColumn, preview);
        PortraitColumn.HorizontalExpand = true;
        PortraitColumn.VerticalExpand = true;
        PortraitColumn.VerticalAlignment = VAlignment.Stretch;
        PortraitFrame.VerticalExpand = true;

        var fields = Column("RockhillEditorFields", 6);
        fields.HorizontalExpand = true;
        fields.VerticalExpand = true;
        _rockhillSectionHeading = Heading("rockhill-editor-general", "RockhillEditorSectionHeading");
        fields.AddChild(_rockhillSectionHeading);
        body.AddChild(Framed(fields, "#171114", 305, 1.25f));

        var textures = IoCManager.Resolve<IResourceCache>();
        BoxContainer NewPage(RockhillSection section, bool outerScroll = true)
        {
            var key = SectionKey(section);
            var button = new Button
            {
                Name = "RockhillNav" + section,
                Text = Loc.GetString(key),
                ToolTip = Loc.GetString(key + "-hint"),
                ToggleMode = true,
                MinHeight = 34,
                HorizontalExpand = true,
            };
            var row = new BoxContainer
            {
                SeparationOverride = 6,
                MouseFilter = MouseFilterMode.Ignore,
            };
            var marker = new PanelContainer
            {
                Name = "RockhillNavSelection",
                MinSize = new Vector2(2, 18),
                VerticalAlignment = VAlignment.Center,
                PanelOverride = new StyleBoxFlat(Color.White),
                Modulate = Color.Transparent,
                MouseFilter = MouseFilterMode.Ignore,
            };
            var icon = new TextureRect
            {
                Name = "RockhillNavIcon",
                Texture = textures.GetTexture($"/Textures/Rockhill/Branding/editor-nav/{section.ToString().ToLowerInvariant()}.png"),
                Stretch = TextureRect.StretchMode.KeepCentered,
                MinSize = new Vector2(16),
                VerticalAlignment = VAlignment.Center,
                MouseFilter = MouseFilterMode.Ignore,
            };
            button.Label.Orphan();
            button.Label.HorizontalExpand = true;
            button.Label.VerticalAlignment = VAlignment.Center;
            button.Label.MouseFilter = MouseFilterMode.Ignore;
            button.TextAlign = Label.AlignMode.Left;
            row.AddChild(marker);
            row.AddChild(icon);
            row.AddChild(button.Label);
            button.AddChild(row);
            nav.AddChild(button);
            button.OnPressed += _ => SelectRockhillSection(section);
            var content = Column("RockhillFields" + section, 9);
            Control page;
            if (outerScroll)
            {
                page = new ScrollContainer { HScrollEnabled = false };
            }
            else
            {
                page = new BoxContainer { Orientation = LayoutOrientation.Vertical };
                content.VerticalExpand = true;
            }

            page.Name = "RockhillPage" + section;
            page.HorizontalExpand = true;
            page.VerticalExpand = true;
            page.Visible = false;
            page.AddChild(content);
            fields.AddChild(page);
            _rockhillPages.Add(section, (button, page, content, icon, marker));
            return content;
        }

        var general = NewPage(RockhillSection.General);
        NameEdit.MinWidth = 145;
        NameEdit.HorizontalExpand = true;
        WarningLabel.Visible = false;
        ResetButton.MinHeight = SaveButton.MinHeight = 36;
        ResetButton.MinWidth = SaveButton.MinWidth = 95;
        foreach (var row in new Control[] { IdentityGroup, SpeciesRow, AgeRow, SexRow, VoiceRow, PronounsRow, SpawnPriorityRow })
            MoveTo(row, general);

        void AddDrawer(string key, Control panel)
        {
            var toggle = new Button
            {
                Text = "+   " + Loc.GetString(key),
                ToggleMode = true,
                MinHeight = 32,
                TextAlign = Label.AlignMode.Left,
            };
            var drawer = Column(key, 4);
            drawer.Visible = false;
            toggle.OnToggled += args =>
            {
                drawer.Visible = args.Pressed;
                toggle.Text = (args.Pressed ? "−   " : "+   ") + Loc.GetString(key);
            };
            general.AddChild(toggle);
            general.AddChild(drawer);
            MoveTo(panel, drawer);
        }

        AddDrawer("rockhill-editor-random", RandomizerGroup);
        AddDrawer("rockhill-editor-files", ProfileHighlight);

        var appearance = NewPage(RockhillSection.Appearance);
        MoveTo(SkinRow, appearance);
        MoveTo(EyesRow, appearance);

        var hair = NewPage(RockhillSection.Hair);
        var beard = NewPage(RockhillSection.Beard);
        var features = NewPage(RockhillSection.Features, outerScroll: false);
        AddRockhillFeatures(features);

        // A single picker is attached to the selected grooming page on demand.
        MoveTo(Markings, hair);
        _rockhillNoMarks = Copy("rockhill-editor-no-markings", "RockhillNoMarkings");
        hair.AddChild(_rockhillNoMarks);

        var clothing = NewPage(RockhillSection.Clothing);
        MoveTo(ClothesRow, clothing);
        clothing.AddChild(Copy("rockhill-editor-clothes-help", "RockhillClothingHint"));

        RockhillBiographyHost = NewPage(RockhillSection.Biography);
        if (_flavorText is { } biography)
        {
            biography.Orphan();
            RockhillBiographyHost.AddChild(biography);
        }
        _rockhillNoBiography = Copy("rockhill-editor-no-biography", "RockhillBiographyUnavailable");
        RockhillBiographyHost.AddChild(_rockhillNoBiography);

        nav.AddChild(Heading("rockhill-editor-personal", "RockhillPersonal"));
        AddPrivatePages(NewPage(RockhillSection.Body), NewPage(RockhillSection.Privacy));

        var footer = new BoxContainer
        {
            Name = "RockhillEditorFooter",
            HorizontalExpand = true,
            SeparationOverride = 12,
        };
        shell.AddChild(Framed(footer, "#171114"));
        MoveTo(ResetButton, footer);
        MoveTo(SaveButton, footer);

        _rockhillSaveStatus = new Label
        {
            Name = "RockhillEditorSaveState",
            HorizontalExpand = true,
            Align = Label.AlignMode.Right,
            VerticalAlignment = VAlignment.Center,
            ClipText = true,
        };
        footer.AddChild(_rockhillSaveStatus);
        _rockhillSaveBack = new Button
        {
            Name = "RockhillSaveBack",
            Text = Loc.GetString("rockhill-editor-save-back"),
            MinWidth = 190,
            VerticalAlignment = VAlignment.Center,
            MinHeight = 36,
            StyleClasses = { RockhillLobbyPalette.Primary },
        };
        footer.AddChild(_rockhillSaveBack);
        _rockhillSaveBack.OnPressed += _ =>
        {
            if (Profile != null && CharacterSlot != null)
                RockhillSaveAndBack?.Invoke();
        };

        LegacyWorkspace.Visible = false;
        AddChild(shell);
        Markings.OptionsUpdated += RefreshRockhillMarkings;
        SelectRockhillSection(RockhillSection.General);
        RefreshRockhillBiographyPlaceholder();
        RefreshRockhillSaveState();
        SizeRockhillPreview();
    }

    private void MoveTo(Control control, Control parent)
    {
        _rockhillMoved.Add((control, control.Parent!, control.GetPositionInParent()));
        control.Orphan();
        parent.AddChild(control);
    }

    private void SelectRockhillSection(RockhillSection section)
    {
        var wasBody = _rockhillSection == RockhillSection.Body;
        _rockhillSection = section;
        if (section is RockhillSection.Body or RockhillSection.Privacy)
            _refreshPrivate?.Invoke();
        // The fitting view always includes clothing. Restore the user's preview toggle on exit.
        if (!ShowClothes.Pressed && wasBody != (section == RockhillSection.Body))
            ReloadPreview();
        foreach (var (item, (button, page, _, icon, marker)) in _rockhillPages)
        {
            var current = section == item;
            button.Pressed = current;
            page.Visible = current;
            icon.Modulate = Color.FromHex(current ? "#E4C38C" : "#AF9168");
            marker.Modulate = current ? Color.FromHex("#D0AA70") : Color.Transparent;
        }

        _rockhillSectionHeading!.Text = Loc.GetString(SectionKey(section));

        if (section is not (RockhillSection.Hair or RockhillSection.Beard))
            return;

        var host = _rockhillPages[section].Content;
        if (Markings.Parent != host)
        {
            Markings.Orphan();
            _rockhillNoMarks!.Orphan();
            host.AddChild(Markings);
            host.AddChild(_rockhillNoMarks);
            Markings.SetPositionInParent(0);
            _rockhillNoMarks.SetPositionInParent(1);
        }

        var selectedLayer = section == RockhillSection.Hair ? HumanoidVisualLayers.Hair : HumanoidVisualLayers.FacialHair;
        Markings.SetLayerFilter(layer => layer == selectedLayer);
        RefreshRockhillMarkings();
    }

    private void AddRockhillFeatures(BoxContainer host)
    {
        var switches = new BoxContainer { HorizontalExpand = true, SeparationOverride = 6 };
        var markingsButton = new Button
        {
            Name = "RockhillFeaturesMarkings",
            Text = Loc.GetString("rockhill-editor-feature-markings"),
            HorizontalExpand = true,
            ToggleMode = true,
        };
        var traitsButton = new Button
        {
            Name = "RockhillFeaturesTraits",
            Text = Loc.GetString("rockhill-editor-feature-traits"),
            HorizontalExpand = true,
            ToggleMode = true,
        };
        switches.AddChild(markingsButton);
        switches.AddChild(traitsButton);
        host.AddChild(switches);

        var markings = new MarkingPicker
        {
            Name = "RockhillFeaturesMarkingPicker",
            HorizontalExpand = true,
            VerticalExpand = true,
        };
        markings.SetLayerFilter(layer => layer is not (HumanoidVisualLayers.Hair or HumanoidVisualLayers.FacialHair));
        markings.UseCompactBodySelector();
        markings.SetModel(_markingsModel);
        var empty = Copy("rockhill-editor-no-markings", "RockhillFeaturesNoMarkings");
        var markingView = Column("RockhillFeaturesMarkingView", 3);
        markingView.VerticalExpand = true;
        markingView.AddChild(markings);
        markingView.AddChild(empty);
        markings.OptionsUpdated += UpdateEmpty;
        UpdateEmpty();
        host.AddChild(markingView);

        var traitView = new ScrollContainer
        {
            Name = "RockhillFeaturesTraitsView",
            HScrollEnabled = false,
            HorizontalExpand = true,
            VerticalExpand = true,
        };
        var traits = Column("RockhillFeaturesTraitsList", 6);
        traitView.AddChild(traits);
        MoveTo(TraitsList, traits);
        host.AddChild(traitView);

        markingsButton.OnPressed += _ => Select(markingTab: true);
        traitsButton.OnPressed += _ => Select(markingTab: false);
        Select(markingTab: true);

        void Select(bool markingTab)
        {
            markingsButton.Pressed = markingTab;
            traitsButton.Pressed = !markingTab;
            markingView.Visible = markingTab;
            traitView.Visible = !markingTab;
        }

        void UpdateEmpty()
        {
            markings.Visible = markings.HasOptions;
            empty.Visible = !markings.HasOptions;
        }
    }

    private void RefreshRockhillMarkings()
    {
        if (_rockhillNoMarks is { } note)
            note.Visible = !Markings.HasOptions;
    }

    private void RefreshRockhillBiographyPlaceholder()
    {
        if (_rockhillNoBiography is { } note)
            note.Visible = _flavorText is null;
    }

    private void RefreshRockhillSaveState()
    {
        if (_rockhillName != null)
            _rockhillName.Text = Profile?.Name;
        if (_rockhillSaveStatus is { } label)
        {
            label.Text = Loc.GetString(Profile is null ? "rockhill-editor-no-character" :
                IsDirty ? "rockhill-editor-unsaved" : "rockhill-editor-saved");
            label.FontColorOverride = Color.FromHex(IsDirty ? "#F3C282" : "#B5C8A1");
        }

        if (_rockhillSaveBack is { } save)
            save.Disabled = Profile is null || CharacterSlot is null;
    }

    protected override void Resized()
    {
        base.Resized();
        SizeRockhillPreview();
    }

    private void SizeRockhillPreview()
    {
        if (_rockhillShell == null || Size.X < 600 || Size.Y < 200)
            return;

        var scale = Math.Clamp(MathF.Floor(MathF.Min((Size.X - 350) / 90, (Size.Y - 150) / 36)), 5f, 10f);
        var target = new Vector2(scale);
        if (SpriteView.Scale != target)
            SpriteView.Scale = target;
    }

    private static string SectionKey(RockhillSection page) => page switch
    {
        RockhillSection.General => "rockhill-editor-general",
        RockhillSection.Appearance => "rockhill-editor-appearance",
        RockhillSection.Hair => "rockhill-editor-hair",
        RockhillSection.Beard => "rockhill-editor-beard",
        RockhillSection.Features => "rockhill-editor-features",
        RockhillSection.Clothing => "rockhill-editor-clothing",
        RockhillSection.Biography => "rockhill-editor-biography",
        RockhillSection.Body => "rockhill-editor-body",
        _ => "rockhill-editor-privacy",
    };

    private static BoxContainer Column(string name, int separation) => new()
    {
        Name = name,
        Orientation = LayoutOrientation.Vertical,
        HorizontalExpand = true,
        SeparationOverride = separation,
    };

    private static Label Heading(string key, string name) => new()
    {
        Name = name,
        Text = Loc.GetString(key),
        FontColorOverride = Color.FromHex("#C7A16D"),
        StyleClasses = { "LabelHeading" },
        Margin = new Thickness(0, 1, 0, 5),
    };

    private static RichTextLabel Copy(string key, string name)
    {
        var result = new RichTextLabel { Name = name, HorizontalExpand = true };
        result.SetMessage(Loc.GetString(key));
        return result;
    }

    private static PanelContainer Framed(Control child, string color, int width = 0, float stretch = 0)
    {
        var panel = new PanelContainer
        {
            MinWidth = width,
            HorizontalExpand = stretch > 0 || width == 0,
            VerticalExpand = width > 0,
            SizeFlagsStretchRatio = stretch > 0 ? stretch : 1,
            PanelOverride = new StyleBoxFlat(Color.FromHex(color))
            {
                BorderThickness = new Thickness(1),
                BorderColor = Color.FromHex("#735539"),
                ContentMarginLeftOverride = 10,
                ContentMarginRightOverride = 10,
                ContentMarginTopOverride = 8,
                ContentMarginBottomOverride = 8,
            },
        };
        panel.AddChild(child);
        return panel;
    }
}
