using Content.Shared.Preferences;
using Robust.Shared.ContentPack;
using Robust.Shared.Network;
using Robust.Shared.Utility;

namespace Content.Client.Lobby;

// Local profile filter categories. Persisted IDs are fixed; no network messages use this enum.
internal enum RockhillScene : byte
{
    Conversation = 0,
    Contact = 1,
    Romance = 2,
}

// Deliberately separate from HumanoidCharacterProfile, including YAML / image exports.
// Index zero means unspecified. Never infer private anatomy or consent from sex.
internal readonly record struct RockhillPrivateProfile(byte Build, byte Chest, byte Hips, byte Anatomy, byte Invitations, byte Pelvis = 0)
{
    public const int Adult = 18;
    // Body shape is a local visual preference. Private anatomy and local filters never select a sprite.
    public string Contour
    {
        get
        {
            var width = Build switch { 1 => 1, 4 => 3, _ => 2 };
            var chest = Chest == 0 ? Build == 3 ? 3 : width : Chest;
            var pelvis = Pelvis == 0 ? width : Pelvis;
            var hips = Hips == 0 ? width : Hips;
            return $"{chest}{pelvis}{hips}";
        }
    }

    public bool Allows(RockhillScene scene) =>
        Enum.IsDefined(scene) && (Invitations & (1 << (int) scene)) != 0;

    public RockhillPrivateProfile Toggle(RockhillScene scene) =>
        Enum.IsDefined(scene)
            ? this with { Invitations = (byte) (Invitations ^ (1 << (int) scene)) }
            : this;

    public static RockhillPrivateProfile Parse(string? value, string name, int age)
    {
        if (age < Adult || value == null || value.Split('\n') is not [var version, var owner, var data] ||
            owner != name || !((version == "1" && data.Length == 5) || (version == "2" && data.Length == 6)) ||
            (version == "2" && data[5] is < '0' or > '3') ||
            !byte.TryParse(data.AsSpan(0, 1), out var build) || build > 4 ||
            !byte.TryParse(data.AsSpan(1, 1), out var chest) || chest > 3 ||
            !byte.TryParse(data.AsSpan(2, 1), out var hips) || hips > 3 ||
            !byte.TryParse(data.AsSpan(3, 1), out var anatomy) || anatomy > 3 ||
            !byte.TryParse(data.AsSpan(4, 1), out var invitations) || invitations > 7)
            return default;

        return new(build, chest, hips, anatomy, invitations, version == "2" ? (byte)(data[5] - '0') : (byte)0);
    }

    public string Encode(string name) => $"2\n{name}\n{Build}{Chest}{Hips}{Anatomy}{Invitations}{Pelvis}";
}

internal sealed class RockhillPrivateStore(IWritableDirProvider files, IClientNetManager net)
{
    private readonly HashSet<ResPath> _blocked = new();

    private ResPath? PathFor(int slot)
    {
        if (net.ServerChannel is not { } channel || slot < 0)
            return null;

        var endpoint = channel.RemoteEndPoint.ToString().Replace(':', '_');
        return new ResPath($"/rockhill/{endpoint}_{channel.UserId}_{slot}.txt");
    }

    public RockhillPrivateProfile Read(int slot, HumanoidCharacterProfile profile)
    {
        if (PathFor(slot) is not { } path || _blocked.Contains(path))
            return default;

        try
        {
            return files.Exists(path) && files.TryReadAllText(path, out var data)
                ? RockhillPrivateProfile.Parse(data, profile.Name, profile.Age)
                : default;
        }
        catch (Exception)
        {
            return default;
        }
    }

    public bool Write(int slot, HumanoidCharacterProfile profile, RockhillPrivateProfile value)
    {
        if (PathFor(slot) is not { } path)
            return false;

        try
        {
            if (profile.Age < RockhillPrivateProfile.Adult || value == default)
            {
                if (files.Exists(path))
                    files.Delete(path);
            }
            else
            {
                files.CreateDir(new ResPath("/rockhill"));
                using var writer = files.OpenWriteText(path);
                writer.Write(value.Encode(profile.Name));
            }

            _blocked.Remove(path);
            return true;
        }
        catch (Exception)
        {
            // A failed write must still use safe default filters for the current session.
            _blocked.Add(path);
            return false;
        }
    }
}
