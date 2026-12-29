using ACE.Entity.Enum;
using ACE.Server.Command;
using ACE.Server.Entity;
using ACE.Server.Entity.Actions;
using ACE.Server.Network;
using ACE.Server.Network.GameMessages.Messages;
using ACE.Server.WorldObjects;

namespace AppearanceSlots;

public static class Commands
{
    const int PerPage = 25;

    [CommandHandler("wardrobe", AccessLevel.Player, CommandHandlerFlag.RequiresWorld, -1,
        "Wear the look of other armour and clothing over your own.", "unlock | list [slot or name] [page] | wear # | preview [#] | clear [slot or all]")]
    public static void Run(Session session, params string[] args)
    {
        var p = session.Player;
        var w = Mod.For(p);
        if (w == null) { Say(p, "Your wardrobe could not be loaded. Please tell an admin."); return; }
        var rest = string.Join(" ", args.Skip(1)).Trim();
        try
        {
            switch (args.FirstOrDefault()?.ToLowerInvariant())
            {
                case "unlock": Unlock(p, w); break;
                case "list": List(p, w, args.Skip(1).ToArray()); break;
                case "wear": Wear(p, w, rest); break;
                case "preview": Preview(p, w, rest); break;
                case "clear": Clear(p, w, rest); break;
                default: Help(p, w); break;
            }
        }
        catch (Exception e)
        {
            Mod.Log.Error($"/wardrobe {string.Join(" ", args)} by {p.Name}", e);
            Say(p, "That did not work, and nothing was changed.");
        }
    }

    static void Say(Player p, string text) =>
        p.Session?.Network.EnqueueSend(new GameMessageSystemChat(text, ChatMessageType.Broadcast));

    static void Help(Player p, Wardrobe w)
    {
        var s = Mod.Settings;
        Say(p, $"Wardrobe: {w.Looks.Length} looks unlocked on this account.");
        foreach (var l in w.WornBy(p.Guid.Full)) Say(p, $"  Wearing {Line(l)}");
        Say(p, $"/wardrobe unlock: unlock the look of the item you last examined. New look {s.Price(s.UnlockCost)}, another colour {s.Price(s.ColourCost)}. You keep the item.");
        Say(p, "/wardrobe preview: try on the item you last examined. Only you see it. Add a number to try an unlocked look.");
        Say(p, "/wardrobe list [slot or name] [page]: your unlocked looks and their numbers.");
        Say(p, $"/wardrobe wear #: put a look on ({s.Price(s.WearCost)}).");
        Say(p, "/wardrobe clear [slot or all]: back to your real gear.");
        Say(p, $"Slots: {Slots.AllNames}.");
    }

    static string Line(Look l) => $"#{l.Id} {l.Name} ({Slots.Names(l.Slots)})";

    /// <summary>The look of an item the player is holding or wearing, or null with the reason.</summary>
    static Look? LookOf(Player p, uint? guid, Player.SearchLocations where, out string why)
    {
        why = "Examine an item you own first, then use the command.";
        var item = guid == null ? null : p.FindObject(guid.Value, where);
        if (item == null) return null;
        var slots = Slots.From(item.ValidLocations);
        why = $"{item.NameWithMaterial} has no look to use. Armour, clothing and cloaks do; weapons, shields and jewellery do not.";
        if (slots == Slot.None || item.ItemType is not (ItemType.Armor or ItemType.Clothing) || item.ClothingBase == null) return null;
        var look = new Look(0, item.NameWithMaterial, slots, item.ClothingBase.Value, item.PaletteTemplate, Math.Round(item.Shade ?? 0, 4));
        why = $"{look.Name} has no model for your race.";
        return Fits(p, look) ? look : null;
    }

    static bool Fits(Player p, Look look) => Overlay.Fit(Overlay.Table(look), Mod.Setups(p)) != null;

    const Player.SearchLocations Mine = Player.SearchLocations.MyInventory | Player.SearchLocations.MyEquippedItems;

    static bool CanPay(Player p, int cost, out string why)
    {
        var have = p.GetNumInventoryItemsOfWCID(Mod.Settings.NoteWcid);
        why = p.IsTrading || p.IsBusy ? "Finish what you are doing first." : $"That costs {Mod.Settings.Price(cost)} and you have {have}.";
        return !p.IsTrading && !p.IsBusy && have >= cost;
    }

    static bool Pay(Player p, int cost)
    {
        if (cost == 0) return true;
        if (!p.TryConsumeFromInventoryWithNetworking(Mod.Settings.NoteWcid, cost)) return false;
        p.RushNextPlayerSave(5);
        return true;
    }

    static void Unlock(Player p, Wardrobe w)
    {
        var guid = p.RequestedAppraisalTarget;
        if (LookOf(p, guid, Mine, out var why) is not { } look) { Say(p, why); return; }
        if (w.Find(look) is { } had) { Say(p, $"Already unlocked: {Line(had)}."); return; }
        int Cost() => w.HasModel(look.ClothingBase) ? Mod.Settings.ColourCost : Mod.Settings.UnlockCost;
        var cost = Cost();
        if (!CanPay(p, cost, out why)) { Say(p, why); return; }

        void Buy()
        {
            // up to half a minute may have passed since the question: check it all again
            if (LookOf(p, guid, Mine, out var no) is not { } now || !now.Same(look)) { Say(p, "You no longer have that item."); return; }
            if (Cost() != cost) { Say(p, "The price has changed. Please try again."); return; }
            if (!CanPay(p, cost, out no)) { Say(p, no); return; }
            try
            {
                var got = w.Unlock(look, () => Pay(p, cost));
                Say(p, got == null ? "That did not work, and nothing was unlocked." : $"Unlocked {Line(got)}. Put it on with /wardrobe wear {got.Id}");
            }
            catch (Exception e)
            {
                Mod.Log.Error($"Unlock by {p.Name}", e);
                Say(p, "Your wardrobe could not be saved, so nothing was unlocked or paid.");
            }
        }
        var ask = $"Unlock the look of {look.Name} for {Mod.Settings.Price(cost)}? You keep the item.";
        if (!p.ConfirmationManager.EnqueueSend(new Confirmation_Custom(p.Guid, Buy), ask)) Say(p, "Answer the question already on your screen first.");
    }

    static void List(Player p, Wardrobe w, string[] args)
    {
        var page = 1;
        if (args.Length > 0 && int.TryParse(args[^1], out var n)) { page = Math.Max(1, n); args = args[..^1]; }
        var find = string.Join(" ", args);
        var slot = Slots.Parse(find);
        var found = w.Looks.Where(l => find == "" || (slot != Slot.None ? (l.Slots & slot) != 0 : l.Name.Contains(find, StringComparison.OrdinalIgnoreCase)))
                     .OrderBy(l => l.Slots).ThenBy(l => l.Name).ToArray();
        if (found.Length == 0) { Say(p, find == "" ? "Nothing unlocked yet. Examine an item, then /wardrobe unlock." : $"No unlocked looks match \"{find}\"."); return; }
        var pages = (found.Length + PerPage - 1) / PerPage;
        page = Math.Min(page, pages);
        var on = w.WornBy(p.Guid.Full).Select(l => l.Id).ToHashSet();
        Say(p, $"Unlocked looks, page {page} of {pages}:");
        foreach (var l in found.Skip((page - 1) * PerPage).Take(PerPage)) Say(p, "  " + Line(l) + (on.Contains(l.Id) ? ", wearing" : ""));
    }

    static Look? ByNumber(Player p, Wardrobe w, string text)
    {
        var look = int.TryParse(text.TrimStart('#'), out var id) ? w.Find(id) : null;
        if (look == null) Say(p, "Give the number of an unlocked look. /wardrobe list shows them.");
        else if (!Fits(p, look)) { Say(p, $"{look.Name} has no model for your race."); return null; }
        return look;
    }

    static void Wear(Player p, Wardrobe w, string text)
    {
        if (ByNumber(p, w, text) is not { } look) return;
        if (w.WornBy(p.Guid.Full).Contains(look)) { Say(p, $"Already wearing {Line(look)}."); return; }
        var cost = Mod.Settings.WearCost;
        if (!CanPay(p, cost, out var why)) { Say(p, why); return; }
        var before = w.WornBy(p.Guid.Full);
        w.Wear(p.Guid.Full, look);
        if (!Pay(p, cost)) { w.Clear(p.Guid.Full, look.Slots); foreach (var l in before) w.Wear(p.Guid.Full, l); Say(p, "That did not work, and nothing was changed."); return; }
        Refresh(p);
        Say(p, $"Wearing {Line(look)}.");
        if (!Mod.Showing(p, new[] { look }).Any()) Say(p, "It will show once you wear real gear there and your helm or cloak is set to show.");
    }

    static void Clear(Player p, Wardrobe w, string text)
    {
        var slots = text == "" || text.Equals("all", StringComparison.OrdinalIgnoreCase) ? (Slot)~0 : Slots.Parse(text);
        if (slots == Slot.None) { Say(p, $"Slots: {Slots.AllNames}, or all."); return; }
        var off = w.Clear(p.Guid.Full, slots);
        if (off.Length == 0) { Say(p, "No look is on there."); return; }
        Refresh(p);
        Say(p, $"Taken off: {string.Join(", ", off.Select(l => l.Name))}.");
    }

    static void Preview(Player p, Wardrobe w, string text)
    {
        Look? look;
        if (text != "") { if ((look = ByNumber(p, w, text)) == null) return; }
        else if ((look = LookOf(p, p.RequestedAppraisalTarget, Player.SearchLocations.Everywhere, out var why)) == null) { Say(p, why); return; }

        AppearancePatch.Preview = Wardrobe.With(w.WornBy(p.Guid.Full), look);
        try { p.Session.Network.EnqueueSend(new GameMessageObjDescEvent(p)); }
        finally { AppearancePatch.Preview = null; }
        var secs = Mod.Settings.PreviewSeconds;
        Say(p, $"Trying on {look.Name} for {secs} seconds. Only you can see it.");
        if (!Mod.Showing(p, new[] { look }).Any()) Say(p, "It will not show until you wear real gear there and your helm or cloak is set to show.");
        var back = new ActionChain();
        back.AddDelaySeconds(secs);
        back.AddAction(p, () => p.Session?.Network.EnqueueSend(new GameMessageObjDescEvent(p)));
        back.EnqueueChain();
    }

    /// <summary>Sends the new appearance to the player and everyone who can see them.</summary>
    static void Refresh(Player p) => p.EnqueueBroadcast(new GameMessageObjDescEvent(p));
}
