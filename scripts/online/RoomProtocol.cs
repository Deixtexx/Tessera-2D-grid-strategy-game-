using System.Text.Json;

namespace Tessera.Online;

internal enum RoomEvent { Create = 1, Join, Created, Matched, Ready, Start, Request, Applied, Rejected, Closed, Error }
internal enum ActionKind { Recruit = 1, Construct, Move, Attack, Ability, EndTurn }

internal sealed record MatchAction(ActionKind Kind, int X = 0, int Y = 0, int FromX = 0, int FromY = 0, int Slot = 0);

internal sealed record RoomMessage(RoomEvent Type, string Code = null, int Version = RoomProtocol.Version,
	MatchAction Action = null, string Detail = null);

internal static class RoomProtocol
{
	public const int Version = 1;
	public const int MaxMessageBytes = 2048;
	public const int CodeLength = 6;
	public const string CodeAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

	public static string Encode(RoomMessage message) => JsonSerializer.Serialize(message);
	public static RoomMessage Decode(string json) => JsonSerializer.Deserialize<RoomMessage>(json);

	public static bool IsCode(string code)
	{
		if (code?.Length != CodeLength) return false;
		foreach (char symbol in code)
			if (!CodeAlphabet.Contains(symbol)) return false;
		return true;
	}
}
