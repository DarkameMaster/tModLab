using System;
using System.IO;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;

namespace SampleMod;

public class SampleMod : Mod
{
	public override object Call(params object[] args) => args switch {
		["GetCharge"] => Main.LocalPlayer.GetModPlayer<SamplePlayer>().Charge,
		["AddCharge", int n] => Main.LocalPlayer.GetModPlayer<SamplePlayer>().Charge += n,
		_ => throw new ArgumentException("Unknown call")
	};

	/// <summary>The only message: "the charge of this player is now this".</summary>
	public override void HandlePacket(BinaryReader reader, int whoAmI) {
		int who = reader.ReadByte(), charge = reader.ReadInt32();
		if (Main.netMode == NetmodeID.Server)
			who = whoAmI; // a player only speaks for itself
		var player = Main.player[who].GetModPlayer<SamplePlayer>();
		player.Charge = charge;
		if (Main.netMode == NetmodeID.Server)
			player.SyncPlayer(-1, whoAmI, false);
	}
}

public static class SampleRules
{
	public static int BoltsFired;
	public static int Double(int n) => n * 2;
}

/// <summary>Counts uses of the blaster and keeps the count with the character.</summary>
public class SamplePlayer : ModPlayer
{
	public int Charge;
	public bool Charm;
	public override void ResetEffects() => Charm = false;
	public override void SaveData(TagCompound tag) => tag["charge"] = Charge;
	public override void LoadData(TagCompound tag) => Charge = tag.GetInt("charge");

	public override void CopyClientState(ModPlayer copy) => ((SamplePlayer)copy).Charge = Charge;
	public override void SendClientChanges(ModPlayer old) {
		if (((SamplePlayer)old).Charge != Charge)
			SyncPlayer(-1, Main.myPlayer, false);
	}
	public override void SyncPlayer(int to, int from, bool newPlayer) {
		var packet = Mod.GetPacket();
		packet.Write((byte)Player.whoAmI);
		packet.Write(Charge);
		packet.Send(to, from);
	}

	public override void ProcessTriggers(Terraria.GameInput.TriggersSet triggers) {
		if (SampleSystem.Burst.JustPressed)
			Charge += 10;
	}
}

public class SampleSystem : ModSystem
{
	public static ModKeybind Burst;
	public override void Load() => Burst = KeybindLoader.RegisterKeybind(Mod, "Burst", "P");
	public override void Unload() => Burst = null;
}

public class SampleCommand : ModCommand
{
	public override CommandType Type => CommandType.Chat;
	public override string Command => "sample";
	public override string Usage => "/sample <text>";
	public override void Action(CommandCaller caller, string input, string[] args) => caller.Reply("Sample says " + string.Join(" ", args));
}
