using Godot;

public partial class MessageUI : Label
{
    private Timer _timer;

    public override void _Ready()
    {
        _timer = new Timer { WaitTime = 2.0, OneShot = true };
        _timer.Timeout += HideMessage;
        AddChild(_timer);
    }

    public void ShowMessage(string message, Color? color = null)
    {
        Text = message;
        Modulate = color ?? Colors.White;
        _timer.Start();
    }

    private void HideMessage() => Modulate = new Color(1, 1, 1, 0);
}
