using System.Collections.Concurrent;
using ACE.DatLoader;
using ACE.DatLoader.FileTypes;
using ACE.Entity;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Server.Mods;
using ACE.Server.WorldObjects;
using HarmonyLib;
using log4net;

namespace AppearanceSlots;

public class Mod : IHarmonyMod
{
    public static readonly ILog Log = LogManager.GetLogger(typeof(Mod));
    public static Settings Settings { get; private set; } = new();
    static string Folder => Path.Combine(ModManager.ModPath, "AppearanceSlots");
    static ConcurrentDictionary<uint, Lazy<Wardrobe?>> wardrobes = new();
    readonly Harmony harmony = new("AaronOriginate.AppearanceSlots");

    public void Initialize()
    {
        Settings = Settings.Load(Path.Combine(Folder, "Settings.json"));
        wardrobes = new();
        harmony.PatchAll(typeof(Mod).Assembly);
    }

    public void Dispose() => harmony.UnpatchAll(harmony.Id);

    /// <summary>The account's wardrobe. Null if its file cannot be read: it is then left alone, not written over.</summary>
    public static Wardrobe? For(Player player)
    {
        var account = player.Character.AccountId;
        return wardrobes.GetOrAdd(account, a => new Lazy<Wardrobe?>(() =>
        {
            var path = Path.Combine(Folder, "Data", $"{a}.json");
            try { return new Wardrobe(path); }
            catch (Exception e) { Log.Error($"Cannot read {path}. Fix or move it, then restart the mod.", e); return null; }
        })).Value;
    }

    /// <summary>Model ids to look a character up by: its own, then the standard one for its race and gender.</summary>
    public static uint[] Setups(Player p)
    {
        var ids = new List<uint> { p.SetupTableId };
        if (DatManager.PortalDat.CharGen.HeritageGroups.TryGetValue((uint)(p.GetProperty(PropertyInt.HeritageGroup) ?? 0), out var race)
            && race.Genders.TryGetValue(p.GetProperty(PropertyInt.Gender) ?? 0, out var sex))
            ids.Add(sex.SetupID);
        return ids.ToArray();
    }

    /// <summary>The looks that show right now, given the character's real gear and their helm and cloak options.</summary>
    public static IEnumerable<Look> Showing(Player p, IEnumerable<Look> looks)
    {
        var gear = Slot.None;
        foreach (var item in p.EquippedObjects.Values)
            if (item.ItemType is ItemType.Armor or ItemType.Clothing) gear |= Slots.From(item.CurrentWieldedLocation);
        var helm = p.GetCharacterOption(CharacterOption.ShowYourHelmOrHeadGear);
        var cloak = p.GetCharacterOption(CharacterOption.ShowYourCloak);
        return looks.Where(l => (!Settings.RequireWornItem || (l.Slots & gear) != 0)
                                && (l.Slots != Slot.Head || helm) && (l.Slots != Slot.Cloak || cloak));
    }
}

[HarmonyPatch(typeof(Creature), nameof(Creature.CalculateObjDesc))]
public static class AppearancePatch
{
    /// <summary>Set while a preview message is built, on that thread only: these looks are used instead.</summary>
    [ThreadStatic] public static Look[]? Preview;

    public static void Postfix(Creature __instance, ObjDesc __result)
    {
        if (__instance is not Player player) return;
        try
        {
            var looks = Preview ?? Mod.For(player)?.WornBy(player.Guid.Full);
            if (looks is not { Length: > 0 }) return;
            var setups = Mod.Setups(player);
            var showing = Mod.Showing(player, looks).Where(l => Overlay.Fit(Overlay.Table(l), setups) != null).ToArray();
            if (showing.Length == 0) return;

            var taken = showing.Aggregate(Slot.None, (s, l) => s | l.Slots);
            var gear = player.EquippedObjects.Values.Where(i => i.ClothingBase != null && Slots.From(i.CurrentWieldedLocation) != Slot.None)
                             .ToLookup(i => (Slots.From(i.CurrentWieldedLocation) & ~taken) == 0, i => i.ClothingBase!.Value);
            Overlay.Hide(__result, gear[true], gear[false], DatManager.PortalDat.ReadFromDat<SetupModel>(player.SetupTableId).Parts, setups);
            Overlay.Apply(__result, showing, setups);
        }
        catch (Exception e)
        {
            Mod.Log.Error($"Appearance of {player.Name} left as it was", e);
        }
    }
}
