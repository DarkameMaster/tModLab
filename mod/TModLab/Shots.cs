using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;

namespace TModLab;

static class Shots
{
	sealed record Request(string Name, bool Ui, int Skip);
	static Request pending;
	static bool hidden;
	internal static bool Busy => pending != null;
	internal static readonly List<string> Taken = new();

	internal static string Ask(string name, bool ui) {
		foreach (char c in Path.GetInvalidFileNameChars())
			name = name.Replace(c, '_');
		string file = $"{Runner.SafeName(Report.Scenario)}--{name}.png";
		pending = new Request(file, ui, 1); // one full frame first, so the picture shows the current state
		if (!ui) {
			hidden = Main.hideUI;
			Main.hideUI = true;
		}
		return "shots/" + file;
	}

	internal static void AfterDraw() {
		if (pending == null)
			return;
		if (pending.Skip > 0) {
			pending = pending with { Skip = pending.Skip - 1 };
			return;
		}
		var r = pending;
		pending = null;
		if (!r.Ui)
			Main.hideUI = hidden;
		try {
			var device = Main.instance.GraphicsDevice;
			int w = device.PresentationParameters.BackBufferWidth, h = device.PresentationParameters.BackBufferHeight;
			var data = new Color[w * h];
			device.GetBackBufferData(data);
			for (int i = 0; i < data.Length; i++)
				data[i].A = 255;
			using var texture = new Texture2D(device, w, h);
			texture.SetData(data);
			using (var file = File.Create(Path.Combine(Report.Dir, "shots", r.Name)))
				texture.SaveAsPng(file, w, h);
			Taken.Add("shots/" + r.Name);
			Report.Event("screenshot", new() { ["file"] = "shots/" + r.Name });
		}
		catch (Exception e) {
			Report.Event("screenshot_failed", new() { ["error"] = e.Message });
		}
	}
}
