using System.Globalization;
using ACE.Entity.Enum;
using ACE.Server.Command;
using ACE.Server.Entity;
using ACE.Server.Network;
using ACE.Server.Network.GameMessages.Messages;
using ACE.Server.WorldObjects;

namespace AppearanceSlots;

/// <summary>The inventory window sends these when slots are clicked and items dropped. They also work typed, on any client.</summary>
public static class Commands
{
    [CommandHandler("appearance", AccessLevel.Player, CommandHandlerFlag.RequiresWorld, -1,
        "Appearance slots: look like one item, with the stats of the gear underneath.", "[unlock slot | set [item id] | clear slot or all]")]
    public static void Run(Session session, params string[] args)
    {
        var p = session.Player;
        var rest = string.Join(" ", args.Skip(1)).Trim();
        try
        {
            switch (args.FirstOrDefault()?.ToLowerInvariant())
            {
                case "unlock": Unlock(p, rest); break;
                case "set": Set(p, rest); break;
                case "clear": Clear(p, rest); break;
                default: Status(p); break;
            }
        }
        catch (Exception e)
        {
            Mod.Log.Error($"/appearance {string.Join(" ", args)} by {p.Name}", e);
            Say(p, "That did not work.");
        }
    }

    static void Say(Player p, string text) =>
        p.Session?.Network.EnqueueSend(new GameMessageSystemChat(text, ChatMessageType.Broadcast));

    static void Status(Player p)
    {
        var held = Appearance.Held(p);
        var open = Appearance.Unlocked(p);
        for (var i = 0; i < Slots.Count; i++)
        {
            var slot = (Slot)(1 << i);
            var item = held[i] == 0 ? null : Appearance.Item(p, held[i]);
            Say(p, $"{Slots.Names(slot)}: {((open & slot) == 0 ? "locked" : item?.NameWithMaterial ?? "empty")}");
        }
        Say(p, $"/appearance unlock <slot>: {Mod.Settings.Price(Mod.Settings.SlotCost)} a slot. /appearance set: use the item you last examined. /appearance clear <slot or all>.");
    }

    static void Unlock(Player p, string text)
    {
        var slot = Slots.Parse(text);
        if (slot == Slot.None) Say(p, $"Slots: {Slots.Names((Slot)~0)}.");
        else if ((Appearance.Unlocked(p) & slot) != 0) Say(p, $"Your {Slots.Names(slot)} appearance slot is already unlocked.");
        else Buy(p, slot, null);
    }

    static bool Occupied(Player p)
    {
        if (!p.IsTrading && !p.IsBusy && !p.IsDead && !p.Teleporting && !p.IsLoggingOut) return false;
        Say(p, "Finish what you are doing first.");
        return true;
    }

    static bool CanPay(Player p, int cost)
    {
        var have = p.GetNumInventoryItemsOfWCID(Mod.Settings.NoteWcid);
        if (Occupied(p)) return false;
        if (have < cost) Say(p, $"That costs {Mod.Settings.Price(cost)} and you have {have}.");
        else return true;
        return false;
    }

    /// <summary>Asks, takes the notes, unlocks the slots, then does the rest.</summary>
    static void Buy(Player p, Slot slots, Action? then)
    {
        var cost = Slots.HowMany(slots) * Mod.Settings.SlotCost;
        if (!CanPay(p, cost)) return;
        var many = Slots.HowMany(slots) > 1 ? "slots" : "slot";
        void Yes()
        {
            try
            {
                // time has passed since the question: check it all again
                if ((Appearance.Unlocked(p) & slots) != 0) { Say(p, "That has changed. Please try again."); return; }
                if (!CanPay(p, cost)) return;
                if (cost > 0 && !p.TryConsumeFromInventoryWithNetworking(Mod.Settings.NoteWcid, cost)) { Say(p, "That did not work."); return; }
                Appearance.Unlock(p, slots);
                p.SavePlayerToDatabase();   // the notes are gone for good already, so the slot must be too
                Appearance.Tell(p);
                Say(p, $"Unlocked your {Slots.Names(slots)} appearance {many}.");
                then?.Invoke();
            }
            catch (Exception e) { Mod.Log.Error($"Unlocking {slots} for {p.Name}", e); Say(p, "That did not work."); }
        }
        if (!p.ConfirmationManager.EnqueueSend(new Confirmation_Custom(p.Guid, Yes), $"Unlock your {Slots.Names(slots)} appearance {many} for {Mod.Settings.Price(cost)}?"))
            Say(p, "Answer the question already on your screen first.");
    }

    static void Set(Player p, string text)
    {
        uint? guid = p.RequestedAppraisalTarget;
        if (text != "")
        {
            if (!uint.TryParse(text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? text[2..] : text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var id))
            { Say(p, "That is not an item id."); return; }
            guid = id;
        }
        var item = guid == null ? null : p.GetInventoryItem(guid.Value) ?? Appearance.Item(p, guid.Value);
        if (item == null) { Say(p, "The item has to be in your pack."); return; }
        if (item.Lifespan != null) { Say(p, $"{item.NameWithMaterial} will not last, so it cannot go in an appearance slot."); return; }
        if (Appearance.Of(item) is not { } look) { Say(p, $"{item.NameWithMaterial} cannot go in an appearance slot. Armour, clothing and cloaks can."); return; }
        if (!Appearance.Fits(p, look)) { Say(p, $"{item.NameWithMaterial} has no model for your race."); return; }

        void Put()
        {
            if (Occupied(p)) return;
            // look it up again: the question may have been on screen for a while
            var now = p.GetInventoryItem(item.Guid) ?? Appearance.Item(p, item.Guid.Full);
            if (now == null) Say(p, "The item has to be in your pack.");
            else if (!Appearance.PutIn(p, now, look.Slots)) Say(p, "There is no room in your pack for what comes out.");
        }
        var locked = look.Slots & ~Appearance.Unlocked(p);
        if (locked == Slot.None) Put(); else Buy(p, locked, Put);
    }

    static void Clear(Player p, string text)
    {
        var slots = text.Equals("all", StringComparison.OrdinalIgnoreCase) ? (Slot)~0 : Slots.Parse(text);
        if (slots == Slot.None) { Say(p, $"Slots: {Slots.Names((Slot)~0)}, or all."); return; }
        if (Occupied(p)) return;
        var held = Appearance.Held(p);
        if (!Appearance.TakeOut(p, Slots.Numbers(slots).Select(i => held[i]).Where(g => g != 0).ToHashSet())) Say(p, "There is no room in your pack.");
    }
}
