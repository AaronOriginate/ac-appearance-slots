using System.Text.Json;

namespace AppearanceSlots;

/// <summary>One unlocked look: a model (ClothingBase) in one colour.</summary>
public record Look(int Id, string Name, Slot Slots, uint ClothingBase, int? Palette, double Shade)
{
    /// <summary>Same model and colour. Shade is a 0 to 1 blend, so it is compared to two places.</summary>
    public bool Same(Look o) => ClothingBase == o.ClothingBase && Palette == o.Palette && Math.Abs(Shade - o.Shade) < 0.005;
}

/// <summary>What one account has unlocked, and what each of its characters has on.</summary>
public class Wardrobe
{
    class Saved
    {
        public int NextId { get; set; } = 1;
        public List<Look> Looks { get; set; } = new();
        public Dictionary<uint, List<int>> Worn { get; set; } = new();
    }

    readonly string path;
    readonly object gate = new();
    Saved data = new();
    // Read on every appearance update by any world thread, so it is replaced whole and never changed in place.
    volatile Dictionary<uint, Look[]> worn = new();

    public Wardrobe(string path)
    {
        this.path = path;
        if (File.Exists(path))
            data = JsonSerializer.Deserialize<Saved>(File.ReadAllText(path)) ?? throw new InvalidDataException($"{path} is empty");
        Refresh();
    }

    public Look[] Looks { get { lock (gate) return data.Looks.ToArray(); } }
    public Look? Find(int id) { lock (gate) return data.Looks.Find(l => l.Id == id); }
    public Look? Find(Look same) { lock (gate) return data.Looks.Find(l => l.Same(same)); }
    public bool HasModel(uint clothingBase) { lock (gate) return data.Looks.Exists(l => l.ClothingBase == clothingBase); }

    public Look[] WornBy(uint character) => worn.TryGetValue(character, out var w) ? w : Array.Empty<Look>();

    /// <summary>
    /// Saves the new look to disk, then calls pay. If pay fails the look is taken away again, so nobody pays for a
    /// look that was not saved or keeps one that was not paid for. Null if it was already unlocked or not paid.
    /// </summary>
    public Look? Unlock(Look look, Func<bool> pay)
    {
        lock (gate)
        {
            if (data.Looks.Exists(l => l.Same(look))) return null;
            var added = look with { Id = data.NextId };
            Change(() => { data.Looks.Add(added); data.NextId++; });
            if (pay()) return added;
            Change(() => { data.Looks.Remove(added); data.NextId--; });
            return null;
        }
    }

    /// <summary>The set after putting this look on: anything sharing one of its slots comes off.</summary>
    public static Look[] With(IEnumerable<Look> set, Look look) => set.Where(l => (l.Slots & look.Slots) == 0).Append(look).ToArray();

    public void Wear(uint character, Look look) => SetWorn(character, With(WornBy(character), look));

    /// <summary>Takes off every look using any of these slots, and returns them.</summary>
    public Look[] Clear(uint character, Slot slots)
    {
        var off = WornBy(character).Where(l => (l.Slots & slots) != 0).ToArray();
        if (off.Length > 0) SetWorn(character, WornBy(character).Except(off));
        return off;
    }

    void SetWorn(uint character, IEnumerable<Look> set)
    {
        var ids = set.Select(l => l.Id).ToList();
        lock (gate) Change(() => { if (ids.Count == 0) data.Worn.Remove(character); else data.Worn[character] = ids; });
    }

    /// <summary>Makes a change and saves it. If the save fails the change is undone and the error goes to the caller.</summary>
    void Change(Action edit)
    {
        var before = JsonSerializer.Serialize(data);
        edit();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            // a crash part way through leaves the old file whole
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(path + ".tmp", path, true);
        }
        catch
        {
            data = JsonSerializer.Deserialize<Saved>(before)!;
            throw;
        }
        finally { Refresh(); }
    }

    void Refresh() => worn = data.Worn.ToDictionary(w => w.Key,
        w => w.Value.Select(id => data.Looks.Find(l => l.Id == id)).OfType<Look>().ToArray());
}
