using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace TModLabCli;

static class Program
{
	const string Help = """
		tmodlab: automated tests for tModLoader mods in the real game, isolated from your own saves.

		  tmodlab doctor                                 is this PC ready?
		  tmodlab build   --mod <folder>                 compile only
		  tmodlab smoke   --mod <folder>                 try all the content of a mod, no scenario needed
		  tmodlab run     <files or folders> --mod <folder>   run scenarios
		  tmodlab inspect --mod <folder>                 list its items, NPCs, commands, recipes... with their names
		  tmodlab up      --mod <folder>                 live mode: open the game and leave it waiting, frozen
		  tmodlab do      '<step or list of steps>'      ... run steps in it (or: do --file steps.json, do - for stdin)
		  tmodlab down                                   ... close it
		  tmodlab validate <files or folders>            check scenarios without opening the game
		  tmodlab ops [name]                             reference of operations and probes
		  tmodlab schema                                 JSON schema of the scenarios
		  tmodlab new <file.json>                        write a commented scenario to start from

		Options
		  --mod <path>       source folder, .csproj or .tmod under test (repeatable)
		  --with <path|name> another mod to load: a path, or the name of one you have from the Workshop (repeatable).
		                     The modReferences of build.txt are looked for by themselves.
		  --name <name>      internal name of the mod if it is not the .csproj or folder name
		  --only <text>      run: only scenarios whose name contains it. smoke: only that content
		  --kinds <a,b>      smoke: items,npcs,projectiles,tiles,walls,buffs
		  --fast             run faster than real time
		  --configs <folder> ModConfig .json files to use
		  --out <folder>     where to leave the report (default: the lab folder)
		  --json             print the whole report as JSON
		  --lab <name>       another lab, to run several at once (default: main)
		  --timeout <s>      most seconds for the whole run
		  --size <WxH>       window size (default 1280x720)
		  --sound            do not mute the game
		  --show             show the game window (Windows: without it the game runs on a hidden desktop)
		  --world <json>     up: world options, as in a scenario
		  --player <json>    up: player options, as in a scenario
		  --running          up: let time run between orders instead of freezing it
		  --check-expected   run: succeed if every verdict is its "expect_verdict" (PASS if it has none)

		Exit codes: 0 PASS, 1 FAIL, 2 INCONCLUSIVE, 3 the mod does not compile, 4 the lab could not work, 64 wrong use.
		""";

	static readonly string[] flags = { "fast", "json", "sound", "show", "running", "check-expected", "help" };
	static readonly string[] valued = { "mod", "with", "name", "only", "kinds", "configs", "out", "lab", "timeout", "size", "world", "player", "file" };
	static readonly Dictionary<string, List<string>> opt = new();
	static readonly List<string> free = new();
	static readonly JsonSerializerOptions pretty = Files.Pretty;

	static bool Has(string o) => opt.ContainsKey(o);
	static string Get(string o) => opt.TryGetValue(o, out var l) ? l[^1] : null;
	static IEnumerable<string> All(string o) => opt.TryGetValue(o, out var l) ? l : Enumerable.Empty<string>();
	static void Say(string s) {
		if (!Has("json"))
			Console.WriteLine(s);
	}

	static int Main(string[] args) {
		Console.OutputEncoding = new UTF8Encoding(false);
		try {
			if (args.Length == 0 || args[0] is "help" or "--help" or "-h") {
				Console.WriteLine(Help);
				return 0;
			}
			for (int i = 1; i < args.Length; i++) {
				if (!args[i].StartsWith("--")) {
					free.Add(args[i]);
					continue;
				}
				string name = args[i][2..], value = "";
				if (valued.Contains(name))
					value = ++i < args.Length ? args[i] : throw new LabException($"--{name} needs a value.", Exit.Usage);
				else if (!flags.Contains(name))
					throw new LabException($"There is no option --{name}.{Spec.Closest(name, flags.Concat(valued))}", Exit.Usage);
				(opt.TryGetValue(name, out var l) ? l : opt[name] = new()).Add(value);
			}
			if (Has("help")) {
				Console.WriteLine(Help);
				return 0;
			}
			return args[0] switch {
				"doctor" => Doctor(), "build" => Build(), "smoke" => Smoke(), "run" => Run(), "inspect" => Inspect(), "up" => Up(), "do" => Do(), "down" => Down(),
				"validate" => Validate(), "ops" => Ops(), "schema" => Print(Spec.Schema().ToJsonString(pretty)), "new" => New(), "version" => Print("tmodlab 0.2.0"),
				_ => throw new LabException($"There is no command \"{args[0]}\".{Spec.Closest(args[0], new[] { "doctor", "build", "smoke", "run", "inspect", "up", "do", "down", "validate", "ops", "schema", "new" })} See tmodlab help.", Exit.Usage)
			};
		}
		catch (LabException e) {
			string kind = e.Code switch { Exit.Build => "BUILD_ERROR", Exit.Usage => "USAGE_ERROR", Exit.Fail => "FAIL", _ => "LAB_ERROR" };
			if (Has("json"))
				Console.WriteLine(new JsonObject { ["verdict"] = kind, ["exit_code"] = e.Code, ["reason"] = e.Message }.ToJsonString(pretty));
			else
				Console.Error.WriteLine($"{kind}: {e.Message}");
			return e.Code;
		}
		catch (Exception e) {
			// Never let a problem of the tool look like a verdict about the mod.
			if (Has("json"))
				Console.WriteLine(new JsonObject { ["verdict"] = "LAB_ERROR", ["exit_code"] = Exit.Lab, ["reason"] = e.ToString() }.ToJsonString(pretty));
			else
				Console.Error.WriteLine($"LAB_ERROR: {e}");
			return Exit.Lab;
		}
	}

	static int Print(string s) {
		Console.WriteLine(s);
		return 0;
	}

	// ---- commands without the game

	static int Doctor() {
		bool ok = true;
		void Line(string what, Func<string> check) {
			try {
				Console.WriteLine($"ok       {what}: {check()}");
			}
			catch (Exception e) {
				ok = false;
				Console.WriteLine($"MISSING  {what}: {e.Message}");
			}
		}
		Line("tModLoader", () => $"{Install.Tml} ({Install.TmlVersion})");
		Line("dotnet", () => Install.Dotnet);
		Line("Steam", () => Install.SteamRunning ? "running" : throw new Exception("it is not running; open it"));
		Line("lab mod", () => Install.Repo);
		Line("lab folder", () => {
			Directory.CreateDirectory(Install.Home);
			string f = Path.Combine(Install.Home, "write-test");
			File.WriteAllText(f, "");
			File.Delete(f);
			return Install.Home;
		});
		if (!OperatingSystem.IsWindows())
			Console.WriteLine("note     only Windows has been tested so far");
		return ok ? 0 : Exit.Lab;
	}

	static int Validate() {
		var list = Spec.LoadScenarios(free.Count > 0 ? free : throw new LabException("Which scenarios?", Exit.Usage));
		Say($"{list.Count} scenario(s) are well formed.");
		foreach (var s in list.Where(s => !s["steps"].AsArray().Any(x => (string)x["op"] is "expect" or "wait_until" or "expect_always" or "expect_chat" or "smoke")))
			Say($"warning: \"{s["name"]}\" checks nothing, so it can never pass.");
		if (Has("json"))
			Console.WriteLine(new JsonObject { ["verdict"] = "VALID", ["scenarios"] = list.Count }.ToJsonString(pretty));
		return 0;
	}

	static int Ops() {
		if (Has("json"))
			return Print((free.Count > 0 ? Spec.Op(free[0]) ?? throw new LabException($"There is no operation \"{free[0]}\".", Exit.Usage) : Spec.Data).ToJsonString(pretty));
		Console.Write(Spec.Reference(free.FirstOrDefault()));
		return 0;
	}

	static int New() {
		string file = free.FirstOrDefault() ?? throw new LabException("Which file?", Exit.Usage);
		if (File.Exists(file))
			throw new LabException($"{file} already exists.", Exit.Usage);
		File.WriteAllText(file, """
			{
			  // Comments are allowed. All positions are in tiles, all times in ticks (60 = 1 second).
			  "name": "my-weapon-hurts-slimes",
			  "description": "The weapon can be used and takes life from a slime.",
			  "player": { "life": 400, "mana": 200, "items": ["CopperShortsword"] },
			  "steps": [
			    { "op": "spawn_npc", "npc": "BlueSlime", "at": { "dx": 3 }, "as": "slime", "still": true, "life": 500 },
			    { "op": "save", "probe": "npc[slime].life", "as": "before" },
			    { "op": "use_item", "item": "CopperShortsword", "times": 3, "aim": { "npc": "slime" } },
			    { "op": "expect", "probe": "npc[slime].life", "is": "<", "value": { "saved": "before" }, "message": "the weapon did no damage" },
			    { "op": "screenshot", "name": "end" }
			  ]
			}

			""");
		Say($"Written {file}. Run it with: tmodlab run {file} --mod <folder of your mod>");
		return 0;
	}

	// ---- preparing the mods

	static readonly Dictionary<string, string> origin = new(); // copy of the source -> original folder

	static (List<ModFile> all, List<string> tested) Mods(Lab lab, bool needed = true) {
		var paths = All("mod").ToList();
		if (paths.Count == 0 && needed)
			throw new LabException("Say which mod to test with --mod <folder>.", Exit.Usage);
		var extra = new List<ModFile>();
		var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "ModLoader" };
		void Reference(string what) {
			if (known.Contains(what))
				return;
			bool path = what.Contains('/') || what.Contains('\\') || File.Exists(what) || Directory.Exists(what);
			string found = path ? what : Lab.FromWorkshop(what) ?? throw new LabException($"I need the mod \"{what}\" and it is not among your Workshop subscriptions. Subscribe to it, or give its path with --with.");
			if (path)
				foreach (string r in Lab.References(found))
					Reference(r);
			var m = lab.Prepare(found, null, extra, Say);
			if (known.Add(m.Name))
				extra.Add(m);
		}
		foreach (string w in All("with"))
			Reference(w);
		var tested = new List<ModFile>();
		foreach (string p in paths) {
			foreach (string r in Lab.References(Path.GetFullPath(p)))
				Reference(r);
			var m = lab.Prepare(p, paths.Count == 1 ? Get("name") : null, extra.Concat(tested).ToList(), Say);
			if (!known.Add(m.Name))
				throw new LabException($"The mod {m.Name} is there twice.", Exit.Usage);
			tested.Add(m);
			string source = Path.GetFullPath(p);
			origin[Path.Combine(lab.Root, "src", m.Name)] = File.Exists(source) ? Path.GetDirectoryName(source) : source;
		}
		return (extra.Concat(tested).ToList(), tested.Select(m => m.Name).ToList());
	}

	static List<ModFile> WithLabMod(Lab lab, List<ModFile> mods) {
		try {
			return mods.Prepend(lab.Prepare(Path.Combine(Install.Repo, "mod", "TModLab"), null, Array.Empty<ModFile>(), Say)).ToList();
		}
		catch (LabException e) when (e.Code == Exit.Build) {
			throw new LabException($"The lab's own mod does not compile with this tModLoader ({Install.TmlVersion}). This is not about your mod.\n{e.Message}");
		}
	}

	static int Build() {
		using var lab = Open();
		var (_, tested) = Mods(lab);
		foreach (string m in tested)
			Say($"{m} compiles: {Path.Combine(lab.Built, m + ".tmod")}");
		if (Has("json"))
			Console.WriteLine(new JsonObject { ["verdict"] = "BUILT", ["exit_code"] = 0, ["mods"] = new JsonArray(tested.Select(m => (JsonNode)Path.Combine(lab.Built, m + ".tmod")).ToArray()) }.ToJsonString(pretty));
		return 0;
	}

	// ---- running

	static Lab Open() {
		var lab = new Lab(Get("lab") ?? "main");
		if (Live(lab.Root) != null) {
			lab.Dispose();
			throw new LabException("This lab has a game open in live mode. Close it with tmodlab down, or use --lab with another name.");
		}
		return lab;
	}

	static string NewRun(Lab lab) {
		string root = Path.Combine(lab.Root, "runs");
		Directory.CreateDirectory(root);
		foreach (string old in Directory.GetDirectories(root).OrderDescending(StringComparer.Ordinal).Skip(19))
			Directory.Delete(old, true);
		string dir = Path.Combine(root, DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
		Directory.CreateDirectory(dir);
		return dir;
	}

	static (int, int) Size() {
		var m = Regex.Match(Get("size") ?? "1280x720", @"^(\d{3,4})x(\d{3,4})$");
		return m.Success ? (int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value)) : throw new LabException("--size is like 1280x720.", Exit.Usage);
	}

	static int Smoke() {
		var step = new JsonObject { ["op"] = "smoke" };
		if (Has("only"))
			step["only"] = Get("only");
		if (Has("kinds"))
			step["kinds"] = new JsonArray(Get("kinds").Split(',').Select(k => (JsonNode)k.Trim()).ToArray());
		return Execute(new List<JsonObject> { new() { ["name"] = "smoke", ["timeout"] = 10_000_000, ["player"] = new JsonObject { ["life"] = 500, ["mana"] = 200 }, ["steps"] = new JsonArray(step) } });
	}

	static int Run() {
		var list = Spec.LoadScenarios(free.Count > 0 ? free : throw new LabException("Which scenarios? Give files or folders.", Exit.Usage));
		if (Has("only"))
			list = list.Where(s => s["name"].ToString().Contains(Get("only"), StringComparison.OrdinalIgnoreCase)).ToList();
		return list.Count > 0 ? Execute(list) : throw new LabException("No scenario has that name.", Exit.Usage);
	}

	static int Execute(List<JsonObject> scenarios) {
		var clock = Stopwatch.StartNew();
		if (Has("fast"))
			foreach (var s in scenarios)
				s["speed"] = "max";
		using var lab = Open();
		var (mods, tested) = Mods(lab);
		var all = WithLabMod(lab, mods);
		var results = new List<JsonObject>();
		string run = NewRun(lab), version = null;
		JsonNode loaded = null;
		var logErrors = new JsonArray();
		void Errors(string log) {
			foreach (var e in LogErrors(log))
				if (logErrors.Count < 20)
					logErrors.Add(e);
		}
		// One game runs all the scenarios of one player; each multiplayer one opens its own games afterwards.
		int alone = scenarios.Count(s => Spec.Players(s) == 1);
		scenarios = scenarios.OrderBy(s => Spec.Players(s) > 1).ToList();
		for (int part = 1; results.Count < alone; part++) {
			var left = scenarios.Take(alone).Skip(results.Count).ToList();
			string dir = part == 1 ? run : Path.Combine(run, $"part{part}");
			Say(part == 1 ? $"Starting the game with {string.Join(", ", mods.Select(m => m.Name))}..." : "Starting the game again for the rest...");
			int before = results.Count;
			var (kind, detail) = Once(lab, dir, all, tested, left, results, part, ref version, ref loaded);
			Errors(Path.Combine(dir, "client.log"));
			if (kind == null)
				continue;
			if (kind == "start" || kind == "lab")
				throw new LabException($"{detail}\nReport folder: {run}");
			if (kind == "load") {
				bool ours = !tested.Any(t => detail.Contains(t)) && detail.Contains("TModLab");
				if (ours)
					throw new LabException($"The lab's own mod did not load in this tModLoader:\n{detail}");
				for (int i = results.Count; i < alone; i++) {
					results.Add(Broken(scenarios[i], "FAIL", "The mod does not load: " + detail));
					Show(results[^1]);
				}
				break;
			}
			// The game died in one scenario: that one gets the blame and the rest run in a new game.
			string phase = (string)Files.Read(Path.Combine(dir, "heartbeat.json"))?["phase"], step = File.Exists(Path.Combine(dir, "step.txt")) ? File.ReadAllText(Path.Combine(dir, "step.txt")) : null;
			if (kind != "limit" && step?.StartsWith("smoke ") == true && part <= 10) {
				// One piece of content took the game down. Note it and go on with the next one.
				string[] piece = step.Split(' ', 3);
				var op = scenarios[results.Count]["steps"].AsArray().First(x => (string)x["op"] == "smoke").AsObject();
				if (op["known"] == null)
					op["known"] = new JsonArray();
				foreach (var e in Events(dir).Where(e => (string)e["type"] == "smoke_problem"))
					op["known"].AsArray().Add(new JsonObject { ["content"] = (string)e["content"], ["kind"] = (string)e["kind"], ["exceptions"] = (int)e["exceptions"], ["problem"] = (string)e["problem"] });
				op["known"].AsArray().Add(new JsonObject { ["content"] = piece[2], ["kind"] = piece[1], ["problem"] = kind == "crash" ? "crashes the game: " + detail.Split('\n')[0] : "freezes the game" });
				op["resume_after"] = piece[1] + " " + piece[2];
				Say($"{piece[2]} {(kind == "crash" ? "crashed" : "froze")} the game.");
				continue;
			}
			bool guilty = kind == "crash" || kind == "hang" && phase == "steps";
			var bad = Broken(scenarios[results.Count], guilty ? "FAIL" : "INCONCLUSIVE", (kind == "crash" ? $"The game crashed at step {step}. " : "") + detail);
			bad["ended_by"] = kind;
			results.Add(bad);
			Show(bad);
		}
		foreach (var s in scenarios.Skip(alone)) {
			int number = results.Count - alone + 1;
			string sub = $"multiplayer{number}", dir = Path.Combine(run, sub);
			Say($"Starting a server and {Spec.Players(s)} games for \"{s["name"]}\"...");
			JsonObject r;
			using (var together = new Together(lab, Get("lab") ?? "main", s, dir)) {
				try {
					var (w, h) = Size();
					together.Open(all, tested, Get("configs"), w, h, Has("sound"), Has("show"));
					r = together.Run();
				}
				catch (Together.Stopped e) {
					if (e.Kind is "start" or "lab")
						throw new LabException($"{e.Message}\nReport folder: {dir}");
					r = Broken(s, e.Kind is "load" or "crash" ? "FAIL" : "INCONCLUSIVE", "The players did not get to be together in the world. " + e.Message);
					r["ended_by"] = e.Kind;
				}
			}
			foreach (string who in Directory.GetDirectories(dir)) {
				Errors(Path.Combine(who, "client.log"));
				Errors(Path.Combine(who, "server.log"));
				if (Events(who).FirstOrDefault(e => (string)e["type"] == "ready") is JsonNode ready)
					(version, loaded) = (version ?? (string)ready["tmodloader"], loaded ?? ready["loaded"].DeepClone());
			}
			r["screenshots"] = new JsonArray(r["screenshots"].AsArray().Select(x => (JsonNode)$"{sub}/{x}").ToArray());
			r["folder"] = sub;
			results.Add(r);
			Show(r);
		}
		return Publish(run, scenarios, results, tested, version, loaded, logErrors, clock);
	}

	static JsonObject Broken(JsonObject s, string verdict, string why) => new() { ["name"] = s["name"].DeepClone(), ["verdict"] = verdict, ["reason"] = why, ["steps"] = new JsonArray(), ["exceptions"] = new JsonArray(), ["screenshots"] = new JsonArray(), ["chat"] = new JsonArray() };

	static (string, string) Once(Lab lab, string dir, List<ModFile> all, List<string> tested, List<JsonObject> left, List<JsonObject> results, int part, ref string version, ref JsonNode loaded) {
		Directory.CreateDirectory(dir);
		Files.Write(Path.Combine(dir, "request.json"), new JsonObject { ["mode"] = "scenarios", ["parent_pid"] = Environment.ProcessId, ["mods"] = Names(tested), ["scenarios"] = new JsonArray(left.Select(s => s.DeepClone()).ToArray()) });
		var (w, h) = Size();
		using var game = lab.Start(dir, all, Get("configs"), w, h, Has("sound"), Has("show"));
		int seen = 0;
		bool Collect() {
			while (seen < left.Count && Files.Read(Path.Combine(dir, $"result-{seen}.json")) is JsonObject r) {
				seen++;
				if (part > 1)
					r["screenshots"] = new JsonArray(r["screenshots"].AsArray().Select(x => (JsonNode)$"part{part}/{x}").ToArray());
				results.Add(r);
				Show(r);
			}
			return File.Exists(Path.Combine(dir, "done.json")) && (seen == left.Count || Files.Read(Path.Combine(dir, "done.json"))?["ok"]?.GetValue<bool>() == false);
		}
		double limit = Has("timeout") ? double.TryParse(Get("timeout"), out double t) && t > 0 ? t : throw new LabException("--timeout is a number of seconds.", Exit.Usage)
			: 240 + left.Sum(s => 90 + ((string)s["world"]?["type"] == "generated" ? 300 : 0) + Math.Min(7200, ((int?)s["timeout"] ?? 7200) / 60.0 * 1.5));
		var stop = game.Until(Collect, TimeSpan.FromSeconds(limit), TimeSpan.FromSeconds(300), TimeSpan.FromSeconds(45));
		foreach (var e in Events(dir).Where(e => (string)e["type"] == "ready")) {
			version = (string)e["tmodloader"];
			loaded = e["loaded"].DeepClone();
			if (e["missing"].AsArray().Count > 0)
				return ("load", $"tModLoader did not load {e["missing"].ToJsonString()}.");
			var ops = e["ops"].AsArray().Select(x => (string)x).ToHashSet();
			if (!ops.SetEquals(Spec.OpNames))
				return ("lab", "The lab's mod and spec/ops.json do not have the same operations: " + string.Join(", ", ops.Except(Spec.OpNames).Concat(Spec.OpNames.Except(ops))));
		}
		if (stop.kind == null && seen < left.Count)
			return ("lab", "The lab failed inside the game: " + Files.Read(Path.Combine(dir, "done.json"))?["error"]);
		return stop;
	}

	static JsonArray Names(IEnumerable<string> l) => new(l.Select(x => (JsonNode)x).ToArray());

	static IEnumerable<JsonNode> Events(string dir) {
		string f = Path.Combine(dir, "events.jsonl");
		return File.Exists(f) ? File.ReadLines(f).Where(l => l.EndsWith('}')).Select(l => JsonNode.Parse(l)) : Enumerable.Empty<JsonNode>();
	}

	static IEnumerable<JsonNode> LogErrors(string log) => !File.Exists(log) ? Enumerable.Empty<JsonNode>()
		: File.ReadLines(log).Select(l => Regex.Match(l, @"^\[[\d:.]+\] \[[^\]]*/(ERROR|FATAL)\] (.*)$")).Where(m => m.Success).Select(m => (JsonNode)m.Groups[2].Value.Trim()).Take(20).ToArray();

	static void Show(JsonObject r) {
		if (Has("json"))
			return;
		string v = (string)r["verdict"];
		Console.WriteLine($"{v,-12} {r["name"]}{(r["seconds"] != null ? $" ({r["seconds"]} s)" : "")}: {Original((string)r["reason"])}");
		// What was asked for with log, and every failure when there are several.
		var failed = r["steps"].AsArray().Where(s => (string)s["status"] is "fail" or "error").ToArray();
		foreach (var s in r["steps"].AsArray())
			if ((string)s["op"] == "log" && (string)s["status"] == "ok")
				Console.WriteLine($"  log    step {s["n"]}{On(s)}: {s["detail"]}");
			else if (failed.Length > 1 && failed.Take(15).Contains(s))
				Console.WriteLine($"  {s["status"],-6} step {s["n"]} ({s["op"]}){On(s)}: {Original((string)s["detail"])}");
	}

	static string On(JsonNode step) => step["on"] == null ? "" : step["on"].ToString() == "server" ? " on the server" : $" on player {step["on"]}";

	/// <summary>Paths of the copy that was compiled become the paths of the person's own files.</summary>
	static string Original(string s) {
		foreach (var (copy, source) in origin)
			s = s?.Replace(copy, source);
		return s;
	}

	static JsonNode Original(JsonNode n) => n switch {
		JsonObject o => new JsonObject(o.Select(p => KeyValuePair.Create(p.Key, Original(p.Value)))),
		JsonArray a => new JsonArray(a.Select(Original).ToArray()),
		JsonValue v when v.GetValueKind() == JsonValueKind.String => Original(v.ToString()),
		null => null,
		_ => n.DeepClone()
	};

	static int Publish(string run, List<JsonObject> asked, List<JsonObject> results, List<string> tested, string version, JsonNode loaded, JsonArray logErrors, Stopwatch clock) {
		string worst = results.Any(r => (string)r["verdict"] == "FAIL") ? "FAIL" : results.Any(r => (string)r["verdict"] != "PASS") ? "INCONCLUSIVE" : "PASS";
		int code = worst switch { "PASS" => Exit.Pass, "FAIL" => Exit.Fail, _ => Exit.Inconclusive };
		var report = new JsonObject { ["verdict"] = worst, ["exit_code"] = code, ["mods"] = Names(tested), ["tmodloader"] = version, ["loaded"] = loaded, ["seconds"] = Math.Round(clock.Elapsed.TotalSeconds, 1) };
		if (Has("check-expected")) {
			var wrong = new JsonArray();
			for (int i = 0; i < results.Count; i++) {
				string want = (string)asked[i]["expect_verdict"] ?? "PASS", got = (string)results[i]["verdict"];
				if (want != got)
					wrong.Add($"{results[i]["name"]}: {got}, expected {want}");
			}
			report["unexpected"] = wrong;
			report["exit_code"] = code = wrong.Count == 0 ? Exit.Pass : Exit.Fail;
		}
		report["scenarios"] = new JsonArray(results.Select(r => Original(r)).ToArray());
		report["log_errors"] = logErrors;
		string outDir = run;
		if (Has("out")) {
			outDir = Path.GetFullPath(Get("out"));
			Directory.CreateDirectory(outDir);
			foreach (string f in Directory.GetFiles(run, "*", SearchOption.AllDirectories).Where(f => f.EndsWith(".png") || Path.GetFileName(f) is "client.log" or "server.log")) {
				string to = Path.Combine(outDir, Path.GetRelativePath(run, f));
				Directory.CreateDirectory(Path.GetDirectoryName(to));
				File.Copy(f, to, true);
			}
		}
		report["folder"] = outDir;
		string file = Path.Combine(outDir, "report.json");
		Files.Write(file, report);
		if (Has("json"))
			Console.WriteLine(report.ToJsonString(pretty));
		else {
			int n(string v) => results.Count(r => (string)r["verdict"] == v);
			Console.WriteLine($"{worst}: {n("PASS")} passed, {n("FAIL")} failed, {n("INCONCLUSIVE")} inconclusive, in {report["seconds"]} s.");
			if (report["unexpected"] is JsonArray u)
				Console.WriteLine(u.Count == 0 ? "Every verdict is the expected one." : "NOT the expected verdicts:\n  " + string.Join("\n  ", u.Select(x => x.ToString())));
			Console.WriteLine($"Details, screenshots and log: {file}");
		}
		return code;
	}

	static int Inspect() {
		using var lab = Open();
		var (mods, tested) = Mods(lab);
		var all = WithLabMod(lab, mods);
		string run = NewRun(lab), file = Path.Combine(run, "catalog.json");
		Say("Starting the game...");
		Files.Write(Path.Combine(run, "request.json"), new JsonObject { ["mode"] = "inspect", ["parent_pid"] = Environment.ProcessId, ["mods"] = Names(tested) });
		var (w, h) = Size();
		using (var game = lab.Start(run, all, Get("configs"), w, h, false, Has("show"))) {
			var (kind, detail) = game.Until(() => File.Exists(file), TimeSpan.FromSeconds(400), TimeSpan.FromSeconds(300), TimeSpan.FromSeconds(60));
			if (kind != null)
				throw new LabException(detail, kind == "load" ? Exit.Fail : Exit.Lab);
		}
		return Print(Files.Read(file).ToJsonString(pretty));
	}

	// ---- live mode

	static string SessionFile(string root) => Path.Combine(root, "session.json");

	/// <summary>The open game of this lab, only if it is really the same process.</summary>
	static (Process game, string run)? Live(string root) {
		var s = Files.Read(SessionFile(root));
		if (s == null)
			return null;
		try {
			var p = Process.GetProcessById((int)s["pid"]);
			if (!p.HasExited && p.StartTime.Ticks == (long)s["started"])
				return (p, (string)s["run"]);
		}
		catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
		return null;
	}

	static int Up() {
		var s = new JsonObject { ["name"] = "live", ["steps"] = new JsonArray(new JsonObject { ["op"] = "wait", ["ticks"] = 1 }) };
		foreach (string part in new[] { "world", "player" })
			if (Has(part))
				s[part] = Spec.Parse(Get(part), "--" + part);
		var wrong = Spec.Check(s).ToArray();
		if (wrong.Length > 0)
			throw new LabException(string.Join("\n", wrong), Exit.Usage);
		using var lab = Open();
		var (mods, tested) = Mods(lab, false);
		var all = WithLabMod(lab, mods);
		string run = NewRun(lab);
		Directory.CreateDirectory(Path.Combine(run, "inbox"));
		Directory.CreateDirectory(Path.Combine(run, "outbox"));
		Files.Write(Path.Combine(run, "request.json"), new JsonObject { ["mode"] = "session", ["mods"] = Names(tested), ["freeze"] = !Has("running"), ["scenario"] = s });
		Say("Starting the game...");
		var (w, h) = Size();
		var game = lab.Start(run, all, Get("configs"), w, h, Has("sound"), Has("show"), true);
		// Noted at once: if this command is interrupted, "down" still finds the game.
		Files.Write(SessionFile(lab.Root), new JsonObject { ["pid"] = game.Pid, ["started"] = Process.GetProcessById(game.Pid).StartTime.Ticks, ["run"] = run });
		var (kind, detail) = game.Until(() => (string)game.Beat()?["phase"] == "waiting", TimeSpan.FromSeconds(700), TimeSpan.FromSeconds(300), TimeSpan.FromSeconds(60));
		if (kind != null) {
			game.Dispose();
			File.Delete(SessionFile(lab.Root));
			throw new LabException(detail, kind == "load" ? Exit.Fail : Exit.Lab);
		}
		game.Release();
		Say($"The game is open and {(Has("running") ? "running" : "frozen")}, in a new flat world. Now: tmodlab do '{{\"op\":\"log\",\"probe\":\"player.life\"}}'. Close it with: tmodlab down");
		if (Has("json"))
			Console.WriteLine(new JsonObject { ["verdict"] = "UP", ["exit_code"] = 0, ["folder"] = run }.ToJsonString(pretty));
		return 0;
	}

	static (Process game, string run, string root) Current() {
		string root = Path.Combine(Install.Home, Get("lab") ?? "main");
		var live = Live(root) ?? throw new LabException("There is no game open in live mode. Open one with tmodlab up --mod <folder>.", Exit.Usage);
		return (live.game, live.run, root);
	}

	static int Do() {
		string text = Has("file") ? File.ReadAllText(Get("file")) : free.Count == 1 ? free[0] == "-" ? Console.In.ReadToEnd() : free[0] : throw new LabException("Give one step or a list of steps in quotes, --file, or - to read them from stdin.", Exit.Usage);
		var steps = Spec.Parse(text, "The order") switch { JsonArray a => a, JsonObject { } o when o["steps"] is JsonArray b => (JsonArray)b.DeepClone(), JsonObject o => new JsonArray(o.DeepClone()), _ => throw new LabException("I expected a step or a list of steps.", Exit.Usage) };
		var wrong = Spec.Steps(steps, "").ToArray();
		if (wrong.Length > 0)
			throw new LabException(string.Join("\n", wrong), Exit.Usage);
		var (game, run, _) = Current();
		string id = DateTime.Now.Ticks.ToString("D20") + ".json", answer = Path.Combine(run, "outbox", id);
		Files.Write(Path.Combine(run, "inbox", id), new JsonObject { ["steps"] = steps.DeepClone() });
		var clock = Stopwatch.StartNew();
		double limit = double.TryParse(Get("timeout"), out double t) ? t : 300;
		while (!File.Exists(answer)) {
			if (game.HasExited) {
				Thread.Sleep(300);
				if (!File.Exists(answer))
					throw new LabException($"The game closed by itself while it ran the steps. Log: {Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(run)), "work", "tModLoader-Logs", "client.log")}", Exit.Fail);
				break;
			}
			if (clock.Elapsed.TotalSeconds > limit)
				throw new LabException($"No answer in {limit} s. The game may be stuck: {Files.Read(Path.Combine(run, "heartbeat.json"))?.ToJsonString()}", Exit.Inconclusive);
			Thread.Sleep(30);
		}
		var r = (JsonObject)Files.Read(answer);
		r["screenshots"] = new JsonArray(r["screenshots"].AsArray().Select(x => (JsonNode)Path.GetFullPath(Path.Combine(run, x.ToString()))).ToArray());
		bool failed = (string)r["verdict"] == "FAIL", errors = r["steps"].AsArray().Any(x => (string)x["status"] == "error");
		if (Has("json"))
			Console.WriteLine(r.ToJsonString(pretty));
		else {
			foreach (var s in r["steps"].AsArray())
				Console.WriteLine($"{((string)s["status"]).ToUpperInvariant(),-6} {s["op"]}: {s["detail"] ?? "done"}");
			foreach (var e in r["exceptions"].AsArray().Where(e => !(bool)e["handled_by_mod"]))
				Console.WriteLine($"EXCEPTION {e["type"]} x{e["count"]} at {e["where"]}: {e["message"]}");
			foreach (var c in r["chat"].AsArray())
				Console.WriteLine($"CHAT   {c}");
			foreach (var s in r["screenshots"].AsArray())
				Console.WriteLine($"IMAGE  {s}");
		}
		return failed ? Exit.Fail : errors ? Exit.Inconclusive : 0;
	}

	static int Down() {
		var (game, run, root) = Current();
		Files.Write(Path.Combine(run, "inbox", "00000000000000000000.json"), new JsonObject { ["quit"] = true });
		if (!game.WaitForExit(15000)) {
			Game.End(game);
		}
		File.Delete(SessionFile(root));
		Say("Closed.");
		return 0;
	}
}
