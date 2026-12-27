using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Terraria;
using Terraria.ModLoader;

namespace TModLab;

/// <summary>What a mod contains, with the names that scenarios use.</summary>
static class Catalog
{
	internal static JObject Build(IEnumerable<string> mods) {
		var all = new JObject();
		foreach (string name in mods) {
			if (!ModLoader.TryGetMod(name, out Mod mod)) {
				all[name] = "<not loaded>";
				continue;
			}
			all[name] = new JObject {
				["version"] = mod.Version.ToString(),
				["items"] = List<ModItem>(mod, m => new JObject { ["name"] = m.FullName, ["title"] = m.DisplayName.Value, ["damage"] = m.Item.damage, ["use_style"] = m.Item.useStyle, ["accessory"] = m.Item.accessory, ["places"] = m.Item.createTile >= 0 ? Names.Tile(m.Item.createTile) : null }),
				["npcs"] = List<ModNPC>(mod, m => new JObject { ["name"] = m.FullName, ["title"] = m.DisplayName.Value, ["life"] = m.NPC.lifeMax, ["damage"] = m.NPC.damage, ["boss"] = m.NPC.boss, ["town"] = m.NPC.townNPC }),
				["projectiles"] = List<ModProjectile>(mod, m => m.FullName),
				["buffs"] = List<ModBuff>(mod, m => m.FullName),
				["tiles"] = List<ModTile>(mod, m => m.FullName),
				["walls"] = List<ModWall>(mod, m => m.FullName),
				["players"] = List<ModPlayer>(mod, m => m.FullName),
				["systems"] = List<ModSystem>(mod, m => m.FullName),
				["commands"] = List<ModCommand>(mod, m => new JObject { ["command"] = "/" + m.Command, ["usage"] = m.Usage, ["type"] = m.Type.ToString() }),
				["keybinds"] = new JArray(Terraria.GameInput.PlayerInput.Triggers.Current.KeyStatus.Keys.Where(k => k.StartsWith(name + "/"))),
				["recipes"] = new JArray(Main.recipe.Take(Recipe.numRecipes).Where(r => r.Mod == mod).Select(r => new JObject { ["makes"] = Names.Item(r.createItem.type), ["stack"] = r.createItem.stack, ["from"] = new JArray(r.requiredItem.Select(i => $"{Names.Item(i.type)} x{i.stack}")), ["at"] = new JArray(r.requiredTile.Select(t => Names.Tile(t))) }))
			};
		}
		return all;
	}

	static JArray List<T>(Mod mod, Func<T, JToken> show) where T : ILoadable => new(mod.GetContent<T>().Select(show));
}
