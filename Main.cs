using Godot;

namespace Extraction;

/// Arranque, menú, nivel de prueba y conexión ENet.
/// El servidor es la autoridad: simula a todos los jugadores.
/// Argumentos (después de --):  --server   servidor dedicado
///                              --join=IP  entrar directo
///                              --test-bot el jugador propio camina solo (pruebas)
public partial class Main : Node
{
    public const int Port = 7777;
    const int MaxPlayers = 16;
    static readonly PackedScene PlayerScene = GD.Load<PackedScene>("res://player.tscn");

    Node3D _players;
    Control _menu;
    LineEdit _ipEdit;
    Label _status;

    public override void _Ready()
    {
        _players = GetNode<Node3D>("Players");
        SetupInput();
        BuildLevel();
        BuildMenu();
        Multiplayer.PeerConnected += id => GD.Print("[net] conectado: ", id);
        foreach (var arg in OS.GetCmdlineUserArgs())
        {
            if (arg == "--server") StartServer(false);
            else if (arg.StartsWith("--join=")) Join(arg["--join=".Length..]);
            else if (arg == "--test-bot") Player.TestBot = true;
            else if (arg.StartsWith("--test-lag=")) Player.TestLagMs = arg["--test-lag=".Length..].ToInt();
        }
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
        Multiplayer.PeerConnected += AddPlayer;
        Multiplayer.PeerDisconnected += RemovePlayer;
        if (withLocalPlayer) AddPlayer(1);
        _menu.Hide();
        GD.Print("[net] servidor en puerto ", Port);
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
        };
        Multiplayer.ConnectionFailed += () => _status.Text = "No se pudo conectar";
        Multiplayer.ServerDisconnected += () =>
        {
            Input.MouseMode = Input.MouseModeEnum.Visible;
            _status.Text = "Se cayó el servidor";
            _menu.Show();
        };
    }

    void AddPlayer(long id)
    {
        var p = PlayerScene.Instantiate<Player>();
        p.Name = id.ToString();
        p.Position = SpawnPoint();
        _players.AddChild(p, true);
    }

    void RemovePlayer(long id)
    {
        _players.GetNodeOrNull(id.ToString())?.QueueFree();
    }

    public Vector3 SpawnPoint() =>
        new((float)GD.RandRange(-12.0, 12.0), 1, (float)GD.RandRange(-12.0, 12.0));

    // ---------- entrada ----------

    static void SetupInput()
    {
        var keys = new System.Collections.Generic.Dictionary<string, Key>
        {
            ["forward"] = Key.W, ["back"] = Key.S, ["left"] = Key.A, ["right"] = Key.D,
            ["jump"] = Key.Space, ["sprint"] = Key.Shift,
        };
        foreach (var (action, key) in keys)
        {
            if (InputMap.HasAction(action)) continue;
            InputMap.AddAction(action);
            InputMap.ActionAddEvent(action, new InputEventKey { PhysicalKeycode = key });
        }
        if (!InputMap.HasAction("shoot"))
        {
            InputMap.AddAction("shoot");
            InputMap.ActionAddEvent("shoot", new InputEventMouseButton { ButtonIndex = MouseButton.Left });
        }
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e.IsActionPressed("ui_cancel"))
            Input.MouseMode = Input.MouseModeEnum.Visible;
        else if (e is InputEventMouseButton { Pressed: true } && !_menu.Visible)
            Input.MouseMode = Input.MouseModeEnum.Captured;
    }

    // ---------- nivel de prueba ----------

    void BuildLevel()
    {
        var env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Sky,
            Sky = new Sky { SkyMaterial = new ProceduralSkyMaterial() },
            AmbientLightSource = Godot.Environment.AmbientSource.Sky,
            TonemapMode = Godot.Environment.ToneMapper.Filmic,
        };
        AddChild(new WorldEnvironment { Environment = env });
        AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-50, 30, 0), ShadowEnabled = true });

        Box(new Vector3(0, -0.5f, 0), new Vector3(60, 1, 60), new Color(0.35f, 0.4f, 0.3f));
        var rng = new RandomNumberGenerator { Seed = 1234 }; // mismo nivel en todos los equipos
        for (int i = 0; i < 25; i++)
        {
            var size = new Vector3(rng.RandfRange(1, 4), rng.RandfRange(1, 3), rng.RandfRange(1, 4));
            var pos = new Vector3(rng.RandfRange(-25, 25), size.Y / 2, rng.RandfRange(-25, 25));
            Box(pos, size, new Color(0.5f, 0.45f, 0.4f));
        }
    }

    void Box(Vector3 pos, Vector3 size, Color color)
    {
        AddChild(new CsgBox3D
        {
            Size = size,
            Position = pos,
            UseCollision = true,
            Material = new StandardMaterial3D { AlbedoColor = color },
        });
    }

    // ---------- menú ----------

    void BuildMenu()
    {
        _menu = new PanelContainer();
        _menu.SetAnchorsPreset(Control.LayoutPreset.Center);
        var box = new VBoxContainer { CustomMinimumSize = new Vector2(320, 0) };
        _menu.AddChild(box);
        box.AddChild(new Label { Text = "EXTRACTION", HorizontalAlignment = HorizontalAlignment.Center });
        var host = new Button { Text = "Crear partida (host)" };
        host.Pressed += () => StartServer(true);
        box.AddChild(host);
        _ipEdit = new LineEdit { Text = "127.0.0.1" };
        box.AddChild(_ipEdit);
        var join = new Button { Text = "Unirse" };
        join.Pressed += () => Join(_ipEdit.Text);
        box.AddChild(join);
        _status = new Label();
        box.AddChild(_status);
        var layer = new CanvasLayer();
        layer.AddChild(_menu);
        AddChild(layer);
        _menu.Position -= new Vector2(160, 80);
    }
}
