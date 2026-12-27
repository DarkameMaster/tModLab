using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.Xna.Framework;
using Newtonsoft.Json.Linq;
using Terraria;
using Terraria.ModLoader;

namespace TModLab;

/// <summary>Reads and writes game state by name: player.life, npc[boss].ModNPC.phase, static[Mod:Type].Field ...</summary>
static class Probe
{
	const BindingFlags Any = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
	internal static readonly Dictionary<string, object> Saved = new();
	static readonly Regex Head = new(@"^(?<root>[a-z]+)(\[(?<arg>[^\]]*)\])?(\.(?<path>.+))?$", RegexOptions.Compiled);
	static readonly string[] Roots = { "player", "npc", "projectile", "count", "inventory", "buff", "tile", "world", "modplayer", "modsystem", "modconfig", "static", "recipe", "saved" };

	internal static object Read(string probe) {
		var (root, arg, path) = Split(probe);
		switch (root) {
			case "saved":
				return Saved.TryGetValue(path ?? "", out object v) ? v : throw new StepError($"Nothing was saved as \"{path}\". Saved: {(Saved.Count == 0 ? "nothing" : string.Join(", ", Saved.Keys))}.");
			case "count":
				var c = Head.Match(path ?? "");
				string who = c.Groups["arg"].Value;
				if (c.Success && who != "")
					switch (c.Groups["root"].Value) {
						case "npc": return Names.FindNpcs(who).Count();
						case "projectile": return Names.FindProjectiles(who).Count();
						case "item":
							int want = who == "*" ? 0 : Names.ItemId(who);
							return Main.item.Take(Main.maxItems).Where(i => i.active && !i.IsAir && (want == 0 || i.type == want)).Sum(i => i.stack);
					}
				throw new StepError($"\"{probe}\": use count.npc[X], count.projectile[X] or count.item[X].");
			case "inventory":
				int item = Names.ItemId(arg);
				return Main.LocalPlayer.inventory.Take(58).Where(i => i.type == item).Sum(i => i.stack);
			case "recipe":
				int made = Names.ItemId(arg);
				return Main.recipe.Take(Recipe.numRecipes).Count(r => r.createItem.type == made && !r.Disabled);
			case "buff":
				return Buff(arg);
			case "tile":
				var (x, y) = TileAt(arg);
				Tile t = Main.tile[x, y];
				return (path ?? "type") switch {
					"type" => t.HasTile ? Names.Tile(t.TileType) : "none",
					"id" => t.HasTile ? t.TileType : -1,
					"active" => t.HasTile,
					"wall" => Names.Wall(t.WallType),
					"liquid" => (int)t.LiquidAmount,
					"frameX" => (int)t.TileFrameX,
					"frameY" => (int)t.TileFrameY,
					_ => throw new StepError($"Tiles have: type, id, active, wall, liquid, frameX, frameY. Not \"{path}\".")
				};
		}
		var (obj, type) = Start(root, arg, probe);
		if (obj is Missing)
			return obj;
		if (path == null)
			return root is "npc" or "projectile" || root == "player" && arg != null ? obj : throw new StepError($"\"{probe}\" needs a member: {probe}.something");
		return Walk(obj, type, Parts(path), 0, probe);
	}

	internal static void Write(string probe, JToken value) {
		var (root, arg, path) = Split(probe);
		if (path == null || root is "saved" or "count" or "inventory" or "recipe" or "buff" or "tile")
			throw new StepError($"\"{probe}\" cannot be written. Write members of player, npc, projectile, world, modplayer, modsystem, modconfig or static.");
		var (obj, type) = Start(root, arg, probe);
		if (obj is Missing)
			throw new StepError($"\"{probe}\": it does not exist now.");
		Put(obj, type, Parts(path), 0, value, probe);
	}

	static (string, string, string) Split(string probe) {
		var m = Head.Match(probe ?? "");
		if (!m.Success || !Roots.Contains(m.Groups["root"].Value))
			throw new StepError($"I do not understand the probe \"{probe}\". Probes start with: {string.Join(", ", Roots)}.");
		return (m.Groups["root"].Value, m.Groups["arg"].Success ? m.Groups["arg"].Value : null, m.Groups["path"].Success ? m.Groups["path"].Value : null);
	}

	static (object, Type) Start(string root, string arg, string probe) {
		if (root is not ("player" or "world") && string.IsNullOrEmpty(arg))
			throw new StepError($"\"{probe}\" needs a name in brackets: {root}[...].");
		switch (root) {
			case "player": return (Someone(arg), typeof(Player));
			case "world": return (null, typeof(Main));
			case "npc":
				NPC n = Names.FindNpc(arg);
				return n == null ? (Missing.Value, null) : (n, typeof(NPC));
			case "projectile":
				Projectile p = Names.FindProjectiles(arg).FirstOrDefault();
				return p == null ? (Missing.Value, null) : (p, typeof(Projectile));
			case "modplayer":
				int at = arg.IndexOf('@');
				return at < 0 ? Own(ModPlayers(Main.LocalPlayer), arg, "ModPlayer") : Someone(arg[(at + 1)..]) is Player other ? Own(ModPlayers(other), arg[..at], "ModPlayer") : (Missing.Value, null);
			case "modsystem": return Own(ModContent.GetContent<ModSystem>().ToArray(), arg, "ModSystem");
			case "modconfig":
				var configs = ModLoader.Mods.SelectMany(m => ConfigsOf(m)).ToArray();
				var hit = configs.FirstOrDefault(c => c.Mod.Name + "/" + c.Name == arg);
				return hit != null ? (hit, hit.GetType()) : throw new StepError($"There is no config \"{arg}\". {Names.Closest(arg, configs.Select(c => c.Mod.Name + "/" + c.Name))}");
			default: // static
				return (null, FindType(arg));
		}
	}

	/// <summary>player[2] is what THIS game knows of player 2 of a multiplayer scenario.</summary>
	static object Someone(string number) {
		if (string.IsNullOrEmpty(number))
			return Main.LocalPlayer;
		if (Main.netMode == Terraria.ID.NetmodeID.SinglePlayer || !int.TryParse(number, out _))
			throw new StepError($"player[{number}]: the number of a player of a multiplayer scenario goes there, from 1.");
		return (object)Main.player.FirstOrDefault(p => p is { active: true } && p.name == "Player" + number) ?? Missing.Value;
	}

	static List<ModType> ModPlayers(Player player) {
		var all = new List<ModType>();
		foreach (ModPlayer p in player.ModPlayers)
			all.Add(p);
		return all;
	}

	static IEnumerable<Terraria.ModLoader.Config.ModConfig> ConfigsOf(Mod m) {
		var table = typeof(Terraria.ModLoader.Config.ConfigManager).GetField("Configs", Any)?.GetValue(null) as IDictionary;
		return table != null && table.Contains(m) ? ((IEnumerable)table[m]).Cast<Terraria.ModLoader.Config.ModConfig>() : Array.Empty<Terraria.ModLoader.Config.ModConfig>();
	}

	static (object, Type) Own(IReadOnlyCollection<ModType> all, string arg, string kind) {
		var found = all.FirstOrDefault(x => x.FullName == arg);
		return found != null ? (found, found.GetType()) : throw new StepError($"There is no {kind} \"{arg}\". {Names.Closest(arg, all.Select(x => x.FullName))}");
	}

	/// <summary>"ModName:Full.Type.Name"; "Terraria:" is the game.</summary>
	internal static Type FindType(string s) {
		int i = s.IndexOf(':');
		if (i < 0)
			throw new StepError($"\"{s}\": write ModName:Full.Type.Name, or Terraria:Full.Type.Name for the game.");
		string mod = s[..i], name = s[(i + 1)..];
		Assembly code = mod == "Terraria" ? typeof(Main).Assembly : ModLoader.TryGetMod(mod, out Mod m) ? m.Code : throw new StepError($"The mod \"{mod}\" is not loaded. Loaded: {string.Join(", ", ModLoader.Mods.Select(x => x.Name))}.");
		var types = code.GetTypes();
		return code.GetType(name) ?? types.FirstOrDefault(t => t.Name == name)
			?? throw new StepError($"There is no type \"{name}\" in {mod}. {Names.Closest(name, types.Where(t => !t.Name.StartsWith('<')).Select(t => t.FullName))}");
	}

	static object Buff(string arg) {
		int at = arg?.IndexOf('@') ?? -1;
		int id = Names.BuffId(at < 0 ? arg : arg[..at]);
		if (at >= 0) {
			NPC n = Names.FindNpc(arg[(at + 1)..]);
			if (n == null)
				return Missing.Value;
			int k = n.FindBuffIndex(id);
			return k < 0 ? 0 : n.buffTime[k];
		}
		int i = Main.LocalPlayer.FindBuffIndex(id);
		return i < 0 ? 0 : Main.LocalPlayer.buffTime[i];
	}

	static (int, int) TileAt(string arg) {
		var p = (arg ?? "").Split(',');
		if (p.Length != 2 || !int.TryParse(p[0].Trim(), out int x) || !int.TryParse(p[1].Trim(), out int y))
			throw new StepError($"tile[{arg}]: write tile[x,y], or tile[+dx,+dy] relative to the player.");
		if (p[0].Trim()[0] is '+' or '-') {
			var me = Place.Feet;
			x += (int)Math.Floor(me.X / 16);
			y += (int)Math.Floor(me.Y / 16);
		}
		return WorldGen.InWorld(x, y) ? (x, y) : throw new StepError($"The tile {x},{y} is outside the world.");
	}

	static string[] Parts(string path) => Regex.Matches(path, @"[^.\[\]]+|\[[^\]]*\]").Select(m => m.Value).ToArray();

	static object Walk(object obj, Type type, string[] parts, int i, string probe) {
		for (; i < parts.Length; i++) {
			if (i > 0) {
				if (obj == null)
					throw new StepError($"\"{probe}\": {parts[i - 1]} is null.");
				type = obj.GetType();
			}
			obj = parts[i][0] == '[' ? Index(obj, parts[i], probe) : i == 0 && Short(obj, type, parts[i], out object s) ? s : Get(obj, type, parts[i], probe);
		}
		return obj;
	}

	/// <summary>Friendly names on top of the real members.</summary>
	static bool Short(object o, Type t, string name, out object v) {
		v = null;
		if (o is Player p)
			switch (name) {
				case "life": v = p.statLife; return true;
				case "max_life": v = p.statLifeMax2; return true;
				case "mana": v = p.statMana; return true;
				case "max_mana": v = p.statManaMax2; return true;
				case "x": v = Math.Round(p.Center.X / 16f, 2); return true;
				case "y": v = Math.Round((p.Bottom.Y - 8) / 16f, 2); return true;
				case "held": v = p.HeldItem.IsAir ? "none" : Names.Item(p.HeldItem.type); return true;
			}
		if (o is Entity e and (NPC or Projectile))
			switch (name) {
				case "x": v = Math.Round(e.Center.X / 16f, 2); return true;
				case "y": v = Math.Round(e.Center.Y / 16f, 2); return true;
				case "name": v = e is NPC n ? Names.Npc(n.netID) : Names.Projectile(((Projectile)e).type); return true;
			}
		if (o == null && t == typeof(Main) && name == "name") {
			v = Main.worldName;
			return true;
		}
		return false;
	}

	static MemberInfo Find(Type type, string name, string probe) {
		for (Type t = type; t != null; t = t.BaseType) {
			MemberInfo m = (MemberInfo)t.GetField(name, Any) ?? t.GetProperties(Any).FirstOrDefault(p => p.Name == name && p.GetIndexParameters().Length == 0);
			if (m != null)
				return m;
		}
		if (type == typeof(Main))
			for (Type t = typeof(NPC); t != null; t = t.BaseType)
				if (t.GetField(name, BindingFlags.Static | BindingFlags.Public) is FieldInfo f)
					return f;
		var known = new List<string>();
		for (Type t = type; t != null && t != typeof(object); t = t.BaseType)
			known.AddRange(t.GetFields(Any).Where(f => f.Name[0] != '<').Select(f => f.Name).Concat(t.GetProperties(Any).Select(p => p.Name)));
		throw new StepError($"\"{probe}\": {type.Name} has no member \"{name}\". {Names.Closest(name, known)}");
	}

	static object Get(object obj, Type type, string name, string probe) {
		var m = Find(type, name, probe);
		if (obj == null && !(m is FieldInfo { IsStatic: true } || m is PropertyInfo q && q.GetGetMethod(true)?.IsStatic == true))
			throw new StepError($"\"{probe}\": \"{name}\" is not static.");
		return m is FieldInfo f ? f.GetValue(f.IsStatic ? null : obj) : ((PropertyInfo)m).GetValue(((PropertyInfo)m).GetGetMethod(true)?.IsStatic == true ? null : obj);
	}

	static object Index(object obj, string part, string probe) {
		string key = part[1..^1];
		try {
			if (obj is IDictionary d) {
				foreach (DictionaryEntry e in d)
					if (e.Key.ToString() == key)
						return e.Value;
				return Missing.Value;
			}
			if (obj is IList l)
				return l[int.Parse(key)];
		}
		catch (Exception e) when (e is FormatException or ArgumentOutOfRangeException or IndexOutOfRangeException) {
			throw new StepError($"\"{probe}\": the position {part} is not valid.");
		}
		throw new StepError($"\"{probe}\": {obj?.GetType().Name ?? "null"} has no positions.");
	}

	/// <summary>Writes the last member. Structs on the way (velocity.X) are copied back into their owner.</summary>
	static object Put(object obj, Type type, string[] parts, int i, JToken value, string probe) {
		if (parts[i][0] == '[') {
			if (obj is not IList list || !int.TryParse(parts[i][1..^1], out int k) || k < 0 || k >= list.Count)
				throw new StepError($"\"{probe}\": the position {parts[i]} is not valid.");
			Type element = obj.GetType().GetElementType() ?? list[k]?.GetType() ?? typeof(object);
			list[k] = i == parts.Length - 1 ? To(value, element, probe) : Put(list[k], list[k].GetType(), parts, i + 1, value, probe);
			return obj;
		}
		string name = i == 0 && type == typeof(Player) ? parts[i] switch { "life" => "statLife", "max_life" => "statLifeMax2", "mana" => "statMana", "max_mana" => "statManaMax2", _ => parts[i] } : parts[i];
		var m = Find(type, name, probe);
		Type t = m is FieldInfo f ? f.FieldType : ((PropertyInfo)m).PropertyType;
		object v;
		if (i == parts.Length - 1)
			v = To(value, t, probe);
		else {
			object inner = Get(obj, type, name, probe) ?? throw new StepError($"\"{probe}\": {name} is null.");
			v = Put(inner, inner.GetType(), parts, i + 1, value, probe);
			if (!inner.GetType().IsValueType)
				return obj;
		}
		if (m is FieldInfo field) {
			if (field.IsLiteral || field.IsInitOnly && field.IsStatic)
				throw new StepError($"\"{probe}\" is constant.");
			field.SetValue(field.IsStatic ? null : obj, v);
		}
		else if (((PropertyInfo)m).GetSetMethod(true) is MethodInfo set)
			set.Invoke(set.IsStatic ? null : obj, new[] { v });
		else
			throw new StepError($"\"{probe}\" is read-only.");
		return obj;
	}

	internal static object To(JToken v, Type t, string what) {
		try {
			t = Nullable.GetUnderlyingType(t) ?? t;
			if (v == null || v.Type == JTokenType.Null)
				return t.IsValueType ? Activator.CreateInstance(t) : null;
			if (t.IsEnum)
				return v.Type == JTokenType.String ? Enum.Parse(t, (string)v, true) : Enum.ToObject(t, (long)v);
			if (t == typeof(Vector2) && v is JArray a)
				return new Vector2((float)a[0], (float)a[1]);
			if (t == typeof(object))
				return Plain(v);
			return v.ToObject(t);
		}
		catch (Exception e) when (e is not StepError) {
			throw new StepError($"{what}: {v.ToString(Newtonsoft.Json.Formatting.None)} is not a {t.Name}.");
		}
	}

	/// <summary>JSON whole numbers become int and decimals float, the types Mod.Call users expect.</summary>
	internal static object Plain(JToken v) => v.Type switch {
		JTokenType.Integer => (long)v is >= int.MinValue and <= int.MaxValue ? (object)(int)v : (long)v,
		JTokenType.Float => (float)v,
		JTokenType.String => (string)v,
		JTokenType.Boolean => (bool)v,
		JTokenType.Null => null,
		JTokenType.Array => v.Select(Plain).ToArray(),
		_ => v
	};

	/// <summary>The right side of a comparison: a literal, or a saved value with an optional sum and factor.</summary>
	internal static object Expected(JToken v) {
		if (v is not JObject o)
			return v == null ? null : Plain(v);
		if (o["saved"] == null)
			throw new StepError("\"value\" must be a literal or {\"saved\":\"name\"}.");
		object s = Read("saved." + (string)o["saved"]);
		if (o["add"] == null && o["times"] == null)
			return s;
		return Number(s, out double n) ? n * ((double?)o["times"] ?? 1) + ((double?)o["add"] ?? 0) : throw new StepError($"The saved value \"{o["saved"]}\" ({Report.Json(s)}) is not a number.");
	}

	internal static bool Number(object v, out double n) {
		n = 0;
		if (v is bool or null or string or char or Enum)
			return false;
		if (v is not IConvertible) { // small wrappers of the game, like Player.statDefense
			var convert = v.GetType().GetMethods(BindingFlags.Static | BindingFlags.Public).FirstOrDefault(m => m.Name is "op_Implicit" && (m.ReturnType == typeof(int) || m.ReturnType == typeof(float)) && m.GetParameters()[0].ParameterType == v.GetType());
			if (convert == null)
				return false;
			v = convert.Invoke(null, new[] { v });
		}
		n = Convert.ToDouble(v);
		return true;
	}

	internal static bool Compare(object actual, string how, object expected, double tolerance) {
		if (how == "missing")
			return actual is Missing;
		if (how == "exists")
			return actual is not Missing;
		if (actual is Missing)
			return false;
		if (how == "contains")
			return actual is string text ? text.Contains(expected?.ToString() ?? "", StringComparison.OrdinalIgnoreCase)
				: actual is IEnumerable list ? list.Cast<object>().Any(x => Equal(x, expected)) : throw new StepError($"\"contains\" needs a text or a list, not {Report.Json(actual)}.");
		if (how is "==" or "!=")
			return Equal(actual, expected) == (how == "==");
		if (!Number(actual, out double a) || !Number(expected, out double b))
			throw new StepError($"\"{how}\" compares numbers, and I have {Report.Json(actual)} and {Report.Json(expected)}.");
		return how switch { "<" => a < b, "<=" => a <= b, ">" => a > b, ">=" => a >= b, "~=" => Math.Abs(a - b) <= tolerance, _ => throw new StepError($"I do not know the comparison \"{how}\".") };
	}

	static bool Equal(object a, object b) {
		if (Number(a, out double x) && Number(b, out double y))
			return a is float || b is float ? (float)x == (float)y : x == y;
		if (a is Enum && Number(b, out double e))
			return Convert.ToDouble(a) == e;
		if (a is Enum or string && b is string)
			return a.ToString() == (string)b;
		if (a is bool != b is bool && a != null && b != null)
			throw new StepError($"I cannot compare {Report.Json(a)} with {Report.Json(b)}: they are different kinds of value.");
		return Equals(a, b) || a != null && b != null && Report.Json(a).ToString() == Report.Json(b).ToString();
	}
}

/// <summary>Positions, always in tiles for the user and in pixels inside.</summary>
static class Place
{
	/// <summary>Middle of the tile that the player's feet are in.</summary>
	internal static Vector2 Feet => new(Main.LocalPlayer.Center.X, Main.LocalPlayer.Bottom.Y - 8f);

	internal static Vector2 World(JToken p, Vector2 origin, JObject fallback = null) {
		if (p == null || p.Type == JTokenType.Null)
			p = fallback ?? throw new StepError("Missing the position.");
		if (p is not JObject o)
			throw new StepError("A position is {\"dx\":n,\"dy\":n}, {\"x\":n,\"y\":n}, {\"npc\":\"alias\"}, {\"projectile\":\"alias\"} or {\"spawn\":true}.");
		Vector2 off = new((float?)o["dx"] ?? 0, (float?)o["dy"] ?? 0);
		Vector2 at;
		if (o["x"] != null || o["y"] != null)
			at = new Vector2(((float?)o["x"] ?? throw new StepError("Missing x.")) * 16 + 8, ((float?)o["y"] ?? throw new StepError("Missing y.")) * 16 + 8);
		else if (o["npc"] != null)
			at = Names.FindNpc((string)o["npc"])?.Center ?? throw new StepError($"The NPC \"{o["npc"]}\" does not exist now.");
		else if (o["projectile"] != null)
			at = Names.FindProjectiles((string)o["projectile"]).FirstOrDefault()?.Center ?? throw new StepError($"The projectile \"{o["projectile"]}\" does not exist now.");
		else if ((bool?)o["spawn"] == true)
			at = new Vector2(Main.spawnTileX * 16 + 8, Main.spawnTileY * 16 - 8);
		else
			at = origin;
		at += off * 16;
		if (!WorldGen.InWorld((int)(at.X / 16), (int)(at.Y / 16), 5))
			throw new StepError($"The position {(int)(at.X / 16)},{(int)(at.Y / 16)} is outside the world.");
		return at;
	}

	internal static Point TileOf(JToken p) => (World(p, Feet) / 16f).ToPoint();

	/// <summary>Follows moving targets. A target that disappears leaves the cursor where it was.</summary>
	internal static Func<Vector2?> Aim(JToken p) {
		Vector2 last = World(p, Main.LocalPlayer.Center, new JObject { ["dx"] = 10 * Main.LocalPlayer.direction });
		JObject own = p as JObject ?? new JObject { ["dx"] = 10 * Main.LocalPlayer.direction };
		return () => {
			try {
				last = World(own, Main.LocalPlayer.Center);
			}
			catch (StepError) { }
			return last;
		};
	}
}
