using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameInput;
using Terraria.GameContent.UI.Chat;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;

namespace TModLab;

/// <summary>Entry point. Without TMODLAB_RUN in the environment nothing is hooked and the mod is inert.</summary>
public class LabMod : Mod
{
	internal static readonly string RunDir = Environment.GetEnvironmentVariable("TMODLAB_RUN");
	internal static bool On => !string.IsNullOrEmpty(RunDir);
	static readonly MethodInfo setActive = typeof(Game).GetProperty("IsActive").GetSetMethod(true);
	static readonly object[] yes = { true };

	public override void Load() {
		if (!On)
			return;
		Report.Open(RunDir);
		Faults.Start();
		if (Main.dedServ) {
			Runner.ServerStart();
			On_Netplay.StartBroadCasting += _ => { }; // the game announces every server to the local network
			On_Main.DoUpdateInWorld += (orig, self, watch) => {
				orig(self, watch);
				Runner.ServerTick();
			};
			return;
		}
		// The game believes it has the focus, so it runs at full speed behind other windows. Real input is cut in LabInput.
		On_Main.DoUpdate += (On_Main.orig_DoUpdate orig, Main self, ref GameTime time) => {
			setActive.Invoke(self, yes);
			self.InactiveSleepTime = TimeSpan.Zero;
			long start = Stopwatch.GetTimestamp();
			do {
				Runner.BeforeUpdate();
				orig(self, ref time);
				Runner.Frame();
				// At top speed several updates share one drawn frame, as the game itself does when it falls behind.
			} while (Runner.Fast && !Main.gameMenu && !Shots.Busy && Stopwatch.GetElapsedTime(start).TotalMilliseconds < 25);
		};
		On_Main.DoUpdateInWorld += (orig, self, watch) => {
			if (Runner.Idle)
				return;
			orig(self, watch);
			Runner.Tick();
		};
		On_Main.DoDraw += (orig, self, time) => {
			orig(self, time);
			Shots.AfterDraw();
		};
		On_RemadeChatMonitor.AddNewMessage += (orig, self, text, color, width) => {
			Report.Chat(text);
			orig(self, text, color, width);
		};
		On_PlayerInput.MouseInput += _ => LabInput.Mouse();
		On_PlayerInput.KeyboardInput += _ => LabInput.Keys();
		On_PlayerInput.GamePadInput += _ => false;
	}

	public override void Unload() {
		if (On)
			Faults.Stop();
	}
}

public class LabSystem : ModSystem
{
	public override void PostSetupRecipes() {
		if (LabMod.On)
			Runner.Loaded = true;
	}
}

public class LabPlayer : ModPlayer
{
	internal static bool God;
	public override bool ImmuneTo(Terraria.DataStructures.PlayerDeathReason source, int cooldown, bool dodgeable) => God && LabMod.On;
	public override void PostUpdateMiscEffects() {
		if (God && LabMod.On && !Player.dead)
			Player.statLife = Player.statLifeMax2;
	}
}

public class LabNpc : GlobalNPC
{
	internal static bool NaturalSpawns = true;
	public override bool InstancePerEntity => true;
	internal bool Still;
	internal int Life;
	Vector2 anchor;

	// Multiplayer scenarios: the clients must know what spawn_npc changed on the server.
	public override void SendExtraAI(NPC npc, BitWriter bits, BinaryWriter writer) {
		bits.WriteBit(Still);
		bool alive = npc.active && Life > 0;
		bits.WriteBit(alive);
		if (alive) {
			writer.Write(npc.life);
			writer.Write(Life);
		}
	}

	public override void ReceiveExtraAI(NPC npc, BitReader bits, BinaryReader reader) {
		Still = bits.ReadBit();
		if (bits.ReadBit())
			(npc.life, npc.lifeMax) = (reader.ReadInt32(), Life = reader.ReadInt32());
	}

	public override void EditSpawnRate(Player player, ref int spawnRate, ref int maxSpawns) {
		if (!LabMod.On || NaturalSpawns)
			return;
		spawnRate = int.MaxValue / 2;
		maxSpawns = 0;
	}

	public override bool PreAI(NPC npc) {
		if (!Still)
			return true;
		if (anchor == default)
			anchor = npc.position;
		npc.position = anchor;
		npc.velocity = Vector2.Zero;
		return false;
	}

	public override bool CanHitPlayer(NPC npc, Player target, ref int cooldownSlot) => !Still;
}
