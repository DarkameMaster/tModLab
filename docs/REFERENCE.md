# Reference

Written by `tmodlab ops` from `spec/ops.json`. Do not edit by hand.

## Scenario

- `name` (string, **required**): Unique name.
- `description` (string, optional): What it proves.
- `world` (object, optional): World to create for this scenario.
  - `type` (string, default `"flat"`): flat: a plain 4200x1200 world made in a moment. generated: the real world generator (slow, runs your worldgen). One of: `flat`, `generated`.
  - `size` (string, default `"small"`): For generated. One of: `small`, `medium`, `large`.
  - `seed` (string, default `"tmodlab"`): For generated.
  - `difficulty` (string, default `"classic"`): World difficulty. One of: `classic`, `expert`, `master`, `journey`.
  - `hardmode` (bool, default `false`): Start in hardmode.
  - `crimson` (bool, default `false`): Crimson instead of corruption.
  - `natural_spawns` (bool, default `false`): Let enemies spawn on their own.
- `player` (object, optional): Character to create.
  - `life` (int, default `100`): Base maximum life, full.
  - `mana` (int, default `20`): Base maximum mana, full.
  - `items` (array, default `[]`): Names, or {item, stack, slot, prefix}.
  - `equip` (array, default `[]`): Names, or {item, slot}.
  - `starting_items` (bool, default `false`): Give the normal starting items, including those your mod adds.
- `players` (int, default `1`): 1 to 4. With 2 or more it is a multiplayer scenario: a dedicated server on this PC, one game per player, and every step says who runs it with "on".
- `seed` (int, default `1`): Seed of Main.rand when the steps start.
- `speed` (string, default `"normal"`): max runs as fast as the PC allows; use normal if the mod depends on the real clock. Multiplayer scenarios always run at normal speed. One of: `normal`, `max`.
- `timeout` (int, default `7200`): Most ticks the whole scenario may take.
- `allow_exceptions` (bool, default `false`): Do not fail on unhandled exceptions of the mod.
- `expect_verdict` (string, optional): For scenarios that must not pass (they prove the lab notices). Used by --check-expected. One of: `PASS`, `FAIL`, `INCONCLUSIVE`.
- `steps` (steps, **required**): Steps, in order.

**Multiplayer.** With `players` of 2 or more, every step takes `on`: a player number (default 1), `all` (every player at once) or `server` (default for the operations that change the world). Aliases given on the server and saved values are known in every game.

**Positions.** All coordinates are in tiles. {"dx","dy"}: relative to the player's feet (dx positive = right, dy negative = up). {"x","y"}: absolute. {"npc":"alias or type"} or {"projectile":...}: its centre; add dx, dy for an offset. {"spawn":true}: the world spawn.

**Names.** Content names: vanilla internal names ("BlueSlime", "WoodenArrow") as in ItemID/NPCID/..., mod content as "ModName/InternalName", or a numeric id.

## Probes

Used by expect, wait_until, expect_always, save, log and set.

| Probe | Reads | Example |
|---|---|---|
| `player.<member> / player[n].<member>` | The local player; on the server, player 1. player[2] is what this game knows of player 2 of a multiplayer scenario. Any field or property of Terraria.Player, plus life, max_life, mana, max_mana, x, y (tiles), dead, held. | `player.life` |
| `npc[X] / npc[X].<member>` | First living NPC of type X or with alias X. Any member of NPC, plus x, y, name; .ModNPC.<member> reaches your own class. Missing if there is none. | `npc[boss].ModNPC.phase` |
| `projectile[X] / projectile[X].<member>` | Same for projectiles. | `projectile[SampleMod/SampleBolt].damage` |
| `count.npc[X] \| count.projectile[X] \| count.item[X]` | How many are active in the world (item = dropped stack total). X = * counts all. | `count.npc[*]` |
| `inventory[X]` | How many the player carries. | `inventory[Gel]` |
| `buff[X] / buff[X@alias]` | Ticks left of a buff on the player, or on the NPC alias. 0 = does not have it. | `buff[OnFire@slime]` |
| `tile[x,y].<member>` | Tile at absolute coordinates, or tile[+dx,+dy] relative to the player's feet: type (name), id, active, wall, liquid. | `tile[+3,+0].type` |
| `world.<member>` | Static member of Terraria.Main, or of NPC for downed* flags, plus player-independent name. | `world.dayTime` |
| `modplayer[Mod/Name].<member>` | Member of your ModPlayer. modplayer[Mod/Name@2] is the copy that this game has of player 2: the way to see whether your data is synchronized. | `modplayer[SampleMod/SamplePlayer].charge` |
| `modsystem[Mod/Name].<member>` | Member of your ModSystem. | `modsystem[SampleMod/SampleSystem].ticks` |
| `modconfig[Mod/Name].<member>` | Member of your ModConfig. | `modconfig[SampleMod/SampleConfig].Power` |
| `static[Mod:Full.Type.Name].<member>` | Static member of any class of a mod (Terraria: for the game). | `static[SampleMod:SampleMod.SampleRules].Version` |
| `recipe[X]` | Number of recipes that create item X. | `recipe[SampleMod/SampleBlaster]` |
| `saved.<name>` | A value stored with save, mod_call or call. | `saved.charge` |

## Operations

### expect

Checks once, now. A failed expect is recorded and the scenario goes on. In multiplayer: on a player or on the server.

- `probe` (probe, **required**): What to read. See PROBES.
- `is` (string, default `"=="`): Comparison. One of: `==`, `!=`, `<`, `<=`, `>`, `>=`, `~=`, `contains`, `exists`, `missing`.
- `value` (value, optional): Literal, or {"saved":"name","add":n,"times":n}. Not used by exists/missing.
- `tolerance` (number, optional): For ~= (default 0.01).
- `message` (string, optional): Shown when it fails.

```json
{"op":"expect","probe":"npc[slime].life","is":"\u003C","value":25}
```

### wait_until

Checks every tick until true. Fails and stops the scenario at the timeout. In multiplayer: on a player or on the server.

- `probe` (probe, **required**): What to read. See PROBES.
- `is` (string, default `"=="`): Comparison. One of: `==`, `!=`, `<`, `<=`, `>`, `>=`, `~=`, `contains`, `exists`, `missing`.
- `value` (value, optional): Literal, or {"saved":"name","add":n,"times":n}. Not used by exists/missing.
- `tolerance` (number, optional): For ~= (default 0.01).
- `timeout` (int, default `600`): Ticks to wait (60 = 1 s).
- `message` (string, optional): Shown when it fails.

```json
{"op":"wait_until","probe":"npc[slime]","is":"missing","timeout":300}
```

### expect_always

The condition must hold on every tick of the window. In multiplayer: on a player or on the server.

- `probe` (probe, **required**): What to read. See PROBES.
- `is` (string, default `"=="`): Comparison. One of: `==`, `!=`, `<`, `<=`, `>`, `>=`, `~=`, `contains`, `exists`, `missing`.
- `value` (value, optional): Literal, or {"saved":"name","add":n,"times":n}. Not used by exists/missing.
- `tolerance` (number, optional): For ~= (default 0.01).
- `ticks` (int, default `60`): Length of the window.
- `message` (string, optional): Shown when it fails.

```json
{"op":"expect_always","probe":"player.life","is":"\u003E","value":0,"ticks":120}
```

### expect_chat

A chat line containing the text has appeared since the scenario started. In multiplayer: on a player.

- `text` (string, **required**): Text to look for (case-insensitive).
- `absent` (bool, default `false`): Pass only if it did NOT appear.

```json
{"op":"expect_chat","text":"boss has awoken"}
```

### save

Remembers a probe's value for later comparisons. In multiplayer: on a player or on the server.

- `probe` (probe, **required**): What to read.
- `as` (string, **required**): Name.

```json
{"op":"save","probe":"npc[slime].life","as":"before"}
```

### log

Writes a value or a text to the report. Checks nothing. In multiplayer: on a player or on the server.

- `probe` (probe, optional): What to read.
- `text` (string, optional): Free text.

```json
{"op":"log","probe":"player.statDefense"}
```

### screenshot

Saves the next frame as PNG. In multiplayer: on a player.

- `name` (string, **required**): File name without extension.
- `ui` (bool, default `true`): Include the interface.

```json
{"op":"screenshot","name":"after-hit"}
```

### wait

Lets the game run. In multiplayer: on a player or on the server.

- `ticks` (int, **required**): 60 ticks = 1 second.

```json
{"op":"wait","ticks":60}
```

### control

Holds real game inputs through the normal input pipeline. In multiplayer: on a player.

- `keys` (strings, **required**): Trigger names: Left Right Up Down Jump MouseLeft MouseRight Grapple QuickMount QuickHeal QuickMana QuickBuff Inventory Throw SmartSelect ... or a mod keybind "ModName/KeybindName".
- `ticks` (int, default `30`): How long.
- `aim` (position, optional): Where the cursor points.
- `background` (bool, default `false`): Go to the next step at once while the keys stay held.

```json
{"op":"control","keys":["Right","Jump"],"ticks":45}
```

### use_item

Selects an item of the inventory and clicks with it, waiting for each use to finish. In multiplayer: on a player.

- `item` (item, optional): Item to use. Default: the selected one.
- `times` (int, default `1`): How many uses.
- `aim` (position, optional): Where the cursor points. Default: 10 tiles in front.
- `alt` (bool, default `false`): Right click (alternate use).
- `allow_refusal` (bool, default `false`): Do not fail if the game refuses the use (no ammo, no mana, CanUseItem false).
- `background` (bool, default `false`): Go to the next step as soon as the last use starts, instead of when it ends. For effects shorter than the use.

```json
{"op":"use_item","item":"SampleMod/SampleBlaster","times":3,"aim":{"npc":"slime"}}
```

### command

Runs a chat command as if typed. In multiplayer: on a player.

- `text` (string, **required**): Including the slash.

```json
{"op":"command","text":"/sample hello"}
```

### give

Puts an item in the inventory. In multiplayer: on a player.

- `item` (item, **required**): Item.
- `stack` (int, default `1`): Amount.
- `slot` (int, optional): Inventory slot 0-57 (0-9 hotbar, 54-57 ammo). Default: first free.
- `prefix` (int, default `0`): Prefix id.

```json
{"op":"give","item":"WoodenArrow","stack":999,"slot":54}
```

### equip

Equips an item. In multiplayer: on a player.

- `item` (item, **required**): Item.
- `slot` (string, default `"auto"`): Where. One of: `auto`, `head`, `body`, `legs`, `accessory1`, `accessory2`, `accessory3`, `accessory4`, `accessory5`.

```json
{"op":"equip","item":"SampleMod/SampleCharm"}
```

### clear_inventory

Empties inventory, equipment and cursor. In multiplayer: on a player.


```json
{"op":"clear_inventory"}
```

### teleport

Moves the player. In multiplayer: on a player.

- `to` (position, **required**): Destination of the feet.

```json
{"op":"teleport","to":{"dx":20}}
```

### set_player

Sets vital stats. In multiplayer: on a player.

- `life` (int, optional): Current life.
- `max_life` (int, optional): Base maximum life.
- `mana` (int, optional): Current mana.
- `max_mana` (int, optional): Base maximum mana.
- `god` (bool, optional): Take no damage.

```json
{"op":"set_player","max_life":400,"life":400,"god":true}
```

### hurt_player

Damages the player through the normal pipeline (defense, hooks, immunity). In multiplayer: on a player.

- `damage` (int, **required**): Damage before defense.

```json
{"op":"hurt_player","damage":50}
```

### add_buff

Gives a buff to the player or an NPC. In multiplayer: on a player.

- `buff` (buff, **required**): Buff.
- `ticks` (int, default `600`): Duration.
- `npc` (npc, optional): NPC (name or alias) instead of the player.

```json
{"op":"add_buff","buff":"OnFire","ticks":300,"npc":"slime"}
```

### clear_buffs

Removes every buff from the player. In multiplayer: on a player.


```json
{"op":"clear_buffs"}
```

### craft

Crafts an item with the inventory and nearby stations. Fails if the recipe is not available. In multiplayer: on a player.

- `item` (item, **required**): Result.
- `to_inventory` (bool, default `true`): Move the result from the cursor to the inventory.
- `allow_refusal` (bool, default `false`): Do not fail if it cannot be crafted. Then check inventory[...] to prove that it was not.

```json
{"op":"craft","item":"SampleMod/SampleBlaster"}
```

### spawn_npc

Spawns an NPC. In multiplayer: on the server.

- `npc` (npc_type, **required**): NPC type.
- `at` (position, optional): Default: 15 tiles in front of the player.
- `as` (string, optional): Alias to use in probes, aims and other steps.
- `life` (int, optional): Override maximum life.
- `still` (bool, default `false`): Freeze it: no AI, no gravity, no contact damage.

```json
{"op":"spawn_npc","npc":"BlueSlime","at":{"dx":12},"as":"slime"}
```

### hit_npc

Damages an NPC through the normal pipeline (defense, hooks). In multiplayer: on a player or on the server.

- `npc` (npc, **required**): NPC (name or alias).
- `damage` (int, **required**): Damage before defense.
- `knockback` (number, default `0`): Knockback.

```json
{"op":"hit_npc","npc":"slime","damage":10}
```

### kill_npc

Kills NPCs with death effects and loot. In multiplayer: on a player or on the server.

- `npc` (npc, **required**): NPC (name or alias).
- `all` (bool, default `false`): All that match.

```json
{"op":"kill_npc","npc":"slime"}
```

### spawn_projectile

Spawns a projectile owned by the player. In multiplayer: on a player or on the server.

- `projectile` (projectile, **required**): Projectile type.
- `at` (position, optional): Default: the player.
- `velocity` (numbers, default `[0,0]`): [x, y] pixels per tick.
- `damage` (int, default `10`): Damage.
- `knockback` (number, default `0`): Knockback.
- `as` (string, optional): Alias.

```json
{"op":"spawn_projectile","projectile":"SampleMod/SampleBolt","velocity":[8,0],"as":"bolt"}
```

### drop_item

Drops an item in the world. In multiplayer: on the server.

- `item` (item, **required**): Item.
- `stack` (int, default `1`): Amount.
- `at` (position, optional): Default: 15 tiles in front of the player.

```json
{"op":"drop_item","item":"Gel","stack":5}
```

### clear_entities

Removes NPCs, projectiles and dropped items without effects. In multiplayer: on the server.

- `kinds` (strings, optional): Any of npcs, projectiles, items. Default: all.

```json
{"op":"clear_entities","kinds":["projectiles"]}
```

### place_tile

Places a tile or furniture, or fills a rectangle. In multiplayer: on the server.

- `tile` (tile, **required**): Tile type.
- `at` (position, **required**): Tile. For rectangles, the top left corner.
- `w` (int, default `1`): Width.
- `h` (int, default `1`): Height.
- `style` (int, default `0`): Style.

```json
{"op":"place_tile","tile":"WorkBenches","at":{"dx":3}}
```

### kill_tile

Breaks tiles with drops and hooks. In multiplayer: on the server.

- `at` (position, **required**): Tile. For rectangles, the top left corner.
- `w` (int, default `1`): Width.
- `h` (int, default `1`): Height.
- `no_item` (bool, default `false`): Drop nothing.

```json
{"op":"kill_tile","at":{"dx":3}}
```

### place_wall

Places a wall. In multiplayer: on the server.

- `wall` (wall, **required**): Wall type.
- `at` (position, **required**): Top left corner.
- `w` (int, default `1`): Width.
- `h` (int, default `1`): Height.

```json
{"op":"place_wall","wall":"Wood","at":{"dx":3},"w":5,"h":5}
```

### set_time

Sets the time of day. In multiplayer: on the server.

- `time` (string, **required**): Moment. One of: `dawn`, `noon`, `dusk`, `midnight`.

```json
{"op":"set_time","time":"midnight"}
```

### save_and_reload

Saves, leaves the world and enters again: tests SaveData/LoadData. Aliases of NPCs and projectiles are lost. Not for multiplayer.


```json
{"op":"save_and_reload"}
```

### set

Writes a field or property (same syntax as probes that end in a member). In multiplayer: on a player or on the server.

- `probe` (probe, **required**): What to write.
- `value` (value, **required**): New value.

```json
{"op":"set","probe":"world.hardMode","value":true}
```

### mod_call

Calls Mod.Call of a loaded mod. In multiplayer: on a player or on the server.

- `mod` (string, **required**): Mod name.
- `args` (array, default `[]`): Arguments.
- `as` (string, optional): Save the result under this name.

```json
{"op":"mod_call","mod":"SampleMod","args":["GetCharge"],"as":"charge"}
```

### call

Calls a static method of a mod or of the game. In multiplayer: on a player or on the server.

- `method` (string, **required**): "ModName:Full.Type.Name.Method"; use Terraria: for the game.
- `args` (array, default `[]`): Arguments.
- `as` (string, optional): Save the result under this name.

```json
{"op":"call","method":"SampleMod:SampleMod.SampleRules.Double","args":[21],"as":"r"}
```

### smoke

Tries every item, NPC, tile, wall and buff of a mod, one by one, and reports which ones throw exceptions, freeze or crash the game. Not for multiplayer.

- `mod` (string, optional): Mod name. Default: the mod under test.
- `kinds` (strings, optional): Any of items, npcs, tiles, walls, buffs, projectiles. Default: all but projectiles, which are only thrown by the items and NPCs that use them; alone, without their owner, many fail without being a bug.
- `ticks` (int, default `45`): Ticks per piece of content.
- `only` (string, optional): Only content whose name contains this text.
- `max` (int, default `100000`): At most this many of each kind.

```json
{"op":"smoke","kinds":["items"]}
```

