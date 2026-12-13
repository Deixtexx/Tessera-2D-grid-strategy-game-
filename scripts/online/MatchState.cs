using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace Tessera.Online;

internal static class MatchState
{
	public static string Fingerprint(Grid grid)
	{
		using var buffer = new MemoryStream();
		using var writer = new BinaryWriter(buffer);
		var turns = grid.TurnManager;
		writer.Write(grid.MapWidth);
		writer.Write(grid.MapHeight);
		writer.Write((int)turns.CurrentTeam);
		writer.Write(turns.CurrentAP);
		writer.Write(turns.GetGold(UnitData.Faction.Player));
		writer.Write(turns.GetGold(UnitData.Faction.Enemy));
		writer.Write(grid.BattleEnded);

		var units = grid.UnitManager.GetAllUnits();
		writer.Write(units.Count);
		foreach (var unit in units.OrderBy(unit => unit.GridPosition.Y).ThenBy(unit => unit.GridPosition.X))
			unit.WriteMatchState(writer);

		var buildings = grid.Buildings.GetPlacedBuildings()
			.OrderBy(building => building.Footprint.Position.Y).ThenBy(building => building.Footprint.Position.X)
			.ToArray();
		writer.Write(buildings.Length);
		foreach (var building in buildings)
		{
			writer.Write(building.Data.ResourcePath);
			writer.Write((int)building.Team);
			writer.Write(building.IsMainBuilding);
			writer.Write(building.Footprint.Position.X);
			writer.Write(building.Footprint.Position.Y);
			writer.Write(building.Footprint.Size.X);
			writer.Write(building.Footprint.Size.Y);
			writer.Write(building.CurrentHealth);
			writer.Write(building.PotionSlot);
			writer.Write(building.PotionBrewTurnsRemaining);
		}

		writer.Flush();
		return Convert.ToHexString(SHA256.HashData(buffer.GetBuffer().AsSpan(0, (int)buffer.Length)));
	}
}
