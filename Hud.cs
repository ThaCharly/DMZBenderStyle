using System.Collections.Generic;
using Godot;

namespace Extraction;

/// Interfaz del cliente: HUD de la incursión y pantalla de base (stash).
/// Solo muestra; todo lo que cambia el juego va por el servidor.
public partial class Hud : CanvasLayer
{
    public static Hud I { get; private set; }

    Label _health, _clock, _prompt, _center, _invTitle;
    VBoxContainer _invList, _feed;
    PanelContainer _invPanel;
    Control _lobby;
    Label _lobbyResult, _lobbyTitle, _lobbyValue;
    VBoxContainer _stashList;
    Button _deploy;
    readonly List<(Label label, double until)> _feedItems = new();
    double _hitUntil;
    Label _hitMarker;
    ColorRect _damageFlash;
    int _lastHealth = 100;

    public bool LobbyVisible => _lobby.Visible;
    public bool InventoryOpen => _invPanel.Visible;

    public override void _Ready()
    {
        I = this;
        var root = new Control();
        root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        root.MouseFilter = Control.MouseFilterEnum.Ignore;
        AddChild(root);

        _damageFlash = new ColorRect { Color = new Color(0.8f, 0, 0, 0), MouseFilter = Control.MouseFilterEnum.Ignore };
        _damageFlash.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        root.AddChild(_damageFlash);

        var cross = Centered(root, "+", 0, 0);
        _hitMarker = Centered(root, "×", 0, 0);
        _hitMarker.AddThemeColorOverride("font_color", new Color(1, 0.3f, 0.3f));
        _hitMarker.AddThemeFontSizeOverride("font_size", 28);
        _hitMarker.Visible = false;
        cross.AddThemeFontSizeOverride("font_size", 20);

        _health = Corner(root, new Vector2(16, -48), Control.LayoutPreset.BottomLeft, 26);
        _clock = Corner(root, new Vector2(-16, 16), Control.LayoutPreset.TopRight, 22);
        _clock.HorizontalAlignment = HorizontalAlignment.Right;
        _prompt = Centered(root, "", 0, 60);
        _center = Centered(root, "", 0, -120);
        _center.AddThemeFontSizeOverride("font_size", 28);

        _feed = new VBoxContainer { Position = new Vector2(16, 16), MouseFilter = Control.MouseFilterEnum.Ignore };
        root.AddChild(_feed);

        _invPanel = new PanelContainer { Visible = false };
        _invPanel.SetAnchorsPreset(Control.LayoutPreset.CenterRight);
        _invPanel.Position = new Vector2(-340, -200);
        var invBox = new VBoxContainer { CustomMinimumSize = new Vector2(320, 0) };
        _invPanel.AddChild(invBox);
        _invTitle = new Label();
        invBox.AddChild(_invTitle);
        _invList = new VBoxContainer();
        invBox.AddChild(_invList);
        invBox.AddChild(new Label { Text = "H: usar botiquín   Tab: cerrar", Modulate = new Color(1, 1, 1, 0.6f) });
        root.AddChild(_invPanel);
        SetInventory(System.Array.Empty<string>(), Raid.Capacity);

        BuildLobby(root);
        SetInRaid(false);
        _lobby.Visible = false;
    }

    static Label Centered(Control root, string text, float dx, float dy)
    {
        var l = new Label { Text = text, HorizontalAlignment = HorizontalAlignment.Center, MouseFilter = Control.MouseFilterEnum.Ignore };
        l.SetAnchorsPreset(Control.LayoutPreset.Center);
        l.GrowHorizontal = Control.GrowDirection.Both;
        l.GrowVertical = Control.GrowDirection.Both;
        l.Position += new Vector2(dx, dy);
        root.AddChild(l);
        return l;
    }

    static Label Corner(Control root, Vector2 offset, Control.LayoutPreset preset, int size)
    {
        var l = new Label { MouseFilter = Control.MouseFilterEnum.Ignore };
        l.SetAnchorsPreset(preset);
        l.GrowHorizontal = preset == Control.LayoutPreset.TopRight ? Control.GrowDirection.Begin : Control.GrowDirection.End;
        l.Position += offset;
        l.AddThemeFontSizeOverride("font_size", size);
        root.AddChild(l);
        return l;
    }

    void BuildLobby(Control root)
    {
        var bg = new ColorRect { Color = new Color(0.06f, 0.07f, 0.08f, 0.92f) };
        bg.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _lobby = bg;
        root.AddChild(bg);
        var center = new CenterContainer();
        center.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        bg.AddChild(center);
        var box = new VBoxContainer { CustomMinimumSize = new Vector2(480, 0) };
        box.AddThemeConstantOverride("separation", 10);
        center.AddChild(box);
        _lobbyTitle = new Label { HorizontalAlignment = HorizontalAlignment.Center };
        _lobbyTitle.AddThemeFontSizeOverride("font_size", 30);
        box.AddChild(_lobbyTitle);
        _lobbyResult = new Label { HorizontalAlignment = HorizontalAlignment.Center, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        _lobbyResult.AddThemeFontSizeOverride("font_size", 20);
        box.AddChild(_lobbyResult);
        box.AddChild(new HSeparator());
        _lobbyValue = new Label();
        box.AddChild(_lobbyValue);
        var scroll = new ScrollContainer { CustomMinimumSize = new Vector2(0, 260) };
        _stashList = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        scroll.AddChild(_stashList);
        box.AddChild(scroll);
        box.AddChild(new Label
        {
            Text = $"Entrás con hasta {Raid.MedkitsIn} botiquines del stash. Si morís, perdés lo que llevás.",
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            Modulate = new Color(1, 1, 1, 0.65f),
        });
        _deploy = new Button { Text = "Entrar a la incursión", CustomMinimumSize = new Vector2(0, 48) };
        _deploy.Pressed += () => Raid.I.RequestDeployFromUi();
        box.AddChild(_deploy);
    }

    // ---------- llamado por Raid/Player ----------

    public void ShowLobby(string name, string result, string[] stash)
    {
        SetInRaid(false);
        _lobby.Visible = true;
        Input.MouseMode = Input.MouseModeEnum.Visible;
        _lobbyTitle.Text = $"BASE — {name}";
        _lobbyResult.Text = result;
        _lobbyValue.Text = $"Stash: {stash.Length} objetos, valor {Items.Fmt(Items.TotalValue(stash))}";
        foreach (var c in _stashList.GetChildren()) c.QueueFree();
        var lines = Items.Summary(stash);
        if (lines.Count == 0) _stashList.AddChild(new Label { Text = "(vacío)" });
        foreach (var line in lines) _stashList.AddChild(new Label { Text = line });
        _deploy.Disabled = false;
    }

    public void HideLobby()
    {
        _lobby.Visible = false;
        SetInRaid(true);
    }

    void SetInRaid(bool inRaid)
    {
        foreach (var c in new Control[] { _health, _clock, _prompt, _center })
            c.Visible = inRaid;
        if (!inRaid) _invPanel.Visible = false;
    }

    public void SetInventory(string[] items, int capacity)
    {
        _invTitle.Text = $"Mochila {items.Length}/{capacity} — valor {Items.Fmt(Items.TotalValue(items))}";
        foreach (var c in _invList.GetChildren()) c.QueueFree();
        var lines = Items.Summary(items);
        if (lines.Count == 0) _invList.AddChild(new Label { Text = "(vacía)" });
        foreach (var line in lines) _invList.AddChild(new Label { Text = line });
    }

    public void ToggleInventory() => _invPanel.Visible = !_invPanel.Visible;

    public void SetHealth(int health)
    {
        _health.Text = $"♥ {health}";
        _health.Modulate = health > 50 ? Colors.White : health > 25 ? new Color(1, 0.8f, 0.3f) : new Color(1, 0.3f, 0.3f);
        if (health < _lastHealth) _damageFlash.Color = new Color(0.8f, 0, 0, 0.35f);
        _lastHealth = health;
    }

    public void SetClock(float secondsLeft, float extractProgress, bool inZone)
    {
        int s = Mathf.Max(0, (int)secondsLeft);
        _clock.Text = $"{s / 60:00}:{s % 60:00}";
        _clock.Modulate = s < 60 ? new Color(1, 0.4f, 0.4f) : Colors.White;
        if (inZone)
            _center.Text = $"EXTRAYENDO… {Mathf.CeilToInt(Raid.ExtractSeconds - extractProgress)}";
        else
            _center.Text = "";
    }

    public void SetPrompt(string text) => _prompt.Text = text;

    public void ShowHit() => _hitUntil = Net.Now + 0.15;

    public void AddMessage(string text)
    {
        var l = new Label { Text = text };
        l.AddThemeColorOverride("font_shadow_color", Colors.Black);
        _feed.AddChild(l);
        _feedItems.Add((l, Net.Now + 6));
        if (_feedItems.Count > 6) { _feedItems[0].label.QueueFree(); _feedItems.RemoveAt(0); }
    }

    public override void _Process(double delta)
    {
        _hitMarker.Visible = Net.Now < _hitUntil;
        var c = _damageFlash.Color;
        _damageFlash.Color = c with { A = Mathf.MoveToward(c.A, 0, (float)delta * 1.2f) };
        for (int i = _feedItems.Count - 1; i >= 0; i--)
            if (Net.Now > _feedItems[i].until) { _feedItems[i].label.QueueFree(); _feedItems.RemoveAt(i); }
    }
}
