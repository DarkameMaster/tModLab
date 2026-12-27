using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using ReLogic.Reflection;
using Terraria;
using Terraria.ID;

namespace TModLab;

/// <summary>The scenario asks for something that cannot be done or understood: the result is INCONCLUSIVE, not a failure of the mod.</summary>
sealed class StepError : Exception { public StepError(string m) : base(m) { } }

/// <summary>The mod did not do what the step demands: the result is FAIL.</summary>
sealed class StepFail : Exception { public StepFail(string m) : base(m) { } }

/// <summary>Content names to ids and back, plus aliases given with "as".</summary>
static class Names
{
	internal static readonly Dictionary<string, NPC> NpcAlias = new();
	internal static readonly Dictionary<string, Projectile> ProjectileAlias = new();

	static int Id(JToken name, IdDictionary table, string kind) {
		if (name == null || name.Type == JTokenType.Null)
			throw new StepError($"Missing the {kind}.");
		if (name.Type == JTokenType.Integer)
			return (int)name;
		string s = name.ToString();
		if (table.TryGetId(s, out int id))
			return id;
		string own = table.Names.FirstOrDefault(n => n.EndsWith("/" + s, StringComparison.OrdinalIgnoreCase)) ?? table.Names.FirstOrDefault(n => string.Equals(n, s, StringComparison.OrdinalIgnoreCase));
		throw new StepError($"There is no {kind} called \"{s}\". " + (own != null ? $"Did you mean \"{own}\"?" : Closest(s, table.Names)));
	}

	internal static int ItemId(JToken n) => Id(n, ItemID.Search, "item");
	internal static int NpcId(JToken n) => Id(n, NPCID.Search, "NPC");
	internal static int ProjectileId(JToken n) => Id(n, ProjectileID.Search, "projectile");
	internal static int BuffId(JToken n) => Id(n, BuffID.Search, "buff");
	internal static int TileId(JToken n) => Id(n, TileID.Search, "tile");
	internal static int WallId(JToken n) => Id(n, WallID.Search, "wall");
	static string Name(IdDictionary t, int id) => t.TryGetName(id, out string n) ? n : id.ToString();
	internal static string Item(int id) => Name(ItemID.Search, id);
	internal static string Npc(int id) => Name(NPCID.Search, id);
	internal static string Projectile(int id) => Name(ProjectileID.Search, id);
	internal static string Tile(int id) => Name(TileID.Search, id);
	internal static string Wall(int id) => id == 0 ? "none" : Name(WallID.Search, id);
	internal static string Buff(int id) => Name(BuffID.Search, id);

	/// <summary>First living NPC with that alias or type; null if there is none.</summary>
	internal static NPC FindNpc(string who) => FindNpcs(who).FirstOrDefault();

	internal static IEnumerable<NPC> FindNpcs(string who) {
		if (NpcAlias.TryGetValue(who, out NPC n))
			return n is { active: true } ? new[] { n } : Array.Empty<NPC>();
		if (who == "*")
			return Main.npc.Take(Main.maxNPCs).Where(x => x.active);
		int id = AliasOr(who, NpcId, "npc", NpcAlias.Keys);
		return Main.npc.Take(Main.maxNPCs).Where(x => x.active && (x.netID == id || x.type == id));
	}

	internal static IEnumerable<Projectile> FindProjectiles(string who) {
		if (ProjectileAlias.TryGetValue(who, out Projectile p))
			return p is { active: true } ? new[] { p } : Array.Empty<Projectile>();
		if (who == "*")
			return Main.projectile.Take(Main.maxProjectiles).Where(x => x.active);
		int id = AliasOr(who, ProjectileId, "projectile", ProjectileAlias.Keys);
		return Main.projectile.Take(Main.maxProjectiles).Where(x => x.active && x.type == id);
	}

	static int AliasOr(string who, Func<JToken, int> find, string kind, IEnumerable<string> aliases) {
		try {
			return int.TryParse(who, out int n) ? n : find(who);
		}
		catch (StepError e) {
			throw new StepError($"{e.Message} It is not an alias either (aliases of {kind}s: {(aliases.Any() ? string.Join(", ", aliases) : "none")}).");
		}
	}

	/// <summary>A slot of a dead entity is reused by the game, so an alias ends with its entity.</summary>
	/// <summary>Multiplayer: names given with "as" on the server, by NPC index, which is the same on every side.</summary>
	static readonly Dictionary<string, (int index, int type, int step)> shared = new();

	internal static void Share(JObject names) {
		foreach (var (name, v) in names) {
			var now = ((int)v["index"], (int)v["type"], (int)v["step"]);
			if (shared.TryGetValue(name, out var old) && old == now)
				continue;
			shared[name] = now;
			NpcAlias.Remove(name);
		}
	}

	/// <summary>True when every named NPC has arrived here. After a moment, one that has not is taken as gone.</summary>
	internal static bool Arrived(bool giveUp) {
		foreach (var (name, v) in shared)
			if (!NpcAlias.ContainsKey(name))
				if (Main.npc[v.index] is { active: true } n && n.netID == v.type)
					NpcAlias[name] = n;
				else if (giveUp)
					NpcAlias[name] = null;
				else
					return false;
		return true;
	}

	internal static void Prune() {
		foreach (var a in NpcAlias.Where(a => a.Value is { active: false }).ToArray())
			NpcAlias[a.Key] = null;
		foreach (var a in ProjectileAlias.Where(a => a.Value is { active: false }).ToArray())
			ProjectileAlias[a.Key] = null;
	}

	internal static void ClearAliases() {
		foreach (string k in NpcAlias.Keys.ToArray())
			NpcAlias[k] = null;
		foreach (string k in ProjectileAlias.Keys.ToArray())
			ProjectileAlias[k] = null;
	}

	internal static string Closest(string s, IEnumerable<string> all) {
		string low = s.ToLowerInvariant();
		var best = all.Where(n => n != null).Distinct().Select(n => (n, d: Score(low, n.ToLowerInvariant()))).OrderBy(x => x.d).ThenBy(x => x.n.Length).Take(4).Where(x => x.d <= Math.Max(3, s.Length / 2)).Select(x => x.n).ToArray();
		return best.Length == 0 ? "" : "Closest: " + string.Join(", ", best) + ".";
	}

	static int Score(string a, string b) {
		if (b.Contains(a))
			return 0;
		string tail = b[(b.LastIndexOf('/') + 1)..];
		return Math.Min(Distance(a, b), Distance(a, tail));
	}

	static int Distance(string a, string b) {
		if (Math.Abs(a.Length - b.Length) > 8)
			return 99;
		var row = Enumerable.Range(0, b.Length + 1).ToArray();
		for (int i = 1; i <= a.Length; i++) {
			int prev = row[0];
			row[0] = i;
			for (int j = 1; j <= b.Length; j++) {
				int keep = row[j];
				row[j] = Math.Min(Math.Min(row[j] + 1, row[j - 1] + 1), prev + (a[i - 1] == b[j - 1] ? 0 : 1));
				prev = keep;
			}
		}
		return row[b.Length];
	}
}
