using Godot;

namespace Extraction;

/// Jugador en primera persona con servidor autoritativo.
/// El cliente dueño manda su entrada (teclas + mirada) al servidor;
/// el servidor mueve el cuerpo y lo replica a todos con el Sync.
public partial class Player : CharacterBody3D
{
    const float Walk = 5f, SprintSpeed = 8f, JumpSpeed = 4.8f, Sens = 0.0025f;
    const int Damage = 25;
    const float Range = 100f;
    static readonly float MaxPitch = Mathf.DegToRad(89);

    [Export] public int Health { get; set; } = 100;

    Node3D _head;
    Camera3D _camera;
    Label _hud;
    readonly float _gravity = (float)ProjectSettings.GetSetting("physics/3d/default_gravity");

    // Estado de entrada (en el servidor: lo último que mandó el dueño)
    Vector2 _inDir;
    bool _inJump, _inSprint;
    // Mirada local del dueño
    float _yaw, _pitch;

    int OwnerId => Name.ToString().ToInt();
    bool IsMine => Multiplayer.GetUniqueId() == OwnerId;

    public override void _Ready()
    {
        // El servidor (peer 1) es la autoridad de todos los jugadores.
        SetMultiplayerAuthority(1);
        _head = GetNode<Node3D>("Head");
        _camera = GetNode<Camera3D>("Head/Camera3D");
        _yaw = Rotation.Y;
        GD.Print("[net] aparece jugador ", Name, IsMine ? " (mío)" : "");
        _camera.Current = IsMine;
        if (IsMine)
        {
            GetNode<MeshInstance3D>("Body").Visible = false;
            Input.MouseMode = Input.MouseModeEnum.Captured;
            BuildHud();
        }
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (!IsMine || Input.MouseMode != Input.MouseModeEnum.Captured) return;
        if (e is InputEventMouseMotion m)
        {
            _yaw -= m.Relative.X * Sens;
            _pitch = Mathf.Clamp(_pitch - m.Relative.Y * Sens, -MaxPitch, MaxPitch);
        }
        else if (e.IsActionPressed("shoot"))
        {
            if (Multiplayer.IsServer()) ServerShoot();
            else RpcId(1, MethodName.ServerShoot);
        }
    }

    public override void _Process(double delta)
    {
        if (!IsMine) return;
        // La mirada propia se aplica al instante (no esperamos al servidor).
        Rotation = Rotation with { Y = _yaw };
        _head.Rotation = _head.Rotation with { X = _pitch };
        _hud.Text = $"Vida: {Health}";
    }

    public override void _PhysicsProcess(double delta)
    {
        if (IsMine)
        {
            var dir = Input.GetVector("left", "right", "forward", "back");
            bool jump = Input.IsActionPressed("jump");
            bool sprint = Input.IsActionPressed("sprint");
            if (Multiplayer.IsServer()) ApplyInput(dir, jump, sprint, _yaw, _pitch);
            else RpcId(1, MethodName.SendInput, dir, jump, sprint, _yaw, _pitch);
        }
        if (Multiplayer.IsServer()) Simulate((float)delta);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.UnreliableOrdered)]
    void SendInput(Vector2 dir, bool jump, bool sprint, float yaw, float pitch)
    {
        if (Multiplayer.GetRemoteSenderId() != OwnerId) return; // nadie maneja el cuerpo de otro
        ApplyInput(dir, jump, sprint, yaw, pitch);
    }

    void ApplyInput(Vector2 dir, bool jump, bool sprint, float yaw, float pitch)
    {
        _inDir = dir.LimitLength(1f);
        _inJump = jump;
        _inSprint = sprint;
        Rotation = Rotation with { Y = yaw };
        _head.Rotation = _head.Rotation with { X = Mathf.Clamp(pitch, -MaxPitch, MaxPitch) };
    }

    void Simulate(float delta)
    {
        var v = Velocity;
        if (!IsOnFloor()) v.Y -= _gravity * delta;
        else if (_inJump) v.Y = JumpSpeed;
        var wish = Transform.Basis * new Vector3(_inDir.X, 0, _inDir.Y) * (_inSprint ? SprintSpeed : Walk);
        v.X = wish.X;
        v.Z = wish.Z;
        Velocity = v;
        MoveAndSlide();
        if (Position.Y < -20) Respawn();
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    void ServerShoot()
    {
        // Solo corre en el servidor: el disparo se valida con la mirada que tiene él.
        if (!Multiplayer.IsServer()) return;
        int sender = Multiplayer.GetRemoteSenderId();
        if ((sender != 0 && sender != OwnerId) || Health <= 0) return;
        var from = _head.GlobalPosition;
        var to = from - _head.GlobalTransform.Basis.Z * Range;
        var q = PhysicsRayQueryParameters3D.Create(from, to);
        q.Exclude = new Godot.Collections.Array<Rid> { GetRid() };
        var hit = GetWorld3D().DirectSpaceState.IntersectRay(q);
        if (hit.Count > 0 && hit["collider"].As<GodotObject>() is Player target)
            target.TakeDamage(Damage, OwnerId);
    }

    public void TakeDamage(int amount, int attacker)
    {
        Health -= amount;
        GD.Print($"[combate] {attacker} le pegó a {Name}, vida {Health}");
        if (Health <= 0) Respawn();
    }

    void Respawn()
    {
        Health = 100;
        Velocity = Vector3.Zero;
        Position = GetNode<Main>("/root/Main").SpawnPoint();
    }

    void BuildHud()
    {
        var layer = new CanvasLayer();
        var cross = new Label { Text = "+" };
        cross.SetAnchorsPreset(Control.LayoutPreset.Center);
        layer.AddChild(cross);
        _hud = new Label { Position = new Vector2(16, 16) };
        layer.AddChild(_hud);
        AddChild(layer);
    }
}
