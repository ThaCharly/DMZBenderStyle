using Godot;

namespace Extraction;

/// Arranque, menú, mapa y conexión ENet. Las reglas de la partida están en Raid.
/// Argumentos (después de --):  --server        servidor dedicado
///                              --host          crear partida y jugar (sin menú)
///                              --join=IP       entrar directo
///                              --screenshot=RUTA[@S]  guarda una captura a los S segundos (8) y sale (pruebas)
///                              --name=NOMBRE   nombre del jugador (y de su stash)
///                              --test-bot      el jugador propio entra y camina solo (pruebas)
///                              --test-combat   (servidor) pone un bot cerca de cada jugador que entra
///                              --test-lag=MS   retrasa los envíos del cliente (pruebas)
public partial class Main : Node
{
    public const int Port = 7777;
    const int MaxPlayers = 16;
    const float MapHalf = 50f;

    Control _menu;
    LineEdit _ipEdit, _nameEdit;
    Label _status;
    Raid _raid;

    public override void _Ready()
    {
        _raid = GetNode<Raid>("Raid");
        SetupInput();
        AddChild(new Graphics());
        BuildLevel();
        BuildMenu();
        AddChild(new Hud());
        string join = null;
        bool server = false, host = false;
        foreach (var arg in OS.GetCmdlineUserArgs())
        {
            if (arg == "--server") server = true;
            else if (arg == "--host") host = true;
            else if (arg.StartsWith("--screenshot=")) Screenshot(arg["--screenshot=".Length..]);
            else if (arg.StartsWith("--join=")) join = arg["--join=".Length..];
            else if (arg.StartsWith("--name=")) _nameEdit.Text = arg["--name=".Length..];
            else if (arg == "--test-combat") Raid.TestCombat = true;
            else if (arg == "--test-bot") { Player.TestBot = true; Raid.TestBot = true; }
            else if (arg.StartsWith("--test-lag=")) Player.TestLagMs = arg["--test-lag=".Length..].ToInt();
            else if (arg.StartsWith("--vista=")) View(arg["--vista=".Length..].ToInt());
        }
        if (server || host) StartServer(host);
        else if (join != null) Join(join);
    }

    // ---------- red ----------

    public void StartServer(bool withLocalPlayer)
    {
        var peer = new ENetMultiplayerPeer();
        var err = peer.CreateServer(Port, MaxPlayers);
        if (err != Error.Ok)
        {
            _status.Text = $"No pude abrir el puerto {Port} ({err})";
            return;
        }
        Multiplayer.MultiplayerPeer = peer;
        Multiplayer.PeerConnected += id => GD.Print("[net] conectado: ", id);
        Multiplayer.PeerDisconnected += id => _raid.OnPeerLeft(id);
        BakeNavigation();
        _menu.Hide();
        GD.Print("[net] servidor en puerto ", Port);
        if (withLocalPlayer) _raid.Register(_nameEdit.Text);
    }

    public void Join(string ip)
    {
        var peer = new ENetMultiplayerPeer();
        var err = peer.CreateClient(ip, Port);
        if (err != Error.Ok)
        {
            _status.Text = $"Error: {err}";
            return;
        }
        Multiplayer.MultiplayerPeer = peer;
        _status.Text = $"Conectando a {ip}...";
        Multiplayer.ConnectedToServer += () =>
        {
            _menu.Hide();
            GD.Print("[net] unido como ", Multiplayer.GetUniqueId());
            _raid.RpcId(1, Raid.MethodName.Register, _nameEdit.Text);
        };
        Multiplayer.ConnectionFailed += () => _status.Text = "No se pudo conectar";
        Multiplayer.ServerDisconnected += () =>
        {
            Input.MouseMode = Input.MouseModeEnum.Visible;
            _status.Text = "Se cayó el servidor";
            _menu.Show();
        };
    }

    /// Cámara fija para comparar calidades (sin partida).
    void View(int n)
    {
        _menu.Hide();
        var spots = new[]
        {
            (new Vector3(-3, 1.7f, 30), new Vector3(-8, 2f, 10)),    // calle hacia las casas
            (new Vector3(30, 14f, 35), new Vector3(0, 0, 0)),        // vista alta del pueblo
            (new Vector3(-11, 1.6f, 9.5f), new Vector3(-13, 1.2f, 14)),  // entrando a una casa
            (new Vector3(-36, 1.7f, 0), new Vector3(-20, 3f, -20)),  // galpón y árboles
            (new Vector3(-20, 1.7f, -30), new Vector3(-14.3f, 2.5f, -21.8f)), // contra el sol (atardecer)
        };
        if (n == 9)
        {
            // Galería de armas, vistas de costado (caño hacia la izquierda = -Z de la cámara girada).
            int k = 0;
            foreach (var w in new[] { "pistola", "subfusil", "escopeta", "rifle", "tirador" })
            {
                var g = Player.GunModel(Weapons.Get(w), true);
                g.Scale = Vector3.One * 1.5f;
                g.Position = new Vector3(0, 2 + k * 0.7f, -3);
                g.RotationDegrees = new Vector3(0, -90, 0);
                AddChild(g);
                k++;
            }
            var gc = new Camera3D { Fov = 50, Current = true };
            AddChild(gc);
            gc.LookAtFromPosition(new Vector3(0, 3.4f, 1.5f), new Vector3(0, 3.4f, -3));
            return;
        }
        var (from, to) = spots[n % spots.Length];
        var cam = new Camera3D { Fov = 80, Current = true };
        AddChild(cam);
        cam.LookAtFromPosition(from, to);
    }

    async void Screenshot(string arg)
    {
        // RUTA o RUTA@SEGUNDOS
        var parts = arg.Split('@');
        string path = parts[0];
        double secs = parts.Length > 1 ? parts[1].ToFloat() : 8;
        await ToSignal(GetTree().CreateTimer(secs), SceneTreeTimer.SignalName.Timeout);
        GetViewport().GetTexture().GetImage().SavePng(path);
        GD.Print("[test] captura en ", path);
        GetTree().Quit();
    }

    // ---------- entrada ----------

    static void SetupInput()
    {
        var keys = new System.Collections.Generic.Dictionary<string, Key>
        {
            ["forward"] = Key.W, ["back"] = Key.S, ["left"] = Key.A, ["right"] = Key.D,
            ["jump"] = Key.Space, ["sprint"] = Key.Shift,
            ["interact"] = Key.E, ["medkit"] = Key.H, ["inventory"] = Key.Tab, ["reload"] = Key.R,
            ["weapon_1"] = Key.Key1, ["weapon_2"] = Key.Key2, ["weapon_3"] = Key.Key3,
            ["weapon_4"] = Key.Key4, ["weapon_5"] = Key.Key5,
        };
        foreach (var (action, key) in keys)
        {
            if (InputMap.HasAction(action)) continue;
            InputMap.AddAction(action);
            InputMap.ActionAddEvent(action, new InputEventKey { PhysicalKeycode = key });
        }
        var buttons = new System.Collections.Generic.Dictionary<string, MouseButton>
        {
            ["shoot"] = MouseButton.Left, ["aim"] = MouseButton.Right,
            ["weapon_next"] = MouseButton.WheelDown, ["weapon_prev"] = MouseButton.WheelUp,
        };
        foreach (var (action, button) in buttons)
        {
            if (InputMap.HasAction(action)) continue;
            InputMap.AddAction(action);
            InputMap.ActionAddEvent(action, new InputEventMouseButton { ButtonIndex = button });
        }
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e.IsActionPressed("ui_cancel"))
            Input.MouseMode = Input.MouseModeEnum.Visible;
        else if (e is InputEventMouseButton { Pressed: true } && !_menu.Visible && !Hud.I.LobbyVisible)
            Input.MouseMode = Input.MouseModeEnum.Captured;
    }

    // ---------- mapa ----------
    // Se genera igual en todos los equipos (semilla fija). Va adentro de una
    // NavigationRegion3D para que el servidor hornee el navmesh de los bots.

    NavigationRegion3D _nav;

    void BuildLevel()
    {
        Graphics.I.BuildWorld(this);

        _nav = new NavigationRegion3D
        {
            NavigationMesh = new NavigationMesh
            {
                AgentRadius = 0.5f,
                AgentHeight = 2f,
                AgentMaxClimb = 0.25f,
                GeometryParsedGeometryType = NavigationMesh.ParsedGeometryType.StaticColliders,
            },
        };
        AddChild(_nav);

        var ground = Village.Ground;
        // Borde del mapa: empalizada de tablones.
        var concrete = Graphics.Tex("Planks037A", 2f, new Color(0.8f, 0.75f, 0.7f));
        Box(new Vector3(0, -0.5f, 0), new Vector3(MapHalf * 2, 1, MapHalf * 2), ground);
        // Paredes del borde
        Box(new Vector3(0, 2, -MapHalf), new Vector3(MapHalf * 2, 4, 1), concrete);
        Box(new Vector3(0, 2, MapHalf), new Vector3(MapHalf * 2, 4, 1), concrete);
        Box(new Vector3(-MapHalf, 2, 0), new Vector3(1, 4, MapHalf * 2), concrete);
        Box(new Vector3(MapHalf, 2, 0), new Vector3(1, 4, MapHalf * 2), concrete);

        var rng = new RandomNumberGenerator { Seed = 1234 };
        var deco = new Node3D { Name = "Deco" };
        AddChild(deco);
        new Village(_nav, deco, rng, MapHalf).Build();

        foreach (var e in Raid.Extracts) ExtractMarker(e);
    }

    static bool NearExtract(Vector3 p, float r)
    {
        foreach (var e in Raid.Extracts)
            if (new Vector2(p.X - e.X, p.Z - e.Z).Length() < r) return true;
        return false;
    }

    void Box(Vector3 pos, Vector3 size, Material material)
    {
        var body = new StaticBody3D { Position = pos };
        body.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = size } });
        body.AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = size },
            MaterialOverride = material,
        });
        _nav.AddChild(body);
    }

    void ExtractMarker(Vector3 at)
    {
        // Bengala verde: anillo en el piso y una columna de luz fina que se ve de lejos.
        var ring = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.3f, 1f, 0.45f),
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            EmissionEnabled = true, Emission = new Color(0.3f, 1f, 0.45f), EmissionEnergyMultiplier = 2f,
        };
        AddChild(new MeshInstance3D
        {
            Mesh = new TorusMesh { InnerRadius = 3.85f, OuterRadius = 4f, Rings = 64 },
            MaterialOverride = ring,
            Position = at + new Vector3(0, 0.03f, 0),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });
        var beam = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.35f, 1f, 0.5f, 0.35f),
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            BlendMode = BaseMaterial3D.BlendModeEnum.Add,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            ProximityFadeEnabled = true, ProximityFadeDistance = 1f,
            DistanceFadeMode = BaseMaterial3D.DistanceFadeModeEnum.PixelAlpha,
            DistanceFadeMinDistance = 6f, DistanceFadeMaxDistance = 20f,
        };
        AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.15f, BottomRadius = 0.5f, Height = 40, Material = beam },
            Position = at + new Vector3(0, 20, 0),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });
        AddChild(new OmniLight3D { Position = at + new Vector3(0, 1.5f, 0), LightColor = new Color(0.3f, 1, 0.5f), OmniRange = 8, LightEnergy = 1.2f });
        AddChild(new Label3D
        {
            Text = "EXTRACCIÓN",
            Position = at + new Vector3(0, 7, 0),
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            FontSize = 96,
            PixelSize = 0.01f,
            Modulate = new Color(0.4f, 1, 0.6f),
            NoDepthTest = true,
        });
    }

    void BakeNavigation()
    {
        _nav.BakeNavigationMesh(false);
        GD.Print($"[nav] navmesh con {_nav.NavigationMesh.GetPolygonCount()} polígonos");
    }

    // ---------- menú ----------

    void BuildMenu()
    {
        _menu = new PanelContainer();
        _menu.SetAnchorsPreset(Control.LayoutPreset.Center);
        var box = new VBoxContainer { CustomMinimumSize = new Vector2(320, 0) };
        _menu.AddChild(box);
        box.AddChild(new Label { Text = "EXTRACTION", HorizontalAlignment = HorizontalAlignment.Center });
        box.AddChild(new Label { Text = "Nombre (es tu stash):" });
        _nameEdit = new LineEdit { Text = System.Environment.UserName, MaxLength = 16 };
        box.AddChild(_nameEdit);
        var host = new Button { Text = "Crear partida (host)" };
        host.Pressed += () => StartServer(true);
        box.AddChild(host);
        box.AddChild(new Label { Text = "IP del host:" });
        _ipEdit = new LineEdit { Text = "127.0.0.1" };
        box.AddChild(_ipEdit);
        var join = new Button { Text = "Unirse" };
        join.Pressed += () => Join(_ipEdit.Text);
        box.AddChild(join);
        box.AddChild(new Label { Text = "Calidad gráfica (F2 en juego, F3 FPS):" });
        var quality = new OptionButton();
        foreach (Graphics.Quality q in System.Enum.GetValues<Graphics.Quality>()) quality.AddItem(Graphics.Name(q), (int)q);
        quality.Selected = (int)Graphics.I.Current;
        quality.ItemSelected += idx => Graphics.I.Apply((Graphics.Quality)(int)idx);
        box.AddChild(quality);
        box.AddChild(new Label { Text = "Antialiasing:" });
        var aa = new OptionButton();
        foreach (Graphics.AntiAlias a in System.Enum.GetValues<Graphics.AntiAlias>()) aa.AddItem(Graphics.Name(a), (int)a);
        aa.Selected = (int)Graphics.I.Aa;
        aa.ItemSelected += idx => Graphics.I.SetAntiAlias((Graphics.AntiAlias)(int)idx);
        box.AddChild(aa);
        _status = new Label();
        box.AddChild(_status);
        var layer = new CanvasLayer { Layer = 2 };
        layer.AddChild(_menu);
        AddChild(layer);
        _menu.Position -= new Vector2(160, 120);
    }
}
