using ACE.Database;
using ACE.Entity;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Server.Command;
using ACE.Server.Entity;
using ACE.Server.Factories;
using ACE.Server.Network;
using ACE.Server.Network.GameMessages.Messages;
using ACE.Server.WorldObjects;

namespace AppearanceSlots;

/// <summary>
/// Not in normal builds. Run /appearancestress on a test server with a character that has nothing to lose. It moves
/// items about at random and checks after every step that each one is in exactly one place.
/// </summary>
public static class StressTest
{
    // girths, coats, leggings, helms, boots, gauntlets, robes, a cloak: many sizes that overlap
    static readonly uint[] Kinds = { 23936, 6043, 6046, 8875, 6047, 8876, 45966, 45978, 25513, 25516, 6605, 6599 };
    static readonly List<string> Bad = new();
    static readonly Dictionary<string, int> Did = new();
    static readonly List<uint> Mine = new();
    static Random random = new(1);
    static int offset, steps, atOnce;
    static string last = "";

    [CommandHandler("appearancestress", AccessLevel.Admin, CommandHandlerFlag.RequiresWorld, 0, "Stress test", "[steps] [seed] [steps at once: 1 is like real play, and leaves the database idle between steps]")]
    public static void Run(Session session, params string[] args)
    {
        var p = session.Player;
        var n = args.Length > 0 ? int.Parse(args[0]) : 1000;
        random = new Random(args.Length > 1 ? int.Parse(args[1]) : 1);
        atOnce = args.Length > 2 ? int.Parse(args[2]) : 25;
        Bad.Clear(); Did.Clear(); Mine.Clear(); steps = 0;
        Appearance.Unlock(p, (Slot)~0);
        Appearance.TakeOut(p, Appearance.Held(p).Where(g => g != 0).ToHashSet());
        for (var i = 0; i < 20; i++) Create(p, Kinds[i % Kinds.Length]);
        offset = Burden(p);
        Check(p, "start");
        Batch(p, n);
    }

    static void Create(Player p, uint kind)
    {
        var item = WorldObjectFactory.CreateNewWorldObject(kind);
        if (item == null) { Bad.Add($"no item {kind}"); return; }
        if (p.TryCreateInInventoryWithNetworking(item)) Mine.Add(item.Guid.Full); else item.Destroy();
    }

    static void Batch(Player p, int left)
    {
        for (var i = 0; i < atOnce && left > 0; i++, left--)
        {
            try { Step(p); } catch (Exception e) { Bad.Add($"{last}: {e}"); }
            steps++;
            Check(p, last);
        }
        if (left > 0) Appearance.Later(p, atOnce == 1 ? 0.2 : 0.6, q => { Saved(q); Batch(q, left); });
        else if (atOnce == 1) Appearance.Later(p, 1, Database);
        else Appearance.Later(p, 0.25, q => Race(q, 0));
    }

    static uint Owner(uint g) => DatabaseManager.Shard.BaseDatabase.GetBiota(g)?.BiotaPropertiesIID.FirstOrDefault(i => i.Type == (ushort)PropertyInstanceId.Container)?.Value ?? 0;

    /// <summary>Items in slots must always be saved as the character's own, or a restart would lose them.</summary>
    static void Saved(Player p)
    {
        foreach (var g in InSlots(p))
            if (Owner(g) != p.Guid.Full) Bad.Add($"{steps} database: slotted 0x{g:X8} belongs to 0x{Owner(g):X8}");
    }

    static HashSet<uint> InSlots(Player p) => Appearance.Held(p).Where(g => g != 0).ToHashSet();
    static uint Pick(IEnumerable<uint> from) { var l = from.ToList(); return l.Count == 0 ? 0 : l[random.Next(l.Count)]; }

    static void Step(Player p)
    {
        var slotted = InSlots(p);
        var kind = random.Next(10);
        if (kind < 4)
        {
            last = "put in";
            var g = Pick(Mine);
            Commands.Run(p.Session, "set", $"0x{g:X8}");
            if (!InSlots(p).Contains(g)) Bad.Add($"{steps}: 0x{g:X8} did not go in");
        }
        else if (kind < 6) { last = "take out"; Commands.Run(p.Session, "clear", Slots.Names((Slot)(1 << random.Next(Slots.Count)))); }
        else if (kind == 6 && random.Next(4) == 0) { last = "take all out"; Commands.Run(p.Session, "clear", "all"); }
        else if (kind < 8)
        {
            last = "change pack";
            var g = Pick(Mine.Where(m => !slotted.Contains(m)));
            var side = p.Inventory.Values.OfType<Container>().FirstOrDefault(c => c.GetFreeInventorySlots() > 0);
            if (g == 0 || side == null || !p.TryRemoveFromInventory(new ObjectGuid(g), out var item)) return;
            Container to = random.Next(2) == 0 ? side : p;
            if (!to.TryAddToInventory(item)) p.TryAddToInventory(item);
            else if (to == side) p.EncumbranceVal += item.EncumbranceVal ?? 0;
        }
        else Attack(p, Pick(slotted));
        Did[last] = Did.GetValueOrDefault(last) + 1;
    }

    /// <summary>Everything a client could ask the server to do with an item, asked for one that is in a slot.</summary>
    static void Attack(Player p, uint g)
    {
        last = "nothing";
        if (g == 0) return;
        var other = p.CurrentLandblock.GetWorldObjectsForPhysicsHandling().OfType<Creature>().FirstOrDefault(c => c != p)?.Guid.Full ?? 0;
        var side = p.Inventory.Values.OfType<Container>().FirstOrDefault()?.Guid.Full ?? p.Guid.Full;
        switch (random.Next(9))
        {
            case 0: last = "drop slotted"; p.HandleActionDropItem(g); break;
            case 1: last = "give slotted"; p.HandleActionGiveObjectRequest(other, g, 1); break;
            case 2: last = "wield slotted"; p.HandleActionGetAndWieldItem(g, EquipMask.AbdomenArmor); break;
            case 3: last = "move slotted to pack"; p.HandleActionPutItemInContainer(g, p.Guid.Full); break;
            case 4: last = "move slotted to side pack"; p.HandleActionPutItemInContainer(g, side); break;
            case 5: last = "salvage slotted"; p.HandleSalvaging(p.Guid.Full, new List<uint> { g }); break;
            case 6: last = "use slotted"; p.HandleActionUseItem(g); break;
            case 7: last = "use on slotted"; p.HandleActionUseWithTarget(Pick(Mine), g); break;
            case 8: last = "find slotted";
                p.HandleActionIdentifyObject(g);
                if (p.FindObject(g, Player.SearchLocations.Everywhere) != null) Bad.Add($"{steps}: found outside examine");
                break;
        }
        if (!InSlots(p).Contains(g)) Bad.Add($"{steps}: {last} moved it");
    }

    static IEnumerable<WorldObject> Pack(Player p) => p.Inventory.Values.Concat(p.Inventory.Values.OfType<Container>().SelectMany(c => c.Inventory.Values));
    static int Burden(Player p) => (p.EncumbranceVal ?? 0) - Pack(p).Where(i => i is not Container).Concat(p.EquippedObjects.Values)
        .Concat(InSlots(p).Select(g => Appearance.Item(p, g)).OfType<WorldObject>()).Sum(i => i.EncumbranceVal ?? 0);

    static void Check(Player p, string after)
    {
        void Fail(string what) { if (Bad.Count < 20) Bad.Add($"{steps} after {after}: {what}"); }
        var held = Appearance.Held(p);
        var slotted = InSlots(p);
        var pack = Pack(p).GroupBy(i => i.Guid.Full).ToDictionary(g => g.Key, g => g.Count());
        foreach (var g in Mine)
        {
            var places = pack.GetValueOrDefault(g) + (Appearance.Item(p, g) != null ? 1 : 0) + (p.GetEquippedItem(g) != null ? 1 : 0) + (p.CurrentLandblock?.GetObject(g) != null ? 1 : 0)
                + (chest?.GetInventoryItem(g) != null ? 1 : 0);
            if (places != 1) Fail($"0x{g:X8} is in {places} places");
            if (slotted.Contains(g) != (Appearance.Item(p, g) != null)) Fail($"0x{g:X8}: slots and items disagree");
        }
        for (var i = 0; i < Slots.Count; i++)
            if (held[i] != 0 && (Appearance.Item(p, held[i]) is not { } item || !Slots.Numbers(Appearance.Of(item)!.Slots).Contains(i))) Fail($"slot {i} holds the wrong thing");
        foreach (var g in slotted)
            foreach (var i in Slots.Numbers(Appearance.Of(Appearance.Item(p, g)!)!.Slots))
                if (held[i] == 0) Fail($"slot {i} is empty under 0x{g:X8}");
        if (Burden(p) != offset) Fail($"burden is out by {Burden(p) - offset}");
    }

    // A tailoring kit, for the slow actions that need a second item
    const uint Kit = 41956;

    static Chest? chest;

    /// <summary>The last step of each slow action, reached with the item already slotted. ACE does not always check again that it is still there.</summary>
    static void LateSteps(Player p)
    {
        var g = Mine[7];
        Commands.Run(p.Session, "clear", "all");
        Commands.Run(p.Session, "set", $"0x{g:X8}");
        var item = Appearance.Item(p, g)!;
        var tries = new (string, Action)[]
        {
            ("into a chest", () => HarmonyLib.AccessTools.Method(typeof(Player), "DoHandleActionPutItemInContainer").Invoke(p, new object?[] { item, p, false, chest, null, 0 })),
            ("into the pack", () => p.TryAddToInventory(item)),
            ("onto the body", () => p.TryEquipObject(item, item.ValidLocations ?? 0)),
            ("create in pack", () => p.TryCreateInInventoryWithNetworking(item)),
        };
        foreach (var (name, act) in tries)
        {
            last = $"late step {name}";
            try { act(); } catch (Exception e) { Bad.Add($"{last}: {e}"); }
            Check(p, last);
            Did[last] = 1;
            // put right whatever went wrong, so the next one starts clean
            chest!.TryRemoveFromInventory(item.Guid); p.TryRemoveFromInventory(item.Guid); p.TryDequipObject(item.Guid, out _, out _);
            item.ContainerId = p.Guid.Full; item.Container = p;
        }
        offset = Burden(p);
        Commands.Run(p.Session, "clear", "all");
    }
    static void Trading(Player p, bool on) => HarmonyLib.AccessTools.PropertySetter(typeof(Player), nameof(Player.IsTrading)).Invoke(p, new object[] { on });

    /// <summary>Starts something slow with an item in the pack, then slots the item before it finishes.</summary>
    static void Race(Player p, int number)
    {
        string[] names = { "drop", "give", "wield", "move to side pack", "tailor", "logged trade", "drop then unslot", "chest", "chest then unslot" };
        if (number == 0) { Commands.Run(p.Session, "clear", "all"); offset = Burden(p); }
        if (number == names.Length)
        {
            LateSteps(p);
            foreach (var m in Mine.Where(m => p.GetInventoryItem(m) == null && Appearance.Item(p, m) == null).ToList()) Mine.Remove(m);   // put away for real
            chest!.Destroy(); chest = null;
            offset = Burden(p);
            Full(p);
            return;
        }
        var g = Mine[number];
        if (number == 0)
        {
            chest = (Chest)WorldObjectFactory.CreateNewWorldObject(143);
            chest.IsLocked = false;
            chest.Location = p.Location.InFrontOf(7);
            chest.EnterWorld();
            chest.Open(p);
        }
        last = $"race: {names[number]}";
        var npc = p.CurrentLandblock.GetWorldObjectsForPhysicsHandling().OfType<Creature>().Where(c => c != p && c is not Player)
            .OrderBy(c => c.Location.DistanceTo(p.Location)).FirstOrDefault();
        var side = p.Inventory.Values.OfType<Container>().First().Guid.Full;
        try
        {
            switch (number)
            {
                case 0: case 6: p.HandleActionDropItem(g); break;
                case 1: if (npc != null) p.HandleActionGiveObjectRequest(npc.Guid.Full, g, 1); break;
                case 2: p.HandleActionGetAndWieldItem(g, p.GetInventoryItem(g)!.ValidLocations ?? 0); break;
                case 3: p.HandleActionPutItemInContainer(g, side); break;
                case 4:
                    var kit = WorldObjectFactory.CreateNewWorldObject(Kit);
                    if (kit == null || !p.TryCreateInInventoryWithNetworking(kit)) { Bad.Add("no kit"); break; }
                    offset = Burden(p);
                    Tailoring.UseObjectOnTarget(p, kit, p.GetInventoryItem(g)!);
                    break;
                case 5: Trading(p, true); break;
                case 7: case 8: p.HandleActionPutItemInContainer(g, chest!.Guid.Full); break;
            }
            var wasIn = p.GetInventoryItem(g) != null;
            Commands.Run(p.Session, "set", $"0x{g:X8}");
            Did[$"{last}, slotted {InSlots(p).Contains(g)}, was in pack {wasIn}"] = 1;
            if (number == 5) { if (InSlots(p).Contains(g)) Bad.Add("slotted during a trade"); Trading(p, false); }
            if (number is 6 or 8) Commands.Run(p.Session, "clear", "all");
        }
        catch (Exception e) { Bad.Add($"{last}: {e}"); }
        Check(p, last);
        Appearance.Later(p, number >= 7 ? 9 : 3, q => {
            if (number >= 7) Mod.Log.Info($"[STRESS] {last}: {q.Location.DistanceTo(chest!.Location):N1} m away, open {chest.IsOpen}, in chest {chest.GetInventoryItem(g) != null}, in slot {Appearance.Item(q, g) != null}, in pack {q.GetInventoryItem(g) != null}");
            Check(q, $"{last}, 3 s later"); Race(q, number + 1); });
    }

    /// <summary>With no room left: nothing may move, and swapping one for one still works.</summary>
    static void Full(Player p)
    {
        try
        {
            Commands.Run(p.Session, "clear", "all");
            Create(p, Kinds[0]); Create(p, Kinds[0]); Create(p, Kinds[2]);
            uint girth = Mine[^3], other = Mine[^2], coat = Mine[^1];
            Commands.Run(p.Session, "set", $"0x{girth:X8}");
            for (var i = 0; p.GetFreeInventorySlots() > 0 && i < 400; i++) Create(p, 23936);
            offset = Burden(p);
            last = "full pack"; Check(p, last);
            if (p.GetFreeInventorySlots() != 0) Bad.Add("the pack did not fill");
            Commands.Run(p.Session, "clear", "all");
            if (!InSlots(p).Contains(girth)) Bad.Add("full pack: the girth came out");
            Check(p, last);
            Commands.Run(p.Session, "set", $"0x{other:X8}");      // another girth: one in, one out
            if (!InSlots(p).SetEquals(new[] { other })) Bad.Add("full pack: the swap did not work");
            Check(p, last);
            Commands.Run(p.Session, "set", $"0x{coat:X8}");      // a coat: frees a space, which another girth takes
            Create(p, 23936);
            offset = Burden(p);
            Check(p, last);
            if (p.GetFreeInventorySlots() != 0 || InSlots(p).Count != 2) Bad.Add("full pack: set up of two for one went wrong");
        }
        catch (Exception e) { Bad.Add($"full pack: {e}"); }
        Appearance.Later(p, 4, Database);
    }

    /// <summary>What a crash right now would leave: every item saved once, belonging to this character.</summary>
    static void Database(Player p)
    {
        var packs = p.Inventory.Values.OfType<Container>().Select(c => c.Guid.Full).Append(p.Guid.Full).ToHashSet();
        foreach (var g in Mine)
        {
            var owner = Owner(g);
            if (InSlots(p).Contains(g) ? owner != p.Guid.Full : !packs.Contains(owner)) Bad.Add($"database: 0x{g:X8} belongs to 0x{owner:X8}");
        }
        foreach (var g in Mine) if (p.TryRemoveFromInventoryWithNetworking(g, out var item, Player.RemoveFromInventoryAction.ConsumeItem)) item.Destroy();
        Commands.Run(p.Session, "clear", "all");
        foreach (var g in Mine) if (p.TryRemoveFromInventoryWithNetworking(g, out var item, Player.RemoveFromInventoryAction.ConsumeItem)) item.Destroy();
        var left = Mine.Count(g => Appearance.Item(p, g) != null || p.GetInventoryItem(g) != null);
        foreach (var b in Bad.Take(20)) Mod.Log.Error($"[STRESS] {b}");
        var sum = $"[STRESS] {steps} steps, {Mine.Count} items, {Bad.Count} problems, {left} left over. " + string.Join(", ", Did.OrderBy(d => d.Key).Select(d => $"{d.Key} {d.Value}"));
        Mod.Log.Info(sum);
        p.Session.Network.EnqueueSend(new GameMessageSystemChat(sum, ChatMessageType.Broadcast));
    }

    /// <summary>Trades with, and gives items to, a second player who is standing near.</summary>
    [CommandHandler("appearancetrade", AccessLevel.Admin, CommandHandlerFlag.RequiresWorld, 1, "Two player test", "<player>")]
    public static void TradeTest(Session session, params string[] args)
    {
        var p = session.Player;
        var q = ACE.Server.Managers.PlayerManager.GetOnlinePlayer(string.Join(" ", args));
        if (q == null) return;
        Bad.Clear(); Mine.Clear();
        foreach (var who in new[] { p, q }) { Appearance.Unlock(who, (Slot)~0); Commands.Run(who.Session, "clear", "all"); }
        for (var i = 0; i < 5; i++) Create(p, Kinds[0]);
        uint a = Mine[0], b = Mine[1], c = Mine[2], d = Mine[3], e = Mine[4];

        string Where(uint g) => string.Join("+", new[] {
            p.GetInventoryItem(g) != null ? "my pack" : "", Appearance.Item(p, g) != null ? "my slot" : "",
            q.GetInventoryItem(g) != null ? "their pack" : "", Appearance.Item(q, g) != null ? "their slot" : "",
            p.CurrentLandblock?.GetObject(g) != null ? "ground" : "" }.Where(w => w != ""));
        void Expect(string step, uint g, string where)
        {
            Mod.Log.Info($"[TRADE] {step}: {Where(g)}");
            if (Where(g) != where) Bad.Add($"{step}: in {Where(g)}, not {where}");
            var owner = where.StartsWith("my") ? p : q;
            if (Owner(g) != owner.Guid.Full) Bad.Add($"{step}: database says 0x{Owner(g):X8}");
        }
        void Set(Player who, uint g) => Commands.Run(who.Session, "set", $"0x{g:X8}");
        void Close() { p.HandleActionCloseTradeNegotiations(); q.HandleActionCloseTradeNegotiations(); }

        var steps = new List<Action>
        {
            () => p.HandleActionOpenTradeNegotiations(q.Guid.Full, true),
            () => {
                if (!p.IsTrading) Bad.Add("the trade did not open");
                p.HandleActionAddToTrade(a, 0);
                Set(p, a);
                Expect("slotting an item that is in the trade window", a, "my pack");
                p.HandleActionAcceptTrade(); q.HandleActionAcceptTrade();
                Set(p, a); Set(q, a);   // while it is changing hands
            },
            () => { Expect("traded", a, "their pack"); Set(q, a); Expect("slotting with the trade window still open", a, "their pack"); Close(); Set(q, a); },
            () => { Expect("slotted by the new owner", a, "their slot"); Set(p, b); p.HandleActionOpenTradeNegotiations(q.Guid.Full, true); },
            () => {
                p.HandleActionAddToTrade(b, 0);
                if (p.ItemsInTradeWindow.Count != 0) Bad.Add("a slotted item went into the trade window");
                p.HandleActionAcceptTrade(); q.HandleActionAcceptTrade();
            },
            () => { Expect("trading a slotted item", b, "my slot"); Close(); p.HandleActionGiveObjectRequest(q.Guid.Full, c, 1); },
            () => { Expect("given", c, "their pack"); p.HandleActionGiveObjectRequest(q.Guid.Full, d, 1); Set(p, d); Mod.Log.Info($"[TRADE] slotted right after giving: {Where(d)}"); },
            () => {
                if (Where(d) is not ("my slot" or "their pack")) Bad.Add($"give then slot: in {Where(d)}");
                Set(p, e); p.HandleActionGiveObjectRequest(q.Guid.Full, e, 1);
            },
            () => { Expect("giving a slotted item", e, "my slot"); Set(q, c); },
            () => {
                Expect("their second item", c, "their slot"); Expect("their first item, swapped out", a, "their pack");
                foreach (var who in new[] { p, q })
                {
                    Commands.Run(who.Session, "clear", "all");
                    foreach (var g in Mine) if (who.TryRemoveFromInventoryWithNetworking(g, out var item, Player.RemoveFromInventoryAction.ConsumeItem)) item.Destroy();
                }
                foreach (var x in Bad) Mod.Log.Error($"[TRADE] {x}");
                Mod.Log.Info($"[TRADE] finished, {Bad.Count} problems");
            },
        };
        void Next(int n)
        {
            try { steps[n](); } catch (Exception x) { Bad.Add($"step {n}: {x}"); Mod.Log.Error($"[TRADE] step {n}", x); }
            if (n + 1 < steps.Count) Appearance.Later(p, 3, _ => Next(n + 1));
        }
        Next(0);
    }
}
