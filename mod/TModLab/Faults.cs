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
		internal string Key, Mod, Type, Message, Where, Stack, Step;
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
	[ThreadStatic] static Fault lastFault;
	[ThreadStatic] static HashSet<(MethodBase, int)> spent; // the handlers that already had it: after a rethrow the trace still shows them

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
		if (busy || map.Count == 0 || ReferenceEquals(args.Exception, last) && lastFault is { Handled: false })
			return;
		busy = true;
		try {
			var frames = new StackTrace(true).GetFrames().SkipWhile(f => f.GetMethod()?.DeclaringType != typeof(Faults)).SkipWhile(f => f.GetMethod()?.DeclaringType == typeof(Faults)).ToArray();
			// tModLoader logs each exception from a handler like this one, and that handler throws some of its own inside.
			if (frames.Any(f => f.GetMethod() is { Name: "FirstChanceExceptionHandler" } h && h.DeclaringType == typeof(Logging)))
				return;
			// The same object again is a rethrow: what a "catch" of the mod had taken may now escape from it.
			Fault again = ReferenceEquals(args.Exception, last) ? lastFault : null;
			last = args.Exception;
			lastFault = null;
			if (again == null)
				spent = new();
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
				if (!resolved && method.DeclaringType != typeof(System.Threading.ExecutionContext) && Catches(method, frame.GetILOffset(), args.Exception)) { // that class always throws it again
					if (own == null)
						return; // .NET or the game threw it and took care of it, below the mod: nothing went wrong
					resolved = true; // the nearest handler decides
					// A Task keeps the exception for whoever awaits it, and there it is thrown again.
					handled = ours || method.DeclaringType?.Namespace == "System.Threading.Tasks";
				}
			}
			if (own == null || again != null && handled)
				return;
			var m = own.GetMethod();
			string where = $"{m.DeclaringType?.FullName}.{m.Name}" + (own.GetFileName() != null ? $" ({own.GetFileName()}:{own.GetFileLineNumber()})" : "");
			string key = args.Exception.GetType().FullName + "|" + where + "|" + handled;
			lock (All) {
				if (again != null && --again.Count == 0) {
					All.Remove(again);
					seen.Remove(again.Key);
				}
				if (seen.TryGetValue(key, out var old)) {
					old.Count++;
					lastFault = old;
					return;
				}
				var fault = new Fault { Key = key, Mod = mod, Type = args.Exception.GetType().FullName, Message = args.Exception.Message, Where = where, Handled = handled, Count = 1, Tick = Report.Ticks, Step = Report.Step, Stack = string.Join("\n", frames.Take(18).Select(f => f.ToString().Trim())) };
				seen[key] = fault;
				All.Add(fault);
				lastFault = fault;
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
				if (spent.Contains((method, c.HandlerOffset)))
					continue;
				if (c.Flags == ExceptionHandlingClauseOptions.Filter || c.Flags == ExceptionHandlingClauseOptions.Clause && (c.CatchType == null || c.CatchType.IsInstanceOfType(e))) {
					spent.Add((method, c.HandlerOffset));
					return true;
				}
			}
		}
		catch (Exception) { } // dynamic methods have no readable body
		return false;
	}
}
