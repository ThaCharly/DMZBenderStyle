using System.Collections.Generic;
using System.Linq;
using Godot;

namespace Extraction;

/// Interfaz del cliente: HUD de la incursión y pantalla de base (stash).
/// Solo muestra; todo lo que cambia el juego va por el servidor.
public partial class Hud : CanvasLayer
{
    public static Hud I { get; private set; }

    Label _health, _clock, _prompt, _center, _invTitle, _weapon, _loadout;
    Control _scope;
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
    ProgressBar _healthBar;
    TextureRect _vignette;
    Control _dmgPivot;
    readonly List<(Control arrow, Vector3 from, double until)> _dmgArrows = new();

    public bool LobbyVisible => _lobby.Visible;
    public bool InventoryOpen => _invPanel.Visible;

    public override void _Ready()
    {
        I = this;
        var root = new Control();
        root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        root.MouseFilter = Control.MouseFilterEnum.Ignore;
        AddChild(root);

        // Mira telescópica: bordes negros con un círculo libre al centro.
        _scope = new TextureRect
        {
            Texture = ScopeTexture(),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false,
        };
        _scope.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        root.AddChild(_scope);

        _damageFlash = new ColorRect { Color = new Color(0.8f, 0, 0, 0), MouseFilter = Control.MouseFilterEnum.Ignore };
        _damageFlash.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        root.AddChild(_damageFlash);

        // Viñeta roja que crece con la vida baja.
        _vignette = new TextureRect
        {
            Texture = VignetteTexture(), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale, MouseFilter = Control.MouseFilterEnum.Ignore,
            Modulate = new Color(1, 1, 1, 0),
        };
        _vignette.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        root.AddChild(_vignette);

        // Centro de la pantalla para las flechas de daño.
        _dmgPivot = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        _dmgPivot.SetAnchorsPreset(Control.LayoutPreset.Center);
        root.AddChild(_dmgPivot);

        var cross = Centered(root, "+", 0, 0);
        _hitMarker = Centered(root, "×", 0, 0);
        _hitMarker.AddThemeColorOverride("font_color", new Color(1, 0.3f, 0.3f));
        _hitMarker.AddThemeFontSizeOverride("font_size", 28);
        _hitMarker.Visible = false;
        cross.AddThemeFontSizeOverride("font_size", 20);

        _health = Corner(root, new Vector2(16, -60), Control.LayoutPreset.BottomLeft, 26);
        _healthBar = new ProgressBar { MaxValue = 100, Value = 100, ShowPercentage = false, MouseFilter = Control.MouseFilterEnum.Ignore };
        _healthBar.SetAnchorsPreset(Control.LayoutPreset.BottomLeft);
        _healthBar.Position = new Vector2(16, -22);
        _healthBar.Size = new Vector2(220, 12);
        _healthBar.OffsetTop = -22; _healthBar.OffsetBottom = -10; _healthBar.OffsetLeft = 16; _healthBar.OffsetRight = 236;
        _healthBar.AddThemeStyleboxOverride("background", new StyleBoxFlat { BgColor = new Color(0, 0, 0, 0.55f) });
        _healthBar.AddThemeStyleboxOverride("fill", new StyleBoxFlat { BgColor = new Color(0.85f, 0.85f, 0.8f) });
        root.AddChild(_healthBar);
        _weapon = Corner(root, new Vector2(-16, -84), Control.LayoutPreset.BottomRight, 24);
        _weapon.HorizontalAlignment = HorizontalAlignment.Right;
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
        invBox.AddChild(new Label { Text = "H: botiquín   R: recargar   1-5 / rueda: arma   Tab: cerrar", Modulate = new Color(1, 1, 1, 0.6f) });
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
        bool right = preset is Control.LayoutPreset.TopRight or Control.LayoutPreset.BottomRight;
        l.GrowHorizontal = right ? Control.GrowDirection.Begin : Control.GrowDirection.End;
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
        _loadout = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        box.AddChild(_loadout);
        box.AddChild(new Label
        {
            Text = "Si morís, perdés todo lo que llevás.",
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            Modulate = new Color(1, 1, 1, 0.65f),
        });
        _deploy = new Button { Text = "Entrar a la incursión", CustomMinimumSize = new Vector2(0, 48) };
        _deploy.Pressed += () => Raid.I.RequestDeployFromUi();
        box.AddChild(_deploy);
    }

    // ---------- llamado por Raid/Player ----------

    public void ShowLobby(string name, string result, string[] stash, string[] loadout)
    {
        _loadout.Text = "Vas a entrar con: " + string.Join(", ", Items.Summary(loadout).Select(l => l[..l.LastIndexOf("  (")]));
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
        foreach (var c in new Control[] { _health, _healthBar, _vignette, _dmgPivot, _clock, _prompt, _center, _weapon })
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
        _healthBar.Value = health;
        var fill = (StyleBoxFlat)_healthBar.GetThemeStylebox("fill");
        fill.BgColor = health > 50 ? new Color(0.85f, 0.85f, 0.8f) : health > 25 ? new Color(1, 0.75f, 0.25f) : new Color(0.95f, 0.2f, 0.15f);
        // Viñeta: aparece por debajo de 60 y llena por debajo de 20.
        _vignette.Modulate = new Color(1, 1, 1, Mathf.Clamp((60 - health) / 40f, 0, 1) * 0.85f);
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

    public void ShowHit(bool head)
    {
        _hitUntil = Net.Now + (head ? 0.3 : 0.15);
        _hitMarker.Modulate = head ? new Color(1, 0.85f, 0.2f) : Colors.White;
    }

    /// Flecha roja alrededor de la mira apuntando hacia donde vino el disparo.
    public void ShowDamageFrom(Vector3 from)
    {
        var holder = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        var arrow = new Polygon2D
        {
            Polygon = new[] { new Vector2(0, -175), new Vector2(-26, -148), new Vector2(26, -148) },
            Color = new Color(0.95f, 0.12f, 0.08f, 0.9f),
        };
        holder.AddChild(arrow);
        _dmgPivot.AddChild(holder);
        _dmgArrows.Add((holder, from, Net.Now + 1.6));
    }

    public void SetWeapon(string name, int mag, int magSize, int reserve, float reloading, bool scoped)
    {
        _scope.Visible = scoped;
        if (name == null) { _weapon.Text = "Sin arma"; return; }
        string ammo = reloading > 0 ? $"recargando {reloading:0.0}" : $"{mag} / {reserve}";
        _weapon.Text = $"{name}\n{ammo}";
        _weapon.Modulate = reloading <= 0 && mag == 0 ? new Color(1, 0.35f, 0.35f)
                         : reloading <= 0 && mag <= magSize / 4 ? new Color(1, 0.8f, 0.3f) : Colors.White;
    }

    static ImageTexture VignetteTexture()
    {
        const int n = 128;
        var img = Image.CreateEmpty(n, n, false, Image.Format.Rgba8);
        for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++)
        {
            float dx = (x + 0.5f) / n * 2 - 1, dy = (y + 0.5f) / n * 2 - 1;
            float r = Mathf.Sqrt(dx * dx + dy * dy) / 1.414f;
            img.SetPixel(x, y, new Color(0.45f, 0, 0, Mathf.SmoothStep(0.45f, 1f, r)));
        }
        return ImageTexture.CreateFromImage(img);
    }

    static ImageTexture ScopeTexture()
    {
        const int n = 256;
        var img = Image.CreateEmpty(n, n, false, Image.Format.Rgba8);
        for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++)
        {
            float dx = x - n / 2f, dy = y - n / 2f, r = Mathf.Sqrt(dx * dx + dy * dy) / (n / 2f);
            bool line = (Mathf.Abs(dx) < 0.6f || Mathf.Abs(dy) < 0.6f) && r < 0.9f;
            float a = r < 0.9f ? (line ? 0.85f : 0) : r < 0.93f ? 1 : 1;
            img.SetPixel(x, y, new Color(0, 0, 0, a));
        }
        return ImageTexture.CreateFromImage(img);
    }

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
        var cam = GetViewport().GetCamera3D();
        for (int i = _dmgArrows.Count - 1; i >= 0; i--)
        {
            var (arrow, from, until) = _dmgArrows[i];
            double left = until - Net.Now;
            if (left <= 0 || cam == null) { arrow.QueueFree(); _dmgArrows.RemoveAt(i); continue; }
            // Ángulo en el plano horizontal relativo a hacia dónde mira la cámara.
            var to = cam.GlobalTransform.AffineInverse() * from;
            arrow.Rotation = Mathf.Atan2(to.X, -to.Z);
            arrow.Modulate = new Color(1, 1, 1, Mathf.Min(1, (float)left / 0.6f));
        }
        var c = _damageFlash.Color;
        _damageFlash.Color = c with { A = Mathf.MoveToward(c.A, 0, (float)delta * 1.2f) };
        for (int i = _feedItems.Count - 1; i >= 0; i--)
            if (Net.Now > _feedItems[i].until) { _feedItems[i].label.QueueFree(); _feedItems.RemoveAt(i); }
    }
}
