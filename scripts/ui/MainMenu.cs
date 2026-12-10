using Godot;
using System;

public partial class MainMenu : Control
{
    [Export] public Texture2D Gear { get; set; }
    [Export] public PackedScene Catalogue { get; set; }

    private const string SettingsPath = "user://tessera-settings.cfg";
    private readonly ConfigFile _settings = new();
    private VBoxContainer _content;
    private Button _settingsButton;
    private Button _firstButton;
    private OnlineSession _online;
    private string _relayInput;
    private string _invitationInput = "";
    private bool _onlinePage;
    private bool _onHome;
    private bool _starting;

    public override void _Ready()
    {
        GetWindow().Title = "Tessera";
        _content = GetNode<VBoxContainer>("Center/Stack/Card/Margin/Content");
        _online = GetNode<OnlineSession>("/root/OnlineSession");
        _online.Changed += OnOnlineChanged;
        _relayInput = _online.Relay ?? OnlineSession.DefaultRelay;
        _settingsButton = GetNode<Button>("Settings");
        _settingsButton.Icon = Gear;
        if (Gear == null) _settingsButton.Text = "⚙";
        _settingsButton.Pressed += ShowSettings;
        AnimateButton(_settingsButton);

        _settings.Load(SettingsPath);
        ApplyVolume((double)_settings.GetValue("audio", "volume", 0.8));
        if ((bool)_settings.GetValue("display", "fullscreen", false))
            GetWindow().Mode = Window.ModeEnum.Fullscreen;
        if (_online.Notice != null) ShowOnline();
        else ShowHome();
    }

    public override void _ExitTree()
    {
        if (IsInstanceValid(_online)) _online.Changed -= OnOnlineChanged;
    }

    public override void _UnhandledInput(InputEvent input)
    {
        if (!_onHome && !_starting && input.IsActionPressed("ui_cancel"))
        {
            if (_onlinePage) LeaveOnline();
            else ShowHome();
            GetViewport().SetInputAsHandled();
        }
    }

    private void ShowHome()
    {
        StartPage();
        _onHome = true;
        AddButton("Играть с ботом", ShowDifficulty, primary: true);
        AddButton("Магазин", ShowShop);
        AddButton("Онлайн-режим", ShowOnline);
        AddButton("Об авторах", () => ShowInformation("Об авторах", "Разработка Tessera\nДаниил Серебров · Deixtexx"));
        RevealPage();
    }

    private void ShowOnline()
    {
        StartPage("Онлайн-режим");
        _onlinePage = true;
        _settingsButton.Hide();

        if (_online.Code != null)
        {
            var code = AddText(_online.Code);
            code.AddThemeColorOverride("font_color", new Color("#ffcb77"));
            code.AddThemeFontSizeOverride("font_size", 40);
            var status = AddText(_online.Notice);
            AddButton("Скопировать приглашение", () =>
            {
                DisplayServer.ClipboardSet(_online.Invitation);
                status.Text = "Приглашение скопировано. Ждём друга…";
            }, primary: true);
            AddButton("Закрыть комнату", LeaveOnline);
        }
        else if (_online.Connecting)
        {
            AddText(_online.Notice ?? "Подключение…");
            AddButton("Отмена", LeaveOnline);
        }
        else
        {
            AddText("Сервер комнат");
            var relay = AddInput("wss://сервер/ws", _relayInput, 350);
            relay.TextChanged += value => _relayInput = value;
            AddButton("Создать комнату", () => _online.CreateRoom(relay.Text), primary: true);
            var invite = AddInput("Код друга или приглашение", _invitationInput, 380);
            invite.TextChanged += value => _invitationInput = value;
            invite.TextSubmitted += value => _online.JoinRoom(relay.Text, value);
            AddButton("Войти по коду", () => _online.JoinRoom(relay.Text, invite.Text));
            if (!string.IsNullOrEmpty(_online.Notice))
            {
                var notice = AddText(_online.Notice);
                notice.CustomMinimumSize = new Vector2(388, 0);
                notice.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                notice.AddThemeColorOverride("font_color", new Color("#ffab92"));
            }
            AddButton("Назад", LeaveOnline);
        }

        RevealPage();
    }

    private LineEdit AddInput(string placeholder, string value, int maxLength)
    {
        var input = new LineEdit
        {
            PlaceholderText = placeholder,
            Text = value,
            MaxLength = maxLength,
            CustomMinimumSize = new Vector2(388, 48),
            ClearButtonEnabled = true
        };
        _content.AddChild(input);
        return input;
    }

    private void OnOnlineChanged()
    {
        if (_onlinePage) ShowOnline();
    }

    private void LeaveOnline()
    {
        ShowHome();
        _online.Disconnect();
    }

    private void ShowDifficulty()
    {
        StartPage("Сложность");
        AddButton("Лёгкий", () => StartMatch(BotDifficulty.Easy), "Небольшой отряд и простые атаки");
        AddButton("Средний", () => StartMatch(BotDifficulty.Normal), "Способности, лечение и более крупный отряд");
        AddButton("Эксперт", () => StartMatch(BotDifficulty.Expert), "Приоритет уязвимых целей и защита своей сферы");
        AddBack();
        RevealPage();
    }

    private void ShowShop()
    {
        StartPage("Магазин");
        AddText("Цены найма на арене");
        var catalogue = Catalogue.Instantiate<DeploymentUI>();
        var units = new GridContainer { Columns = 2 };
        units.AddThemeConstantOverride("h_separation", 14);
        units.AddThemeConstantOverride("v_separation", 8);
        _content.AddChild(units);
        foreach (var unit in catalogue.Recruits)
            AddCatalogueEntry(units, unit.RecruitDisplayName, unit.GoldCost);
        foreach (var building in catalogue.Buildings)
            AddCatalogueEntry(units, building.BuildingName, building.GoldCost);
        catalogue.Free();
        AddBack();
        RevealPage();
    }

    private static void AddCatalogueEntry(GridContainer grid, string name, int price)
    {
        var label = new Label
        {
            Text = $"{name}\n{price} зол.",
            CustomMinimumSize = new Vector2(180, 62),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        label.AddThemeColorOverride("font_color", new Color("#ffda92"));
        grid.AddChild(label);
    }

    private void ShowSettings()
    {
        StartPage("Настройки");
        var volume = (double)_settings.GetValue("audio", "volume", 0.8);
        var volumeLabel = AddText($"Громкость · {volume:P0}");
        var slider = new HSlider { MinValue = 0, MaxValue = 1, Step = 0.05, Value = volume,
            CustomMinimumSize = new Vector2(0, 38), MouseDefaultCursorShape = CursorShape.PointingHand };
        slider.ValueChanged += value =>
        {
            ApplyVolume(value);
            volumeLabel.Text = $"Громкость · {value:P0}";
            SaveSetting("audio", "volume", value);
        };
        _content.AddChild(slider);

        var fullscreen = new CheckButton
        {
            Text = "Полноэкранный режим",
            ButtonPressed = GetWindow().Mode == Window.ModeEnum.Fullscreen,
            CustomMinimumSize = new Vector2(0, 52),
            MouseDefaultCursorShape = CursorShape.PointingHand
        };
        fullscreen.Toggled += enabled =>
        {
            GetWindow().Mode = enabled ? Window.ModeEnum.Fullscreen : Window.ModeEnum.Windowed;
            SaveSetting("display", "fullscreen", enabled);
        };
        _content.AddChild(fullscreen);
        AddBack();
        RevealPage();
    }

    private void ShowInformation(string title, string message)
    {
        StartPage(title);
        AddText(message);
        AddBack();
        RevealPage();
    }

    private void StartPage(string title = null)
    {
        foreach (var child in _content.GetChildren())
        {
            _content.RemoveChild(child);
            child.QueueFree();
        }
        _onHome = false;
        _onlinePage = false;
        _firstButton = null;
        _settingsButton.Visible = title != "Настройки";
        if (title != null)
        {
            var heading = AddText(title);
            heading.AddThemeFontSizeOverride("font_size", 32);
            heading.AddThemeColorOverride("font_color", new Color("#ffcb77"));
        }
    }

    private void RevealPage()
    {
        _content.Modulate = new Color(1, 1, 1, 0.2f);
        CreateTween().TweenProperty(_content, "modulate", Colors.White, 0.16);
        _firstButton?.GrabFocus();
    }

    private Label AddText(string text)
    {
        var label = new Label { Text = text, HorizontalAlignment = HorizontalAlignment.Center };
        _content.AddChild(label);
        return label;
    }

    private void AddBack() => AddButton("Назад", ShowHome);

    private void AddButton(string label, Action selected, string tooltip = "", bool primary = false)
    {
        var button = new Button
        {
            Text = label,
            TooltipText = tooltip,
            CustomMinimumSize = new Vector2(0, primary ? 68 : 54),
            MouseDefaultCursorShape = CursorShape.PointingHand
        };
        if (primary)
        {
            button.AddThemeFontSizeOverride("font_size", 28);
            button.AddThemeColorOverride("font_color", new Color("#ffcf7e"));
        }
        if (!primary) button.AddThemeFontSizeOverride("font_size", 23);
        button.Pressed += selected;
        _content.AddChild(button);
        _firstButton ??= button;
        AnimateButton(button);
    }

    private static void AnimateButton(Button button)
    {
        Tween motion = null;
        void Animate(bool accented, float scale = 1.025f)
        {
            motion?.Kill();
            button.PivotOffset = button.Size / 2f;
            motion = button.CreateTween().SetParallel().SetTrans(Tween.TransitionType.Sine);
            motion.TweenProperty(button, "scale", Vector2.One * (accented ? scale : 1f), 0.13);
            motion.TweenProperty(button, "self_modulate", accented ? new Color(1.13f, 1.06f, 0.95f) : Colors.White, 0.13);
        }
        button.MouseEntered += () => Animate(true);
        button.MouseExited += () => Animate(button.HasFocus());
        button.FocusEntered += () => Animate(true);
        button.FocusExited += () => Animate(button.IsHovered());
        button.ButtonDown += () => Animate(true, 0.975f);
        button.ButtonUp += () => Animate(button.IsHovered() || button.HasFocus());
    }

    private void StartMatch(BotDifficulty difficulty)
    {
        if (_starting) return;
        _starting = true;
        GameSetup.Difficulty = difficulty;
        if (GetTree().ChangeSceneToFile(GameSetup.BotArena) != Error.Ok)
        {
            _starting = false;
            ShowInformation("Арена недоступна", "Не удалось запустить бой.");
        }
    }

    private static void ApplyVolume(double volume)
    {
        AudioServer.SetBusMute(0, volume <= 0);
        AudioServer.SetBusVolumeDb(0, Mathf.LinearToDb((float)Math.Max(0.001, volume)));
    }

    private void SaveSetting(string section, string key, Variant value)
    {
        _settings.SetValue(section, key, value);
        if (_settings.Save(SettingsPath) != Error.Ok)
            GD.PushWarning("Не удалось сохранить настройки Tessera.");
    }
}
