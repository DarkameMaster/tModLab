using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using Newtonsoft.Json.Linq;
using Terraria.ModLoader;

namespace TModLab;

/// <summary>
/// Notices every exception that passes through the code of the mods under test, even those that the game swallows
/// (Main.Update hides them). Exceptions that the mod itself catches are recorded but do not count against it.
/// </summary>
static class Faults
{
	internal sealed class Fault
	{
		internal string Mod, Type, Message, Where, Stack, Step;
		internal bool Handled;
		internal int Count;
		internal long Tick;
		internal JObject Json() => new() { ["mod"] = Mod, ["type"] = Type, ["message"] = Message, ["where"] = Where, ["handled_by_mod"] = Handled, ["count"] = Count, ["tick"] = Tick, ["step"] = Step, ["stack"] = Stack };
	}

	internal static readonly List<Fault> All = new();
	static readonly Dictionary<string, Fault> seen = new();
	static Dictionary<Assembly, string> watched = new();
	[ThreadStatic] static bool busy;
	[ThreadStatic] static Exception last;

	internal static void Start() => AppDomain.CurrentDomain.FirstChanceException += Catch;
	internal static void Stop() => AppDomain.CurrentDomain.FirstChanceException -= Catch;

	internal static void Watch(IEnumerable<string> mods) {
		var map = new Dictionary<Assembly, string>();
		foreach (string name in mods)
			if (ModLoader.TryGetMod(name, out Mod mod))
				map[mod.Code] = name;
		watched = map;
	}

	internal static void Clear() {
		lock (All) {
			All.Clear();
			seen.Clear();
		}
	}

	internal static int Unhandled() {
		lock (All)
			return All.Where(f => !f.Handled).Sum(f => f.Count);
	}

	internal static Fault[] Snapshot() {
		lock (All)
			return All.ToArray();
	}

	static void Catch(object sender, FirstChanceExceptionEventArgs args) {
		var map = watched;
		if (busy || map.Count == 0 || ReferenceEquals(args.Exception, last))
			return;
		busy = true;
		try {
			var frames = new StackTrace(true).GetFrames().SkipWhile(f => f.GetMethod()?.DeclaringType != typeof(Faults)).SkipWhile(f => f.GetMethod()?.DeclaringType == typeof(Faults)).ToArray();
			// tModLoader logs each exception from a handler like this one, and that handler throws some of its own inside.
			if (frames.Any(f => f.GetMethod() is { Name: "FirstChanceExceptionHandler" } h && h.DeclaringType == typeof(Logging)))
				return;
			last = args.Exception; // a rethrow of the same object is the same fault
			string mod = null;
			StackFrame own = null;
			bool handled = false, resolved = false;
			foreach (var frame in frames) {
				var method = frame.GetMethod();
				if (method == null)
					continue;
				string owner = null;
				bool ours = method.DeclaringType != null && map.TryGetValue(method.DeclaringType.Assembly, out owner);
				if (ours && own == null) {
					own = frame;
					mod = owner;
				}
				if (!resolved && Catches(method, frame.GetILOffset(), args.Exception)) {
					resolved = true; // the nearest handler decides
					handled = ours;
				}
			}
			if (own == null)
				return;
			var m = own.GetMethod();
			string where = $"{m.DeclaringType?.FullName}.{m.Name}" + (own.GetFileName() != null ? $" ({own.GetFileName()}:{own.GetFileLineNumber()})" : "");
			string key = args.Exception.GetType().FullName + "|" + where + "|" + handled;
			lock (All) {
				if (seen.TryGetValue(key, out var old)) {
					old.Count++;
					return;
				}
				var fault = new Fault { Mod = mod, Type = args.Exception.GetType().FullName, Message = args.Exception.Message, Where = where, Handled = handled, Count = 1, Tick = Report.Ticks, Step = Report.Step, Stack = string.Join("\n", frames.Take(18).Select(f => f.ToString().Trim())) };
				seen[key] = fault;
				All.Add(fault);
				Report.Event("exception", fault.Json());
			}
		}
		catch (Exception) { } // never let the observer break the game
		finally {
			busy = false;
		}
	}

	static bool Catches(MethodBase method, int offset, Exception e) {
		if (offset < 0)
			return false;
		try {
			foreach (var c in method.GetMethodBody()?.ExceptionHandlingClauses ?? Array.Empty<ExceptionHandlingClause>()) {
				if (offset < c.TryOffset || offset >= c.TryOffset + c.TryLength)
					continue;
				if (c.Flags == ExceptionHandlingClauseOptions.Filter || c.Flags == ExceptionHandlingClauseOptions.Clause && (c.CatchType == null || c.CatchType.IsInstanceOfType(e)))
					return true;
			}
		}
		catch (Exception) { } // dynamic methods have no readable body
		return false;
	}
}
