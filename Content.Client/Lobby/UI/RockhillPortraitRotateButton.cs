using Robust.Client.UserInterface.Controls;

namespace Content.Client.Lobby.UI;

public sealed class RockhillPortraitRotateButton : Button
{
    internal const string Rotation = "RockhillPortraitRotate";
    internal const string Focused = "RockhillPortraitRotateFocus";

    protected override void KeyboardFocusEntered()
    {
        base.KeyboardFocusEntered();
        if (StyleClasses.Contains(Rotation))
            AddStyleClass(Focused);
    }

    protected override void KeyboardFocusExited()
    {
        base.KeyboardFocusExited();
        RemoveStyleClass(Focused);
    }
}
