using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.GameInput;

namespace TModLab;

/// <summary>Replaces the real keyboard, mouse and gamepads. The steps press triggers here and the game processes them as usual.</summary>
static class LabInput
{
	static readonly Dictionary<string, long> held = new(); // trigger -> last tick it is held
	internal static Func<Vector2?> Aim; // world pixels

	internal static void Reset() {
		held.Clear();
		Aim = null;
	}

	internal static void Hold(string key, int ticks) => held[key] = Report.Ticks + Math.Max(1, ticks) - 1;
	internal static void Release(string key) => held.Remove(key);

	/// <summary>Accepts the trigger names of the game in any case, and mod keybinds as "Mod/Name".</summary>
	internal static string Resolve(string key) {
		var known = PlayerInput.Triggers.Current.KeyStatus.Keys;
		return known.FirstOrDefault(k => k == key) ?? known.FirstOrDefault(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase))
			?? throw new StepError($"There is no input called \"{key}\". {Names.Closest(key, known)}");
	}

	internal static void Mouse() {
		PlayerInput.MouseInfoOld = PlayerInput.MouseInfo;
		PlayerInput.MouseInfo = new MouseState();
		Vector2 at = new(Main.screenWidth * 0.5f, Main.screenHeight * 0.4f);
		if (!Main.gameMenu && Aim?.Invoke() is Vector2 world) {
			Vector2 me = Main.LocalPlayer.MountedCenter - Main.screenPosition;
			at = world - Main.screenPosition;
			// Off screen or under the interface at the top the click would be lost: keep the direction, come closer.
			if (at.X < 8 || at.X > Main.screenWidth - 8 || at.Y < 130 || at.Y > Main.screenHeight - 8) {
				Vector2 way = at - me;
				if (way != Vector2.Zero)
					at = me + Vector2.Normalize(way) * Math.Min(way.Length(), 180f);
			}
		}
		PlayerInput.MouseX = (int)at.X;
		PlayerInput.MouseY = (int)at.Y;
	}

	internal static bool Keys() {
		Main.blockKey = Microsoft.Xna.Framework.Input.Keys.None.ToString();
		if (Main.gameMenu)
			return false;
		foreach (var k in held.Where(k => k.Value < Report.Ticks).ToArray())
			held.Remove(k.Key);
		if (held.Count == 0)
			return false;
		PlayerInput.CurrentInputMode = InputMode.Keyboard;
		foreach (string key in held.Keys)
			PlayerInput.Triggers.Current.KeyStatus[key] = true;
		return true;
	}
}
