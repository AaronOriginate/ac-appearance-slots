# AC Appearance Slots

Guild Wars 2 style appearance slots for Asheron's Call servers that run [ACEmulator](https://github.com/ACEmulator/ACE). Put an item in an appearance slot and your character looks like that item. Your stats still come from the gear you are really wearing.

![The Appearance view in the inventory window, with the character wearing the looks](docs/inventory.png)

## How it works

1. Open your inventory and click **Appearance**, above **Slots**.
2. Click a locked slot and pay its price in MMDs. Each slot is unlocked once per character.
3. Drag an item from your pack onto the slot. Everyone sees the new look.
4. Drag the item out of the slot to go back to your real gear.

## Screenshots

### Locked slots

Every slot starts locked. The green part of each icon shows what it covers.

![Ten locked appearance slots](docs/locked.png)

### Dragging an item in

The character still shows the real gear: green Seasoned Explorer armour.

![Dragging Amuli Leggings onto the abdomen slot](docs/drag.png)

### Unlocking

Leggings cover three slots, so the server asks for all three at once.

![The question: unlock your abdomen, upper legs, lower legs appearance slots for 30 MMDs](docs/unlock.png)

### Layering

Amuli Leggings on their own fill three slots. An Auroric Exarch Girth on top then takes just the abdomen.

| Leggings | Leggings with the girth over them |
|---|---|
| ![Amuli Leggings in three slots](docs/leggings.png) | ![The girth in the abdomen slot, leggings still on the legs](docs/girth.png) |

### Real gear underneath

The normal Slots view still shows the armour that gives the stats.

![The Slots view with the real armour, while the character shows the looks](docs/slots.png)

## Rules

- There are ten slots: head, chest, abdomen, upper arms, lower arms, hands, upper legs, lower legs, feet and cloak.
- An item needs every slot it covers. If some are locked, the server offers to unlock the rest in one go.
- You can layer items. A one-slot girth over full leggings takes the abdomen, and the leggings keep the legs. Take the girth out and the leggings get the abdomen back.
- The item stays in your pack and takes up space there. It adds no stats, spells or armour, and you do not need to meet its wield requirements.
- If the item leaves your pack (sold, traded, dropped or put on), its slots empty.
- Helm and cloak looks follow the game's own options to show your helm and cloak.
- Weapons, shields and jewellery have no appearance slot.

## Parts

| Folder | What it is |
|---|---|
| `server` | The ACE mod: unlocking, MMDs, saving and drawing |
| `client` | A patch that adds the Appearance view to OpenAC, and [the protocol](client/PROTOCOL.md) for any other client |
| `tests` | Checks for the slot rules, and for drawing every clothing model in the game |

Without a patched client the same things work as chat commands: `/appearance`, `/appearance unlock <slot>`, `/appearance set` (uses the last item you examined) and `/appearance clear <slot or all>`.

## Server install

1. Build it: `./build.sh <folder with ACE.Server.dll> [game files folder]`. This needs the .NET 10 SDK. With the game files folder it also runs the drawing checks.
2. Copy `dist/AppearanceSlots` into the server's `Mods` folder.
3. Restart the server.

`Settings.json` in the mod's folder:

| Setting | Default | Meaning |
|---|---|---|
| `NoteWcid` | 20630 | The item slots are paid for in. 20630 is the 250,000 trade note (MMD) |
| `NoteName` | MMD | Its name in messages |
| `SlotCost` | 10 | How many each slot costs |
| `RequireWornItem` | false | When true, a look only shows while you wear real gear in one of its slots |

What is unlocked and what is in each slot are saved on the character, in the server's own database.

## Client install

The patch is for [OpenAC](https://github.com/eriknihlen/OpenAC) at commit `e09833c`:

```
git checkout e09833c
git apply openac.patch
```

Then build OpenAC as usual. The Appearance button only shows on a server that has the mod.

## Licence

MIT, see [LICENSE](LICENSE). `client/openac.patch` changes OpenAC, which is also MIT licensed: see [client/OPENAC-LICENSE](client/OPENAC-LICENSE).
