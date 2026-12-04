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
            (new Vector3(-30, 1.7f, 22), new Vector3(10, 1.2f, -10)),
            (new Vector3(28, 2.2f, -20), new Vector3(-5, 1f, 10)),
            (new Vector3(0, 9f, 46), new Vector3(0, 0, 0)),
            (new Vector3(-10, 1.7f, 10), new Vector3(20, 3f, -20)),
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

        var ground = Graphics.Material(Graphics.Surface.Ground, new Color(0.36f, 0.33f, 0.26f));
        var concrete = Graphics.Material(Graphics.Surface.Concrete, new Color(0.5f, 0.46f, 0.4f));
        var wood = Graphics.Material(Graphics.Surface.Wood, new Color(0.42f, 0.32f, 0.22f));
        var metal = Graphics.Material(Graphics.Surface.Metal, new Color(0.36f, 0.38f, 0.36f));
        Box(new Vector3(0, -0.5f, 0), new Vector3(MapHalf * 2, 1, MapHalf * 2), ground);
        // Paredes del borde
        Box(new Vector3(0, 2, -MapHalf), new Vector3(MapHalf * 2, 4, 1), concrete);
        Box(new Vector3(0, 2, MapHalf), new Vector3(MapHalf * 2, 4, 1), concrete);
        Box(new Vector3(-MapHalf, 2, 0), new Vector3(1, 4, MapHalf * 2), concrete);
        Box(new Vector3(MapHalf, 2, 0), new Vector3(1, 4, MapHalf * 2), concrete);

        var rng = new RandomNumberGenerator { Seed = 1234 };
        // Granja: edificios de Quaternius sin pisarse entre sí ni las extracciones.
        var used = new System.Collections.Generic.List<(Vector2 p, float r)>();
        bool Free(Vector3 p, float r)
        {
            if (NearExtract(p, r + 6) || Mathf.Abs(p.X) > MapHalf - r - 2 || Mathf.Abs(p.Z) > MapHalf - r - 2) return false;
            foreach (var u in used) if (u.p.DistanceTo(new Vector2(p.X, p.Z)) < u.r + r + 3) return false;
            return true;
        }
        Vector3? Spot(float r)
        {
            for (int t = 0; t < 60; t++)
            {
                var c = new Vector3(rng.RandfRange(-44, 44), 0, rng.RandfRange(-44, 44));
                if (Free(c, r)) { used.Add((new Vector2(c.X, c.Z), r)); return c; }
            }
            return null;
        }
        var buildings = new (string path, float h, float r)[]
        {
            ("granja/BigBarn.fbx", 10, 9), ("granja/Barn.fbx", 8, 7), ("granja/OpenBarn.fbx", 6.5f, 6),
            ("granja/SmallBarn.fbx", 5.5f, 5), ("granja/Silo_House.fbx", 13, 6), ("granja/Silo.fbx", 12, 3.5f),
            ("granja/WaterTower.fbx", 14, 3), ("granja/TowerWindmill.fbx", 16, 5), ("granja/Windmill.fbx", 12, 4),
            ("granja/Barn.fbx", 8, 7), ("granja/OpenBarn.fbx", 6.5f, 6), ("granja/SmallBarn.fbx", 5.5f, 5),
            ("granja/ChickenCoop.fbx", 2.6f, 2.5f), ("granja/Well.fbx", 2.2f, 1.5f), ("granja/ChickenCoop.fbx", 2.6f, 2.5f),
        };
        foreach (var (path, h, r) in buildings)
            if (Spot(r) is Vector3 c)
                Models.Place(_nav, path, h, c, rng.RandiRange(0, 3) * 90 + rng.RandfRange(-8, 8), Models.Collision.Mesh);

        // Cobertura suelta: cajones de madera y contenedores.
        for (int i = 0; i < 40; i++)
        {
            var size = new Vector3(rng.RandfRange(1, 3), rng.RandfRange(1, 2.2f), rng.RandfRange(1, 3));
            var pos = new Vector3(rng.RandfRange(-46, 46), size.Y / 2, rng.RandfRange(-46, 46));
            if (!Free(pos, 1)) continue;
            Box(pos, size, i % 3 == 0 ? metal : wood);
        }
        // Cercos en tramos.
        for (int i = 0; i < 14; i++)
        {
            var start = new Vector3(rng.RandfRange(-44, 44), 0, rng.RandfRange(-44, 44));
            float yaw = rng.RandiRange(0, 1) * 90;
            var dir = yaw == 0 ? Vector3.Right : Vector3.Forward;
            int n = rng.RandiRange(2, 5);
            for (int k = 0; k < n; k++)
            {
                var p2 = start + dir * k * 4f;
                if (!Free(p2, 0.5f)) break;
                Models.Place(_nav, rng.Randf() < 0.5f ? "granja/Fence.fbx" : "granja/Fence2.fbx", 4f, p2, yaw, Models.Collision.Box, byLength: true);
            }
        }
        // Rocas (sólidas), árboles (tronco sólido) y arbustos (se atraviesan).
        for (int i = 0; i < 25; i++)
            if (Spot(1.5f) is Vector3 c)
                Models.Place(_nav, $"naturaleza/Rock{rng.RandiRange(1, 3)}.fbx", rng.RandfRange(0.8f, 2.4f), c, rng.RandfRange(0, 360), Models.Collision.Mesh);
        for (int i = 0; i < 45; i++)
            if (Spot(1.2f) is Vector3 c)
            {
                Models.Place(this, $"naturaleza/Tree{rng.RandiRange(1, 4)}.fbx", rng.RandfRange(6, 11), c, rng.RandfRange(0, 360), Models.Collision.None);
                var trunk = new StaticBody3D { Position = c + new Vector3(0, 1.5f, 0) };
                trunk.AddChild(new CollisionShape3D { Shape = new CylinderShape3D { Radius = 0.35f, Height = 3 } });
                _nav.AddChild(trunk);
            }
        for (int i = 0; i < 70; i++)
        {
            var c = new Vector3(rng.RandfRange(-47, 47), 0, rng.RandfRange(-47, 47));
            if (NearExtract(c, 5)) continue;
            Models.Place(this, $"naturaleza/Bush{rng.RandiRange(1, 3)}.fbx", rng.RandfRange(0.8f, 1.6f), c, rng.RandfRange(0, 360), Models.Collision.None);
        }
        for (int i = 0; i < 8; i++)
            if (Spot(0.5f) is Vector3 c)
                Models.Place(_nav, i % 2 == 0 ? "calle/Streetlight_Single.fbx" : "calle/Sign_Stop.fbx", i % 2 == 0 ? 6 : 2.6f, c, rng.RandfRange(0, 360), Models.Collision.Box);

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
