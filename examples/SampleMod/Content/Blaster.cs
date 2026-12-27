using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;

namespace SampleMod.Content;

public class SampleBlaster : ModItem
{
	public override string Texture => $"Terraria/Images/Item_{ItemID.SpaceGun}";

	public override void SetDefaults() {
		Item.damage = 20;
		Item.DamageType = DamageClass.Magic;
		Item.mana = 5;
		Item.width = Item.height = 24;
		Item.useTime = Item.useAnimation = 15;
		Item.useStyle = ItemUseStyleID.Shoot;
		Item.noMelee = true;
		Item.shoot = ModContent.ProjectileType<SampleBolt>();
		Item.shootSpeed = 12f;
	}

	public override bool Shoot(Player player, EntitySource_ItemUse_WithAmmo source, Vector2 position, Vector2 velocity, int type, int damage, float knockback) {
		player.GetModPlayer<SamplePlayer>().Charge++;
		SampleRules.BoltsFired++;
		return true;
	}

	public override void AddRecipes() => CreateRecipe().AddIngredient(ItemID.Gel, 5).AddIngredient(ItemID.Wood, 10).AddTile(TileID.WorkBenches).Register();
}

public class SampleBolt : ModProjectile
{
	public override string Texture => $"Terraria/Images/Projectile_{ProjectileID.GreenLaser}";

	public override void SetDefaults() {
		Projectile.width = Projectile.height = 8;
		Projectile.friendly = true;
		Projectile.DamageType = DamageClass.Magic;
		Projectile.timeLeft = 180;
	}

	public override void OnHitNPC(NPC target, NPC.HitInfo hit, int damageDone) => target.AddBuff(ModContent.BuffType<SampleMark>(), 300);
}

public class SampleMark : ModBuff
{
	public override string Texture => $"Terraria/Images/Buff_{BuffID.OnFire}";
}

public class SampleCharm : ModItem
{
	public override string Texture => $"Terraria/Images/Item_{ItemID.BandofRegeneration}";

	public override void SetDefaults() {
		Item.width = Item.height = 24;
		Item.accessory = true;
		Item.defense = 7;
	}

	public override void UpdateAccessory(Player player, bool hideVisual) => player.GetModPlayer<SamplePlayer>().Charm = true;
}
