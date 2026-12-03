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
        var env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Sky,
            Sky = new Sky { SkyMaterial = new ProceduralSkyMaterial() },
            AmbientLightSource = Godot.Environment.AmbientSource.Sky,
            TonemapMode = Godot.Environment.ToneMapper.Filmic,
            FogEnabled = true,
            FogDensity = 0.004f,
            FogSkyAffect = 0.2f,
            FogLightColor = new Color(0.62f, 0.66f, 0.7f),
        };
        AddChild(new WorldEnvironment { Environment = env });
        AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-50, 30, 0), ShadowEnabled = true });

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

        var ground = new Color(0.33f, 0.36f, 0.28f);
        var concrete = new Color(0.55f, 0.53f, 0.5f);
        var crate = new Color(0.45f, 0.42f, 0.36f);
        Box(new Vector3(0, -0.5f, 0), new Vector3(MapHalf * 2, 1, MapHalf * 2), ground);
        // Paredes del borde
        Box(new Vector3(0, 2, -MapHalf), new Vector3(MapHalf * 2, 4, 1), concrete);
        Box(new Vector3(0, 2, MapHalf), new Vector3(MapHalf * 2, 4, 1), concrete);
        Box(new Vector3(-MapHalf, 2, 0), new Vector3(1, 4, MapHalf * 2), concrete);
        Box(new Vector3(MapHalf, 2, 0), new Vector3(1, 4, MapHalf * 2), concrete);

        var rng = new RandomNumberGenerator { Seed = 1234 };
        // Edificios: cuatro paredes con una abertura.
        for (int i = 0; i < 7; i++)
        {
            var c = new Vector3(rng.RandfRange(-35, 35), 0, rng.RandfRange(-35, 35));
            if (NearExtract(c, 14)) continue;
            float w = rng.RandfRange(8, 14), d = rng.RandfRange(8, 14), h = 3.5f;
            Box(c + new Vector3(0, h / 2, -d / 2), new Vector3(w, h, 0.4f), concrete);
            Box(c + new Vector3(-w / 2, h / 2, 0), new Vector3(0.4f, h, d), concrete);
            Box(c + new Vector3(w / 2, h / 2, 0), new Vector3(0.4f, h, d), concrete);
            // pared de enfrente con puerta en el medio
            float side = (w - 2.4f) / 2;
            Box(c + new Vector3(-w / 2 + side / 2, h / 2, d / 2), new Vector3(side, h, 0.4f), concrete);
            Box(c + new Vector3(w / 2 - side / 2, h / 2, d / 2), new Vector3(side, h, 0.4f), concrete);
        }
        // Cobertura suelta
        for (int i = 0; i < 70; i++)
        {
            var size = new Vector3(rng.RandfRange(1, 4), rng.RandfRange(1, 2.5f), rng.RandfRange(1, 4));
            var pos = new Vector3(rng.RandfRange(-46, 46), size.Y / 2, rng.RandfRange(-46, 46));
            if (NearExtract(pos, 7)) continue;
            Box(pos, size, crate);
        }

        foreach (var e in Raid.Extracts) ExtractMarker(e);
    }

    static bool NearExtract(Vector3 p, float r)
    {
        foreach (var e in Raid.Extracts)
            if (new Vector2(p.X - e.X, p.Z - e.Z).Length() < r) return true;
        return false;
    }

    void Box(Vector3 pos, Vector3 size, Color color)
    {
        var body = new StaticBody3D { Position = pos };
        body.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = size } });
        body.AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = size },
            MaterialOverride = new StandardMaterial3D { AlbedoColor = color },
        });
        _nav.AddChild(body);
    }

    void ExtractMarker(Vector3 at)
    {
        var mat = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.2f, 1f, 0.4f, 0.18f),
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 4, BottomRadius = 4, Height = 6, Material = mat },
            Position = at + new Vector3(0, 3, 0),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });
        AddChild(new OmniLight3D { Position = at + new Vector3(0, 3, 0), LightColor = new Color(0.3f, 1, 0.5f), OmniRange = 9, LightEnergy = 1.5f });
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
        _status = new Label();
        box.AddChild(_status);
        var layer = new CanvasLayer { Layer = 2 };
        layer.AddChild(_menu);
        AddChild(layer);
        _menu.Position -= new Vector2(160, 120);
    }
}
