
using Content.Shared.Preferences;
using Content.Shared.Rockhill;

namespace Content.Client.Lobby.UI;

public sealed partial class HumanoidProfileEditor
{
    private void SetName(string newName)
    {
        Profile = Profile?.WithName(newName);
        if (_rockhillName != null)
            _rockhillName.Text = newName;
        SetDirty();

        if (!IsDirty)
            return;

        SpriteView.SetName(newName);
    }

    private void UpdateNameEdit()
    {
        NameEdit.Text = Profile?.Name ?? "";
    }

    /// <summary>
    /// Randomize values selectively while respecting locked values.
    /// </summary>
    private void RandomizeProfile()
    {
        var randomize = RandomizeLockButton.RandomizeCfg;
        if (MedievalCharacterEditor)
            randomize &= ~HumanoidCharacterProfile.RandomizeCfg.Species;
        Profile = Profile == null
            ? MedievalCharacterEditor ? RockhillMedievalCharacter.CreateRandom() : HumanoidCharacterProfile.Random()
            : HumanoidCharacterProfile.Random(randomize, Profile);
        SetProfile(Profile, CharacterSlot);
        SetDirty();
    }
}
