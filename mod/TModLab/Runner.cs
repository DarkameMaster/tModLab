using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Terraria;
using Terraria.ModLoader;
using Terraria.Utilities;

namespace TModLab;

enum Wait { Tick, Frame }

/// <summary>A routine that can wait for game ticks and call other routines by yielding them.</summary>
sealed class Routine
{
	readonly Stack<IEnumerator> stack = new();
	internal Wait Current { get; private set; }
	internal Routine(IEnumerator first) => stack.Push(first);

	internal bool Next() {
		while (stack.Count > 0) {
			var top = stack.Peek();
			if (!top.MoveNext()) {
				stack.Pop();
				continue;
			}
			if (top.Current is IEnumerator inner) {
				stack.Push(inner);
				continue;
			}
			Current = top.Current is Wait w ? w : Wait.Tick;
			return true;
		}
		return false;
	}
}

/// <summary>Reads the request of the command line tool and carries it out from the menu to the exit.</summary>
static class Runner
{
	internal static bool Loaded, Idle, Fast;
	internal static JObject Request;
	internal static string[] Mods = Array.Empty<string>();
	static Routine main;
	static bool stalled;
	static readonly Stopwatch sinceTick = Stopwatch.StartNew();
	static readonly FieldInfo isLoading = typeof(ModLoader).GetField("isLoading", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
	static Process parent;

	internal static string SafeName(string s) => string.Concat((s ?? "run").Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.' ? c : '_'));

	internal static void BeforeUpdate() {
		Interlocked.Increment(ref Report.Updates);
		if (parent is { HasExited: true })
			Environment.Exit(9); // the tool that started this game is gone
	}

	internal static void Frame() {
		main ??= new Routine(Everything());
		if (Main.gameMenu || Idle)
			sinceTick.Restart();
		stalled = main.Current == Wait.Tick && sinceTick.Elapsed.TotalSeconds > 20;
		if (main.Current == Wait.Frame || stalled || !started)
			Pump();
	}

	internal static void Tick() {
		Interlocked.Increment(ref Report.Ticks);
		sinceTick.Restart();
		stalled = false;
		Names.Prune();
		if (started && main.Current == Wait.Tick)
			Pump();
	}

	static bool started, over;

	// ---- the dedicated server of a multiplayer scenario

	internal static void ServerStart() {
		Request = JObject.Parse(File.ReadAllText(Path.Combine(Report.Dir, "request.json")));
		int pid = (int)Request["parent_pid"];
		// With nobody inside the server does not update, so this cannot wait for a tick.
		new Thread(() => {
			try {
				Process.GetProcessById(pid).WaitForExit();
			}
			catch (ArgumentException) { }
			Environment.Exit(9);
		}) { IsBackground = true, Name = "tModLab parent" }.Start();
	}

	/// <summary>Operations see the first player as "the player": positions are relative to it.</summary>
	internal static void ServerTick() {
		// By name: the first to connect is not always player 1.
		int first = Array.FindIndex(Main.player, p => p is { active: true, name: "Player1" });
		if (first < 0)
			return;
		Interlocked.Increment(ref Report.Updates);
		Interlocked.Increment(ref Report.Ticks);
		Names.Prune();
		int mine = Main.myPlayer;
		Main.myPlayer = first;
		try {
			main ??= new Routine(OnServer());
			Pump();
		}
		finally {
			Main.myPlayer = mine;
		}
	}

	static IEnumerator OnServer() {
		Mods = Request["mods"].Select(m => (string)m).ToArray();
		Faults.Watch(Mods);
		Report.Phase = "ready";
		yield return Session();
	}

	static void Pump() {
		if (over)
			return;
		started = true;
		try {
			if (main.Next())
				return;
			over = true;
		}
		catch (Exception e) {
			over = true;
			Report.Event("lab_error", new JObject { ["error"] = e.ToString() });
			Report.WriteAtomic(Path.Combine(Report.Dir, "done.json"), new JObject { ["ok"] = false, ["error"] = e.ToString() }.ToString());
		}
		Report.Phase = "closing";
		if (Main.dedServ)
			Environment.Exit(0);
		Main.instance.Exit();
	}

	static IEnumerator Everything() {
		while (!Loaded || Main.showSplash || !Main.gameMenu || isLoading?.GetValue(null) is true)
			yield return Wait.Frame;
		for (int i = 0; i < 15; i++)
			yield return Wait.Frame;
		Request = JObject.Parse(File.ReadAllText(Path.Combine(Report.Dir, "request.json")));
		if ((int?)Request["parent_pid"] is int pid)
			try {
				parent = Process.GetProcessById(pid);
			}
			catch (ArgumentException) { }
		Mods = Request["mods"].Select(m => (string)m).ToArray();
		Faults.Watch(Mods);
		Report.Phase = "ready";
		Report.Event("ready", new JObject { ["tmodloader"] = BuildInfo.tMLVersion.ToString(), ["loaded"] = new JArray(ModLoader.Mods.Select(m => $"{m.Name} {m.Version}")), ["missing"] = new JArray(Mods.Where(m => !ModLoader.HasMod(m))), ["ops"] = new JArray(Ops.All) });
		switch ((string)Request["mode"]) {
			case "inspect":
				Report.WriteAtomic(Path.Combine(Report.Dir, "catalog.json"), Catalog.Build(Mods).ToString());
				break;
			case "session":
				yield return Session();
				break;
			default:
				var list = Request["scenarios"].Cast<JObject>().ToArray();
				for (int i = 0; i < list.Length; i++)
					yield return Scenario(list[i], i, i == list.Length - 1);
				break;
		}
		Report.WriteAtomic(Path.Combine(Report.Dir, "done.json"), "{\"ok\":true}");
	}

	static void Fresh(JObject s) {
		Faults.Clear();
		LabInput.Reset();
		Names.NpcAlias.Clear();
		Names.ProjectileAlias.Clear();
		Probe.Saved.Clear();
		Shots.Taken.Clear();
		LabPlayer.God = false;
		LabNpc.NaturalSpawns = (bool?)s["world"]?["natural_spawns"] ?? false;
		lock (Report.ChatLines)
			Report.ChatLines.Clear();
	}

	static IEnumerator Scenario(JObject s, int index, bool last) {
		Report.Scenario = (string)s["name"];
		Fresh(s);
		var result = new JObject { ["name"] = s["name"], ["verdict"] = "INCONCLUSIVE", ["reason"] = "It did not finish." };
		string file = Path.Combine(Report.Dir, $"result-{index}.json");
		var watch = Stopwatch.StartNew();
		Report.Event("scenario_start");
		Report.Phase = "world";
		string bad = null;
		var enter = new Routine(Worlds.Enter(s, index));
		while (true) {
			try {
				if (!enter.Next())
					break;
			}
			catch (Exception e) {
				bad = e is StepError ? e.Message : e.ToString();
				break;
			}
			yield return enter.Current;
		}
		if (bad != null) {
			result["reason"] = "I could not prepare the world: " + bad;
			result["exceptions"] = new JArray(Faults.Snapshot().Select(f => f.Json()));
			if (Faults.Unhandled() > 0 && (bool?)s["allow_exceptions"] != true) {
				result["verdict"] = "FAIL";
				result["reason"] = "The mod threw exceptions while the world was being prepared. " + result["reason"];
			}
		}
		else {
			Report.Phase = "steps";
			Main.rand = new UnifiedRandom((int?)s["seed"] ?? 1);
			Fast = (string)s["speed"] == "max";
			long start = Report.Ticks;
			var steps = new JArray();
			yield return Steps((JArray)s["steps"], steps, start + ((int?)s["timeout"] ?? 7200));
			Fast = false;
			LabInput.Reset();
			result["ticks"] = Report.Ticks - start;
			Judge(result, steps, ((JArray)s["steps"]).Count, (bool?)s["allow_exceptions"] ?? false);
		}
		lock (Report.ChatLines)
			result["chat"] = new JArray(Report.ChatLines.TakeLast(40));
		result["screenshots"] = new JArray(Shots.Taken);
		result["seconds"] = Math.Round(watch.Elapsed.TotalSeconds, 1);
		Report.WriteAtomic(file, result.ToString());
		Report.Event("scenario_end", new JObject { ["verdict"] = result["verdict"], ["reason"] = result["reason"] });
		if (last)
			yield break;
		Report.Phase = "leaving";
		yield return Worlds.Leave();
	}

	/// <summary>PASS needs at least one check that looked and was satisfied. What could not be looked at is never a PASS.</summary>
	static void Judge(JObject result, JArray steps, int total, bool allow) {
		var failed = steps.Where(x => (string)x["status"] == "fail").ToArray();
		var errors = steps.Where(x => (string)x["status"] == "error").ToArray();
		int checks = steps.Count(x => (bool?)x["check"] == true && (string)x["status"] == "ok");
		var faults = Faults.Snapshot();
		int unhandled = faults.Where(f => !f.Handled).Sum(f => f.Count);
		string First(JToken[] a) => $"step {a[0]["n"]} ({a[0]["op"]}): {a[0]["detail"]}" + (a.Length > 1 ? $" (and {a.Length - 1} more)" : "");
		(string v, string why) =
			failed.Length > 0 ? ("FAIL", First(failed)) :
			unhandled > 0 && !allow ? ("FAIL", $"{unhandled} unhandled exception(s) in the mod: {faults.First(f => !f.Handled).Type} at {faults.First(f => !f.Handled).Where}: {faults.First(f => !f.Handled).Message}") :
			errors.Length > 0 ? ("INCONCLUSIVE", First(errors)) :
			steps.Count < total ? ("INCONCLUSIVE", $"Only {steps.Count} of {total} steps ran.") :
			checks == 0 ? ("INCONCLUSIVE", "No step checks anything. Add expect, wait_until, expect_always, expect_chat or smoke.") :
			("PASS", checks == 1 ? (string)steps.First(x => (bool?)x["check"] == true && (string)x["status"] == "ok")["detail"] : $"{checks} checks satisfied.");
		result["verdict"] = v;
		result["reason"] = why;
		result["checks"] = checks;
		result["steps"] = steps;
		result["exceptions"] = new JArray(faults.Select(f => f.Json()));
	}

	/// <summary>Runs steps in order. Failed checks go on; failed actions and errors stop.</summary>
	static IEnumerator Steps(JArray list, JArray done, long deadline) {
		for (int n = 0; n < list.Count; n++) {
			var step = (JObject)list[n];
			string op = (string)step["op"];
			var r = new JObject { ["n"] = n + 1, ["op"] = op, ["check"] = Ops.IsCheck(op), ["status"] = "ok", ["tick"] = Report.Ticks };
			Report.Step = $"{n + 1} {op}";
			bool stop = false;
			Routine work = null;
			Exception failure = null;
			try {
				var body = Ops.Start(op, step, r);
				if (body != null)
					work = new Routine(body);
			}
			catch (Exception e) {
				failure = e;
			}
			while (work != null && failure == null) {
				try {
					if (!work.Next())
						break;
				}
				catch (Exception e) {
					failure = e;
					break;
				}
				if (Report.Ticks > deadline) {
					failure = new StepError("The scenario used up its \"timeout\" here.");
					break;
				}
				yield return work.Current;
				if (stalled) {
					failure = new StepError($"The game has been paused for 20 seconds ({Worlds.WhyPaused()}).");
					stalled = false;
				}
			}
			if (failure is TargetInvocationException { InnerException: not null } wrapped)
				failure = new StepFail($"The mod threw {wrapped.InnerException.GetType().Name}: {wrapped.InnerException.Message}");
			if (failure != null) {
				bool fail = failure is StepFail;
				r["status"] = fail ? "fail" : "error";
				r["detail"] = failure is StepFail or StepError ? failure.Message : "Problem inside the lab or the game: " + failure;
				stop = !(fail && op is "expect" or "expect_chat" or "expect_always");
			}
			done.Add(r);
			Report.Event("step", (JObject)r.DeepClone());
			if (failure is StepFail) {
				Shots.Ask($"fail-step-{n + 1}", true);
				bool idle = Idle;
				Idle = true; // the picture takes two frames and must not move the game under the next checks
				for (int i = 0; i < 30 && Shots.Busy; i++)
					yield return Wait.Frame;
				Idle = idle;
			}
			if (stop)
				yield break;
		}
		Report.Step = null;
	}

	/// <summary>Live mode: the game stays open, frozen between orders, and answers batches of steps.</summary>
	static IEnumerator Session() {
		var s = (JObject)Request["scenario"];
		string inbox = Path.Combine(Report.Dir, "inbox"), outbox = Path.Combine(Report.Dir, "outbox");
		bool freeze = (bool?)Request["freeze"] ?? true;
		Report.Scenario = "live";
		bool together = Request["player"] != null;
		if (together || Main.dedServ)
			Report.Scenario = (string)s["name"];
		Fresh(s);
		Report.Phase = "world";
		if (together)
			yield return Worlds.Join(s, (int)Request["player"]);
		else if (!Main.dedServ)
			yield return Worlds.Enter(s, 0);
		Main.rand = new UnifiedRandom((int?)s["seed"] ?? 1);
		while (true) {
			Report.Phase = "waiting";
			Idle = freeze;
			string next = Directory.GetFiles(inbox, "*.json").OrderBy(f => f, StringComparer.Ordinal).FirstOrDefault();
			var order = next == null ? null : Report.TryRead(next);
			if (order == null) {
				yield return Wait.Frame;
				continue;
			}
			Idle = false;
			Report.Phase = "steps";
			File.Delete(next);
			if ((bool?)order["quit"] == true)
				yield break;
			if (!together && !Main.dedServ)
				Faults.Clear(); // in a multiplayer scenario everything thrown since the start counts
			foreach (var x in order["saved"] as JObject ?? new JObject())
				Probe.Saved[x.Key] = ((JValue)x.Value).Value;
			if (together) {
				Names.Share(order["aliases"] as JObject ?? new JObject());
				for (int i = 0; !Names.Arrived(i >= 120); i++)
					yield return Wait.Tick;
			}
			Shots.Taken.Clear();
			int chat;
			lock (Report.ChatLines)
				chat = Report.ChatLines.Count;
			long start = Report.Ticks;
			var steps = new JArray();
			yield return Steps((JArray)order["steps"], steps, start + ((int?)order["timeout"] ?? 7200));
			var result = new JObject { ["ticks"] = Report.Ticks - start };
			Judge(result, steps, ((JArray)order["steps"]).Count, false);
			lock (Report.ChatLines)
				result["chat"] = new JArray(Report.ChatLines.Skip(chat));
			result["screenshots"] = new JArray(Shots.Taken);
			// What crosses to the other games of a multiplayer scenario.
			result["saved"] = new JObject(Probe.Saved.Select(x => (x.Key, v: Report.Json(x.Value))).Where(x => x.v is JValue).Select(x => new JProperty(x.Key, x.v)));
			Report.WriteAtomic(Path.Combine(outbox, Path.GetFileName(next)), result.ToString());
		}
	}
}
