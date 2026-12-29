// Plain checks, no test framework. Usage: Tests [folder with client_portal.dat]
using ACE.DatLoader;
using ACE.DatLoader.FileTypes;
using ACE.Entity;
using ACE.Entity.Enum;
using ACE.Entity.Models;
using AppearanceSlots;

var failed = 0;
void Check(string name, bool ok) { Console.WriteLine((ok ? "ok    " : "FAIL  ") + name); if (!ok) failed++; }
var dir = Directory.CreateTempSubdirectory("wardrobe").FullName;
var file = Path.Combine(dir, "Data", "7.json");
Look L(string name, Slot s, uint model, int? pal = 1, double shade = 0) => new(0, name, s, model, pal, shade);

// slots
Check("a hauberk takes chest, abdomen and both arm slots", Slots.From(EquipMask.ChestArmor | EquipMask.AbdomenArmor | EquipMask.UpperArmArmor | EquipMask.LowerArmArmor)
    == (Slot.Chest | Slot.Abdomen | Slot.UpperArms | Slot.LowerArms));
Check("weapons, shields and rings have no slot", Slots.From(EquipMask.MeleeWeapon | EquipMask.Shield | EquipMask.FingerWearLeft) == Slot.None && Slots.From(null) == Slot.None);
Check("slot names read as typed", Slots.Parse("Upper Arms") == Slot.UpperArms && Slots.Parse("cloak") == Slot.Cloak && Slots.Parse("sword") == Slot.None);

// unlocking
var w = new Wardrobe(file);
var coat = w.Unlock(L("Coat", Slot.Chest | Slot.UpperArms, 0x10000001), () => true)!;
var helm = w.Unlock(L("Helm", Slot.Head, 0x10000002), () => true)!;
Check("unlocks get their own numbers", coat.Id == 1 && helm.Id == 2);
var charged = false;
Check("the same look is not sold twice", w.Unlock(L("Coat again", Slot.Chest | Slot.UpperArms, 0x10000001), () => charged = true) == null && !charged);
Check("another colour is a new look of a known model", w.HasModel(0x10000001) && w.Unlock(L("Red Coat", Slot.Chest | Slot.UpperArms, 0x10000001, 2), () => true) != null);
Check("not paid: not unlocked, on disk too", w.Unlock(L("Boots", Slot.Feet, 0x10000003), () => false) == null && w.Looks.Length == 3 && new Wardrobe(file).Looks.Length == 3);
Directory.Delete(Path.Combine(dir, "Data"), true); File.WriteAllText(Path.Combine(dir, "Data"), "");   // saving now fails
var threw = false; charged = false;
try { w.Unlock(L("Boots", Slot.Feet, 0x10000003), () => charged = true); } catch (IOException) { threw = true; }
Check("cannot save: not charged and not unlocked", threw && !charged && w.Looks.Length == 3);
File.Delete(Path.Combine(dir, "Data"));

// wearing
w.Wear(100, coat); w.Wear(100, helm); w.Wear(200, helm);
var vest = w.Unlock(L("Vest", Slot.Chest, 0x10000004), () => true)!;
w.Wear(100, vest);
Check("a look sharing a slot comes off", w.WornBy(100).Select(l => l.Name).Order().SequenceEqual(new[] { "Helm", "Vest" }));
var again = new Wardrobe(file);
Check("looks and what is worn survive a restart", again.Looks.Length == 4 && again.WornBy(100).Length == 2 && again.WornBy(200).Length == 1);
w.Clear(100, Slot.Head);
Check("clearing one slot leaves the rest and other characters", w.WornBy(100).Single().Name == "Vest" && w.WornBy(200).Length == 1);
File.WriteAllText(file, "{ broken");
threw = false; try { _ = new Wardrobe(file); } catch (System.Text.Json.JsonException) { threw = true; }
Check("a damaged file is refused, not replaced", threw && File.ReadAllText(file) == "{ broken");
Directory.Delete(dir, true);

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
            Overlay.Apply(d, new[] { L("x", Slot.Chest, id, t.ClothingSubPalEffects.Count > 0 ? (int)t.ClothingSubPalEffects.Keys.First() : null, 0.5) }, setup);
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
    bool Unchanged() { var d = new ObjDesc(); Overlay.Apply(d, new[] { L("x", Slot.Chest, tables[0]) }, 0xDEAD); return d.AnimPartChanges.Count + d.SubPalettes.Count == 0; }
}
else Console.WriteLine("skip  drawing checks: no game files folder given");
Console.WriteLine(failed == 0 ? "all passed" : $"{failed} failed");
return failed == 0 ? 0 : 1;
