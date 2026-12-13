using System.Text.Json;
using System.Text.Json.Serialization;
using System.Net;

namespace Tessera.Online;

internal enum RoomEvent { Create = 1, Join, Created, Matched, Ready, Start, Request, Applied, Rejected, Closed, Error }
internal enum ActionKind { Recruit = 1, Construct, Move, Attack, Ability, EndTurn, BrewPotion, ThrowPotion }

internal sealed record MatchAction(ActionKind Kind, int X = 0, int Y = 0, int FromX = 0, int FromY = 0, int Slot = 0);

internal sealed record RoomMessage([property: JsonRequired] RoomEvent Type, string Code = null,
	[property: JsonRequired] int Version = RoomProtocol.Version, MatchAction Action = null,
	string Detail = null, int Sequence = 0, string State = null);

internal static class RoomProtocol
{
	public const int Version = 5;
	public const int MaxMessageBytes = 2048;
	public const int CodeLength = 12;
	public const string CodeAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

	private static readonly JsonSerializerOptions JsonOptions = new()
	{
		MaxDepth = 5,
		UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
		DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault
	};

	public static string Encode(RoomMessage message) => JsonSerializer.Serialize(message, JsonOptions);
	public static RoomMessage Decode(string json) => JsonSerializer.Deserialize<RoomMessage>(json, JsonOptions);

	public static bool IsCode(string code)
	{
		if (code?.Length != CodeLength) return false;
		foreach (char symbol in code)
			if (!CodeAlphabet.Contains(symbol)) return false;
		return true;
	}

	public static bool IsLoopback(IPAddress address) => address != null
		&& IPAddress.IsLoopback(address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address);

	public static bool IsLoopbackLiteral(string address) =>
		IPAddress.TryParse(address, out var ip) && IsLoopback(ip);

	public static bool IsAction(MatchAction action)
	{
		if (action == null) return false;
		if (action.Kind == ActionKind.EndTurn) return action == new MatchAction(ActionKind.EndTurn);
		if ((uint)action.X >= 128 || (uint)action.Y >= 128 || (uint)action.Slot >= 128) return false;

		return action.Kind switch
		{
			ActionKind.Recruit or ActionKind.Construct => action.FromX == 0 && action.FromY == 0,
			ActionKind.Move or ActionKind.Attack or ActionKind.ThrowPotion => action.Slot == 0
				&& (uint)action.FromX < 128 && (uint)action.FromY < 128,
			ActionKind.Ability => (uint)action.FromX < 128 && (uint)action.FromY < 128,
			ActionKind.BrewPotion => action.X == 0 && action.Y == 0
				&& (uint)action.FromX < 128 && (uint)action.FromY < 128,
			_ => false
		};
	}

	public static bool IsRejection(string detail)
	{
		if (string.IsNullOrEmpty(detail) || detail.Length > 160) return false;
		foreach (char character in detail)
			if (char.IsControl(character)) return false;
		return true;
	}

	public static bool IsState(string state)
	{
		if (state?.Length != 64) return false;
		foreach (char character in state)
			if (character is not (>= '0' and <= '9' or >= 'A' and <= 'F')) return false;
		return true;
	}
}
