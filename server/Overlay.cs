using ACE.DatLoader;
using ACE.DatLoader.FileTypes;
using ACE.Entity;
using ACE.Entity.Models;

namespace AppearanceSlots;

/// <summary>Draws looks over a character's finished appearance. Real items are never touched.</summary>
public static class Overlay
{
    const byte Head = 0x10;
    const int Most = 255;   // the client message counts each list in one byte

    /// <summary>The model id this look has clothing data for: the character's own, or its race's standard one.</summary>
    public static uint? Fit(ClothingTable table, params uint[] setups)
    {
        foreach (var s in setups)
            if (table.ClothingBaseEffects.ContainsKey(s)) return s;
        return null;
    }

    public static ClothingTable Table(Look look) => DatManager.PortalDat.ReadFromDat<ClothingTable>(look.ClothingBase);

    /// <summary>Body parts first, then hands, feet and head: the order the server layers real armour in.</summary>
    public static uint Layer(Look look) => (uint)(Table(look).GetVisualPriority() ?? 0);

    static IEnumerable<byte> Parts(uint clothingBase, uint[] setups)
    {
        var table = DatManager.PortalDat.ReadFromDat<ClothingTable>(clothingBase);
        return Fit(table, setups) is uint s ? table.ClothingBaseEffects[s].CloObjectEffects.Select(p => (byte)p.Index) : Array.Empty<byte>();
    }

    /// <summary>
    /// Takes real gear out of the picture where looks cover every slot it uses. Without this, parts a look has no
    /// model for stay on show: shoulder spikes stick out of a robe. What is left bare goes back to the plain body.
    /// </summary>
    public static void Hide(ObjDesc desc, IEnumerable<uint> covered, IEnumerable<uint> others, IList<uint> body, params uint[] setups)
    {
        var keep = others.SelectMany(g => Parts(g, setups)).ToHashSet();
        foreach (var index in covered.SelectMany(g => Parts(g, setups)).Distinct().Where(i => i != Head && !keep.Contains(i) && i < body.Count))
        {
            desc.AnimPartChanges.RemoveAll(p => p.Index == index);
            desc.TextureChanges.RemoveAll(t => t.PartIndex == index);
            desc.AnimPartChanges.Add(new PropertiesAnimPart { Index = index, AnimationId = body[index] });
        }
    }

    /// <summary>Draws looks in the order given: later ones go on top.</summary>
    public static void Apply(ObjDesc desc, IEnumerable<Look> looks, params uint[] setups)
    {
        foreach (var look in looks)
        {
            var table = Table(look);
            if (Fit(table, setups) is not uint setup) continue;

            foreach (var part in table.ClothingBaseEffects[setup].CloObjectEffects)
            {
                var index = (byte)part.Index;
                desc.AnimPartChanges.RemoveAll(p => p.Index == index);
                // The head keeps its textures: they are the character's face, seen under open helmets and hats.
                if (index != Head) desc.TextureChanges.RemoveAll(t => t.PartIndex == index);
                desc.AddAnimPartChange(new PropertiesAnimPart { Index = index, AnimationId = part.ModelId });
                foreach (var t in part.CloTextureEffects)
                    desc.AddTextureChange(new PropertiesTextureMap { PartIndex = index, OldTexture = t.OldTexture, NewTexture = t.NewTexture });
            }
            AddColours(desc, table, look);
        }
        // later entries win on the client, so the oldest are the ones already covered
        if (desc.SubPalettes.Count > Most) desc.SubPalettes.RemoveRange(0, desc.SubPalettes.Count - Most);
        if (desc.TextureChanges.Count > Most) desc.TextureChanges.RemoveRange(0, desc.TextureChanges.Count - Most);
    }

    static void AddColours(ObjDesc desc, ClothingTable table, Look look)
    {
        if (table.ClothingSubPalEffects.Count == 0) return;
        if (!table.ClothingSubPalEffects.TryGetValue((uint)(look.Palette ?? 0), out var colours))
            colours = table.ClothingSubPalEffects.Values.First();
        foreach (var sub in colours.CloSubPalettes)
        {
            // cut to 16 bits as the server does for real items
            var palette = (ushort)DatManager.PortalDat.ReadFromDat<PaletteSet>(sub.PaletteSet).GetPaletteID(look.Shade);
            foreach (var r in sub.Ranges)
                desc.SubPalettes.Add(new PropertiesPalette
                    { SubPaletteId = palette, Offset = (ushort)(r.Offset / 8), Length = (ushort)(r.NumColors / 8) });
        }
    }
}
