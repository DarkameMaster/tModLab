using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Terraria;

namespace TModLab;

/// <summary>Files shared with the command line tool: events.jsonl, heartbeat.json and one result per scenario.</summary>
static class Report
{
	internal static string Dir;
	internal static readonly List<string> ChatLines = new();
	internal static long Updates, Ticks;
	internal static string Phase = "loading", Scenario;
	static string step;

	/// <summary>Written at once, not with the heartbeat: if the game dies in this step, the tool must know which one it was.</summary>
	internal static string Step {
		get => step;
		set {
			step = value;
			try {
				File.WriteAllText(Path.Combine(Dir, "step.txt"), value ?? "");
			}
			catch (IOException) { }
		}
	}
	static readonly object gate = new();
	static volatile bool stop;

	internal static void Open(string dir) {
		Dir = dir;
		Directory.CreateDirectory(Path.Combine(dir, "shots"));
		stop = false;
		new Thread(Beat) { IsBackground = true, Name = "tModLab heartbeat" }.Start();
	}

	static void Beat() {
		string file = Path.Combine(Dir, "heartbeat.json");
		while (!stop) {
			try {
				WriteAtomic(file, new JObject { ["updates"] = Interlocked.Read(ref Updates), ["ticks"] = Interlocked.Read(ref Ticks), ["phase"] = Phase, ["scenario"] = Scenario, ["step"] = Step }.ToString(Formatting.None));
			}
			catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
			Thread.Sleep(400);
		}
	}

	internal static void Close() => stop = true;

	internal static void WriteAtomic(string file, string text) {
		string tmp = file + ".tmp";
		File.WriteAllText(tmp, text, new UTF8Encoding(false));
		File.Move(tmp, file, true);
	}

	/// <summary>Null while the other side is still putting the file in its place: try again later.</summary>
	internal static JObject TryRead(string file) {
		try {
			return JObject.Parse(File.ReadAllText(file));
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
			return null;
		}
	}

	internal static void Event(string type, JObject data = null) {
		var o = new JObject { ["t"] = DateTime.Now.ToString("HH:mm:ss.fff"), ["type"] = type, ["scenario"] = Scenario, ["tick"] = Ticks };
		if (data != null)
			o.Merge(data);
		lock (gate)
			File.AppendAllText(Path.Combine(Dir, "events.jsonl"), o.ToString(Formatting.None) + "\n");
	}

	internal static void Chat(string text) {
		lock (ChatLines)
			ChatLines.Add(text);
		Event("chat", new JObject { ["text"] = text });
	}

	internal static string ChatLine(string text) {
		lock (ChatLines)
			return ChatLines.LastOrDefault(l => l.Contains(text, StringComparison.OrdinalIgnoreCase));
	}

	internal static JToken Json(object v) {
		switch (v) {
			case null: return JValue.CreateNull();
			case JToken j: return j;
			case Missing: return "<missing>";
			case float f when float.IsNaN(f) || float.IsInfinity(f): return f.ToString();
			case double d when double.IsNaN(d) || double.IsInfinity(d): return d.ToString();
			case float f: return Math.Round((double)f, 4);
			case string or bool or int or long or double or uint or short or ushort or byte or sbyte: return new JValue(v);
			case Enum e: return e.ToString();
			case Microsoft.Xna.Framework.Vector2 p: return new JArray(Math.Round((double)p.X, 3), Math.Round((double)p.Y, 3));
			case Item i: return i.IsAir ? "<empty>" : $"{Names.Item(i.type)} x{i.stack}";
			case NPC n: return n.active ? $"{Names.Npc(n.type)} life {n.life}/{n.lifeMax}" : "<inactive npc>";
			case Projectile p: return p.active ? Names.Projectile(p.type) : "<inactive projectile>";
			case System.Collections.ICollection c when c.Count <= 64: return new JArray(c.Cast<object>().Select(Json));
			case System.Collections.ICollection c: return $"<{v.GetType().Name}, {c.Count} elements>";
			default: return Probe.Number(v, out double number) ? Math.Round(number, 4) : v.ToString();
		}
	}
}

/// <summary>What a probe returns when the thing it asks about does not exist right now (no such NPC, for example).</summary>
sealed class Missing
{
	internal static readonly Missing Value = new();
	public override string ToString() => "<missing>";
}
