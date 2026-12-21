using System.Linq;
using Content.Client.Actions;
using Content.Shared.Input;
using Content.Shared.Rockhill;
using Robust.Client.Player;
using Robust.Client.Input;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Client.UserInterface.Systems.Actions.Controls;

[Virtual]
public partial class ActionButtonContainer : GridContainer
{
    [Dependency] private IEntityManager _entity = default!;
    [Dependency] private IInputManager _input = default!;
    [Dependency] private IPlayerManager _players = default!;
    private bool _hideRockhillDefaults;

    // Only the top bar of screens that actually install Rockhill sets this.
    internal Control? RockhillRailPanel { get; set; }

    public event Action<GUIBoundKeyEventArgs, ActionButton>? ActionPressed;
    public event Action<GUIBoundKeyEventArgs, ActionButton>? ActionUnpressed;
    public event Action<ActionButton>? ActionFocusExited;

    public ActionButtonContainer()
    {
        IoCManager.InjectDependencies(this);
    }

    public ActionButton this[int index]
    {
        get => (ActionButton) GetChild(index);
    }

    public void SetActionData(ActionsSystem system, params EntityUid?[] actionTypes)
    {
        RefreshRockhillActionVisibility();
        var uniqueCount = Math.Min(system.GetClientActions().Count(), actionTypes.Length + 1);
        var keys = ContentKeyFunctions.GetHotbarBoundKeys();

        for (var i = 0; i < uniqueCount; i++)
        {
            if (i >= ChildCount)
            {
                AddChild(MakeButton(i));
            }

            if (!actionTypes.TryGetValue(i, out var action))
                action = null;
            var button = (ActionButton) GetChild(i);
            button.UpdateData(action, system);
            if (RockhillRailPanel != null)
                UpdateRockhillActionVisibility(button);
        }

        for (var i = ChildCount - 1; i >= uniqueCount; i--)
        {
            RemoveChild(GetChild(i));
        }

        ActionButton MakeButton(int index)
        {
            var button = new ActionButton(_entity);

            if (!keys.TryGetValue(index, out var boundKey))
                return button;

            button.KeyBind = boundKey;
            if (_input.TryGetKeyBinding(boundKey, out var binding))
            {
                button.Label.Text = binding.GetKeyString();
            }

            return button;
        }
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        RefreshRockhillActionVisibility();
    }

    private void RefreshRockhillActionVisibility()
    {
        var hide = RockhillRailPanel?.VisibleInTree == true && _players.LocalEntity is { } local &&
            _entity.HasComponent<RockhillCharacterStatsComponent>(local);
        if (hide == _hideRockhillDefaults)
            return;

        _hideRockhillDefaults = hide;
        foreach (var button in GetButtons())
            UpdateRockhillActionVisibility(button);
    }

    private void UpdateRockhillActionVisibility(ActionButton button)
    {
        // Keep the original child/index and action object: keyboard and action-menu assignments
        // do not go through the button's visibility.
        var prototype = button.Action is { } action &&
            _entity.TryGetComponent<MetaDataComponent>(action.Owner, out var metadata)
            ? metadata.EntityPrototype?.ID
            : null;
        button.Visible = !_hideRockhillDefaults ||
            prototype is not ("ActionCombatModeToggle" or "ActionScream" or "ActionRockhillSprint" or "ActionRockhillSneak" or
                "ActionCritSuccumb" or "ActionCritFakeDeath" or "ActionCritLastWords");
    }

    public void ClearActionData()
    {
        foreach (var button in Children)
        {
            ((ActionButton) button).ClearData();
            if (RockhillRailPanel != null)
                button.Visible = true;
        }
    }

    protected override void ChildAdded(Control newChild)
    {
        base.ChildAdded(newChild);

        if (newChild is not ActionButton button)
            return;

        button.ActionPressed += ActionPressed;
        button.ActionUnpressed += ActionUnpressed;
        button.ActionFocusExited += ActionFocusExited;
    }

    protected override void ChildRemoved(Control newChild)
    {
        if (newChild is not ActionButton button)
            return;

        button.ActionPressed -= ActionPressed;
        button.ActionUnpressed -= ActionUnpressed;
        button.ActionFocusExited -= ActionFocusExited;
    }

    public bool TryGetButtonIndex(ActionButton button, out int position)
    {
        if (button.Parent != this)
        {
            position = 0;
            return false;
        }

        position = button.GetPositionInParent();
        return true;
    }

    public IEnumerable<ActionButton> GetButtons()
    {
        foreach (var control in Children)
        {
            if (control is ActionButton button)
                yield return button;
        }
    }
}
