public enum BotDifficulty { Easy, Normal, Expert }

public static class GameSetup
{
    public static BotDifficulty Difficulty { get; set; } = BotDifficulty.Normal;

    public const string MainMenu = "res://scenes/ui/MainMenu.tscn";
    public const string BotArena = "res://scenes/levels/BotArena.tscn";
    public const string OnlineArena = "res://scenes/levels/OnlineArena.tscn";
}
