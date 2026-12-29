using System.Text.Json;

namespace AppearanceSlots;

/// <summary>Read from Settings.json in the mod's folder when the mod starts.</summary>
public class Settings
{
    /// <summary>What slots are paid for in. 20630 is the 250,000 trade note (MMD).</summary>
    public uint NoteWcid { get; set; } = 20630;
    public string NoteName { get; set; } = "MMD";

    /// <summary>Notes to unlock one slot, once per character.</summary>
    public int SlotCost { get; set; } = 10;

    /// <summary>True: a look only shows while real gear is worn in one of its slots.</summary>
    public bool RequireWornItem { get; set; }

    public static Settings Load(string path)
    {
        if (!File.Exists(path)) return new Settings();
        var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(path)) ?? new Settings();
        return s.SlotCost >= 0 ? s : throw new InvalidDataException("Settings.json: SlotCost cannot be negative");
    }

    public string Price(int notes) => notes == 0 ? "free" : notes == 1 ? $"1 {NoteName}" : $"{notes} {NoteName}s";
}
