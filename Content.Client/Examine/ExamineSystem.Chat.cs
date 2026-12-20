using System.Linq;
using Content.Client.Inventory;
using Content.Client.UserInterface.Systems.Chat;
using Content.Shared.Chat;
using Content.Shared.IdentityManagement;
using Content.Shared.Inventory;
using Robust.Client.GameObjects;
using Robust.Shared.Utility;

namespace Content.Client.Examine;

public sealed partial class ExamineSystem
{
    private void WriteExamineChat(FormattedMessage report)
    {
        var chat = _userInterfaceManager.GetUIController<ChatUIController>();
        chat.ProcessChatMessage(new ChatMessage(ChatChannel.Visual, report.ToString(), report.ToMarkup(),
            NetEntity.Invalid, null), speechBubble: false);
    }

    private FormattedMessage BuildExamineReport(EntityUid viewer, EntityUid target, FormattedMessage description)
    {
        var name = FormattedMessage.EscapeText(Identity.Name(target, EntityManager, viewer));
        var report = FormattedMessage.FromMarkupPermissive($"[bold]{name}[/bold]");
        if (!string.IsNullOrWhiteSpace(description.ToString()))
        {
            report.AddText("\n");
            report.AddMessage(description);
        }

        if (!IsInDetailsRange(viewer, target) ||
            !TryComp<InventorySlotsComponent>(target, out var visuals) ||
            !TryComp<SpriteComponent>(target, out var sprite) ||
            !TryComp<InventoryComponent>(target, out var inv))
            return report;

        var inventory = EntityManager.System<InventorySystem>();
        var covered = inventory.TryGetSlotEntity(target, "outerClothing", out _, inv);
        var slots = inventory.GetSlotEnumerator((target, inv));
        while (slots.NextItem(out var item, out var slot))
        {
            // Existing inventory slots need not be visible on the character.
            if (slot.StripHidden ||
                (slot.SlotFlags & (SlotFlags.POCKET | SlotFlags.SUITSTORAGE | SlotFlags.IDCARD | SlotFlags.PREVENTEQUIP)) != 0 ||
                (covered && (slot.SlotFlags & SlotFlags.INNERCLOTHING) != 0) ||
                !visuals.VisualLayerKeys.TryGetValue(slot.Name, out var keys) ||
                !keys.Any(key => _sprite.LayerMapTryGet((target, sprite), key, out var idx, false) && sprite[idx].Visible))
                continue;

            report.AddText("\n");
            report.AddText(Loc.GetString("rockhill-examine-wearing", ("item", Identity.Name(item, EntityManager, viewer))));
        }
        return report;
    }
}
