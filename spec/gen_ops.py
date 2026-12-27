"""Writes spec/ops.json. Edit the table here, then: python -I spec/gen_ops.py"""
import json, pathlib
R="required"
POS="position"
def p(t, doc, req=False, default=None, enum=None):
    d={"type":t,"doc":doc}
    if req: d["required"]=True
    if default is not None: d["default"]=default
    if enum: d["enum"]=enum
    return d
CMP=["==","!=","<","<=",">",">=","~=","contains","exists","missing"]
cmpp=lambda: {"probe":p("probe","What to read. See PROBES.",True),
 "is":p("string","Comparison.",default="==",enum=CMP),
 "value":p("value","Literal, or {\"saved\":\"name\",\"add\":n,\"times\":n}. Not used by exists/missing."),
 "tolerance":p("number","For ~= (default 0.01).")}
O=[]
def op(name, group, doc, params, ex): O.append({"op":name,"group":group,"doc":doc,"params":params,"example":ex})
op("expect","check","Checks once, now. A failed expect is recorded and the scenario goes on.",{**cmpp(),"message":p("string","Shown when it fails.")},{"op":"expect","probe":"npc[slime].life","is":"<","value":25})
op("wait_until","check","Checks every tick until true. Fails and stops the scenario at the timeout.",{**cmpp(),"timeout":p("int","Ticks to wait (60 = 1 s).",default=600),"message":p("string","Shown when it fails.")},{"op":"wait_until","probe":"npc[slime]","is":"missing","timeout":300})
op("expect_always","check","The condition must hold on every tick of the window.",{**cmpp(),"ticks":p("int","Length of the window.",default=60),"message":p("string","Shown when it fails.")},{"op":"expect_always","probe":"player.life","is":">","value":0,"ticks":120})
op("expect_chat","check","A chat line containing the text has appeared since the scenario started.",{"text":p("string","Text to look for (case-insensitive).",True),"absent":p("bool","Pass only if it did NOT appear.",default=False)},{"op":"expect_chat","text":"boss has awoken"})
op("save","check","Remembers a probe's value for later comparisons.",{"probe":p("probe","What to read.",True),"as":p("string","Name.",True)},{"op":"save","probe":"npc[slime].life","as":"before"})
op("log","check","Writes a value or a text to the report. Checks nothing.",{"probe":p("probe","What to read."),"text":p("string","Free text.")},{"op":"log","probe":"player.statDefense"})
op("screenshot","check","Saves the next frame as PNG.",{"name":p("string","File name without extension.",True),"ui":p("bool","Include the interface.",default=True)},{"op":"screenshot","name":"after-hit"})
op("wait","time","Lets the game run.",{"ticks":p("int","60 ticks = 1 second.",True)},{"op":"wait","ticks":60})
op("control","input","Holds real game inputs through the normal input pipeline.",{"keys":p("strings","Trigger names: Left Right Up Down Jump MouseLeft MouseRight Grapple QuickMount QuickHeal QuickMana QuickBuff Inventory Throw SmartSelect ... or a mod keybind \"ModName/KeybindName\".",True),"ticks":p("int","How long.",default=30),"aim":p(POS,"Where the cursor points."),"background":p("bool","Go to the next step at once while the keys stay held.",default=False)},{"op":"control","keys":["Right","Jump"],"ticks":45})
op("use_item","input","Selects an item of the inventory and clicks with it, waiting for each use to finish.",{"item":p("item","Item to use. Default: the selected one."),"times":p("int","How many uses.",default=1),"aim":p(POS,"Where the cursor points. Default: 10 tiles in front."),"alt":p("bool","Right click (alternate use).",default=False),"allow_refusal":p("bool","Do not fail if the game refuses the use (no ammo, no mana, CanUseItem false).",default=False),"background":p("bool","Go to the next step as soon as the last use starts, instead of when it ends. For effects shorter than the use.",default=False)},{"op":"use_item","item":"SampleMod/SampleBlaster","times":3,"aim":{"npc":"slime"}})
op("command","input","Runs a chat command as if typed.",{"text":p("string","Including the slash.",True)},{"op":"command","text":"/sample hello"})
op("give","player","Puts an item in the inventory.",{"item":p("item","Item.",True),"stack":p("int","Amount.",default=1),"slot":p("int","Inventory slot 0-57 (0-9 hotbar, 54-57 ammo). Default: first free."),"prefix":p("int","Prefix id.",default=0)},{"op":"give","item":"WoodenArrow","stack":999,"slot":54})
op("equip","player","Equips an item.",{"item":p("item","Item.",True),"slot":p("string","Where.",default="auto",enum=["auto","head","body","legs","accessory1","accessory2","accessory3","accessory4","accessory5"])},{"op":"equip","item":"SampleMod/SampleCharm"})
op("clear_inventory","player","Empties inventory, equipment and cursor.",{},{"op":"clear_inventory"})
op("teleport","player","Moves the player.",{"to":p(POS,"Destination of the feet.",True)},{"op":"teleport","to":{"dx":20}})
op("set_player","player","Sets vital stats.",{"life":p("int","Current life."),"max_life":p("int","Base maximum life."),"mana":p("int","Current mana."),"max_mana":p("int","Base maximum mana."),"god":p("bool","Take no damage.")},{"op":"set_player","max_life":400,"life":400,"god":True})
op("hurt_player","player","Damages the player through the normal pipeline (defense, hooks, immunity).",{"damage":p("int","Damage before defense.",True)},{"op":"hurt_player","damage":50})
op("add_buff","player","Gives a buff to the player or an NPC.",{"buff":p("buff","Buff.",True),"ticks":p("int","Duration.",default=600),"npc":p("npc","NPC (name or alias) instead of the player.")},{"op":"add_buff","buff":"OnFire","ticks":300,"npc":"slime"})
op("clear_buffs","player","Removes every buff from the player.",{},{"op":"clear_buffs"})
op("craft","player","Crafts an item with the inventory and nearby stations. Fails if the recipe is not available.",{"item":p("item","Result.",True),"to_inventory":p("bool","Move the result from the cursor to the inventory.",default=True),"allow_refusal":p("bool","Do not fail if it cannot be crafted. Then check inventory[...] to prove that it was not.",default=False)},{"op":"craft","item":"SampleMod/SampleBlaster"})
op("spawn_npc","world","Spawns an NPC.",{"npc":p("npc_type","NPC type.",True),"at":p(POS,"Default: 15 tiles in front of the player."),"as":p("string","Alias to use in probes, aims and other steps."),"life":p("int","Override maximum life."),"still":p("bool","Freeze it: no AI, no gravity, no contact damage.",default=False)},{"op":"spawn_npc","npc":"BlueSlime","at":{"dx":12},"as":"slime"})
op("hit_npc","world","Damages an NPC through the normal pipeline (defense, hooks).",{"npc":p("npc","NPC (name or alias).",True),"damage":p("int","Damage before defense.",True),"knockback":p("number","Knockback.",default=0)},{"op":"hit_npc","npc":"slime","damage":10})
op("kill_npc","world","Kills NPCs with death effects and loot.",{"npc":p("npc","NPC (name or alias).",True),"all":p("bool","All that match.",default=False)},{"op":"kill_npc","npc":"slime"})
op("spawn_projectile","world","Spawns a projectile owned by the player.",{"projectile":p("projectile","Projectile type.",True),"at":p(POS,"Default: the player."),"velocity":p("numbers","[x, y] pixels per tick.",default=[0,0]),"damage":p("int","Damage.",default=10),"knockback":p("number","Knockback.",default=0),"as":p("string","Alias.")},{"op":"spawn_projectile","projectile":"SampleMod/SampleBolt","velocity":[8,0],"as":"bolt"})
op("drop_item","world","Drops an item in the world.",{"item":p("item","Item.",True),"stack":p("int","Amount.",default=1),"at":p(POS,"Default: 15 tiles in front of the player.")},{"op":"drop_item","item":"Gel","stack":5})
op("clear_entities","world","Removes NPCs, projectiles and dropped items without effects.",{"kinds":p("strings","Any of npcs, projectiles, items. Default: all.")},{"op":"clear_entities","kinds":["projectiles"]})
op("place_tile","world","Places a tile or furniture, or fills a rectangle.",{"tile":p("tile","Tile type.",True),"at":p(POS,"Tile. For rectangles, the top left corner.",True),"w":p("int","Width.",default=1),"h":p("int","Height.",default=1),"style":p("int","Style.",default=0)},{"op":"place_tile","tile":"WorkBenches","at":{"dx":3}})
op("kill_tile","world","Breaks tiles with drops and hooks.",{"at":p(POS,"Tile. For rectangles, the top left corner.",True),"w":p("int","Width.",default=1),"h":p("int","Height.",default=1),"no_item":p("bool","Drop nothing.",default=False)},{"op":"kill_tile","at":{"dx":3}})
op("place_wall","world","Places a wall.",{"wall":p("wall","Wall type.",True),"at":p(POS,"Top left corner.",True),"w":p("int","Width.",default=1),"h":p("int","Height.",default=1)},{"op":"place_wall","wall":"Wood","at":{"dx":3},"w":5,"h":5})
op("set_time","world","Sets the time of day.",{"time":p("string","Moment.",True,enum=["dawn","noon","dusk","midnight"])},{"op":"set_time","time":"midnight"})
op("save_and_reload","world","Saves, leaves the world and enters again: tests SaveData/LoadData. Aliases of NPCs and projectiles are lost.",{},{"op":"save_and_reload"})
op("set","code","Writes a field or property (same syntax as probes that end in a member).",{"probe":p("probe","What to write.",True),"value":p("value","New value.",True)},{"op":"set","probe":"world.hardMode","value":True})
op("mod_call","code","Calls Mod.Call of a loaded mod.",{"mod":p("string","Mod name.",True),"args":p("array","Arguments.",default=[]),"as":p("string","Save the result under this name.")},{"op":"mod_call","mod":"SampleMod","args":["GetCharge"],"as":"charge"})
op("call","code","Calls a static method of a mod or of the game.",{"method":p("string","\"ModName:Full.Type.Name.Method\"; use Terraria: for the game.",True),"args":p("array","Arguments.",default=[]),"as":p("string","Save the result under this name.")},{"op":"call","method":"SampleMod:SampleMod.SampleRules.Double","args":[21],"as":"r"})
op("smoke","auto","Tries every item, NPC, tile, wall and buff of a mod, one by one, and reports which ones throw exceptions, freeze or crash the game.",{"mod":p("string","Mod name. Default: the mod under test."),"kinds":p("strings","Any of items, npcs, tiles, walls, buffs, projectiles. Default: all but projectiles, which are only thrown by the items and NPCs that use them; alone, without their owner, many fail without being a bug."),"ticks":p("int","Ticks per piece of content.",default=45),"only":p("string","Only content whose name contains this text."),"max":p("int","At most this many of each kind.",default=100000)},{"op":"smoke","kinds":["items"]})
PROBES=[
 ("player.<member> / player[n].<member>","The local player; on the server, player 1. player[2] is what this game knows of player 2 of a multiplayer scenario. Any field or property of Terraria.Player, plus life, max_life, mana, max_mana, x, y (tiles), dead, held.","player.life"),
 ("npc[X] / npc[X].<member>","First living NPC of type X or with alias X. Any member of NPC, plus x, y, name; .ModNPC.<member> reaches your own class. Missing if there is none.","npc[boss].ModNPC.phase"),
 ("projectile[X] / projectile[X].<member>","Same for projectiles.","projectile[SampleMod/SampleBolt].damage"),
 ("count.npc[X] | count.projectile[X] | count.item[X]","How many are active in the world (item = dropped stack total). X = * counts all.","count.npc[*]"),
 ("inventory[X]","How many the player carries.","inventory[Gel]"),
 ("buff[X] / buff[X@alias]","Ticks left of a buff on the player, or on the NPC alias. 0 = does not have it.","buff[OnFire@slime]"),
 ("tile[x,y].<member>","Tile at absolute coordinates, or tile[+dx,+dy] relative to the player's feet: type (name), id, active, wall, liquid.","tile[+3,+0].type"),
 ("world.<member>","Static member of Terraria.Main, or of NPC for downed* flags, plus player-independent name.","world.dayTime"),
 ("modplayer[Mod/Name].<member>","Member of your ModPlayer. modplayer[Mod/Name@2] is the copy that this game has of player 2: the way to see whether your data is synchronized.","modplayer[SampleMod/SamplePlayer].charge"),
 ("modsystem[Mod/Name].<member>","Member of your ModSystem.","modsystem[SampleMod/SampleSystem].ticks"),
 ("modconfig[Mod/Name].<member>","Member of your ModConfig.","modconfig[SampleMod/SampleConfig].Power"),
 ("static[Mod:Full.Type.Name].<member>","Static member of any class of a mod (Terraria: for the game).","static[SampleMod:SampleMod.SampleRules].Version"),
 ("recipe[X]","Number of recipes that create item X.","recipe[SampleMod/SampleBlaster]"),
 ("saved.<name>","A value stored with save, mod_call or call.","saved.charge"),
]
# Who can run each operation when a scenario has several players: any game, only a player's, only the server's, or none.
SIDES={"server":"spawn_npc drop_item clear_entities place_tile kill_tile place_wall set_time","alone":"save_and_reload smoke",
 "any":"expect wait_until expect_always save log wait hit_npc kill_npc spawn_projectile set mod_call call"}
for o in O: o["side"]=next((k for k,v in SIDES.items() if o["op"] in v.split()),"player")
out={"version":1,"comparisons":CMP,
 "position":{"doc":"All coordinates are in tiles. {\"dx\",\"dy\"}: relative to the player's feet (dx positive = right, dy negative = up). {\"x\",\"y\"}: absolute. {\"npc\":\"alias or type\"} or {\"projectile\":...}: its centre; add dx, dy for an offset. {\"spawn\":true}: the world spawn."},
 "names":{"doc":"Content names: vanilla internal names (\"BlueSlime\", \"WoodenArrow\") as in ItemID/NPCID/..., mod content as \"ModName/InternalName\", or a numeric id."},
 "scenario":{
  "name":p("string","Unique name.",True),"description":p("string","What it proves."),
  "world":{"type":"object","doc":"World to create for this scenario.","fields":{
    "type":p("string","flat: a plain 4200x1200 world made in a moment. generated: the real world generator (slow, runs your worldgen).",default="flat",enum=["flat","generated"]),
    "size":p("string","For generated.",default="small",enum=["small","medium","large"]),
    "seed":p("string","For generated.",default="tmodlab"),
    "difficulty":p("string","World difficulty.",default="classic",enum=["classic","expert","master","journey"]),
    "hardmode":p("bool","Start in hardmode.",default=False),
    "crimson":p("bool","Crimson instead of corruption.",default=False),
    "natural_spawns":p("bool","Let enemies spawn on their own.",default=False)}},
  "player":{"type":"object","doc":"Character to create.","fields":{
    "life":p("int","Base maximum life, full.",default=100),"mana":p("int","Base maximum mana, full.",default=20),
    "items":p("array","Names, or {item, stack, slot, prefix}.",default=[]),
    "equip":p("array","Names, or {item, slot}.",default=[]),
    "starting_items":p("bool","Give the normal starting items, including those your mod adds.",default=False)}},
  "players":p("int","1 to 4. With 2 or more it is a multiplayer scenario: a dedicated server on this PC, one game per player, and every step says who runs it with \"on\".",default=1),
  "seed":p("int","Seed of Main.rand when the steps start.",default=1),
  "speed":p("string","max runs as fast as the PC allows; use normal if the mod depends on the real clock. Multiplayer scenarios always run at normal speed.",default="normal",enum=["normal","max"]),
  "timeout":p("int","Most ticks the whole scenario may take.",default=7200),
  "allow_exceptions":p("bool","Do not fail on unhandled exceptions of the mod.",default=False),
  "expect_verdict":p("string","For scenarios that must not pass (they prove the lab notices). Used by --check-expected.",enum=["PASS","FAIL","INCONCLUSIVE"]),
  "steps":p("steps","Steps, in order.",True)},
 "ops":O,"probes":[{"probe":a,"doc":b,"example":c} for a,b,c in PROBES]}
pathlib.Path(__file__).with_name("ops.json").write_text(json.dumps(out,indent=1,ensure_ascii=False)+"\n",encoding="utf-8",newline="\n")
print(len(O),"ops")
