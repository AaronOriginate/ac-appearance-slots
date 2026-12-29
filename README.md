# AC appearance slots

A server mod for [ACE](https://github.com/ACEmulator/ACE). Players unlock the look of armour, clothing and cloaks with MMDs (250,000 trade notes), then wear that look over their real gear. Stats, sets and spells still come from the real gear. Everyone sees the look, with no client change.

## Player commands

| Command | Effect |
| --- | --- |
| `/wardrobe` | Help, and what you have on |
| `/wardrobe preview` | Try on the item you last examined for 15 seconds. Only you see it. Add a number to try an unlocked look |
| `/wardrobe unlock` | Unlock the look of the item you last examined. Asks first. You keep the item |
| `/wardrobe list [slot or name] [page]` | Your unlocked looks and their numbers |
| `/wardrobe wear #` | Put a look on |
| `/wardrobe clear [slot or all]` | Back to your real gear |

Slots: head, chest, abdomen, upperarms, lowerarms, hands, upperlegs, lowerlegs, feet, cloak.

## Rules

- Unlocks are shared by every character on the account. What is worn is set per character.
- A look takes every slot its item covers, so a robe replaces most other looks.
- The colour is part of the look. Another colour of a look you own costs less.
- A look only shows while real gear is worn in one of its slots.
- The show helm and show cloak options still apply to looks that are only a helm or only a cloak.
- Real gear stays visible wherever no look covers it.

## Settings

`Settings.json` in the mod's folder, read when the mod starts.

| Setting | Default | Meaning |
| --- | --- | --- |
| `NoteWcid`, `NoteName` | 20630, MMD | What unlocks are paid in |
| `UnlockCost` | 4 | A new look |
| `ColourCost` | 1 | Another colour of a look the account has |
| `WearCost` | 0 | Each time a look is put on |
| `RequireWornItem` | true | Looks need real gear in the slot |
| `PreviewSeconds` | 15 | Length of a preview |

## Build and install

Needs the .NET 10 SDK or later, and a built ACE server.

```sh
./build.sh <folder with ACE.Server.dll> [folder with client_portal.dat]
```

This runs the tests, then builds `dist/AppearanceSlots`. The second folder adds tests that draw every clothing model in the game. Copy `dist/AppearanceSlots` into the server's mods folder and restart the server.

Unlocks are saved in `AppearanceSlots/Data/<account id>.json`. Back that folder up with the database, and keep it (and your `Settings.json`) when updating the mod.

## Limits

- No weapons, shields or jewellery. Held items are drawn as separate objects, not as part of the character.
- No window: it is chat commands and the game's own yes/no box.
- Items with no clothing model of their own, such as some guises, cannot be unlocked.
- Written and tested against ACE on .NET 10.
