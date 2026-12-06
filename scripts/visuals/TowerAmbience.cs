using Godot;

public partial class TowerAmbience : Node2D
{
    [Export] public float FirstFlightDelay { get; set; } = 3f;

    private Node2D _flock;
    private Timer _flightTimer;

    public override void _Ready()
    {
        _flock = GetNode<Node2D>("Flock");
        _flightTimer = GetNode<Timer>("FlightTimer");
        _flightTimer.Timeout += FlyAcrossTower;
        GetNode<AnimatedSprite2D>("EastFlag").SetFrameAndProgress(2, 0.35f);
        _flightTimer.Start(FirstFlightDelay);
    }

    private void FlyAcrossTower()
    {
        bool fliesRight = GD.Randf() < 0.5f;
        var left = new Vector2(0, (float)GD.RandRange(45.0, 90.0));
        var right = new Vector2(1440, (float)GD.RandRange(61.0, 121.0));
        _flock.Position = fliesRight ? left : right;
        _flock.Scale = new Vector2(fliesRight ? 1 : -1, 1);
        _flock.Show();

        var flight = CreateTween();
        flight.TweenProperty(_flock, "position", fliesRight ? right : left, GD.RandRange(5.5, 7.5));
        flight.Finished += () =>
        {
            _flock.Hide();
            _flightTimer.Start(GD.RandRange(10.0, 18.0));
        };
    }
}
