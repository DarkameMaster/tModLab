# tModLab for AI agents

You can compile a tModLoader mod, run it in the real game and get a verdict, without a person looking at the screen. Everything happens in a separate save folder: the user's mods, characters, worlds and settings are not touched.

All commands: `tmodlab.cmd <command>` on Windows, `sh tmodlab.sh <command>` elsewhere. Add `--json` for a machine-readable report. **Read the exit code, not only the text.**

| Exit code | Verdict | What you do |
|---|---|---|
| 0 | PASS | At least one check looked at the game and was satisfied, and the mod threw nothing. |
| 1 | FAIL | The mod did not do what the scenario demands, threw, froze, crashed or did not load. Fix the mod. |
| 2 | INCONCLUSIVE | Nothing was proved: a wrong name, no checks, a timeout. **Fix the scenario. Never report this as success.** |
| 3 | BUILD_ERROR | It does not compile. File and line are in the message. |
| 4 | LAB_ERROR | The PC is not ready (Steam closed, lab in use...). Run `doctor`. |
| 64 | USAGE_ERROR | Wrong command or malformed scenario. The message says where. |

## The loop

1. `doctor` once.
2. `smoke --mod <folder> --fast` after each change: uses every item, spawns and kills every NPC, places every tile and wall, applies every buff. About 10 s to start the game, then hundreds of pieces of content in seconds.
3. `inspect --mod <folder>` when you need exact names (`MyMod/MyItem`), recipes, commands or keybinds.
4. Write a scenario for the behaviour you changed (below) and `run <file> --mod <folder>`.
5. To explore, use live mode: `up --mod <folder>`, then as many `do '<json>'` as you want (about 0.1 s each plus game time; the world is frozen between orders), then `down`. After editing the code: `down`, `up`.
6. Prove that your test can fail: break the feature on purpose, or run the scenario before writing the fix, and see FAIL.

Fewer game starts are cheaper: put many scenarios in one `run`. A file holds one scenario or a list of them, `[{...}, {...}]`, and `run` takes several files and folders. Each gets a new character and a new world. Static fields of the mod survive from one scenario to the next.

## A scenario

```json
{
  "name": "staff-burns-slimes",
  "player": { "life": 400, "mana": 200, "items": ["MyMod/FireStaff"] },
  "steps": [
    { "op": "spawn_npc", "npc": "BlueSlime", "at": { "dx": 10 }, "as": "slime", "still": true, "life": 500 },
    { "op": "use_item", "item": "MyMod/FireStaff", "times": 2, "aim": { "npc": "slime" } },
    { "op": "wait_until", "probe": "npc[slime].life", "is": "<", "value": 500, "timeout": 120 },
    { "op": "expect", "probe": "buff[OnFire@slime]", "is": ">", "value": 0 }
  ]
}
```

- Positions are in tiles. `dx`/`dy` are relative to the player's feet; `dy` negative is up. Times are in ticks, 60 per second.
- The world is flat by default: `dy: 0` is the row of air where the player stands and where furniture goes, `dy: 1` is the first row of dirt. Midday, no natural spawns. The player starts with exactly the items you list.
- Names: vanilla content by its internal name (`BlueSlime`, `OnFire`, `WorkBenches`), mod content as `ModName/ClassName`. A wrong name gives suggestions.
- `expect` failures are noted and the scenario goes on. A failed `wait_until` or action stops it. Every failure leaves a screenshot.
- Prefer `wait_until` over `wait` + `expect`: it does not depend on exact timing.
- `use_item` presses the real button, so mana, ammo, `CanUseItem` and cooldowns apply. If the weapon must refuse, add `"allow_refusal": true` and check that nothing happened. The same works in `craft`.

- `use_item` returns when the use has finished, about half a second later. For something shorter (a debuff of a few ticks), add `"background": true` and follow with `wait_until`, which looks on every tick.
- Test the edges, not only a comfortable number: 1 and not only 7, exactly half life, the 5th shot and also the 4th and the 6th.

`ops` prints every operation and probe with an example; `ops <name>` prints one. `schema` prints the JSON schema. `validate <file>` checks a scenario without opening the game.

## Multiplayer

Add `"players": 2` (up to 4) and the scenario runs with a real dedicated server and one game per player, all on this PC, hidden, and reachable only from it. Steps run in order, one at a time, and `on` says who runs each:

```json
{
  "name": "charge-reaches-everybody",
  "players": 2,
  "player": { "items": ["MyMod/ChargeStaff"] },
  "steps": [
    { "op": "use_item", "on": 1, "item": "MyMod/ChargeStaff" },
    { "op": "wait_until", "on": "server", "probe": "modplayer[MyMod/MyPlayer@1].charge", "value": 1, "timeout": 120 },
    { "op": "wait_until", "on": 2, "probe": "modplayer[MyMod/MyPlayer@1].charge", "value": 1, "timeout": 120 },
    { "op": "screenshot", "on": "all", "name": "both" }
  ]
}
```

- `on`: a player number (default 1), `"all"` (every player at the same time) or `"server"`. Operations that change the world (`spawn_npc`, `place_tile`, `set_time`...) run on the server without saying so; those that need a character cannot. Positions on the server are relative to player 1.
- `player[2].x` and `modplayer[MyMod/MyPlayer@2].charge` are the copies that the game running the step has of player 2. Reading the same thing `on` 1, 2 and the server is how you find state that is not synchronized.
- Aliases (`"as"`) given on the server and saved values are known in every game.
- News takes a few ticks to travel: after an action of somebody else use `wait_until`, not `expect`.
- An exception or a crash in any of the games is a FAIL, and the report says where (`on`). Each game leaves its own log and screenshots in `multiplayerN/player1`, `player2` and `server`.
- Every multiplayer scenario opens its own games, so it costs more than one of a single player. `save_and_reload`, `smoke`, `--fast` and live mode are for one player.

## Reading the mod's own state

Probes reach fields and properties, private ones too:

- `modplayer[MyMod/MyPlayer].charge`, `modsystem[MyMod/MySystem].wave`, `modconfig[MyMod/MyConfig].Power`
- `npc[boss].ModNPC.phase`, `projectile[bolt].ModProjectile.bounces`
- `static[MyMod:MyMod.Rules].Count`; `static[Terraria:Terraria.Main].invasionType` for the game
- `player.velocity.X`, `npc[boss].ai[0]`, `tile[+3,0].type`, `count.projectile[MyMod/Bolt]`

`set` writes them, `call` runs a static method, `mod_call` uses `Mod.Call`, `command` runs a chat command, and `control` holds keys, mod keybinds included (`"MyMod/Dash"`).

## The report

The text output has the verdict, the first reason, every other failure and what you asked for with `log`. `--json` prints everything, and the same goes to `report.json` in the folder shown at the end (`--out <folder>` to choose it):

```
verdict, exit_code, seconds, folder, log_errors
scenarios[]: name, verdict, reason, ticks, chat[], screenshots[]
  steps[]: n, op, on (multiplayer), status (ok | fail | error), detail, actual, tick
  exceptions[]: type, message, where, handled_by_mod, count, step, stack
```

## Exceptions

Terraria hides many exceptions: the player only sees an item that does nothing. The lab sees them all. An exception that leaves the mod's code makes the scenario FAIL even if every check passed, with type, file, line and stack. An exception that the mod catches itself is listed with `handled_by_mod: true` and does not count. So is one that ends inside a `Task` that nobody awaits: look at that list if your mod uses `async`.

In `smoke`, NPCs that are parts of a boss are spawned alone, without the boss. An exception there is real, but may be impossible in normal play: check before you "fix" it. The same goes for a buff put on without the item that normally gives it. Tiles are tried on the ground, on a wall, under a ceiling, against a side, in a doorway and on a table; those that need something else are listed in `untested`.

## Limits you must tell the user about

- Tested on Windows with the Steam version. Linux and macOS code paths exist and nobody has run them.
- Multiplayer scenarios run on one PC, where messages arrive at once and in order. They find state that is not synchronized and code that breaks on the server; they do not prove how the mod behaves with lag or packet loss.
- It does not judge looks, sound or fun. Look at the screenshots yourself (`screenshots` in the report), and say what you could not check.
- A PASS covers only what the scenario checks.
- On Windows the game runs muted on a hidden desktop: no window, no taskbar button, no focus change. Use `--show` only if the user wants to watch. Screenshots work either way. While it runs, Steam shows the user as playing tModLoader.
