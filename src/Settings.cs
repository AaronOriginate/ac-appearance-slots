using System.Text.Json;

namespace AppearanceSlots;

/// <summary>Read from Settings.json in the mod's folder when the mod starts.</summary>
public class Settings
{
    /// <summary>What unlocks are paid in. 20630 is the 250,000 trade note (MMD).</summary>
    public uint NoteWcid { get; set; } = 20630;
    public string NoteName { get; set; } = "MMD";

    /// <summary>Notes to unlock a look the account does not have yet.</summary>
    public int UnlockCost { get; set; } = 4;

    /// <summary>Notes to unlock another colour of a look the account already has.</summary>
    public int ColourCost { get; set; } = 1;

    /// <summary>Notes each time an unlocked look is put on.</summary>
    public int WearCost { get; set; } = 0;

    /// <summary>True: a look only shows while real gear is worn in one of its slots.</summary>
    public bool RequireWornItem { get; set; } = true;

    public int PreviewSeconds { get; set; } = 15;

    public static Settings Load(string path)
    {
        if (!File.Exists(path)) return new Settings();
        var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(path)) ?? new Settings();
        if (s.UnlockCost < 0 || s.ColourCost < 0 || s.WearCost < 0 || s.PreviewSeconds < 1)
            throw new InvalidDataException("Settings.json: costs cannot be negative and PreviewSeconds must be at least 1");
        return s;
    }

    public string Price(int notes) => notes == 0 ? "free" : notes == 1 ? $"1 {NoteName}" : $"{notes} {NoteName}s";
}
