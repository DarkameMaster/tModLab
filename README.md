# tModLab

Automated tests for [tModLoader](https://github.com/tModLoader/tModLoader) mods **in the real game**. Made so that an AI agent (or a script, or you) can find out by itself whether a mod works.

[Español](README.es.md) · [Guide for AI agents](AGENTS.md) · [Reference](docs/REFERENCE.md)

```
> tmodlab smoke --mod C:\mods\MyMod --fast
Starting the game with MyMod...
FAIL  smoke (1.2 s): 1 of 57 pieces of content have problems:
      MyMod/CrashingStaff (System.NullReferenceException at MyMod.CrashingStaff.UseItem (Staff.cs:41))
```

## What it does

- **One command**: compiles a copy of your mod, opens a separate tModLoader, makes a test character and world, plays the scenario and gives a verdict.
- **Leaves your game alone**: its own save folder, muted, and with no window: the game runs on a hidden Windows desktop, so nothing flashes and nothing takes the focus or your mouse. Add `--show` to watch it. Your mods, characters, worlds and settings are not touched.
- **`smoke`**: tries every item, NPC, tile, wall and buff of any mod, with nothing to write. If one freezes or crashes the game, it names it and goes on with the rest.
- **Scenarios in JSON**: 35 operations (use an item, spawn, craft, press a mod's keybind, save and reload...) and probes that read any field of the game or of your mod.
- **Multiplayer**: `"players": 2` runs the scenario with a real dedicated server and one hidden game per player, all on your PC. Each step says who runs it, and any game can be asked what it knows of the others: state that your mod forgets to synchronize shows up at once.
- **Sees the exceptions that Terraria hides**, with file and line, and tells apart those your mod handles.
- **Honest verdicts**: PASS, FAIL or INCONCLUSIVE. A test that checked nothing is never a PASS.
- **Live mode**: the game stays open and frozen while you, or an AI, send it steps one at a time.

## Requirements

- Windows, Terraria and tModLoader from Steam, with Steam running.
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0), the same one needed to make mods.

Nothing else: no Python, no packages, nothing to install in your tModLoader.

## Start

```
git clone https://github.com/DarkameMaster/tModLab
cd tModLab
tmodlab doctor
tmodlab run examples/scenarios/sample --mod examples/SampleMod
tmodlab run examples/scenarios/sample-multiplayer --mod examples/SampleMod
tmodlab smoke --mod "C:\path\to\YourMod"
tmodlab new my-test.json
```

`--mod` takes a source folder or a `.tmod`. Dependencies in `modReferences` are taken from your Workshop subscriptions; add others with `--with`.

For an AI agent: "Read AGENTS.md in the tModLab folder and test my mod with it."

## Measured

Ryzen 9800X3D, RTX 5090, December 2026, tModLoader 2026.10, with `--fast`:

| Mod | Content tried | Whole command | Result |
|---|---|---|---|
| Calamity (plus its music mod) | 4493 of 4554 | 98 s | 2 NPCs throw when they die alone |
| Thorium | 3857 of 3879 | 55 s | clean |
| JoJoStands | 463 of 464 | 21 s | 1 buff divides by zero when put on without its item |
| DBZMODPORT | 247 of 249 | 16 s | clean |
| FortniteItems | 140 of 140 | 19 s | clean |

These findings were obtained by trying each piece alone. They are real exceptions in the mod's code, and may be impossible to reach in normal play. The pieces not tried are tiles that need something special to be placed; the report names them.

Compiling and starting the game with a small mod takes about 10 s. A step in live mode answers in about 0.1 s plus its game time.

## Limits

- Only tested on Windows with the Steam version. The Linux, macOS and GOG paths have not been run.
- Multiplayer scenarios (2 to 4 players) run on one PC: they do not test lag or packet loss.
- It does not judge graphics, sound or balance. It takes screenshots; someone has to look at them.
- `smoke` finds exceptions, freezes and crashes, not wrong behaviour. A sword that does no damage passes `smoke`; you need a scenario for that.
- `smoke` spawns the parts of a boss without the boss, so a few of its findings cannot happen in normal play.
- A mod is code with full access to your PC. The lab separates saves, it is not a security sandbox: do not run mods you do not trust.

## How it works

`cli/` is the command line tool. It builds with tModLoader's own `-build`, writes a request to a folder and starts the game with another save directory. `mod/TModLab` is a small mod that carries out the request from inside and writes the results. In a multiplayer scenario it is also in the server, and the tool hands out the steps one by one. `spec/ops.json` is the only definition of the format: validation, help, JSON schema and reference come from it.

Not affiliated with Re-Logic or the tModLoader team. MIT licence.
