using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Newtonsoft.Json.Linq;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace TModLab;

/// <summary>Tries all the content of a mod, one piece at a time, and blames each exception on the piece that was being tried.</summary>
static class Smoke
{
	static readonly string[] Kinds = { "items", "npcs", "tiles", "walls", "buffs", "projectiles" };

	internal static IEnumerator Run(JObject a, JObject r) {
		string name = (string)a["mod"] ?? Runner.Mods.FirstOrDefault() ?? throw new StepError("Say which mod.");
		if (!ModLoader.TryGetMod(name, out Mod mod))
			throw new StepError($"The mod \"{name}\" is not loaded.");
		string[] kinds = a["kinds"]?.Select(k => (string)k).ToArray() ?? Kinds[..5];
		int ticks = (int?)a["ticks"] ?? 45, max = (int?)a["max"] ?? int.MaxValue, tried = 0;
		string only = (string)a["only"];
		bool Fits(ModType m) => only == null || m.Name.Contains(only, StringComparison.OrdinalIgnoreCase);
		// After a freeze or a crash the tool starts another game, which goes on after the guilty piece.
		string resume = (string)a["resume_after"];
		var problems = a["known"] as JArray is { } known ? (JArray)known.DeepClone() : new JArray();
		var counts = new JObject();
		Vector2 home = Main.LocalPlayer.position;
		bool god = LabPlayer.God;
		LabPlayer.God = true;

		foreach (string kind in kinds) {
			var work = kind switch {
				"items" => mod.GetContent<ModItem>().Where(Fits).Select(m => (m.FullName, TryItem(m.Type, ticks))),
				"npcs" => mod.GetContent<ModNPC>().Where(Fits).Select(m => (m.FullName, Npc(m.Type, ticks))),
				"projectiles" => mod.GetContent<ModProjectile>().Where(Fits).Select(m => (m.FullName, Shoot(m.Type, ticks))),
				"tiles" => mod.GetContent<ModTile>().Where(Fits).Select(m => (m.FullName, PlaceBreak(m.Type, ticks))),
				"walls" => mod.GetContent<ModWall>().Where(Fits).Select(m => (m.FullName, Wall(m.Type))),
				"buffs" => mod.GetContent<ModBuff>().Where(Fits).Select(m => (m.FullName, Buff(m.Type, ticks))),
				_ => throw new StepError($"\"{kind}\" is not one of {string.Join(", ", Kinds)}.")
			};
			int n = 0;
			foreach (var (content, routine) in work.Take(max).ToArray()) {
				n++;
				if (resume != null) {
					if (resume == kind + " " + content)
						resume = null;
					continue;
				}
				Report.Step = $"smoke {kind} {content}";
				int before = Faults.Unhandled();
				var run = new Routine(routine);
				string broke = null;
				while (true) {
					try {
						if (!run.Next())
							break;
					}
					catch (Exception e) {
						broke = e is StepError or StepFail ? e.Message : $"{e.GetType().Name}: {e.Message}";
						break;
					}
					yield return run.Current;
				}
				Clean(home);
				yield return Wait.Tick;
				int thrown = Faults.Unhandled() - before;
				if (thrown > 0 || broke != null) {
					problems.Add(new JObject { ["content"] = content, ["kind"] = kind, ["exceptions"] = thrown, ["problem"] = Faults.Snapshot().LastOrDefault(f => !f.Handled && f.Step == Report.Step) is { } f ? $"{f.Type} at {f.Where}" : broke ?? "see exceptions" });
					Report.Event("smoke_problem", (JObject)problems.Last.DeepClone());
				}
			}
			counts[kind] = n;
			tried += n;
		}
		LabPlayer.God = god;
		r["tried"] = counts;
		r["problems"] = problems;
		if (tried == 0)
			throw new StepError($"{name} has no content of the kinds asked for.");
		if (problems.Count > 0)
			throw new StepFail($"{problems.Count} of {tried} pieces of content have problems: {string.Join("; ", problems.Take(12).Select(p => $"{p["content"]} ({p["problem"]})"))}");
		r["detail"] = $"{tried} pieces of content tried without exceptions";
	}

	static void Clean(Vector2 home) {
		LabInput.Reset();
		Player p = Main.LocalPlayer;
		foreach (NPC n in Main.npc)
			n.active = false;
		foreach (Projectile x in Main.projectile)
			x.active = false;
		foreach (Item i in Main.item)
			i.TurnToAir();
		p.inventory[0] = new Item();
		p.armor[3] = new Item();
		Main.playerInventory = false;
		Main.InGameUI.SetState(null);
		p.mount.Dismount(p);
		for (int i = Player.MaxBuffs - 1; i >= 0; i--)
			if (p.buffType[i] > 0)
				p.DelBuff(i);
		if (p.dead)
			p.respawnTimer = 0;
		p.position = home;
		p.velocity = Vector2.Zero;
		p.fallStart = (int)(home.Y / 16f);
	}

	static IEnumerator TryItem(int type, int ticks) {
		Player p = Main.LocalPlayer;
		p.statMana = p.statManaMax2;
		p.selectedItem = 0;
		p.inventory[0] = new Item();
		p.inventory[0].SetDefaults(type);
		Item item = p.inventory[0];
		if (item.accessory || item.headSlot >= 0 || item.bodySlot >= 0 || item.legSlot >= 0) {
			int slot = item.accessory ? 3 : item.headSlot >= 0 ? 0 : item.bodySlot >= 0 ? 1 : 2;
			Item old = p.armor[slot];
			p.armor[slot] = item.Clone();
			for (int i = 0; i < ticks; i++)
				yield return Wait.Tick;
			p.armor[slot] = old;
		}
		if (item.useAmmo > 0) {
			var ammo = new Item();
			ammo.SetDefaults(item.useAmmo);
			ammo.stack = 99;
			p.inventory[54] = ammo;
		}
		if (item.useStyle != ItemUseStyleID.None) {
			LabInput.Aim = Place.Aim(new JObject { ["dx"] = 3, ["dy"] = item.createTile >= 0 ? 1 : 0 });
			for (int i = 0; i < ticks; i++) {
				LabInput.Hold("MouseLeft", 2);
				yield return Wait.Tick;
			}
			LabInput.Reset();
		}
		for (int i = 0; i < 10; i++)
			yield return Wait.Tick;
		p.inventory[54] = new Item();
	}

	static IEnumerator Npc(int type, int ticks) {
		NPC n = Ops.NewNpc(type, Place.Feet + new Vector2(160, 8));
		for (int i = 0; i < ticks; i++)
			yield return Wait.Tick;
		if (n.active && n.type == type) {
			n.SimpleStrikeNPC(1, 1);
			yield return Wait.Tick;
			n.StrikeInstantKill();
		}
		for (int i = 0; i < 10; i++)
			yield return Wait.Tick;
	}

	static IEnumerator Shoot(int type, int ticks) {
		Projectile.NewProjectile(Ops.Source, Main.LocalPlayer.Center + new Vector2(32, -32), new Vector2(6, 0), type, 10, 1f, Main.myPlayer);
		for (int i = 0; i < ticks; i++)
			yield return Wait.Tick;
	}

	static IEnumerator PlaceBreak(int type, int ticks) {
		Point at = (Place.Feet / 16f).ToPoint() + new Point(6, 0);
		WorldGen.PlaceTile(at.X, at.Y, type, true, false, Main.myPlayer);
		if (!Main.tile[at.X, at.Y].HasTile)
			yield break; // it needs other support: not a fault
		for (int i = 0; i < Math.Min(ticks, 20); i++)
			yield return Wait.Tick;
		TileLoader.MouseOver(at.X, at.Y);
		WorldGen.KillTile(at.X, at.Y);
		yield return Wait.Tick;
		for (int x = -5; x <= 5; x++)
			for (int y = -9; y <= 0; y++)
				if (Main.tile[at.X + x, at.Y + y].HasTile)
					WorldGen.KillTile(at.X + x, at.Y + y, false, false, true);
	}

	static IEnumerator Wall(int type) {
		Point at = (Place.Feet / 16f).ToPoint() + new Point(6, -2);
		WorldGen.PlaceWall(at.X, at.Y, type, true);
		for (int i = 0; i < 5; i++)
			yield return Wait.Tick;
		WorldGen.KillWall(at.X, at.Y);
	}

	static IEnumerator Buff(int type, int ticks) {
		Main.LocalPlayer.AddBuff(type, ticks);
		NPC n = Ops.NewNpc(NPCID.BlueSlime, Place.Feet + new Vector2(240, 8));
		n.AddBuff(type, ticks);
		for (int i = 0; i < ticks; i++)
			yield return Wait.Tick;
	}
}
