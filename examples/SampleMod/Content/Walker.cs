using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SampleMod.Content;

/// <summary>Walks towards the player, speeds up under half life and drops gel.</summary>
public class SampleWalker : ModNPC
{
	public int Phase => NPC.life < NPC.lifeMax / 2 ? 2 : 1;
	public override string Texture => $"Terraria/Images/NPC_{NPCID.Zombie}";
	public override void SetStaticDefaults() => Main.npcFrameCount[Type] = 3;

	public override void SetDefaults() {
		NPC.width = 18;
		NPC.height = 40;
		NPC.lifeMax = 100;
		NPC.damage = 10;
		NPC.defense = 4;
		NPC.aiStyle = -1;
		NPC.knockBackResist = 0.5f;
	}

	public override void AI() {
		NPC.TargetClosest();
		NPC.velocity.X = NPC.direction * (Phase == 2 ? 3f : 1.5f);
	}

	public override void ModifyNPCLoot(NPCLoot loot) => loot.Add(Terraria.GameContent.ItemDropRules.ItemDropRule.Common(ItemID.Gel, 1, 3, 3));
}
