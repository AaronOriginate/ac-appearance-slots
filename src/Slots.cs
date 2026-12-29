using ACE.Entity.Enum;

namespace AppearanceSlots;

/// <summary>The appearance slots. A look takes every slot its item covers, as the real item would.</summary>
[Flags]
public enum Slot
{
    None = 0,
    Head = 1, Chest = 2, Abdomen = 4, UpperArms = 8, LowerArms = 16, Hands = 32,
    UpperLegs = 64, LowerLegs = 128, Feet = 256, Cloak = 512,
}

public static class Slots
{
    static readonly (Slot slot, EquipMask mask, string name)[] Map =
    {
        (Slot.Head, EquipMask.HeadWear, "head"),
        (Slot.Chest, EquipMask.ChestWear | EquipMask.ChestArmor, "chest"),
        (Slot.Abdomen, EquipMask.AbdomenWear | EquipMask.AbdomenArmor, "abdomen"),
        (Slot.UpperArms, EquipMask.UpperArmWear | EquipMask.UpperArmArmor, "upperarms"),
        (Slot.LowerArms, EquipMask.LowerArmWear | EquipMask.LowerArmArmor, "lowerarms"),
        (Slot.Hands, EquipMask.HandWear, "hands"),
        (Slot.UpperLegs, EquipMask.UpperLegWear | EquipMask.UpperLegArmor, "upperlegs"),
        (Slot.LowerLegs, EquipMask.LowerLegWear | EquipMask.LowerLegArmor, "lowerlegs"),
        (Slot.Feet, EquipMask.FootWear, "feet"),
        (Slot.Cloak, EquipMask.Cloak, "cloak"),
    };

    public static Slot From(EquipMask? locations)
    {
        var s = Slot.None;
        foreach (var m in Map)
            if (((locations ?? EquipMask.None) & m.mask) != 0) s |= m.slot;
        return s;
    }

    /// <summary>A slot from what a player typed ("chest", "Upper Arms"), or None.</summary>
    public static Slot Parse(string text)
    {
        text = text.Replace(" ", "").Replace("-", "").ToLowerInvariant();
        return Map.FirstOrDefault(m => m.name == text).slot;
    }

    public static string Names(Slot s) => string.Join(", ", Map.Where(m => (s & m.slot) != 0).Select(m => m.name));
    public static string AllNames => string.Join(", ", Map.Select(m => m.name));
}
