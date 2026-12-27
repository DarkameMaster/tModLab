using System;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;

namespace BuggyMod;

public class BuggyMod : Mod { }

/// <summary>Bug: the charge is saved under one name and read under another.</summary>
public class BuggyPlayer : ModPlayer
{
	public int Charge;
	public override void SaveData(TagCompound tag) => tag["charge"] = Charge;
	public override void LoadData(TagCompound tag) => Charge = tag.GetInt("Charge");
}

/// <summary>Bug: the class was never given a damage number, so it does nothing.</summary>
public class HarmlessSword : ModItem
{
	public override string Texture => $"Terraria/Images/Item_{ItemID.CopperBroadsword}";
	public override void SetDefaults() {
		Item.width = Item.height = 32;
		Item.useTime = Item.useAnimation = 20;
		Item.useStyle = ItemUseStyleID.Swing;
	}
}

/// <summary>Bug: a null reference that the game hides. The player only sees an item that does nothing.</summary>
public class CrashingStaff : ModItem
{
	int[] charges;
	public override string Texture => $"Terraria/Images/Item_{ItemID.DiamondStaff}";
	public override void SetDefaults() {
		Item.width = Item.height = 32;
		Item.useTime = Item.useAnimation = 20;
		Item.useStyle = ItemUseStyleID.Shoot;
	}
	public override bool? UseItem(Player player) {
		charges[0]++;
		return true;
	}
}

/// <summary>Not a bug: it throws, but it handles its own exception.</summary>
public class CarefulRod : ModItem
{
	public override string Texture => $"Terraria/Images/Item_{ItemID.AmethystStaff}";
	public override void SetDefaults() {
		Item.width = Item.height = 32;
		Item.useTime = Item.useAnimation = 20;
		Item.useStyle = ItemUseStyleID.Shoot;
	}
	public override bool? UseItem(Player player) {
		try {
			int.Parse("not a number");
		}
		catch (FormatException) { }
		return true;
	}
}

/// <summary>Bug: an endless loop.</summary>
public class FreezingBell : ModItem
{
	public override string Texture => $"Terraria/Images/Item_{ItemID.Bell}";
	public override void SetDefaults() {
		Item.width = Item.height = 32;
		Item.useTime = Item.useAnimation = 20;
		Item.useStyle = ItemUseStyleID.HoldUp;
	}
	public override bool? UseItem(Player player) {
		while (player.active)
			System.Threading.Thread.Sleep(1);
		return true;
	}
}

/// <summary>Bug: it takes the whole game down.</summary>
public class DeadlyHorn : ModItem
{
	public override string Texture => $"Terraria/Images/Item_{ItemID.Bell}";
	public override void SetDefaults() {
		Item.width = Item.height = 32;
		Item.useTime = Item.useAnimation = 20;
		Item.useStyle = ItemUseStyleID.HoldUp;
	}
	public override bool? UseItem(Player player) {
		Environment.FailFast("BuggyMod does this on purpose");
		return true;
	}
}
