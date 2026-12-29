using System.Numerics;
using ACE.Entity.Enum;

namespace AppearanceSlots;

/// <summary>The appearance slots. The bit number is the slot's number in the messages to the client: do not reorder.</summary>
[Flags]
public enum Slot
{
    None = 0,
    Head = 1, Chest = 2, Abdomen = 4, UpperArms = 8, LowerArms = 16, Hands = 32,
    UpperLegs = 64, LowerLegs = 128, Feet = 256, Cloak = 512,
}

/// <summary>How an item looks, and the slots it takes: every one it covers, as when it is really worn.</summary>
public record Look(Slot Slots, uint ClothingBase, int? Palette, double Shade);

public static class Slots
{
    public const int Count = 10;

    static readonly (EquipMask mask, string name)[] Map =
    {
        (EquipMask.HeadWear, "head"),
        (EquipMask.ChestWear | EquipMask.ChestArmor, "chest"),
        (EquipMask.AbdomenWear | EquipMask.AbdomenArmor, "abdomen"),
        (EquipMask.UpperArmWear | EquipMask.UpperArmArmor, "upper arms"),
        (EquipMask.LowerArmWear | EquipMask.LowerArmArmor, "lower arms"),
        (EquipMask.HandWear, "hands"),
        (EquipMask.UpperLegWear | EquipMask.UpperLegArmor, "upper legs"),
        (EquipMask.LowerLegWear | EquipMask.LowerLegArmor, "lower legs"),
        (EquipMask.FootWear, "feet"),
        (EquipMask.Cloak, "cloak"),
    };

    public static IEnumerable<int> Numbers(Slot s) => Enumerable.Range(0, Count).Where(i => ((int)s & 1 << i) != 0);
    public static int HowMany(Slot s) => BitOperations.PopCount((uint)s);
    public static string Names(Slot s) => string.Join(", ", Numbers(s).Select(i => Map[i].name));

    public static Slot From(EquipMask? locations)
    {
        var s = Slot.None;
        for (var i = 0; i < Count; i++)
            if (((locations ?? EquipMask.None) & Map[i].mask) != 0) s |= (Slot)(1 << i);
        return s;
    }

    /// <summary>A slot from what a player typed ("chest", "Upper Arms", "upperarms"), or None.</summary>
    public static Slot Parse(string text)
    {
        static string Plain(string t) => t.Replace(" ", "").Replace("-", "").ToLowerInvariant();
        var i = Array.FindIndex(Map, m => Plain(m.name) == Plain(text));
        return i < 0 ? Slot.None : (Slot)(1 << i);
    }

    /// <summary>
    /// An item goes in on top. It takes every slot it covers; a bigger item already there keeps its other slots, so a
    /// girth over full leggings takes the abdomen and leaves the leggings on the legs.
    /// </summary>
    public static uint[] Put(uint[] held, uint item, Slot covers)
    {
        var after = (uint[])held.Clone();
        foreach (var i in Numbers(covers)) after[i] = item;
        return after;
    }

    /// <summary>Takes items out. A slot that leaves empty goes back to the topmost item left that covers it.</summary>
    public static uint[] Take(uint[] held, ICollection<uint> items, Func<uint, Slot> covers, Func<uint, uint> layer)
    {
        var left = Order(held, held.Where(g => g != 0 && !items.Contains(g)).Distinct(), covers, layer);
        return held.Select((g, i) => items.Contains(g) ? left.LastOrDefault(l => ((int)covers(l) & 1 << i) != 0) : g).ToArray();
    }

    /// <summary>
    /// Items from the bottom up. Whatever holds a slot another item also covers went in later, so it is above it.
    /// The rest go by layer, the game's own order for worn gear.
    /// </summary>
    public static List<uint> Order(uint[] held, IEnumerable<uint> items, Func<uint, Slot> covers, Func<uint, uint> layer)
    {
        var rest = items.OrderBy(layer).ToList();
        var done = new List<uint>();
        while (rest.Count > 0)
        {
            var next = rest.FirstOrDefault(top => !rest.Any(low => low != top && Numbers(covers(low)).Any(i => held[i] == top)), rest[0]);
            rest.Remove(next);
            done.Add(next);
        }
        return done;
    }
}
