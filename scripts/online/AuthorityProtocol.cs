namespace Tessera.Online;

// This protocol is carried over the private pipes between the relay and Godot.
internal enum AuthorityOperation { Open = 1, Apply, Close }

internal sealed record AuthorityCommand(long Id, AuthorityOperation Operation, string Match,
	int Team = 0, MatchAction Action = null);

internal sealed record AuthorityReply(long Id, bool Accepted, int Team = 0, string State = null,
	string Detail = null, bool Ended = false, int Version = RoomProtocol.Version);

internal static class AuthorityProtocol
{
	public const string ReplyPrefix = "TESSERA_AUTHORITY ";
	public const string Unavailable = "Сервер матча недоступен.";
	public const string Capacity = "Сервер занят. Попробуйте позже.";
}
