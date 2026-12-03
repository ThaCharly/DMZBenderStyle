using System.Collections.Generic;
using Godot;

namespace Extraction;

/// Jugador en primera persona con servidor autoritativo y predicción en el cliente.
///
/// Cómo se mueve el jugador propio (cliente):
///   1. Cada tick de física arma una entrada numerada (secuencia) y la aplica
///      enseguida con la misma simulación que usa el servidor (predicción).
///   2. Guarda la entrada en un buffer y la manda al servidor, junto con las
///      anteriores todavía sin confirmar (por si se pierde un paquete).
///   3. El servidor simula cada entrada una vez, en orden, y le devuelve al dueño
///      su estado real y la última secuencia que procesó.
///   4. El cliente se pone en ese estado, tira las entradas confirmadas y vuelve
///      a simular las que faltan (reconciliación). Si predijo bien, no se nota.
///
/// Los demás jugadores se ven por NetPosition/NetYaw/NetPitch (MultiplayerSynchronizer)
/// e interpolan hacia ahí para no verse a los saltos.
public partial class Player : CharacterBody3D
{
    const float Walk = 5f, SprintSpeed = 8f, JumpSpeed = 4.8f, Sens = 0.0025f;
    const int Damage = 25;
    const float Range = 100f;
    const int MaxResend = 8;        // entradas sin confirmar que van en cada paquete
    const int MaxServerQueue = 30;  // tope de entradas pendientes en el servidor
    const int MaxStepsPerTick = 4;  // el servidor alcanza a un cliente atrasado sin saltar
    const float RemoteSmoothing = 18f;
    static readonly float MaxPitch = Mathf.DegToRad(89);

    // Estado replicado para los demás (lo escribe solo el servidor).
    [Export] public Vector3 NetPosition { get; set; }
    [Export] public float NetYaw { get; set; }
    [Export] public float NetPitch { get; set; }
    [Export] public int Health { get; set; } = 100;

    struct InputFrame
    {
        public int Seq;
        public Vector2 Dir;
        public bool Jump, Sprint;
        public float Yaw, Pitch;
        public Vector3 PredictedPos;   // dónde quedó el cliente después de esta entrada
    }

    Node3D _head;
    Camera3D _camera;
    Label _hud;
    readonly float _gravity = (float)ProjectSettings.GetSetting("physics/3d/default_gravity");

    // Cliente dueño
    float _yaw, _pitch;
    int _nextSeq = 1;
    readonly List<InputFrame> _pending = new();
    float _lastCorrection;           // metros que corrigió la última reconciliación
    public static bool TestBot;      // --test-bot: camina solo para medir
    public static int TestLagMs;     // --test-lag=MS: retrasa los envíos del cliente (pruebas)
    readonly Queue<(ulong due, Variant[] args)> _lagged = new();

    // En el piso según la simulación propia (no IsOnFloor(), que queda viejo
    // cuando la reconciliación mueve el cuerpo a mano).
    bool _grounded;
    // Corrección visual pendiente: la cámara se acerca de a poco en vez de saltar.
    Vector3 _visualOffset;
    Vector3 _headBase;
    const float CorrectionSmoothing = 15f;

    // Servidor
    readonly Queue<InputFrame> _serverQueue = new();
    int _lastProcessed;
    InputFrame _current;

    int OwnerId => Name.ToString().ToInt();
    bool IsMine => Multiplayer.GetUniqueId() == OwnerId;
    bool Predicts => IsMine && !Multiplayer.IsServer();

    public override void _Ready()
    {
        // El servidor (peer 1) es la autoridad de todos los jugadores.
        SetMultiplayerAuthority(1);
        _head = GetNode<Node3D>("Head");
        _camera = GetNode<Camera3D>("Head/Camera3D");
        _headBase = _head.Position;
        if (Multiplayer.IsServer()) NetPosition = Position;
        else Position = NetPosition;
        _yaw = NetYaw;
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
            if (Multiplayer.IsServer()) ServerShoot(_yaw, _pitch);
            else RpcId(1, MethodName.ServerShoot, _yaw, _pitch);
        }
    }

    public override void _Process(double delta)
    {
        if (IsMine)
        {
            // La mirada propia se aplica al instante.
            Rotation = Rotation with { Y = _yaw };
            _head.Rotation = _head.Rotation with { X = _pitch };
            _hud.Text = $"Vida: {Health}";
            _visualOffset *= Mathf.Exp(-CorrectionSmoothing * (float)delta);
            if (_visualOffset.LengthSquared() > 4f) _visualOffset = Vector3.Zero; // reaparición: sin suavizar
            _head.Position = _headBase + Transform.Basis.Inverse() * _visualOffset;
        }
        else if (!Multiplayer.IsServer())
        {
            // Jugadores ajenos: interpolar hacia lo último que mandó el servidor.
            float t = 1f - Mathf.Exp(-RemoteSmoothing * (float)delta);
            if (Position.DistanceTo(NetPosition) > 5f) Position = NetPosition; // teletransporte/reaparición
            else Position = Position.Lerp(NetPosition, t);
            Rotation = Rotation with { Y = Mathf.LerpAngle(Rotation.Y, NetYaw, t) };
            _head.Rotation = _head.Rotation with { X = Mathf.Lerp(_head.Rotation.X, NetPitch, t) };
        }
    }

    public override void _PhysicsProcess(double delta)
    {
        if (IsMine)
        {
            var frame = ReadInput();
            if (Multiplayer.IsServer())
            {
                // Host: es su propio servidor, no hay nada que predecir.
                Step(frame);
            }
            else
            {
                Reconcile();
                Step(frame);           // predicción
                frame.PredictedPos = Position;
                _pending.Add(frame);
                SendPending();
            }
        }
        if (Multiplayer.IsServer() && !IsMine) ServerTick();
        if (Multiplayer.IsServer())
        {
            NetPosition = Position;
            NetYaw = Rotation.Y;
            NetPitch = _head.Rotation.X;
        }
    }

    InputFrame ReadInput()
    {
        var f = new InputFrame { Seq = _nextSeq++, Yaw = _yaw, Pitch = _pitch };
        if (TestBot)
        {
            // Camina en círculo, corre a ratos y salta cada tanto.
            _yaw += 0.01f;
            f.Yaw = _yaw;
            f.Dir = new Vector2(0, -1);
            f.Sprint = (f.Seq / 120) % 2 == 0;
            f.Jump = f.Seq % 90 == 0;
        }
        else if (Input.MouseMode == Input.MouseModeEnum.Captured)
        {
            f.Dir = Input.GetVector("left", "right", "forward", "back");
            f.Jump = Input.IsActionPressed("jump");
            f.Sprint = Input.IsActionPressed("sprint");
        }
        return f;
    }

    /// Un tick de simulación con una entrada. Lo usan igual servidor y cliente:
    /// si no da lo mismo en los dos, la predicción falla.
    void Step(InputFrame f)
    {
        Rotation = Rotation with { Y = f.Yaw };
        _head.Rotation = _head.Rotation with { X = Mathf.Clamp(f.Pitch, -MaxPitch, MaxPitch) };
        float delta = 1f / Engine.PhysicsTicksPerSecond;
        var v = Velocity;
        if (!_grounded) v.Y -= _gravity * delta;
        else if (f.Jump) v.Y = JumpSpeed;
        var dir = f.Dir.LimitLength(1f);
        var wish = Transform.Basis * new Vector3(dir.X, 0, dir.Y) * (f.Sprint ? SprintSpeed : Walk);
        v.X = wish.X;
        v.Z = wish.Z;
        Velocity = v;
        MoveAndSlide();
        _grounded = IsOnFloor();
        if (Position.Y < -20 && Multiplayer.IsServer()) Respawn();
    }

    // ---------- cliente → servidor ----------

    void SendPending()
    {
        int start = Mathf.Max(0, _pending.Count - MaxResend);
        int n = _pending.Count - start;
        var dirs = new Vector2[n];
        var flags = new byte[n];
        var yaws = new float[n];
        var pitches = new float[n];
        for (int i = 0; i < n; i++)
        {
            var f = _pending[start + i];
            dirs[i] = f.Dir;
            flags[i] = (byte)((f.Jump ? 1 : 0) | (f.Sprint ? 2 : 0));
            yaws[i] = f.Yaw;
            pitches[i] = f.Pitch;
        }
        Variant[] args = { _pending[start].Seq, dirs, flags, yaws, pitches };
        if (TestLagMs <= 0) { RpcId(1, MethodName.ReceiveInputs, args); return; }
        _lagged.Enqueue((Time.GetTicksMsec() + (ulong)TestLagMs, args));
        while (_lagged.Count > 0 && _lagged.Peek().due <= Time.GetTicksMsec())
            RpcId(1, MethodName.ReceiveInputs, _lagged.Dequeue().args);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.UnreliableOrdered)]
    void ReceiveInputs(int firstSeq, Vector2[] dirs, byte[] flags, float[] yaws, float[] pitches)
    {
        if (!Multiplayer.IsServer() || Multiplayer.GetRemoteSenderId() != OwnerId) return;
        int n = dirs.Length;
        if (flags.Length != n || yaws.Length != n || pitches.Length != n || n > MaxResend) return;
        int lastQueued = _lastProcessed + _serverQueue.Count;
        for (int i = 0; i < n; i++)
        {
            int seq = firstSeq + i;
            if (seq <= lastQueued) continue;  // ya la tenía (reenvío)
            if (seq > lastQueued + 1) break;  // hueco: esperar el próximo paquete
            if (_serverQueue.Count >= MaxServerQueue) break;
            _serverQueue.Enqueue(new InputFrame
            {
                Seq = seq,
                Dir = dirs[i].LimitLength(1f),   // no confiar en el cliente
                Jump = (flags[i] & 1) != 0,
                Sprint = (flags[i] & 2) != 0,
                Yaw = yaws[i],
                Pitch = Mathf.Clamp(pitches[i], -MaxPitch, MaxPitch),
            });
            lastQueued = seq;
        }
    }

    // ---------- servidor ----------

    void ServerTick()
    {
        int steps = 0;
        // Normalmente llega una entrada por tick; si se juntaron, alcanzar de a poco.
        while (_serverQueue.Count > 0 && steps < MaxStepsPerTick)
        {
            _current = _serverQueue.Dequeue();
            _lastProcessed = _current.Seq;
            Step(_current);
            steps++;
        }
        if (steps > 0)
            RpcId(OwnerId, MethodName.ReceiveState, _lastProcessed, Position, Velocity, _grounded);
    }

    // ---------- servidor → cliente dueño ----------

    // Último estado del servidor, aplicado en el próximo tick de física.
    // (MoveAndSlide fuera del tick de física usa el delta del dibujo, no el de física,
    // y la re-simulación daría otra cosa.)
    bool _hasState;
    int _stateSeq;
    Vector3 _statePos, _stateVel;
    bool _stateGrounded;

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.UnreliableOrdered)]
    void ReceiveState(int lastSeq, Vector3 position, Vector3 velocity, bool grounded)
    {
        if (!Predicts || (_hasState && lastSeq <= _stateSeq)) return;
        _hasState = true;
        _stateSeq = lastSeq;
        _statePos = position;
        _stateVel = velocity;
        _stateGrounded = grounded;
    }

    void Reconcile()
    {
        if (!_hasState) return;
        _hasState = false;
        int lastSeq = _stateSeq;
        Vector3 position = _statePos, velocity = _stateVel;
        bool grounded = _stateGrounded;
        // Tirar lo que el servidor ya confirmó.
        int drop = 0;
        while (drop < _pending.Count && _pending[drop].Seq <= lastSeq) drop++;
        if (TestBot && drop > 0 && _pending[drop - 1].Seq == lastSeq)
        {
            float err = _pending[drop - 1].PredictedPos.DistanceTo(position);
            _seqErr.Add(err);
            if (err > 0.01f) GD.Print($"[pred] seq {lastSeq} error {err * 100:0.0} cm, server {position}, pred {_pending[drop - 1].PredictedPos}, piso {grounded}");
        }
        _pending.RemoveRange(0, drop);

        var predicted = Position;
        Position = position;
        Velocity = velocity;
        _grounded = grounded;
        for (int i = 0; i < _pending.Count; i++)   // re-simular lo que falta confirmar
        {
            var f = _pending[i];
            Step(f);
            f.PredictedPos = Position;
            _pending[i] = f;
        }
        _lastCorrection = predicted.DistanceTo(Position);
        _visualOffset += predicted - Position;
        if (TestBot) _stats.Add(_lastCorrection);
        // Mirada: la del jugador manda, no la vieja de las entradas.
        Rotation = Rotation with { Y = _yaw };
    }

    // ---------- disparo ----------

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    void ServerShoot(float yaw, float pitch)
    {
        // Solo corre en el servidor. Usa la posición del servidor y la mirada del
        // momento del disparo (la de la cola de entradas puede venir atrasada).
        if (!Multiplayer.IsServer()) return;
        int sender = Multiplayer.GetRemoteSenderId();
        if ((sender != 0 && sender != OwnerId) || Health <= 0) return;
        pitch = Mathf.Clamp(pitch, -MaxPitch, MaxPitch);
        var dirBasis = new Basis(Vector3.Up, yaw) * new Basis(Vector3.Right, pitch);
        var from = _head.GlobalPosition;
        var to = from - dirBasis.Z * Range;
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

    // ---------- HUD y prueba ----------

    readonly List<float> _stats = new();
    readonly List<float> _seqErr = new();

    public override void _ExitTree()
    {
        if (!TestBot || !Predicts || _stats.Count == 0) return;
        _stats.Sort();
        float sum = 0;
        int over1cm = 0;
        foreach (var s in _stats) { sum += s; if (s > 0.01f) over1cm++; }
        GD.Print($"[pred] reconciliaciones {_stats.Count}, media {sum / _stats.Count * 100:0.00} cm, " +
                 $"p99 {_stats[(int)(_stats.Count * 0.99)] * 100:0.00} cm, máx {_stats[^1] * 100:0.00} cm, " +
                 $"> 1 cm: {over1cm}");
        int bad = _seqErr.FindAll(e => e > 0.01f).Count;
        GD.Print($"[pred] misma secuencia: {_seqErr.Count} comparadas, {bad} con más de 1 cm");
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
