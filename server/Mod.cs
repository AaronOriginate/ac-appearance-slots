using ACE.DatLoader;
using ACE.DatLoader.FileTypes;
using ACE.Entity;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Server.Entity.Actions;
using ACE.Server.Mods;
using ACE.Server.Network.GameMessages.Messages;
using ACE.Server.WorldObjects;
using HarmonyLib;
using log4net;

namespace AppearanceSlots;

public class Mod : IHarmonyMod
{
    public static readonly ILog Log = LogManager.GetLogger(typeof(Mod));
    public static Settings Settings { get; private set; } = new();
    readonly Harmony harmony = new("AaronOriginate.AppearanceSlots");

    public void Initialize()
    {
        Settings = Settings.Load(Path.Combine(ModManager.ModPath, "AppearanceSlots", "Settings.json"));
        harmony.PatchAll(typeof(Mod).Assembly);
    }

    public void Dispose() => harmony.UnpatchAll(harmony.Id);
}

/// <summary>
/// A character's appearance slots. They are properties on the character, so ACE saves them with it. The item itself
/// stays in the character's pack and the slot points at it: nothing here can lose or copy an item.
/// </summary>
public static class Appearance
{
    // Sent to the owner's client under the same numbers. See client/PROTOCOL.md.
    const PropertyInt UnlockedId = (PropertyInt)41000, CostId = (PropertyInt)41001;
    static PropertyInstanceId ItemId(int slot) => (PropertyInstanceId)(41010 + slot);

    public static Slot Unlocked(Player p) => (Slot)(p.GetProperty(UnlockedId) ?? 0);
    public static void Unlock(Player p, Slot s) => p.SetProperty(UnlockedId, (int)(Unlocked(p) | s));

    public static uint[] Held(Player p) => Enumerable.Range(0, Slots.Count).Select(i => p.GetProperty(ItemId(i)) ?? 0).ToArray();

    /// <summary>Saves what the slots hold, then shows it to the player and everyone who can see them.</summary>
    public static void Hold(Player p, uint[] items)
    {
        for (var i = 0; i < Slots.Count; i++)
            if (items[i] == 0) p.RemoveProperty(ItemId(i)); else p.SetProperty(ItemId(i), items[i]);
        Tell(p);
        p.EnqueueBroadcast(new GameMessageObjDescEvent(p));
    }

    /// <summary>Sends the owner's client the state of the slots. A client that does not know them ignores it.</summary>
    public static void Tell(Player p)
    {
        if (p.Session == null) return;
        var held = Held(p);
        p.Session.Network.EnqueueSend(new GameMessagePrivateUpdatePropertyInt(p, CostId, Mod.Settings.SlotCost));
        for (var i = 0; i < Slots.Count; i++)
            p.Session.Network.EnqueueSend(new GameMessagePrivateUpdateInstanceID(p, ItemId(i), held[i]));
        p.Session.Network.EnqueueSend(new GameMessagePrivateUpdatePropertyInt(p, UnlockedId, (int)Unlocked(p)));
    }

    /// <summary>Empties slots whose item has left the pack: sold, traded, dropped, or put on for real.</summary>
    public static void Tidy(Player p)
    {
        var gone = Held(p).Where(g => g != 0 && p.GetInventoryItem(g) == null).ToHashSet();
        if (gone.Count > 0) TakeOut(p, gone);
    }

    public static void TakeOut(Player p, ICollection<uint> items)
    {
        var held = Held(p);
        var looks = Looks(p, held);
        // an item with no look any more goes too, so that it cannot hold a slot and show nothing
        Hold(p, Slots.Take(held, held.Where(g => g != 0 && (items.Contains(g) || !looks.ContainsKey(g))).ToHashSet(), g => looks[g].Slots, g => Overlay.Layer(looks[g])));
    }

    static Dictionary<uint, Look> Looks(Player p, uint[] held)
    {
        var looks = new Dictionary<uint, Look>();
        foreach (var g in held.Where(g => g != 0).Distinct())
            if (p.GetInventoryItem(g) is { } item && Of(item) is { } look && Fits(p, look)) looks[g] = look;
        return looks;
    }

    /// <summary>An item's look, or null if it has none: weapons, shields, jewellery and items with no clothing model.</summary>
    public static Look? Of(WorldObject item)
    {
        var slots = Slots.From(item.ValidLocations);
        return slots == Slot.None || item.ClothingBase == null || item.ItemType is not (ItemType.Armor or ItemType.Clothing)
            ? null : new Look(slots, item.ClothingBase.Value, item.PaletteTemplate, item.Shade ?? 0);
    }

    public static bool Fits(Player p, Look look) => Overlay.Fit(Overlay.Table(look), Setups(p)) != null;

    /// <summary>Model ids to look a character up by: its own, then the standard one for its race and gender.</summary>
    static uint[] Setups(Player p)
    {
        var ids = new List<uint> { p.SetupTableId };
        if (DatManager.PortalDat.CharGen.HeritageGroups.TryGetValue((uint)(p.GetProperty(PropertyInt.HeritageGroup) ?? 0), out var race)
            && race.Genders.TryGetValue(p.GetProperty(PropertyInt.Gender) ?? 0, out var sex))
            ids.Add(sex.SetupID);
        return ids.ToArray();
    }

    public static void Draw(Player p, ObjDesc desc)
    {
        var held = Held(p);
        var all = Looks(p, held);
        if (all.Count == 0) return;
        var gear = p.EquippedObjects.Values.Where(i => i.ClothingBase != null)
                    .Select(i => (slots: Slots.From(i.CurrentWieldedLocation), model: i.ClothingBase!.Value)).Where(g => g.slots != Slot.None).ToArray();
        var worn = gear.Aggregate(Slot.None, (s, g) => s | g.slots);
        var helm = p.GetCharacterOption(CharacterOption.ShowYourHelmOrHeadGear);
        var cloak = p.GetCharacterOption(CharacterOption.ShowYourCloak);
        var looks = Slots.Order(held, all.Keys, g => all[g].Slots, g => Overlay.Layer(all[g])).Select(g => all[g])
            .Where(l => (l.Slots != Slot.Head || helm) && (l.Slots != Slot.Cloak || cloak)
                        && (!Mod.Settings.RequireWornItem || (l.Slots & worn) != 0)).ToArray();
        if (looks.Length == 0) return;

        var taken = looks.Aggregate(Slot.None, (s, l) => s | l.Slots);
        var split = gear.ToLookup(g => (g.slots & ~taken) == 0, g => g.model);
        var setups = Setups(p);
        Overlay.Hide(desc, split[true], split[false], DatManager.PortalDat.ReadFromDat<SetupModel>(p.SetupTableId).Parts, setups);
        Overlay.Apply(desc, looks, setups);
    }

    public static void Later(Player p, double seconds, Action<Player> what)
    {
        var chain = new ActionChain();
        chain.AddDelaySeconds(seconds);
        chain.AddAction(p, () => what(p));
        chain.EnqueueChain();
    }
}

[HarmonyPatch]
public static class Patches
{
    static void Safely(Player p, string what, Action act)
    {
        try { act(); } catch (Exception e) { Mod.Log.Error($"{what} for {p.Name}", e); }
    }

    [HarmonyPostfix, HarmonyPatch(typeof(Creature), nameof(Creature.CalculateObjDesc))]
    public static void Drawn(Creature __instance, ObjDesc __result)
    {
        if (__instance is Player p) Safely(p, "Drawing appearance slots", () => Appearance.Draw(p, __result));
    }

    // a few seconds on, once the client has its own copy of the character to put these on
    [HarmonyPostfix, HarmonyPatch(typeof(Player), nameof(Player.PlayerEnterWorld))]
    public static void Entered(Player __instance) =>
        Appearance.Later(__instance, 3, p => Safely(p, "Appearance slots at login", () => { Appearance.Tidy(p); Appearance.Tell(p); }));

    // Moving an item between packs also takes it out for a moment, so look again shortly after.
    [HarmonyPostfix, HarmonyPatch(typeof(Container), nameof(Container.TryRemoveFromInventory),
        new[] { typeof(ObjectGuid), typeof(WorldObject), typeof(bool) }, new[] { ArgumentType.Normal, ArgumentType.Out, ArgumentType.Normal })]
    public static void Removed(Container __instance, ObjectGuid objectGuid, WorldObject item, bool __result)
    {
        if (!__result || (__instance as Player ?? __instance.Container as Player) is not { } p) return;
        if (item is Container || Appearance.Held(p).Contains(objectGuid.Full))
            Appearance.Later(p, 1, q => Safely(q, "Checking appearance slots", () => Appearance.Tidy(q)));
    }
}
