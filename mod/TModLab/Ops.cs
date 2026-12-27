using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using Newtonsoft.Json.Linq;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;

namespace TModLab;

/// <summary>One method per operation of spec/ops.json. Instant ones return null; the others wait by yielding.</summary>
static class Ops
{
	delegate IEnumerator Op(JObject a, JObject r);
	static readonly HashSet<string> checks = new() { "expect", "wait_until", "expect_always", "expect_chat", "smoke" };
	static readonly Dictionary<string, Op> table = new() {
		["expect"] = Expect, ["wait_until"] = WaitUntil, ["expect_always"] = Always, ["expect_chat"] = Chat, ["save"] = Save, ["log"] = Log, ["screenshot"] = Shot,
		["wait"] = Pause, ["control"] = Control, ["use_item"] = Use, ["command"] = Command,
		["give"] = (a, r) => Do(() => Give(a)), ["equip"] = (a, r) => Do(() => Equip(a)), ["clear_inventory"] = (a, r) => Do(ClearInventory), ["teleport"] = Teleport,
		["set_player"] = SetPlayer, ["hurt_player"] = Hurt, ["add_buff"] = AddBuff, ["clear_buffs"] = ClearBuffs, ["craft"] = Craft,
		["spawn_npc"] = SpawnNpc, ["hit_npc"] = HitNpc, ["kill_npc"] = KillNpc, ["spawn_projectile"] = SpawnProjectile, ["drop_item"] = Drop, ["clear_entities"] = ClearEntities,
		["place_tile"] = PlaceTile, ["kill_tile"] = KillTile, ["place_wall"] = PlaceWall, ["set_time"] = SetTime, ["save_and_reload"] = (a, r) => Worlds.Reload(),
		["set"] = Set, ["mod_call"] = ModCall, ["call"] = Call, ["smoke"] = Smoke.Run
	};
	internal static IEnumerable<string> All => table.Keys;
	internal static bool IsCheck(string op) => checks.Contains(op);
	internal static IEnumerator Start(string op, JObject a, JObject r) => table.TryGetValue(op ?? "", out Op f) ? f(a, r) : throw new StepError($"I do not know the operation \"{op}\". {TModLab.Names.Closest(op ?? "", table.Keys)}");
	internal static IEntitySource Source => new EntitySource_DebugCommand("tModLab");

	static IEnumerator Do(Action f) {
		f();
		return null;
	}

	static Player Me => Main.LocalPlayer;
	static bool OnServer => Main.netMode == NetmodeID.Server;

	// ---- checks

	static (bool ok, string text) Look(JObject a, JObject r) {
		string probe = (string)a["probe"], how = (string)a["is"] ?? "==";
		object actual = Probe.Read(probe);
		if (how is not ("exists" or "missing") && a["value"] == null)
			throw new StepError("Missing \"value\".");
		object wanted = how is "exists" or "missing" ? null : Probe.Expected(a["value"]);
		bool ok = Probe.Compare(actual, how, wanted, (double?)a["tolerance"] ?? 0.01);
		r["actual"] = Report.Json(actual);
		string text = $"{probe} is {Show(actual)}" + (ok ? "" : $"; expected {how}{(how is "exists" or "missing" ? "" : " " + Show(wanted))}");
		return (ok, text);
	}

	static string Show(object v) => Report.Json(v).ToString(Newtonsoft.Json.Formatting.None);
	static string Because(JObject a, string text) => a["message"] != null ? $"{a["message"]} ({text})" : text;

	static IEnumerator Expect(JObject a, JObject r) {
		var (ok, text) = Look(a, r);
		if (!ok)
			throw new StepFail(Because(a, text));
		r["detail"] = text;
		return null;
	}

	static IEnumerator WaitUntil(JObject a, JObject r) {
		int limit = (int?)a["timeout"] ?? 600;
		for (int t = 0; ; t++) {
			var (ok, text) = Look(a, r);
			if (ok) {
				r["detail"] = $"{text} after {t} ticks";
				yield break;
			}
			if (t >= limit)
				throw new StepFail(Because(a, $"{text}, still after {t} ticks"));
			yield return Wait.Tick;
		}
	}

	static IEnumerator Always(JObject a, JObject r) {
		int ticks = (int?)a["ticks"] ?? 60;
		for (int t = 0; t < ticks; t++) {
			var (ok, text) = Look(a, r);
			if (!ok)
				throw new StepFail(Because(a, $"{text}, at tick {t} of {ticks}"));
			r["detail"] = $"held for {ticks} ticks; {text}";
			yield return Wait.Tick;
		}
	}

	static IEnumerator Chat(JObject a, JObject r) {
		string text = (string)a["text"];
		bool absent = (bool?)a["absent"] ?? false;
		string line = Report.ChatLine(text);
		if (line != null == absent) {
			string[] last;
			lock (Report.ChatLines)
				last = Report.ChatLines.TakeLast(5).ToArray();
			throw new StepFail(absent ? $"The chat shows \"{line}\"." : $"The chat does not show \"{text}\". Last lines: {(last.Length == 0 ? "none" : string.Join(" | ", last))}");
		}
		r["detail"] = absent ? $"\"{text}\" did not appear" : $"the chat shows \"{line}\"";
		return null;
	}

	static IEnumerator Save(JObject a, JObject r) {
		object v = Probe.Read((string)a["probe"]);
		if (v is Missing)
			throw new StepError($"{a["probe"]} does not exist now, there is nothing to save.");
		Probe.Saved[(string)a["as"]] = v;
		r["detail"] = $"{a["as"]} = {Show(v)}";
		return null;
	}

	static IEnumerator Log(JObject a, JObject r) {
		r["detail"] = string.Join(" ", new[] { (string)a["text"], a["probe"] != null ? $"{a["probe"]} = {Show(Probe.Read((string)a["probe"]))}" : null }.Where(x => x != null));
		return null;
	}

	static IEnumerator Shot(JObject a, JObject r) {
		r["detail"] = Shots.Ask((string)a["name"], (bool?)a["ui"] ?? true);
		for (int i = 0; Shots.Busy; i++) {
			if (i > 300)
				throw new StepError("The game did not draw any frame.");
			yield return Wait.Frame;
		}
	}

	// ---- time and input

	static IEnumerator Pause(JObject a, JObject r) {
		for (int i = (int)a["ticks"]; i > 0; i--)
			yield return Wait.Tick;
	}

	static IEnumerator Control(JObject a, JObject r) {
		string[] keys = a["keys"].Select(k => LabInput.Resolve((string)k)).ToArray();
		int ticks = (int?)a["ticks"] ?? 30;
		if (a["aim"] != null)
			LabInput.Aim = Place.Aim(a["aim"]);
		foreach (string k in keys)
			LabInput.Hold(k, ticks + 1);
		if ((bool?)a["background"] == true)
			yield break;
		for (int i = 0; i < ticks; i++)
			yield return Wait.Tick;
		foreach (string k in keys)
			LabInput.Release(k);
		LabInput.Aim = null;
		yield return Wait.Tick; // the release reaches the game
	}

	static IEnumerator Use(JObject a, JObject r) {
		if (a["item"] != null)
			yield return Select(TModLab.Names.ItemId(a["item"]));
		if (Me.HeldItem.IsAir)
			throw new StepError("The player holds nothing.");
		string name = TModLab.Names.Item(Me.HeldItem.type), key = (bool?)a["alt"] == true ? "MouseRight" : "MouseLeft";
		int times = (int?)a["times"] ?? 1, used = 0;
		LabInput.Aim = Place.Aim(a["aim"]);
		yield return Wait.Tick; // the cursor gets there first
		for (int n = 0; n < times; n++) {
			bool began = false;
			for (int i = 0; i < 40 && !began; i++) {
				LabInput.Hold(key, 2);
				yield return Wait.Tick;
				began = Me.itemAnimation > 0;
			}
			LabInput.Release(key);
			if (!began)
				break;
			used++;
			if (n == times - 1 && (bool?)a["background"] == true) {
				r["uses"] = used;
				r["detail"] = $"{name} started use {used} of {times}";
				yield break;
			}
			for (int i = 0; i < 1200 && (Me.itemAnimation > 0 || Me.channel); i++)
				yield return Wait.Tick;
			yield return Wait.Tick;
		}
		LabInput.Aim = null;
		r["uses"] = used;
		r["detail"] = $"{name} used {used} of {times} times";
		if (used < times && (bool?)a["allow_refusal"] != true)
			throw new StepFail($"{name} was used {used} of {times} times: {WhyNot()}");
	}

	static string WhyNot() {
		Player p = Me;
		Item i = p.HeldItem;
		var why = new List<string>();
		if (p.dead) why.Add("the player is dead");
		if (i.IsAir) why.Add("nothing is held any more");
		if (i.useStyle == ItemUseStyleID.None) why.Add("the item has no useStyle");
		if (i.useAmmo > 0 && !p.HasAmmo(i)) why.Add("there is no ammo");
		if (i.mana > 0 && p.statMana < p.GetManaCost(i)) why.Add($"there is not enough mana ({p.statMana} of {p.GetManaCost(i)})");
		if (p.noItems || p.CCed) why.Add("a debuff prevents using items");
		if (p.mouseInterface) why.Add("the cursor is over the interface");
		if (!i.IsAir && !ItemLoader.CanUseItem(i, p)) why.Add("CanUseItem returned false");
		return why.Count == 0 ? "the game did not start the use and I could not tell why" : string.Join("; ", why);
	}

	internal static IEnumerator Select(int type) {
		int slot = Array.FindIndex(Me.inventory, 0, 58, i => i.type == type && i.stack > 0);
		if (slot < 0)
			throw new StepError($"The player does not carry {TModLab.Names.Item(type)}. Use give first.");
		if (slot > 9) {
			(Me.inventory[slot], Me.inventory[Me.selectedItem % 10]) = (Me.inventory[Me.selectedItem % 10], Me.inventory[slot]);
			slot = Me.selectedItem % 10;
		}
		for (int i = 0; i < 600 && (Me.itemAnimation > 0 || Me.itemTime > 0 || Me.reuseDelay > 0); i++)
			yield return Wait.Tick;
		Me.selectedItem = slot;
		yield return Wait.Tick;
		if (Me.selectedItem != slot)
			throw new StepError("The game did not let me select the item.");
	}

	static IEnumerator Command(JObject a, JObject r) {
		string text = (string)a["text"];
		if (!text.StartsWith('/'))
			text = "/" + text;
		const BindingFlags any = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
		var tml = typeof(ModLoader).Assembly;
		object caller = Activator.CreateInstance(tml.GetType("Terraria.ModLoader.ChatCommandCaller"), true);
		if (!(bool)typeof(CommandLoader).GetMethod("HandleCommand", any).Invoke(null, new[] { text, caller }))
			throw new StepError($"No loaded mod has the command \"{text.Split(' ')[0]}\". Commands: {string.Join(", ", ModContent.GetContent<ModCommand>().Select(c => "/" + c.Command))}");
		return null;
	}

	// ---- player

	internal static Item Make(JObject a) {
		var item = new Item();
		item.SetDefaults(TModLab.Names.ItemId(a["item"]));
		item.stack = (int?)a["stack"] ?? 1;
		if (((int?)a["prefix"] ?? 0) != 0)
			item.Prefix((int)a["prefix"]);
		return item;
	}

	internal static void Give(JObject a) {
		Item item = Make(a);
		int slot = (int?)a["slot"] ?? Array.FindIndex(Me.inventory, 0, 50, i => i.IsAir);
		if (slot is < 0 or > 57)
			throw new StepError("There is no free inventory slot, or the slot is not between 0 and 57.");
		Me.inventory[slot] = item;
	}

	internal static void Equip(JObject a) {
		Item item = Make(a);
		string where = (string)a["slot"] ?? "auto";
		int slot = where switch { "head" => 0, "body" => 1, "legs" => 2, "auto" => item.headSlot >= 0 ? 0 : item.bodySlot >= 0 ? 1 : item.legSlot >= 0 ? 2 : item.accessory ? Array.FindIndex(Me.armor, 3, 5, i => i.IsAir) : -1, _ => where.StartsWith("accessory") ? 2 + int.Parse(where[9..]) : -1 };
		if (slot < 0)
			throw new StepError($"{a["item"]} cannot be equipped, or there is no free accessory slot.");
		Me.armor[slot] = item;
	}

	static void ClearInventory() {
		foreach (Item[] set in new[] { Me.inventory, Me.armor, Me.dye, Me.miscEquips })
			for (int i = 0; i < set.Length; i++)
				set[i] = new Item();
		Main.mouseItem = new Item();
	}

	static IEnumerator Teleport(JObject a, JObject r) {
		Vector2 to = Place.World(a["to"], Place.Feet);
		Me.Teleport(new Vector2(to.X - Me.width / 2f, to.Y + 8 - Me.height), -1);
		Me.velocity = Vector2.Zero;
		Me.fallStart = (int)(Me.position.Y / 16f);
		if (Main.netMode == NetmodeID.MultiplayerClient)
			NetMessage.SendData(MessageID.PlayerControls, number: Me.whoAmI);
		return null;
	}

	static IEnumerator SetPlayer(JObject a, JObject r) {
		if ((int?)a["max_life"] is int life) {
			Me.ConsumedLifeCrystals = Math.Clamp((life - 100) / 20, 0, 15);
			Me.ConsumedLifeFruit = Math.Clamp((life - 400) / 5, 0, 20);
		}
		if ((int?)a["max_mana"] is int mana)
			Me.ConsumedManaCrystals = Math.Clamp((mana - 20) / 20, 0, 9);
		if ((bool?)a["god"] is bool god)
			LabPlayer.God = god;
		if (a["max_life"] != null || a["max_mana"] != null)
			yield return Wait.Tick; // the game computes the new maximum
		if (a["life"] != null)
			Me.statLife = Math.Min((int)a["life"], Me.statLifeMax2);
		if (a["mana"] != null)
			Me.statMana = Math.Min((int)a["mana"], Me.statManaMax2);
		r["detail"] = $"life {Me.statLife}/{Me.statLifeMax2}, mana {Me.statMana}/{Me.statManaMax2}";
	}

	static IEnumerator Hurt(JObject a, JObject r) {
		int before = Me.statLife;
		Me.immune = false;
		Me.immuneTime = 0;
		Me.Hurt(PlayerDeathReason.LegacyDefault(), (int)a["damage"], 0);
		r["detail"] = $"life {before} -> {Me.statLife}";
		return null;
	}

	static IEnumerator AddBuff(JObject a, JObject r) {
		int id = TModLab.Names.BuffId(a["buff"]), ticks = (int?)a["ticks"] ?? 600;
		if (a["npc"] != null) {
			NPC n = Living((string)a["npc"]);
			n.AddBuff(id, ticks);
			r["detail"] = n.HasBuff(id) ? "added" : "the NPC is immune";
		}
		else {
			Me.AddBuff(id, ticks);
			r["detail"] = Me.HasBuff(id) ? "added" : "the player is immune";
		}
		return null;
	}

	static IEnumerator ClearBuffs(JObject a, JObject r) {
		for (int i = Player.MaxBuffs - 1; i >= 0; i--)
			if (Me.buffType[i] > 0)
				Me.DelBuff(i);
		return null;
	}

	static IEnumerator Craft(JObject a, JObject r) {
		int type = TModLab.Names.ItemId(a["item"]);
		yield return Wait.Tick;
		Me.AdjTiles(); // the game only looks for stations around while the inventory is open
		Recipe.FindRecipes();
		Recipe recipe = Enumerable.Range(0, Main.numAvailableRecipes).Select(i => Main.recipe[Main.availableRecipe[i]]).FirstOrDefault(x => x.createItem.type == type);
		if (recipe == null && (bool?)a["allow_refusal"] == true) {
			r["detail"] = "refused: not available here with what the player carries";
			yield break;
		}
		if (recipe == null) {
			var all = Main.recipe.Take(Recipe.numRecipes).Where(x => x.createItem.type == type && !x.Disabled).ToArray();
			throw new StepFail(all.Length == 0 ? $"No recipe makes {a["item"]}." : $"{a["item"]} cannot be crafted here. It needs {string.Join(" or ", all.Select(x => string.Join(" + ", x.requiredItem.Select(i => $"{TModLab.Names.Item(i.type)} x{i.stack}")) + (x.requiredTile.Count > 0 ? " at " + string.Join(", ", x.requiredTile.Select(TModLab.Names.Tile)) : "")))}.");
		}
		Main.CraftItem(recipe);
		if ((bool?)a["to_inventory"] ?? true)
			Main.mouseItem = Me.GetItem(Me.whoAmI, Main.mouseItem, GetItemSettings.InventoryEntityToPlayerInventorySettings);
		r["detail"] = $"made {recipe.createItem.stack}";
	}

	// ---- world

	static NPC Living(string who) => TModLab.Names.FindNpc(who) ?? throw new StepError($"The NPC \"{who}\" does not exist now.");

	internal static NPC NewNpc(int id, Vector2 feet) {
		int type = NPCID.FromNetId(id);
		int i = NPC.NewNPC(Source, (int)feet.X, (int)feet.Y, type);
		if (i >= Main.maxNPCs)
			throw new StepError("There is no room for more NPCs.");
		if (id < 0)
			Main.npc[i].SetDefaults(id);
		return Main.npc[i];
	}

	static IEnumerator SpawnNpc(JObject a, JObject r) {
		int id = TModLab.Names.NpcId(a["npc"]);
		NPC n = NewNpc(id, Place.World(a["at"], Place.Feet, new JObject { ["dx"] = 15 * Me.direction }) + new Vector2(0, 8));
		if (a["life"] != null)
			n.life = n.lifeMax = (int)a["life"];
		if ((bool?)a["still"] == true) {
			n.GetGlobalNPC<LabNpc>().Still = true;
			n.noGravity = true;
		}
		if (a["as"] != null)
			TModLab.Names.NpcAlias[(string)a["as"]] = n;
		if (OnServer) {
			n.GetGlobalNPC<LabNpc>().Life = (int?)a["life"] ?? 0;
			NetMessage.SendData(MessageID.SyncNPC, number: n.whoAmI);
			r["index"] = n.whoAmI;
			r["npc_id"] = n.netID;
		}
		r["detail"] = Show(n);
		return null;
	}

	static IEnumerator HitNpc(JObject a, JObject r) {
		NPC n = Living((string)a["npc"]);
		int before = n.life;
		int dealt = n.SimpleStrikeNPC((int)a["damage"], Me.Center.X < n.Center.X ? 1 : -1, false, (float?)a["knockback"] ?? 0);
		r["detail"] = $"dealt {dealt}; life {before} -> {(n.active ? n.life : 0)}";
		return null;
	}

	static IEnumerator KillNpc(JObject a, JObject r) {
		var targets = TModLab.Names.FindNpcs((string)a["npc"]).ToArray();
		if (targets.Length == 0)
			throw new StepError($"The NPC \"{a["npc"]}\" does not exist now.");
		if ((bool?)a["all"] != true)
			targets = targets[..1];
		foreach (NPC n in targets)
			n.StrikeInstantKill();
		r["detail"] = $"{targets.Length} killed";
		return null;
	}

	static IEnumerator SpawnProjectile(JObject a, JObject r) {
		var v = a["velocity"] as JArray;
		Vector2 speed = v is { Count: 2 } ? new Vector2((float)v[0], (float)v[1]) : Vector2.Zero;
		Projectile p = Projectile.NewProjectileDirect(Source, Place.World(a["at"], Me.Center, new JObject()), speed, TModLab.Names.ProjectileId(a["projectile"]), (int?)a["damage"] ?? 10, (float?)a["knockback"] ?? 0, Me.whoAmI);
		if (a["as"] != null)
			TModLab.Names.ProjectileAlias[(string)a["as"]] = p;
		return null;
	}

	static IEnumerator Drop(JObject a, JObject r) {
		Item.NewItem(Source, Place.World(a["at"], Place.Feet, new JObject { ["dx"] = 15 * Me.direction }), Vector2.Zero, TModLab.Names.ItemId(a["item"]), (int?)a["stack"] ?? 1);
		return null;
	}

	static IEnumerator ClearEntities(JObject a, JObject r) {
		string[] kinds = a["kinds"]?.Select(k => (string)k).ToArray() ?? new[] { "npcs", "projectiles", "items" };
		if (kinds.Contains("npcs"))
			foreach (NPC n in Main.npc)
				if (n.active) {
					n.active = false;
					if (OnServer)
						NetMessage.SendData(MessageID.SyncNPC, number: n.whoAmI);
				}
		if (kinds.Contains("projectiles"))
			foreach (Projectile p in Main.projectile)
				if (p.active) {
					p.active = false;
					if (OnServer)
						NetMessage.SendData(MessageID.KillProjectile, number: p.identity, number2: p.owner);
				}
		if (kinds.Contains("items"))
			foreach (Item i in Main.item)
				if (i.active) {
					i.TurnToAir();
					if (OnServer)
						NetMessage.SendData(MessageID.SyncItem, number: i.whoAmI);
				}
		TModLab.Names.Prune();
		return null;
	}

	static void SendTiles(JObject a) {
		if (!OnServer)
			return;
		Point p = Place.TileOf(a["at"]);
		// With room around for furniture, which takes several tiles.
		int x = Math.Max(0, p.X - 4), y = Math.Max(0, p.Y - 4);
		NetMessage.SendTileSquare(-1, x, y, Math.Min(Main.maxTilesX, p.X + ((int?)a["w"] ?? 1) + 4) - x, Math.Min(Main.maxTilesY, p.Y + ((int?)a["h"] ?? 1) + 4) - y);
	}

	static IEnumerable<Point> Box(JObject a) {
		Point p = Place.TileOf(a["at"]);
		int w = (int?)a["w"] ?? 1, h = (int?)a["h"] ?? 1;
		if (w < 1 || h < 1 || w * (long)h > 250000 || !WorldGen.InWorld(p.X + w, p.Y + h, 5))
			throw new StepError("The rectangle is empty, too large or leaves the world.");
		for (int y = h - 1; y >= 0; y--) // from the bottom up, so things that need support find it
			for (int x = 0; x < w; x++)
				yield return new Point(p.X + x, p.Y + y);
	}

	static IEnumerator PlaceTile(JObject a, JObject r) {
		int type = TModLab.Names.TileId(a["tile"]), placed = 0, total = 0;
		Point first = default;
		foreach (Point p in Box(a)) {
			total++;
			WorldGen.PlaceTile(p.X, p.Y, type, true, false, Me.whoAmI, (int?)a["style"] ?? 0);
			Tile t = Main.tile[p.X, p.Y];
			if (t.HasTile && t.TileType == type)
				placed++;
			else if (first == default)
				first = p;
		}
		SendTiles(a);
		if (placed < total)
			throw new StepFail($"{a["tile"]}: {placed} of {total} placed; the first refused is at dx {first.X - (int)(Me.Center.X / 16)}, dy {first.Y - (int)((Me.Bottom.Y - 8) / 16)} ({(Main.tile[first.X, first.Y].HasTile ? "occupied by " + TModLab.Names.Tile(Main.tile[first.X, first.Y].TileType) : "the game does not allow it there: nothing to stand on, no room, or CanPlace said no; furniture on the ground goes at dy 0")}).");
		r["detail"] = $"{placed} placed";
		return null;
	}

	static IEnumerator KillTile(JObject a, JObject r) {
		int broken = 0, left = 0;
		foreach (Point p in Box(a)) {
			if (!Main.tile[p.X, p.Y].HasTile)
				continue;
			WorldGen.KillTile(p.X, p.Y, false, false, (bool?)a["no_item"] ?? false);
			if (Main.tile[p.X, p.Y].HasTile)
				left++;
			else
				broken++;
		}
		SendTiles(a);
		r["detail"] = $"{broken} broken, {left} resisted";
		if (broken + left == 0)
			throw new StepError("There was no tile there.");
		if (left > 0)
			throw new StepFail($"{left} tile(s) could not be broken (CanKillTile, or something rests on them).");
		return null;
	}

	static IEnumerator PlaceWall(JObject a, JObject r) {
		int type = TModLab.Names.WallId(a["wall"]);
		foreach (Point p in Box(a)) {
			WorldGen.PlaceWall(p.X, p.Y, type, true);
			if (Main.tile[p.X, p.Y].WallType != type)
				throw new StepFail($"The wall was not placed at {p.X},{p.Y} (there is {TModLab.Names.Wall(Main.tile[p.X, p.Y].WallType)}).");
		}
		SendTiles(a);
		return null;
	}

	static IEnumerator SetTime(JObject a, JObject r) {
		(Main.dayTime, Main.time) = (string)a["time"] switch { "dawn" => (true, 0), "noon" => (true, 27000), "dusk" => (false, 0), "midnight" => (false, 16200), _ => throw new StepError("time is dawn, noon, dusk or midnight.") };
		if (OnServer)
			NetMessage.SendData(MessageID.WorldData);
		return null;
	}

	// ---- code

	static IEnumerator Set(JObject a, JObject r) {
		Probe.Write((string)a["probe"], a["value"]);
		return null;
	}

	static void Result(JObject a, JObject r, object v) {
		r["detail"] = "returned " + Show(v);
		if (a["as"] != null)
			Probe.Saved[(string)a["as"]] = v;
	}

	static IEnumerator ModCall(JObject a, JObject r) {
		if (!ModLoader.TryGetMod((string)a["mod"], out Mod mod))
			throw new StepError($"The mod \"{a["mod"]}\" is not loaded.");
		object v;
		try {
			v = mod.Call((a["args"] as JArray ?? new JArray()).Select(Probe.Plain).ToArray());
		}
		catch (Exception e) {
			throw new TargetInvocationException(e);
		}
		Result(a, r, v);
		return null;
	}

	static IEnumerator Call(JObject a, JObject r) {
		string s = (string)a["method"];
		int dot = s.LastIndexOf('.');
		if (dot < 0)
			throw new StepError("\"method\" is ModName:Full.Type.Name.Method.");
		Type type = Probe.FindType(s[..dot]);
		var args = a["args"] as JArray ?? new JArray();
		var all = type.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
		var method = all.FirstOrDefault(m => m.Name == s[(dot + 1)..] && !m.IsGenericMethod && m.GetParameters().Length == args.Count)
			?? throw new StepError($"{type.FullName} has no static method {s[(dot + 1)..]} with {args.Count} argument(s). {TModLab.Names.Closest(s[(dot + 1)..], all.Select(m => m.Name))}");
		var wanted = method.GetParameters();
		Result(a, r, method.Invoke(null, args.Select((x, i) => Probe.To(x, wanted[i].ParameterType, wanted[i].Name)).ToArray()));
		return null;
	}
}
