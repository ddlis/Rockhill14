using Content.Shared.Preferences;
using Content.Shared.Rockhill;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace Content.Client.Lobby.UI;

public sealed partial class HumanoidProfileEditor
{
    private Action? _refreshPrivate;
    private RockhillPrivateProfile _privateAppearance;

    private void AddPrivatePages(BoxContainer body, BoxContainer privacy)
    {
        var current = default(RockhillPrivateProfile);
        var controls = new List<Action<RockhillPrivateProfile>>();
        var pages = new[] { body, privacy };
        var hosts = new[] { Column("RockhillBodyForm", 12), Column("RockhillPrivacyForm", 10) };
        var messages = new List<RichTextLabel>();
        var locked = new List<RichTextLabel>();
        for (var i = 0; i < pages.Length; i++)
        {
            var note = Copy("rockhill-private-adult", "AdultOnly");
            locked.Add(note);
            pages[i].AddChild(note);
            pages[i].AddChild(hosts[i]);
            var message = Copy("rockhill-private-local", "PrivateStatus");
            messages.Add(message);
            hosts[i].AddChild(message);
        }

        hosts[0].AddChild(Framed(Copy("rockhill-body-help", "BodyHelp"), "#211B19"));
        AddChoice("build", 4, p => p.Build, id => current with { Build = id });
        AddChoice("chest", 3, p => p.Chest, id => current with { Chest = id });
        AddChoice("pelvis", 3, p => p.Pelvis, id => current with { Pelvis = id });
        AddChoice("hips", 3, p => p.Hips, id => current with { Hips = id });
        AddChoice("anatomy", 3, p => p.Anatomy, id => current with { Anatomy = id });
        var clear = new Button { Text = Loc.GetString("rockhill-body-clear"), MinHeight = 34 };
        clear.OnPressed += _ => Store(new RockhillPrivateProfile { Invitations = current.Invitations });
        hosts[0].AddChild(clear);

        hosts[1].AddChild(Framed(Copy("rockhill-private-help", "PrivacyHelp"), "#211B19"));
        foreach (var scene in new[] { RockhillScene.Conversation, RockhillScene.Contact, RockhillScene.Romance })
        {
            var toggle = new Button
            {
                Name = "RockhillAllow" + scene,
                ToggleMode = true,
                MinHeight = 34,
                MinWidth = 112,
            };
            toggle.OnPressed += _ => Store(current.Toggle(scene));
            controls.Add(value =>
            {
                toggle.Pressed = value.Allows(scene);
                toggle.Text = Loc.GetString(toggle.Pressed ? "rockhill-private-open" : "rockhill-private-closed");
                toggle.Label.FontColorOverride = Color.FromHex(toggle.Pressed ? "#FFE2A8" : "#C7B8AF");
            });
            AddRow(hosts[1], $"rockhill-scene-{scene}", toggle);
        }

        var revoke = new Button
        {
            Name = "RockhillRevoke",
            Text = Loc.GetString("rockhill-private-revoke"),
            MinHeight = 36,
            StyleClasses = { RockhillLobbyPalette.Primary },
        };
        revoke.OnPressed += _ => Store(current with { Invitations = 0 });
        controls.Add(value => revoke.Disabled = value.Invitations == 0);
        hosts[1].AddChild(revoke);
        hosts[1].AddChild(Copy("rockhill-private-ingame", "PrivacyInGame"));

        _refreshPrivate = () => Refresh(false);
        Refresh(false);

        HumanoidCharacterProfile? Saved()
        {
            if (CharacterSlot is { } slot && Profile?.Age >= RockhillPrivateProfile.Adult &&
                int.TryParse(AgeEdit.Text, out var age) && age >= RockhillPrivateProfile.Adult &&
                _preferencesManager.Preferences?.Characters.TryGetValue(slot, out var saved) == true &&
                saved.Age >= RockhillPrivateProfile.Adult)
                return saved;

            return null;
        }

        void Store(RockhillPrivateProfile value)
        {
            if (Saved() is not { } saved || CharacterSlot is not { } slot)
                return;

            Refresh(!_preferencesManager.PrivateProfiles.Write(slot, saved, value));
            if (_rockhillSection == RockhillSection.Body)
                SpriteView.ApplySilhouette(current);
        }

        void Refresh(bool error)
        {
            var saved = Saved();
            current = saved != null && CharacterSlot is { } slot
                ? _preferencesManager.PrivateProfiles.Read(slot, saved)
                : default;
            _privateAppearance = current;
            foreach (var apply in controls)
                apply(current);
            foreach (var host in hosts)
                host.Visible = saved != null;
            foreach (var note in locked)
                note.Visible = saved == null;
            foreach (var message in messages)
                message.SetMessage(Loc.GetString(error ? "rockhill-private-error" : "rockhill-private-local"));
        }

        void AddChoice(string key, int count, Func<RockhillPrivateProfile, byte> read, Func<byte, RockhillPrivateProfile> change)
        {
            var picker = new OptionButton { Name = "RockhillBody" + key, MinWidth = 150, MinHeight = 34 };
            picker.AddItem(Loc.GetString("rockhill-body-none"), 0);
            for (var i = 1; i <= count; i++)
                picker.AddItem(Loc.GetString($"rockhill-body-{key}-{i}"), i);
            picker.OnItemSelected += args => Store(change((byte) args.Id));
            controls.Add(value => picker.SelectId(read(value)));
            AddRow(hosts[0], $"rockhill-body-{key}", picker);
        }

        static void AddRow(BoxContainer host, string key, Control input)
        {
            var row = new BoxContainer { SeparationOverride = 8 };
            var label = Copy(key, "Caption");
            label.VerticalAlignment = VAlignment.Center;
            row.AddChild(label);
            row.AddChild(input);
            host.AddChild(row);
        }
    }
}
