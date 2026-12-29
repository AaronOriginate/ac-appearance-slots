# Client protocol

How the inventory window and the server mod talk. Any client can add the Appearance view with this. `openac.patch` is a working example.

## Server to client

Private property updates on the player, using the game's own messages. They are sent about 3 seconds after the character enters the world and again after every change.

| Property | Message | Id | Meaning |
|---|---|---|---|
| Unlocked slots | PrivateUpdatePropertyInt | 41000 | One bit a slot, in the order below |
| Price | PrivateUpdatePropertyInt | 41001 | MMDs a slot. If it never arrives, the server has no appearance slots: hide the button |
| Item in slot n | PrivateUpdatePropertyInstanceID | 41010 + n | The id of the item in it, or 0 |

A client that does not know these ids can ignore them.

Items in slots are not in the pack. When one goes in, the server deletes the object and creates it again with no container. When it comes out, the server creates it with its container and sends the usual "item is now in this container" event. The object can arrive after the property that names it, so draw the slot again when it does.

## Slots

| n | Name | Paperdoll element |
|---|---|---|
| 0 | head | 0x100005AB |
| 1 | chest | 0x100005AC |
| 2 | abdomen | 0x100005AD |
| 3 | upper arms | 0x100005AE |
| 4 | lower arms | 0x100005AF |
| 5 | hands | 0x100005B0 |
| 6 | upper legs | 0x100005B1 |
| 7 | lower legs | 0x100005B2 |
| 8 | feet | 0x100005B3 |
| 9 | cloak | 0x100005E9 |

## Client to server

Chat commands, sent as if the player typed them.

| Command | When |
|---|---|
| `/appearance unlock <name>` | A locked slot is clicked |
| `/appearance set 0x<item id>` | An item is dropped on any slot it covers |
| `/appearance clear <name>` | A slot is double-clicked, or its item is dropped on the pack |

The server checks everything. It asks before taking MMDs with the game's own Yes/No dialog, and sends the new state when it is done. The client only has to draw what it is sent.
