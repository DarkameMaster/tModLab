using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Terraria;
using Terraria.GameContent.UI.States;
using Terraria.ID;
using Terraria.IO;
using Terraria.ModLoader;

namespace TModLab;

/// <summary>Creates a new character and world for every scenario inside the lab's own save folder, never in the Steam cloud.</summary>
static class Worlds
{
	const int Ground = 300;

	internal static string WhyPaused() => Main.ingameOptionsWindow ? "the options window is open" : Main.InGameUI.IsVisible ? $"the interface {Main.InGameUI.CurrentState?.GetType().Name} is open" : Main.playerInventory && Main.autoPause ? "the inventory is open with autopause" : "unknown reason";

	internal static IEnumerator Enter(JObject s, int index) {
		var w = s["world"] as JObject ?? new JObject();
		var p = s["player"] as JObject ?? new JObject();
		int mode = (string)w["difficulty"] switch { "expert" => 1, "master" => 2, "journey" => 3, _ => 0 };
		string name = $"tModLab-{Process.GetCurrentProcess().Id}-{index}";
		Main.menuMode = 10;
		Main.statusText = "tModLab: preparing the test world";
		LoadPlayer(CreatePlayer(name, p, mode));
		yield return Make(w, name, mode);
		yield return Play();

		if ((bool?)w["hardmode"] == true)
			Main.hardMode = true;
		Main.raining = false;
		Main.maxRaining = 0;
		yield return Outfit(p);
	}

	/// <summary>Multiplayer: player 1 makes the world, the tool starts a server with it, and every player joins.</summary>
	internal static IEnumerator Join(JObject s, int who) {
		var w = s["world"] as JObject ?? new JObject();
		var p = s["player"] as JObject ?? new JObject();
		int mode = (string)w["difficulty"] switch { "expert" => 1, "master" => 2, "journey" => 3, _ => 0 };
		Main.menuMode = 10;
		Main.statusText = "tModLab: preparing the test world";
		LoadPlayer(CreatePlayer("Player" + who, p, mode));
		if (who == 1) {
			yield return Make(w, $"tModLab-{Process.GetCurrentProcess().Id}", mode);
			Main.raining = false;
			Main.maxRaining = 0;
			if ((bool?)w["hardmode"] == true)
				Main.hardMode = true;
			WorldFile.SaveWorld(false, true);
			Report.WriteAtomic(Path.Combine(Report.Dir, "world.json"), new JObject { ["path"] = Main.ActiveWorldFileData.Path }.ToString());
		}
		string file = Path.Combine(Report.Dir, "server.json");
		var watch = Stopwatch.StartNew();
		JObject server;
		while (!File.Exists(file) || (server = Report.TryRead(file)) == null) {
			if (watch.Elapsed.TotalSeconds > 600)
				throw new StepError("The server did not start.");
			yield return Wait.Frame;
		}
		Main.menuMultiplayer = true;
		Netplay.ListenPort = (int)server["port"];
		Netplay.ServerPassword = "";
		Main.autoPass = false;
		if (!Netplay.SetRemoteIP("127.0.0.1"))
			throw new StepError("This PC does not accept 127.0.0.1.");
		Main.statusText = "tModLab: joining";
		Main.menuMode = 14;
		Netplay.StartTcpClient();
		watch.Restart();
		while (Main.gameMenu || Main.netMode != NetmodeID.MultiplayerClient) {
			if (watch.Elapsed.TotalSeconds > 5 && Main.menuMode is 0 or 15 || watch.Elapsed.TotalSeconds > 180)
				throw new StepError($"Player {who} could not join the server (menu {Main.menuMode}: {Main.statusText}).");
			yield return Wait.Frame;
		}
		for (int i = 0; i < 30; i++)
			yield return Wait.Tick;
		var me = Main.LocalPlayer;
		for (int i = 0; i < 300 && me.velocity.Y != 0; i++)
			yield return Wait.Tick;
		yield return Outfit(p);
	}

	static IEnumerator Make(JObject w, string name, int mode) {
		bool flat = (string)w["type"] != "generated";
		(Main.maxTilesX, Main.maxTilesY) = flat ? (4200, 1200) : (string)w["size"] switch { "large" => (8400, 2400), "medium" => (6400, 1800), _ => (4200, 1200) };
		WorldGen.setWorldSize();
		bool crimson = (bool?)w["crimson"] ?? false;
		WorldGen.WorldGenParam_Evil = crimson ? 1 : 0;
		var data = WorldFile.CreateMetadata(name, false, mode);
		data.SetSeed((string)w["seed"] ?? "tmodlab");
		data.SetWorldSize(Main.maxTilesX, Main.maxTilesY);
		Main.ActiveWorldFileData = data;
		Main.WorldFileMetadata = data.Metadata;
		var watch = Stopwatch.StartNew();
		Task making = flat ? Task.Run(() => MakeFlat(crimson)) : WorldGen.CreateNewWorld();
		while (!making.IsCompleted)
			yield return Wait.Frame;
		if (making.Exception != null)
			throw new StepError("The world could not be created: " + making.Exception.InnerException);
		if (!File.Exists(data.Path))
			throw new StepError("The world generator did not leave a world. See the log.");
		Report.Event("world_ready", new JObject { ["flat"] = flat, ["seconds"] = Math.Round(watch.Elapsed.TotalSeconds, 1) });
	}

	static IEnumerator Outfit(JObject p) {
		foreach (JToken i in p["items"] as JArray ?? new JArray())
			Ops.Give(i is JObject o ? o : new JObject { ["item"] = i });
		foreach (JToken i in p["equip"] as JArray ?? new JArray())
			Ops.Equip(i is JObject o ? o : new JObject { ["item"] = i });
		for (int i = 0; i < 5; i++)
			yield return Wait.Tick;
		Main.LocalPlayer.statLife = Main.LocalPlayer.statLifeMax2;
		Main.LocalPlayer.statMana = Main.LocalPlayer.statManaMax2;
	}

	static string CreatePlayer(string name, JObject p, int mode) {
		int life = (int?)p["life"] ?? 100, mana = (int?)p["mana"] ?? 20;
		var player = new Player { name = name, difficulty = (byte)(mode == 3 ? PlayerDifficultyID.Creative : PlayerDifficultyID.SoftCore) };
		if ((bool?)p["starting_items"] == true) {
			var screen = new UICharacterCreation(player);
			typeof(UICharacterCreation).GetMethod("SetupPlayerStatsAndInventoryBasedOnDifficulty", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(screen, null);
		}
		player.ConsumedLifeCrystals = Math.Clamp((life - 100) / 20, 0, 15);
		player.ConsumedLifeFruit = Math.Clamp((life - 400) / 5, 0, 20);
		player.ConsumedManaCrystals = Math.Clamp((mana - 20) / 20, 0, 9);
		player.statLife = player.statLifeMax = life;
		player.statMana = player.statManaMax = mana;
		string path = Main.GetPlayerPathFromName(name, false);
		var file = new PlayerFileData(path, false) { Player = player, Metadata = FileMetadata.FromCurrentSettings(FileType.Player) };
		Player.SavePlayer(file, true);
		return path;
	}

	static void LoadPlayer(string path) {
		var data = Player.LoadPlayer(path, false);
		if (data?.Player == null || data.Player.loadStatus != 0)
			throw new StepError("The character could not be loaded: " + path);
		Main.myPlayer = 0;
		Main.netMode = 0;
		data.SetAsActive();
	}

	static void MakeFlat(bool crimson) {
		WorldGen.generatingWorld = true;
		WorldGen.gen = true;
		try {
			WorldGen.clearWorld();
			WorldGen.crimson = crimson;
			Main.worldSurface = 420;
			Main.rockLayer = 620;
			Main.spawnTileX = Main.maxTilesX / 2;
			Main.spawnTileY = Ground;
			Main.dungeonX = 200;
			Main.dungeonY = Ground;
			Main.worldID = 1 + Math.Abs(Main.ActiveWorldFileData.Seed % 1000000);
			Main.dayTime = true;
			Main.time = 13500;
			Main.moonPhase = 0;
			int width = Main.maxTilesX, height = Main.maxTilesY;
			for (int x = 0; x < width; x++)
				for (int y = Ground; y < height; y++) {
					Tile t = Main.tile[x, y];
					t.HasTile = true;
					t.TileType = y < Ground + 40 ? TileID.Dirt : y < height - 200 ? TileID.Stone : TileID.Ash;
				}
		}
		finally {
			WorldGen.gen = false;
			WorldGen.generatingWorld = false;
		}
		WorldFile.SaveWorld(false, true);
	}

	static IEnumerator Play() {
		Main.menuMode = 10;
		Main.gameMenu = true;
		var watch = Stopwatch.StartNew();
		WorldGen.playWorld();
		while (Main.gameMenu) {
			if (watch.Elapsed.TotalSeconds > 3 && Main.menuMode is 200 or 201 || watch.Elapsed.TotalSeconds > 180)
				throw new StepError($"The world did not load (menu {Main.menuMode}: {Main.statusText}).");
			yield return Wait.Frame;
		}
		for (int i = 0; i < 20; i++)
			yield return Wait.Tick;
		var me = Main.LocalPlayer;
		for (int i = 0; i < 300 && me.velocity.Y != 0; i++)
			yield return Wait.Tick;
	}

	internal static IEnumerator Leave() {
		bool left = false;
		LabInput.Reset();
		WorldGen.SaveAndQuit(() => left = true);
		var watch = Stopwatch.StartNew();
		while (!left) {
			if (watch.Elapsed.TotalSeconds > 90)
				throw new StepError("The game did not manage to save and leave the world in 90 seconds.");
			yield return Wait.Frame;
		}
		for (int i = 0; i < 10; i++)
			yield return Wait.Frame;
	}

	internal static IEnumerator Reload() {
		string player = Main.ActivePlayerFileData.Path, world = Main.ActiveWorldFileData.Path;
		yield return Leave();
		Names.ClearAliases();
		LoadPlayer(player);
		var data = WorldFile.GetAllMetadata(world, false) ?? throw new StepError("The saved world cannot be read: " + world);
		data.SetAsActive();
		yield return Play();
	}
}
