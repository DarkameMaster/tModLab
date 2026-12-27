using System.Diagnostics;
using System.Text.RegularExpressions;

namespace TModLabCli;

/// <summary>The tool cannot do its job here (wrong use, missing program...). Never says anything about the mod.</summary>
sealed class LabException : Exception
{
	public readonly int Code;
	public LabException(string message, int code = Exit.Lab) : base(message) => Code = code;
}

static class Exit
{
	public const int Pass = 0, Fail = 1, Inconclusive = 2, Build = 3, Lab = 4, Usage = 64;
}

/// <summary>Where things are: tModLoader, the .NET host and the lab's own folder.</summary>
static class Install
{
	public static string Home => Path.GetFullPath(Environment.GetEnvironmentVariable("TMODLAB_HOME") is { Length: > 0 } h ? h : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".tmodlab"));

	/// <summary>Folder of this repository, which carries the in-game half.</summary>
	public static string Repo {
		get {
			for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
				if (File.Exists(Path.Combine(d.FullName, "mod", "TModLab", "build.txt")))
					return d.FullName;
			throw new LabException("I cannot find mod/TModLab. Run the tool from its repository.");
		}
	}

	public static string Tml {
		get {
			string set = Environment.GetEnvironmentVariable("TMODLAB_TML");
			if (!string.IsNullOrEmpty(set))
				return IsTml(set) ? Path.GetFullPath(set) : throw new LabException($"TMODLAB_TML is \"{set}\" and there is no tModLoader.dll there.");
			foreach (string lib in SteamLibraries()) {
				string dir = Path.Combine(lib, "steamapps", "common", "tModLoader");
				if (IsTml(dir))
					return Path.GetFullPath(dir);
			}
			throw new LabException("I cannot find tModLoader. Install it from Steam, or put its folder in the TMODLAB_TML environment variable.");
		}
	}

	static bool IsTml(string dir) => File.Exists(Path.Combine(dir, "tModLoader.dll"));

	public static IEnumerable<string> SteamLibraries() {
		var roots = new List<string>();
		string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
		if (OperatingSystem.IsWindows()) {
			if (Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) is string s)
				roots.Add(s);
			roots.Add(@"C:\Program Files (x86)\Steam");
		}
		else
			roots.AddRange(new[] { ".steam/steam", ".local/share/Steam", "Library/Application Support/Steam" }.Select(r => Path.Combine(home, r)));
		var all = new List<string>();
		foreach (string root in roots.Where(Directory.Exists)) {
			all.Add(root);
			string vdf = Path.Combine(root, "steamapps", "libraryfolders.vdf");
			if (File.Exists(vdf))
				all.AddRange(Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\"").Select(m => m.Groups[1].Value.Replace(@"\\", @"\")));
		}
		return all.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase);
	}

	/// <summary>The .NET host that runs tModLoader: the one running this tool, or the one that tModLoader brings.</summary>
	public static string Dotnet {
		get {
			string own = Environment.ProcessPath;
			if (Path.GetFileNameWithoutExtension(own) == "dotnet")
				return own;
			string name = OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet";
			string root = Environment.GetEnvironmentVariable("DOTNET_ROOT");
			var places = new[] { root }.Concat((Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)).Append(Path.Combine(Tml, "dotnet"));
			return places.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => Path.Combine(p, name)).FirstOrDefault(File.Exists) ?? throw new LabException("I cannot find the dotnet program.");
		}
	}

	public static string TmlVersion => FileVersionInfo.GetVersionInfo(Path.Combine(Tml, "tModLoader.dll")).ProductVersion ?? "unknown";

	public static bool SteamRunning => Process.GetProcesses().Any(p => {
		try { return p.ProcessName is "steam" or "steam_osx"; } catch (Exception) { return false; }
	});
}
