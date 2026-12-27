using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace TModLabCli;

sealed record ModFile(string Name, string Tmod)
{
	/// <summary>The name becomes part of paths that get deleted and written, and it may come from a file somebody else made.</summary>
	public static string Valid(string name) => Regex.IsMatch(name ?? "", @"^[\p{L}_][\p{L}\p{Nd}_]*$") ? name
		: throw new LabException($"\"{name}\" cannot be the name of a mod. It must be the internal name: letters, digits and _. Use --name if the folder is called something else.", Exit.Usage);
}

/// <summary>
/// One isolated laboratory: its own working folder (so its own game log) and its own save folder.
/// The person's mods, worlds, characters and settings are never opened for writing.
/// </summary>
sealed class Lab : IDisposable
{
	public readonly string Root, Work, Save, Built;
	readonly FileStream gate;

	public Lab(string name) {
		if (name.Length == 0 || name.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_')))
			throw new LabException("--lab only takes letters, digits, - and _.", Exit.Usage);
		Root = Path.Combine(Install.Home, name);
		Work = Path.Combine(Root, "work");
		Save = Path.Combine(Root, "save");
		Built = Path.Combine(Root, "built");
		foreach (string d in new[] { Root, Work, Save, Built })
			Directory.CreateDirectory(d);
		try {
			gate = new FileStream(Path.Combine(Root, "lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
		}
		catch (IOException) {
			throw new LabException($"The lab \"{name}\" is in use by another tmodlab. Wait, or use --lab with another name to run at the same time.");
		}
		foreach (string link in new[] { "Libraries", "Content" })
			Link(Path.Combine(Work, link), Path.Combine(Install.Tml, link));
		// The logging library writes next to tModLoader.dll, so the lab starts its own copy of that one file.
		foreach (string f in new[] { "tModLoader.dll", "tModLoader.deps.json", "tModLoader.runtimeconfig.json", "steam_appid.txt" }) {
			var from = new FileInfo(Path.Combine(Install.Tml, f));
			var to = new FileInfo(Path.Combine(Work, f));
			if (from.Exists && (!to.Exists || to.Length != from.Length || to.LastWriteTimeUtc != from.LastWriteTimeUtc))
				from.CopyTo(to.FullName, true);
		}
	}

	public void Dispose() => gate.Dispose();

	/// <summary>A directory link needs no privileges on Windows if it is a junction.</summary>
	static void Link(string link, string target) {
		var info = new DirectoryInfo(link);
		if (info.Exists || info.LinkTarget != null) {
			if (string.Equals(info.LinkTarget?.TrimEnd('\\', '/'), target.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
				return;
			if (info.LinkTarget == null)
				throw new LabException($"{link} should be a link to tModLoader and is a normal folder.");
			info.Delete(); // only the link
		}
		if (!OperatingSystem.IsWindows()) {
			Directory.CreateSymbolicLink(link, target);
			return;
		}
		var start = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, Arguments = $"/d /c mklink /J \"{link}\" \"{target}\"" };
		using var p = Process.Start(start);
		string error = p.StandardError.ReadToEnd();
		p.WaitForExit();
		if (p.ExitCode != 0)
			throw new LabException($"I could not link {link} to {target}: {error.Trim()}");
	}

	// ---- building

	/// <summary>Accepts a source folder, a .csproj or a .tmod.</summary>
	public ModFile Prepare(string path, string name, IReadOnlyList<ModFile> references, Action<string> say) {
		path = Path.GetFullPath(path);
		if (File.Exists(path) && path.EndsWith(".tmod", StringComparison.OrdinalIgnoreCase))
			return new ModFile(ModFile.Valid(TmodName(path)), path);
		if (File.Exists(path) && path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)) {
			name ??= Path.GetFileNameWithoutExtension(path);
			path = Path.GetDirectoryName(path);
		}
		if (!File.Exists(Path.Combine(path, "build.txt")))
			throw new LabException($"{path} is not a mod: there is no build.txt. Give the folder of the mod's source, or a .tmod file.", Exit.Usage);
		if (name == null) {
			var projects = Directory.GetFiles(path, "*.csproj");
			name = projects.Length == 1 ? Path.GetFileNameWithoutExtension(projects[0]) : Path.GetFileName(path.TrimEnd('\\', '/'));
		}
		ModFile.Valid(name);
		// tModLoader writes inside the folder it builds (compile_temp, localization files), so it gets a copy.
		string copy = Path.Combine(Root, "src", name);
		string tmod = Path.Combine(Built, name + ".tmod"), stamp = tmod + ".hash";
		var files = Sources(path).ToArray();
		string hash = Hash(path, files, references);
		if (File.Exists(tmod) && File.Exists(stamp) && File.ReadAllText(stamp) == hash)
			return new ModFile(name, tmod);
		say($"Building {name}...");
		if (Directory.Exists(copy))
			Directory.Delete(copy, true);
		foreach (string f in files) {
			string to = Path.Combine(copy, f);
			Directory.CreateDirectory(Path.GetDirectoryName(to));
			File.Copy(Path.Combine(path, f), to);
		}
		string save = Path.Combine(Root, "build-save");
		Directory.CreateDirectory(Path.Combine(save, "Mods"));
		foreach (string old in Directory.GetFiles(Path.Combine(save, "Mods")))
			File.Delete(old);
		foreach (var r in references)
			File.Copy(r.Tmod, Path.Combine(save, "Mods", r.Name + ".tmod"));
		var start = Host("-server", "-build", copy, "-tmlsavedirectory", save);
		start.RedirectStandardOutput = start.RedirectStandardError = true;
		start.StandardOutputEncoding = start.StandardErrorEncoding = Encoding.UTF8;
		using var p = Process.Start(start);
		var err = p.StandardError.ReadToEndAsync();
		var outp = p.StandardOutput.ReadToEndAsync();
		if (!p.WaitForExit(300_000)) {
			Game.End(p);
			throw new LabException($"Building {name} took more than 5 minutes.");
		}
		p.WaitForExit();
		string made = Path.Combine(save, "Mods", name + ".tmod");
		string text = (outp.Result + "\n" + err.Result).Replace(copy, path);
		if (p.ExitCode != 0 || !File.Exists(made)) {
			var lines = text.Split('\n').Select(l => l.Trim()).Where(l => l.Contains("error", StringComparison.OrdinalIgnoreCase)).Distinct().Take(30).ToArray();
			throw new LabException($"{name} does not compile:\n" + (lines.Length > 0 ? string.Join("\n", lines) : string.Join("\n", text.Split('\n').TakeLast(30))), Exit.Build);
		}
		File.Move(made, tmod, true);
		File.WriteAllText(stamp, hash);
		return new ModFile(name, tmod);
	}

	static readonly string[] skipped = { "bin", "obj", ".git", ".vs", ".idea", ".vscode", "compile_temp", "node_modules", ".tmodlab" };

	static IEnumerable<string> Sources(string root) {
		var pending = new Stack<string>(new[] { root });
		while (pending.Count > 0) {
			string dir = pending.Pop();
			foreach (string d in Directory.GetDirectories(dir))
				if (!skipped.Contains(Path.GetFileName(d), StringComparer.OrdinalIgnoreCase) && new DirectoryInfo(d).LinkTarget == null)
					pending.Push(d);
			foreach (string f in Directory.GetFiles(dir))
				yield return Path.GetRelativePath(root, f);
		}
	}

	static string Hash(string root, string[] files, IReadOnlyList<ModFile> references) {
		using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
		void Add(string label, string file) {
			sha.AppendData(Encoding.UTF8.GetBytes(label + "\0"));
			using var s = File.OpenRead(file);
			sha.AppendData(SHA256.HashData(s));
		}
		sha.AppendData(Encoding.UTF8.GetBytes(root + "\0" + Install.TmlVersion + "\0"));
		foreach (string f in files.OrderBy(f => f, StringComparer.Ordinal))
			Add(f, Path.Combine(root, f));
		foreach (var r in references)
			Add(r.Name, r.Tmod);
		return Convert.ToHexString(sha.GetHashAndReset());
	}

	/// <summary>Header of a .tmod: "TMOD", loader version, hash (20), signature (256), length (4), name, version.</summary>
	public static string TmodName(string file) {
		using var r = new BinaryReader(File.OpenRead(file));
		if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "TMOD")
			throw new LabException($"{file} is not a .tmod file.", Exit.Usage);
		r.ReadString();
		r.ReadBytes(20 + 256 + 4);
		return r.ReadString();
	}

	/// <summary>Names in modReferences of build.txt ("CalamityMod@2.0" -> "CalamityMod").</summary>
	public static IEnumerable<string> References(string source) {
		string file = Path.Combine(File.Exists(source) ? Path.GetDirectoryName(source) : source, "build.txt");
		if (source.EndsWith(".tmod", StringComparison.OrdinalIgnoreCase) || !File.Exists(file))
			return Array.Empty<string>();
		return File.ReadLines(file).Select(l => l.Split('=', 2)).Where(p => p.Length == 2 && p[0].Trim() == "modReferences").SelectMany(p => p[1].Split(',')).Select(n => n.Split('@')[0].Trim()).Where(n => n.Length > 0);
	}

	/// <summary>Looks for a mod among the Steam Workshop subscriptions. Only reads.</summary>
	public static string FromWorkshop(string name) {
		ModFile.Valid(name);
		return Install.SteamLibraries().Select(l => Path.Combine(l, "steamapps", "workshop", "content", "1281930")).Where(Directory.Exists)
			.SelectMany(d => Directory.GetFiles(d, name + ".tmod", SearchOption.AllDirectories))
			.OrderByDescending(f => Version.TryParse(Path.GetFileName(Path.GetDirectoryName(f)), out var v) ? v : new Version(0, 0)).FirstOrDefault();
	}

	// ---- running

	ProcessStartInfo Host(params string[] args) {
		var start = new ProcessStartInfo(Install.Dotnet) { WorkingDirectory = Work, UseShellExecute = false, CreateNoWindow = true };
		foreach (string a in new[] { "exec", "--additionalprobingpath", Path.Combine(Install.Tml, "Libraries"), Path.Combine(Work, "tModLoader.dll") }.Concat(args))
			start.ArgumentList.Add(a);
		// tModLoader writes every environment variable to a log. API keys and tokens of the person must not get there, nor to the mods.
		foreach (string name in start.Environment.Keys.ToArray())
			if (!Harmless.IsMatch(name))
				start.Environment.Remove(name);
		return start;
	}

	static readonly System.Text.RegularExpressions.Regex Harmless = new(@"^(PATH|PATHEXT|OS|COMSPEC|SYSTEMROOT|SYSTEMDRIVE|WINDIR|TEMP|TMP|TMPDIR|HOME|HOMEDRIVE|HOMEPATH|USERPROFILE|USERNAME|USER|USERDOMAIN|COMPUTERNAME|PUBLIC|APPDATA|LOCALAPPDATA|PROGRAMDATA|ALLUSERSPROFILE|PROGRAMFILES.*|PROGRAMW6432|COMMONPROGRAM.*|DRIVERDATA|NUMBER_OF_PROCESSORS|PROCESSOR_.*|DOTNET_ROOT.*|LANG|LC_[A-Z]+|DISPLAY|WAYLAND_DISPLAY|XAUTHORITY|XDG_[A-Z_]+|DBUS_SESSION_BUS_ADDRESS|LD_LIBRARY_PATH|DYLD_.*|SDL_.*|FNA3?D?_.*)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

	public string Log => Path.Combine(Work, "tModLoader-Logs", "client.log");

	/// <summary>A dedicated server without a window that only this PC can reach.</summary>
	public Game Serve(string run, IReadOnlyList<ModFile> mods, string configs, string world, int port) {
		Clean(mods, configs);
		string copy = Path.Combine(Save, "Worlds", "lab.wld");
		File.Copy(world, copy);
		if (File.Exists(Path.ChangeExtension(world, ".twld")))
			File.Copy(Path.ChangeExtension(world, ".twld"), Path.ChangeExtension(copy, ".twld"));
		var start = Host("-server", "-ip", "127.0.0.1", "-port", port.ToString(), "-noupnp", "-players", "8", "-world", copy, "-tmlsavedirectory", Save);
		start.Environment["TMODLAB_RUN"] = run;
		// The standard input stays open and silent: with none, the console of the server spins.
		start.RedirectStandardInput = start.RedirectStandardOutput = start.RedirectStandardError = true;
		var p = Process.Start(start);
		p.OutputDataReceived += (_, e) => Files.Append(Path.Combine(run, "stdout.log"), e.Data);
		p.ErrorDataReceived += (_, e) => { if (e.Data?.Contains("Steam ID") == false) Files.Append(Path.Combine(run, "stderr.log"), e.Data); };
		p.BeginOutputReadLine();
		p.BeginErrorReadLine();
		return new Game(p, run, this, true);
	}

	void Clean(IReadOnlyList<ModFile> mods, string configs) {
		if (!Install.SteamRunning)
			throw new LabException("Steam is not running. tModLoader needs it to check that Terraria is yours. Open Steam and try again.");
		// Everything here was made by previous runs of this lab.
		foreach (string d in new[] { "Mods", "Players", "Worlds", "ModConfigs" }) {
			string dir = Path.Combine(Save, d);
			if (Directory.Exists(dir))
				Directory.Delete(dir, true);
			Directory.CreateDirectory(dir);
		}
		foreach (var m in mods)
			File.Copy(m.Tmod, Path.Combine(Save, "Mods", m.Name + ".tmod"));
		File.WriteAllText(Path.Combine(Save, "Mods", "enabled.json"), new JsonArray(mods.Select(m => (JsonNode)m.Name).ToArray()).ToJsonString());
		if (configs != null)
			foreach (string f in Directory.GetFiles(configs, "*.json"))
				File.Copy(f, Path.Combine(Save, "ModConfigs", Path.GetFileName(f)));
		if (Directory.Exists(Path.GetDirectoryName(Log)))
			Directory.Delete(Path.GetDirectoryName(Log), true);
	}

	public Game Start(string run, IReadOnlyList<ModFile> mods, string configs, int width, int height, bool sound, bool show, bool stays = false) {
		Clean(mods, configs);
		double volume = sound ? 1.0 : 0.0;
		File.WriteAllText(Path.Combine(Save, "config.json"), new JsonObject {
			// Without these two the game believes it is its first start ever and takes other paths.
			["LastLaunchedVersion"] = 279, ["LastLaunchedTModLoaderVersion"] = Regex.Match(Install.TmlVersion, @"\+(\d+(\.\d+)+)").Groups[1].Value,
			["Language"] = "en-US", ["VolumeSound"] = volume, ["VolumeMusic"] = volume, ["VolumeAmbient"] = volume,
			["Fullscreen"] = false, ["WindowMaximized"] = false, ["WindowBorderless"] = false, ["DisplayWidth"] = width, ["DisplayHeight"] = height,
			["Zoom"] = 1.0, ["UIScale"] = 1.0, ["ResetDefaultUIScale"] = false, ["ThrottleWhenInactive"] = false, ["AutoSave"] = false, ["AutoPause"] = false,
			["FrameSkipMode"] = 0, ["SmartCursorToggle"] = false, ["CloudSavingDefault"] = false, ["WorldRollbacksToKeep"] = 0,
			["SeenFirstLaunchModderWelcomeMessage"] = true, ["BetaUpgradeWelcomed144"] = true, ["ShowModMenuNotifications"] = false, ["ShowNewUpdatedModsInfo"] = false,
			// The lights of the person's keyboard and mouse are not ours.
			["UseRazerRGB"] = false, ["UseCorsairRGB"] = false, ["UseLogitechRGB"] = false, ["UseSteelSeriesRGB"] = false
		}.ToJsonString());
		var start = Host("-tmlsavedirectory", Save, "-steam");
		start.Environment["TMODLAB_RUN"] = run;
		start.Environment["SDL_WINDOW_NO_ACTIVATION_WHEN_SHOWN"] = "1"; // the window appears without taking the focus
		string errors = Path.Combine(run, "stderr.log");
		void Output(string line) => File.AppendAllText(Path.Combine(run, "stdout.log"), line + "\n");
		void Error(string line) {
			if (!string.IsNullOrWhiteSpace(line) && !line.Contains("Steam ID")) // the account id is nobody's business
				File.AppendAllText(errors, line + "\n");
		}
		if (!show && OperatingSystem.IsWindows())
			return new Game(stays ? Hidden.Start(start) : Hidden.Start(start, Output, Error), run, this);
		if (stays && OperatingSystem.IsWindows()) {
			// This game outlives the tool: it must not inherit the console or pipes of whoever called us, or they would wait for it.
			foreach (string v in new[] { "TMODLAB_RUN", "SDL_WINDOW_NO_ACTIVATION_WHEN_SHOWN" })
				Environment.SetEnvironmentVariable(v, start.Environment[v]);
			var free = new ProcessStartInfo(start.FileName) { WorkingDirectory = Work, UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden };
			foreach (string a in start.ArgumentList)
				free.ArgumentList.Add(a);
			return new Game(Process.Start(free), run, this);
		}
		start.RedirectStandardOutput = start.RedirectStandardError = !stays;
		var p = Process.Start(start);
		if (stays)
			return new Game(p, run, this);
		p.OutputDataReceived += (_, e) => Output(e.Data);
		p.ErrorDataReceived += (_, e) => Error(e.Data);
		p.BeginOutputReadLine();
		p.BeginErrorReadLine();
		return new Game(p, run, this);
	}
}

/// <summary>A running game that this tool started. Only this process (and its children) is ever closed.</summary>
sealed class Game : IDisposable
{
	readonly Process process;
	readonly string run;
	readonly Lab lab;
	readonly string log;
	readonly Stopwatch sinceUpdate = Stopwatch.StartNew(), sinceStart = Stopwatch.StartNew();
	long updates = -1;
	string phase;
	bool behind;
	public int Pid => process.Id;

	public Game(Process p, string run, Lab lab, bool server = false) => (process, this.run, this.lab, log) = (p, run, lab, server ? Path.Combine(lab.Work, "tModLoader-Logs", "server.log") : lab.Log);

	public JsonNode Beat() => Files.Read(Path.Combine(run, "heartbeat.json"));

	/// <summary>Waits until the condition holds. Says why it stopped waiting: null (it holds), crash, load, start or hang.</summary>
	public (string kind, string detail) Until(Func<bool> done, TimeSpan limit, TimeSpan startLimit, TimeSpan hangLimit) {
		var watch = Stopwatch.StartNew();
		while (true) {
			var stop = Look(done, startLimit, hangLimit);
			if (stop.over)
				return (stop.kind, stop.detail);
			if (watch.Elapsed > limit)
				return ("limit", $"It did not finish in {limit.TotalSeconds:0} s (phase {phase}, scenario {Beat()?["scenario"]}, step {Beat()?["step"]}).");
			Thread.Sleep(150);
		}
	}

	/// <summary>Looks once. Over with no kind: the condition holds.</summary>
	public (bool over, string kind, string detail) Look(Func<bool> done, TimeSpan startLimit, TimeSpan hangLimit) {
		if (done())
			return (true, null, null);
		if (process.HasExited) {
			Thread.Sleep(300);
			if (done())
				return (true, null, null);
			if (Files.Read(Path.Combine(run, "done.json")) is JsonObject end && (bool?)end["ok"] == false)
				return (true, "lab", "The lab failed inside the game: " + end["error"]);
			return LoadError() is string l ? (true, "load", l) : (true, "crash", $"The game closed by itself (code 0x{process.ExitCode:X8}). {LastWords() ?? Tail()}");
		}
		Behind();
		var beat = Beat();
		phase = (string)beat?["phase"] ?? phase; // null: it is being written, keep the last one
		long now = (long?)beat?["updates"] ?? updates;
		if (now != updates) {
			updates = now;
			sinceUpdate.Restart();
		}
		if (phase is null or "loading") {
			if (LoadError() is string error)
				return (true, "load", error);
			if (sinceStart.Elapsed > startLimit)
				return (true, "start", $"The game did not get to the menu in {startLimit.TotalSeconds:0} s. {Tail()}");
		}
		else if (sinceUpdate.Elapsed > (phase == "steps" ? TimeSpan.FromSeconds(25) : hangLimit))
			return (true, "hang", $"The game has not advanced for {sinceUpdate.Elapsed.TotalSeconds:0} s (phase {phase}, scenario {beat?["scenario"]}, step {beat?["step"]}): an endless loop or a lock.");
		return default;
	}

	string LogText() => Files.Text(log) ?? "";

	/// <summary>What .NET prints when it dies: the exception or the FailFast message, and where.</summary>
	string LastWords() {
		string file = Path.Combine(run, "stderr.log");
		var lines = (Files.Text(file) ?? "").Split('\n').Select(l => l.TrimEnd()).SkipWhile(l => !Regex.IsMatch(l, "^(Unhandled exception|Process terminated|Fatal error|Stack overflow)")).Take(12).ToArray();
		return lines.Length > 0 ? string.Join("\n", lines) : null;
	}

	string Tail() => "Last lines of the log:\n" + string.Join("\n", LogText().Split('\n').Where(l => l.Trim().Length > 0).TakeLast(12)).Trim();

	/// <summary>When a mod breaks the loading, tModLoader unloads everything and shows an error screen.</summary>
	string LoadError() {
		string text = LogText();
		foreach (string mark in new[] { "An error occurred while loading", "Mods couldn't be loaded", "Error loading mods", "caused an error while loading", "Missing dependenc", "missing dependenc" }) {
			int i = text.IndexOf(mark, StringComparison.OrdinalIgnoreCase);
			if (i >= 0)
				return string.Join("\n", text[i..].Split('\n').Take(14)).Trim();
		}
		return null;
	}

	/// <summary>Sends the window to the bottom once, without moving the focus.</summary>
	void Behind() {
		if (behind || !OperatingSystem.IsWindows())
			return;
		process.Refresh();
		nint h = process.MainWindowHandle;
		if (h == 0)
			return;
		SetWindowPos(h, 1, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010); // HWND_BOTTOM; NOSIZE | NOMOVE | NOACTIVATE
		if (Beat() != null)
			behind = true; // from here on the person may bring it up to watch
	}

	[DllImport("user32.dll")]
	static extern bool SetWindowPos(nint h, nint after, int x, int y, int w, int t, uint flags);

	/// <summary>Closes a process that this tool started, with its children.</summary>
	public static void End(Process p) {
		try {
			p.Kill(true);
		}
		catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException) { } // it was already closing
		p.WaitForExit(10000);
	}

	/// <summary>Leaves the game running (live mode).</summary>
	public void Release() => process.Dispose();

	public void Dispose() {
		if (!process.WaitForExit(File.Exists(Path.Combine(run, "done.json")) ? 8000 : 0)) {
			End(process);
		}
		try {
			if (File.Exists(log))
				File.Copy(log, Path.Combine(run, Path.GetFileName(log)), true);
		}
		catch (IOException) { }
		process.Dispose();
	}
}

static class Files
{
	public static readonly System.Text.Json.JsonSerializerOptions Pretty = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping, TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver() };

	public static void Append(string file, string line) {
		if (!string.IsNullOrWhiteSpace(line))
			lock (Pretty)
				File.AppendAllText(file, line + "\n");
	}

	/// <summary>Reads without getting in the way of the game, which may be writing or replacing the file. Null if it is not there.</summary>
	public static string Text(string file) {
		try {
			using var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
			return new StreamReader(s).ReadToEnd();
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
			return null;
		}
	}

	public static JsonNode Read(string file) {
		try {
			return Text(file) is { Length: > 0 } text ? JsonNode.Parse(text) : null;
		}
		catch (System.Text.Json.JsonException) {
			return null; // being written
		}
	}

	public static void Write(string file, JsonNode data) {
		File.WriteAllText(file + ".tmp", data.ToJsonString(Pretty), new UTF8Encoding(false));
		File.Move(file + ".tmp", file, true);
	}
}
