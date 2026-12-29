using System.Runtime.CompilerServices;
using ACE.DatLoader;
using ACE.DatLoader.FileTypes;
using ACE.Entity;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Server.Entity.Actions;
using ACE.Server.Mods;
using ACE.Server.Network.GameEvent.Events;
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
/// A character's appearance slots. Items in them are out of the pack, as worn gear is, but are not worn: they give no
/// stats. Which item is in which slot is saved as properties on the character. In the database the items themselves
/// still belong to the character's main pack, so if a slot is not saved in time, or this mod is taken away, they are
/// back in the pack at the next login. No crash can lose or copy one.
/// </summary>
public static class Appearance
{
    // Sent to the owner's client under the same numbers. See client/PROTOCOL.md.
    const PropertyInt UnlockedId = (PropertyInt)41000, CostId = (PropertyInt)41001;
    static PropertyInstanceId ItemId(int slot) => (PropertyInstanceId)(41010 + slot);

    static readonly ConditionalWeakTable<Player, Dictionary<uint, WorldObject>> Slotted = new();
    static Dictionary<uint, WorldObject> Items(Player p) => Slotted.GetOrCreateValue(p);
    public static WorldObject? Item(Player p, uint guid) => Items(p).GetValueOrDefault(guid);

    static readonly ConditionalWeakTable<WorldObject, object> Away = new();
    /// <summary>Whether an item is in anyone's slot.</summary>
    public static bool IsSlotted(WorldObject item) => Away.TryGetValue(item, out _);

    public static Slot Unlocked(Player p) => (Slot)(p.GetProperty(UnlockedId) ?? 0);
    public static void Unlock(Player p, Slot s) => p.SetProperty(UnlockedId, (int)(Unlocked(p) | s));

    public static uint[] Held(Player p) => Enumerable.Range(0, Slots.Count).Select(i => p.GetProperty(ItemId(i)) ?? 0).ToArray();

    /// <summary>Saves what the slots hold, then shows it to the player and everyone who can see them.</summary>
    static void Hold(Player p, uint[] items)
    {
        Save(p, items);
        Tell(p);
        p.EnqueueBroadcast(new GameMessageObjDescEvent(p));
    }

    static void Save(Player p, uint[] items)
    {
        for (var i = 0; i < Slots.Count; i++)
            if (items[i] == 0) p.RemoveProperty(ItemId(i)); else p.SetProperty(ItemId(i), items[i]);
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

    /// <summary>At login, before the client is told what is in the pack: takes the items in the slots back out of it.</summary>
    public static void Load(Player p)
    {
        var held = Held(p);
        // The slots can be older than the pack after a crash. Skip items that have gone or no longer fit where they were.
        foreach (var g in held.Where(g => g != 0).Distinct())
            if (p.GetInventoryItem(g) is { } item && Of(item) is { } look
                && Enumerable.Range(0, Slots.Count).All(i => held[i] != g || Slots.Numbers(look.Slots).Contains(i)))
                FromPack(p, item);
        Save(p, Without(p, held, held.Where(g => g != 0 && Item(p, g) == null).ToHashSet()));
    }

    /// <summary>Tells the owner's client about the items in the slots, which the game does not send as they are not in the pack.</summary>
    public static void Show(Player p)
    {
        foreach (var item in Items(p).Values) Send(p, item);
        Tell(p);
    }

    static void Send(Player p, WorldObject item)
    {
        var owner = item.ContainerId;
        item.ContainerId = null;   // or the client would put it in the pack
        p.Session.Network.EnqueueSend(new GameMessageCreateObject(item));
        item.ContainerId = owner;
        // Saves run on another thread, so one could have caught it with no owner. This one, made after, puts that right.
        // It is also the only save the item gets while it is in a slot, as the game's own saves skip it.
        item.SaveBiotaToDatabase();
    }

    /// <summary>Lifts an item out of the pack. Send has to follow, as that saves it.</summary>
    static bool FromPack(Player p, WorldObject item)
    {
        if (!p.TryRemoveFromInventory(item.Guid, out var taken)) return false;
        p.EncumbranceVal += taken.EncumbranceVal ?? 0;   // it still weighs what it did, as worn gear does
        Items(p)[taken.Guid.Full] = taken;
        Away.AddOrUpdate(taken, p);
        taken.ContainerId = p.Guid.Full;
        return true;
    }

    static void ToPack(Player p, uint guid)
    {
        if (!Items(p).Remove(guid, out var item)) return;
        Away.Remove(item);
        p.EncumbranceVal -= item.EncumbranceVal ?? 0;
        if (!p.TryAddToInventory(item, out var pack, burdenCheck: false))
        {
            // Room was checked first, so this should not happen. The item is still the character's in the database.
            Mod.Log.Error($"No room for {item.Name} (0x{guid:X8}) in {p.Name}'s pack. It will be there at the next login.");
            return;
        }
        item.SaveBiotaToDatabase();
        p.Session.Network.EnqueueSend(new GameMessageCreateObject(item), new GameEventItemServerSaysContainId(p.Session, item, pack));
    }

    /// <summary>Moves an item from the pack into its slots. Items it covers completely go back to the pack. False if they have no room.</summary>
    public static bool PutIn(Player p, WorldObject item, Slot covers)
    {
        var before = Held(p);
        var after = Slots.Put(before, item.Guid.Full, covers);
        var leaving = before.Where(g => g != 0 && !after.Contains(g)).ToHashSet();
        var isNew = Item(p, item.Guid.Full) == null;
        if (leaving.Count > p.GetFreeInventorySlots() + (isNew ? 1 : 0)) return false;
        if (isNew)
        {
            if (!FromPack(p, item)) return false;
            // Not InventoryRemoveObject: that travels in another queue and can arrive after the create.
            p.Session.Network.EnqueueSend(new GameMessageDeleteObject(item));
            Send(p, item);
        }
        foreach (var g in leaving) ToPack(p, g);
        Hold(p, after);
        return true;
    }

    static uint[] Without(Player p, uint[] held, ICollection<uint> items)
    {
        var looks = Looks(p, held);
        return Slots.Take(held, items, g => looks.TryGetValue(g, out var l) ? l.Slots : Slot.None, g => looks.TryGetValue(g, out var l) ? Overlay.Layer(l) : 0);
    }

    /// <summary>Moves items from their slots to the pack. False if it has no room for them all.</summary>
    public static bool TakeOut(Player p, ICollection<uint> items)
    {
        if (items.Count > p.GetFreeInventorySlots()) return false;
        var after = Without(p, Held(p), items);
        foreach (var g in items) ToPack(p, g);
        Hold(p, after);
        return true;
    }

    static Dictionary<uint, Look> Looks(Player p, uint[] held)
    {
        var looks = new Dictionary<uint, Look>();
        foreach (var g in held.Where(g => g != 0).Distinct())
            if (Item(p, g) is { } item && Of(item) is { } look && Fits(p, look)) looks[g] = look;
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

    [HarmonyPrefix, HarmonyPatch(typeof(Player), nameof(Player.PlayerEnterWorld))]
    public static void Entering(Player __instance) => Safely(__instance, "Loading appearance slots", () => Appearance.Load(__instance));

    // a few seconds on, once the client has its own copy of the character to put these on
    [HarmonyPostfix, HarmonyPatch(typeof(Player), nameof(Player.PlayerEnterWorld))]
    public static void Entered(Player __instance) =>
        Appearance.Later(__instance, 3, p => Safely(p, "Showing appearance slots", () => Appearance.Show(p)));

    // Some of the game's slower actions, such as walking to a chest to put an item in it, do not stop if the item has
    // left the pack by the time they finish. These two make sure an item in a slot can never be put anywhere else too.
    [HarmonyPrefix, HarmonyPatch(typeof(Container), nameof(Container.TryAddToInventory), new[] { typeof(WorldObject), typeof(Container), typeof(int), typeof(bool), typeof(bool) },
        new[] { ArgumentType.Normal, ArgumentType.Out, ArgumentType.Normal, ArgumentType.Normal, ArgumentType.Normal })]
    public static bool Adding(WorldObject worldObject, ref Container? container, ref bool __result)
    {
        if (!Appearance.IsSlotted(worldObject)) return true;
        container = null;
        return __result = false;
    }

    [HarmonyPrefix, HarmonyPatch(typeof(Creature), nameof(Creature.TryEquipObject))]
    public static bool Equipping(WorldObject worldObject, ref bool __result) => !Appearance.IsSlotted(worldObject) || (__result = false);

    // Lets players examine the items in their own slots. Nothing else finds them there, so they cannot be sold,
    // traded, dropped or used until they are back in the pack.
    [ThreadStatic] static bool examining;

    [HarmonyPrefix, HarmonyPatch(typeof(Player), nameof(Player.HandleActionIdentifyObject))]
    public static void Examining() => examining = true;

    [HarmonyFinalizer, HarmonyPatch(typeof(Player), nameof(Player.HandleActionIdentifyObject))]
    public static void Examined() => examining = false;

    [HarmonyPostfix, HarmonyPatch(typeof(Player), nameof(Player.FindObject), new[] { typeof(ObjectGuid), typeof(Player.SearchLocations), typeof(Container), typeof(Container), typeof(bool) },
        new[] { ArgumentType.Normal, ArgumentType.Normal, ArgumentType.Out, ArgumentType.Out, ArgumentType.Out })]
    public static void Found(Player __instance, ObjectGuid objectGuid, ref WorldObject? __result)
    {
        if (examining) __result ??= Appearance.Item(__instance, objectGuid.Full);
    }
}
