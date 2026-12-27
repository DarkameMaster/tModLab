using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;

namespace TModLabCli;

/// <summary>
/// A multiplayer scenario: one dedicated server and one game per player, all on this PC and only reachable from it.
/// The steps are handed out one at a time, in order, to whoever "on" says.
/// </summary>
sealed class Together : IDisposable
{
	readonly Lab[] labs; // 0 is the server, then the players
	readonly Game[] games;
	readonly string[] dirs;
	readonly JsonObject scenario;
	readonly string run;
	readonly int players;
	readonly JsonObject aliases = new(), saved = new();
	readonly JsonNode[] exceptions;
	int[] previous;
	/// <summary>Everybody is in the world.</summary>
	bool inside;
	int orders, spent;

	static readonly TimeSpan starting = TimeSpan.FromSeconds(300), hanging = TimeSpan.FromSeconds(60);

	public sealed class Stopped(string kind, string who, string detail) : Exception($"{who}: {detail}")
	{
		public readonly string Kind = kind;
	}

	static string Name(int who) => who == 0 ? "server" : "player" + who;

	/// <param name="first">The lab of the command, already open: it is player 1's.</param>
	public Together(Lab first, string lab, JsonObject scenario, string run) {
		(this.scenario, this.run, players) = (scenario, run, Spec.Players(scenario));
		labs = new Lab[players + 1];
		games = new Game[players + 1];
		exceptions = new JsonNode[players + 1];
		dirs = Enumerable.Range(0, players + 1).Select(i => Path.Combine(run, Name(i))).ToArray();
		labs[1] = first;
		try {
			for (int i = 0; i <= players; i++)
				labs[i] ??= new Lab($"{lab}-{Name(i)}");
		}
		catch {
			Dispose();
			throw;
		}
	}

	public void Dispose() {
		// The players first: they leave by themselves when asked.
		for (int i = 1; i <= players; i++)
			if (games[i] != null)
				Quietly(() => Send(i, new JsonObject { ["quit"] = true }));
		for (int i = players; i >= 0; i--)
			Quietly(() => games[i]?.Dispose());
		for (int i = 0; i <= players; i++)
			if (i != 1)
				Quietly(() => labs[i]?.Dispose());
	}

	/// <summary>Whatever goes wrong while closing one game, the others are closed too.</summary>
	static void Quietly(Action close) {
		try {
			close();
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception) {
			Console.Error.WriteLine("tmodlab: while closing: " + e.Message);
		}
	}

	string Send(int who, JsonObject order) {
		string id = $"{++orders:D8}.json";
		if ((bool?)order["quit"] == true)
			File.WriteAllText(Path.Combine(dirs[who], "done.json"), "{}"); // tells Game.Dispose to give it a moment
		Files.Write(Path.Combine(dirs[who], "inbox", id), order);
		return Path.Combine(dirs[who], "outbox", id);
	}

	/// <summary>Waits for the condition while watching every game: if one dies, whoever it is, there is no point in waiting.</summary>
	void Until(Func<bool> done, double seconds, string what) {
		var clock = System.Diagnostics.Stopwatch.StartNew();
		while (!done()) {
			for (int i = 0; i <= players; i++)
				// The server only advances with somebody inside, so it cannot be judged by its heartbeat until then.
				if (games[i]?.Look(done, i == 0 ? TimeSpan.MaxValue : starting, i == 0 && !inside ? TimeSpan.MaxValue : hanging) is { over: true, kind: not null } bad)
					throw new Stopped(bad.kind, Name(i), bad.detail);
			if (clock.Elapsed.TotalSeconds > seconds)
				throw new Stopped("limit", what, $"no answer in {seconds:0} s.");
			Thread.Sleep(15);
		}
	}

	static int FreePort() {
		var l = new TcpListener(IPAddress.Loopback, 0);
		l.Start();
		int port = ((IPEndPoint)l.LocalEndpoint).Port;
		l.Stop();
		return port;
	}

	public void Open(List<ModFile> mods, List<string> tested, string configs, int width, int height, bool sound, bool show) {
		for (int i = 0; i <= players; i++) {
			Directory.CreateDirectory(Path.Combine(dirs[i], "inbox"));
			Directory.CreateDirectory(Path.Combine(dirs[i], "outbox"));
			var request = new JsonObject { ["mode"] = "session", ["parent_pid"] = Environment.ProcessId, ["freeze"] = false, ["mods"] = new JsonArray(tested.Select(t => (JsonNode)t).ToArray()), ["scenario"] = scenario.DeepClone() };
			if (i > 0)
				request["player"] = i;
			Files.Write(Path.Combine(dirs[i], "request.json"), request);
		}
		for (int i = 1; i <= players; i++)
			games[i] = labs[i].Start(dirs[i], mods, configs, width, height, sound, show);
		JsonNode world = null;
		Until(() => (world = Files.Read(Path.Combine(dirs[1], "world.json"))) != null, 700, "the world");
		int port = FreePort();
		games[0] = labs[0].Serve(dirs[0], mods, configs, (string)world["path"], port);
		string console = Path.Combine(dirs[0], "stdout.log");
		Until(() => Files.Text(console)?.Contains("Server started") == true, 300, "the server");
		for (int i = 1; i <= players; i++)
			Files.Write(Path.Combine(dirs[i], "server.json"), new JsonObject { ["port"] = port });
		Until(() => Enumerable.Range(0, players + 1).All(i => (string)games[i].Beat()?["phase"] == "waiting"), 400, "the players joining");
		inside = true;
	}

	/// <summary>Runs the steps and returns the same result that a game writes for a scenario of one player.</summary>
	public JsonObject Run() {
		var clock = System.Diagnostics.Stopwatch.StartNew();
		var steps = scenario["steps"].AsArray();
		var done = new JsonArray();
		var shots = new JsonArray();
		var chat = new JsonArray();
		Stopped dead = null;
		bool stop = false;
		int n = 0;

		void Ask(int[] who, JsonObject step, int number) {
			// What one game did needs a moment to reach the others.
			if (previous != null && !who.SequenceEqual(previous))
				Thread.Sleep(100);
			previous = who;
			string op = (string)step["op"];
			var asked = step.DeepClone().AsObject();
			asked.Remove("on");
			int most = (int?)scenario["timeout"] ?? 7200, left = number == 0 ? 600 : Math.Max(1, most - spent), longest = 0;
			var answers = who.ToDictionary(i => i, i => Send(i, new JsonObject { ["steps"] = new JsonArray(asked.DeepClone()), ["timeout"] = left, ["aliases"] = aliases.DeepClone(), ["saved"] = saved.DeepClone() }));
			Until(() => answers.Values.All(File.Exists), 60 + left / 60.0 * 1.5, string.Join(" and ", who.Select(Name)));
			foreach (var (i, file) in answers) {
				JsonNode r = null;
				Until(() => (r = Files.Read(file)) != null, 10, Name(i));
				exceptions[i] = r["exceptions"];
				longest = Math.Max(longest, (int)r["ticks"]);
				foreach (var x in r["screenshots"].AsArray())
					shots.Add($"{Name(i)}/{x}");
				foreach (var x in r["chat"].AsArray())
					chat.Add($"{Name(i)}: {x}");
				foreach (var (k, v) in r["saved"].AsObject())
					if (op is "save" or "mod_call" or "call" && k == (string)step["as"])
						saved[k] = v?.DeepClone();
				if (number == 0)
					continue;
				foreach (var x in r["steps"].AsArray()) {
					var s = x.DeepClone().AsObject();
					s["n"] = number;
					s["on"] = i == 0 ? "server" : i;
					if (s["index"] != null && step["as"] != null)
						aliases[(string)step["as"]] = new JsonObject { ["index"] = (int)s["index"], ["type"] = (int)s["npc_id"], ["step"] = number };
					s.Remove("index");
					s.Remove("npc_id");
					done.Add(s);
					if ((string)s["status"] == "error" || (string)s["status"] == "fail" && op is not ("expect" or "expect_chat" or "expect_always"))
						stop = true;
				}
			}
			spent += longest;
		}

		try {
			for (; n < steps.Count && !stop; n++)
				Ask(Spec.On(steps[n].AsObject(), players), steps[n].AsObject(), n + 1);
			// What the last steps caused in the other games needs a moment to happen.
			Ask(Enumerable.Range(0, players + 1).ToArray(), new JsonObject { ["op"] = "wait", ["ticks"] = 20 }, 0);
		}
		catch (Stopped e) {
			dead = e;
		}
		var thrown = new JsonArray();
		for (int i = 0; i <= players; i++)
			foreach (var x in exceptions[i]?.AsArray() ?? new JsonArray()) {
				var e = x.DeepClone().AsObject();
				e["on"] = i == 0 ? "server" : i;
				thrown.Add(e);
			}
		var result = new JsonObject { ["name"] = scenario["name"].DeepClone(), ["players"] = players };
		(result["verdict"], result["reason"]) = Judge(done, steps.Count, thrown, dead, n < steps.Count ? $"step {n + 1} ({steps[n]["op"]})" : "the end");
		result["checks"] = Good(done).Count();
		result["steps"] = done;
		result["exceptions"] = thrown;
		result["chat"] = new JsonArray(chat.TakeLast(60).Select(x => x.DeepClone()).ToArray());
		result["screenshots"] = shots;
		result["seconds"] = Math.Round(clock.Elapsed.TotalSeconds, 1);
		if (dead != null)
			result["ended_by"] = dead.Kind;
		return result;
	}

	static IEnumerable<JsonNode> Good(JsonArray done) => done.Where(x => (bool?)x["check"] == true && (string)x["status"] == "ok");

	/// <summary>The same rules as for one player: PASS needs a check that looked and was satisfied.</summary>
	(string, string) Judge(JsonArray done, int total, JsonArray thrown, Stopped dead, string where) {
		string Say(JsonNode s) => $"step {s["n"]} ({s["op"]}) on {(s["on"].ToString() is "server" ? "the server" : "player " + s["on"])}: {s["detail"]}";
		string First(JsonNode[] a) => Say(a[0]) + (a.Length > 1 ? $" (and {a.Length - 1} more)" : "");
		var failed = done.Where(s => (string)s["status"] == "fail").ToArray();
		var errors = done.Where(s => (string)s["status"] == "error").ToArray();
		var unhandled = thrown.Where(e => (bool?)e["handled_by_mod"] != true).ToArray();
		if (dead?.Kind is "crash" or "load")
			return ("FAIL", $"{(dead.Kind == "load" ? "The mod does not load" : "A game crashed")} at {where}. {dead.Message}");
		if (failed.Length > 0)
			return ("FAIL", First(failed));
		if (unhandled.Length > 0 && (bool?)scenario["allow_exceptions"] != true)
			return ("FAIL", $"{unhandled.Sum(e => (int)e["count"])} unhandled exception(s) in the mod, on {(unhandled[0]["on"].ToString() is "server" ? "the server" : "player " + unhandled[0]["on"])}: {unhandled[0]["type"]} at {unhandled[0]["where"]}: {unhandled[0]["message"]}");
		if (dead != null)
			return (dead.Kind == "hang" ? "FAIL" : "INCONCLUSIVE", $"Stopped at {where}. {dead.Message}");
		if (errors.Length > 0)
			return ("INCONCLUSIVE", First(errors));
		if (done.Select(s => (int)s["n"]).Distinct().Count() < total)
			return ("INCONCLUSIVE", "Not every step ran.");
		var good = Good(done).ToArray();
		return good.Length == 0 ? ("INCONCLUSIVE", "No step checks anything. Add expect, wait_until, expect_always or expect_chat.") : ("PASS", good.Length == 1 ? (string)good[0]["detail"] : $"{good.Length} checks satisfied.");
	}
}
