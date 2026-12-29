// Plain checks, no test framework. Usage: Tests [folder with client_portal.dat]
using ACE.DatLoader;
using ACE.DatLoader.FileTypes;
using ACE.Entity;
using ACE.Entity.Enum;
using ACE.Entity.Models;
using AppearanceSlots;

var failed = 0;
void Check(string name, bool ok) { Console.WriteLine((ok ? "ok    " : "FAIL  ") + name); if (!ok) failed++; }
Look L(Slot s, uint model, int? pal = 1, double shade = 0) => new(s, model, pal, shade);

// slots
const Slot Coat = Slot.Chest | Slot.Abdomen | Slot.UpperArms | Slot.LowerArms;
Check("a hauberk takes chest, abdomen and both arm slots", Slots.From(EquipMask.ChestArmor | EquipMask.AbdomenArmor | EquipMask.UpperArmArmor | EquipMask.LowerArmArmor) == Coat);
Check("weapons, shields and rings have no slot", Slots.From(EquipMask.MeleeWeapon | EquipMask.Shield | EquipMask.FingerWearLeft) == Slot.None && Slots.From(null) == Slot.None);
Check("slot names read as typed", Slots.Parse("Upper Arms") == Slot.UpperArms && Slots.Parse("upperarms") == Slot.UpperArms && Slots.Parse("cloak") == Slot.Cloak && Slots.Parse("sword") == Slot.None);
Check("names and counts", Slots.Names(Slot.Chest | Slot.UpperArms) == "chest, upper arms" && Slots.HowMany(Coat) == 4 && Slots.Numbers((Slot)~0).Count() == Slots.Count);

// putting items in and taking them out: 0 head, 1 chest, 2 abdomen, 3 upper arms, 4 lower arms, 5 hands, 6 upper legs, 7 lower legs
const uint Leggings = 0xA, Girth = 0xB, Hauberk = 0xC;
var covers = new Dictionary<uint, Slot> { [Leggings] = Slot.Abdomen | Slot.UpperLegs | Slot.LowerLegs, [Girth] = Slot.Abdomen, [Hauberk] = Coat };
uint[] In(params uint[] items) => items.Aggregate(new uint[10], (h, i) => Slots.Put(h, i, covers[i]));
uint[] Out(uint[] h, params uint[] items) => Slots.Take(h, items, g => covers[g], g => g);
List<uint> Order(uint[] h, params uint[] given) => Slots.Order(h, given, g => covers[g], g => g);   // layer: the id
Check("a girth over full leggings takes only the abdomen", In(Leggings, Girth).SequenceEqual(new uint[] { 0, 0, Girth, 0, 0, 0, Leggings, Leggings, 0, 0 }));
Check("the girth is drawn over the leggings, whatever order they are listed in",
    Order(In(Leggings, Girth), Girth, Leggings).SequenceEqual(new[] { Leggings, Girth }) && Order(In(Leggings, Girth), Leggings, Girth).Last() == Girth);
Check("taking the girth out gives the abdomen back to the leggings", Out(In(Leggings, Girth), Girth).SequenceEqual(In(Leggings)));
Check("taking the leggings out leaves the girth", Out(In(Leggings, Girth), Leggings).SequenceEqual(In(Girth)));
Check("leggings over a girth replace it", In(Girth, Leggings).SequenceEqual(In(Leggings)));
Check("three deep: the slot goes back to the upper layer of the two left", Out(In(Leggings, Hauberk, Girth), Girth).SequenceEqual(In(Leggings, Hauberk))
    && Order(In(Leggings, Hauberk, Girth), Girth, Hauberk, Leggings).SequenceEqual(new[] { Leggings, Hauberk, Girth }));
Check("taking everything out empties every slot", Out(In(Leggings, Hauberk, Girth), Leggings, Hauberk, Girth).All(g => g == 0));

// drawing, with the real game files
if (args.Length > 0)
{
    const uint Male = 0x02000001, Female = 0x0200004E;
    System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);   // as ACE does at startup
    DatManager.Initialize(args[0], true, false);
    var tables = DatManager.PortalDat.AllFiles.Keys.Where(k => k >> 24 == 0x10).ToArray();
    int drawn = 0, wrong = 0;
    foreach (var id in tables)
        foreach (var setup in new[] { Male, Female })
        {
            var t = DatManager.PortalDat.ReadFromDat<ClothingTable>(id);
            if (Overlay.Fit(t, setup) == null) continue;
            var parts = t.ClothingBaseEffects[setup].CloObjectEffects;
            var d = new ObjDesc();
            for (byte i = 0; i < 17; i++) d.AnimPartChanges.Add(new PropertiesAnimPart { Index = i, AnimationId = 0x01000001 });
            d.TextureChanges.Add(new PropertiesTextureMap { PartIndex = 16, OldTexture = 1, NewTexture = 2 });   // a face
            Overlay.Apply(d, new[] { L(Slot.Chest, id, t.ClothingSubPalEffects.Count > 0 ? (int)t.ClothingSubPalEffects.Keys.First() : null, 0.5) }, setup);
            drawn++;
            // 0x100006B8 lists one part twice: the last one counts, as it does on the client
            var ok = parts.GroupBy(p => p.Index).All(g => d.AnimPartChanges.Single(a => a.Index == g.Key).AnimationId == g.Last().ModelId)
                && Enumerable.Range(0, 17).Where(i => parts.All(p => p.Index != i)).All(i => d.AnimPartChanges.Single(a => a.Index == i).AnimationId == 0x01000001)
                && d.TextureChanges.Any(x => x is { PartIndex: 16, NewTexture: 2 })
                && d.SubPalettes.Count <= 255 && d.TextureChanges.Count <= 255 && d.AnimPartChanges.Count <= 255
                && d.SubPalettes.All(s => s.Offset <= 255 && s.Length <= 256);
            if (!ok && wrong++ < 5) Console.WriteLine($"      0x{id:X8} on 0x{setup:X8}");
        }
    Check($"every clothing model in the game draws its own parts and leaves the others ({drawn} drawn)", drawn > 1000 && wrong == 0);
    // hiding: gear a look covers goes, unless other gear draws the same part
    var arms = tables.First(k => HasParts(k, 10, 13) && !HasParts(k, 9));     // arm piece that draws the upper arms
    var chest = tables.First(k => HasParts(k, 9) && !HasParts(k, 10));
    bool HasParts(uint k, params uint[] want) { var t = DatManager.PortalDat.ReadFromDat<ClothingTable>(k);
        return t.ClothingBaseEffects.TryGetValue(Male, out var e) && want.All(i => e.CloObjectEffects.Any(p => p.Index == i)); }
    var body = Enumerable.Range(0, 34).Select(i => 0x01000100u + (uint)i).ToList();
    ObjDesc Worn() { var d = new ObjDesc(); for (byte i = 0; i < 17; i++) d.AnimPartChanges.Add(new PropertiesAnimPart { Index = i, AnimationId = 9 });
        d.TextureChanges.Add(new PropertiesTextureMap { PartIndex = 10, OldTexture = 1, NewTexture = 2 }); return d; }
    var h = Worn(); Overlay.Hide(h, new[] { arms }, new[] { chest }, body, Male);
    Check("covered gear goes back to the body, other gear stays", h.AnimPartChanges.Single(p => p.Index == 10).AnimationId == body[10]
        && h.TextureChanges.Count == 0 && h.AnimPartChanges.Single(p => p.Index == 9).AnimationId == 9 && h.AnimPartChanges.Count == 17);
    h = Worn(); Overlay.Hide(h, new[] { arms }, new[] { arms }, body, Male);
    Check("a part other gear also draws is left alone", h.AnimPartChanges.All(p => p.AnimationId == 9));
    Check("a model with no data for the race changes nothing", Unchanged());
    bool Unchanged() { var d = new ObjDesc(); Overlay.Apply(d, new[] { L(Slot.Chest, tables[0]) }, 0xDEAD); return d.AnimPartChanges.Count + d.SubPalettes.Count == 0; }
}
else Console.WriteLine("skip  drawing checks: no game files folder given");
Console.WriteLine(failed == 0 ? "all passed" : $"{failed} failed");
return failed == 0 ? 0 : 1;
