using Godot;

namespace Extraction;

/// Bot PvE. Lo simula solo el servidor; los clientes lo ven por NetPosition/NetYaw
/// e interpolan. Patrulla por el navmesh, persigue y dispara a quien ve u oye.
public partial class Bot : CharacterBody3D, IDamageable
{
    const float PatrolSpeed = 3f, ChaseSpeed = 4.5f;
    const float SightRange = 40f, PreferredRange = 12f, FovDot = 0.55f;
    const int Damage = 12;
    const double ForgetAfter = 8;

    [Export] public Vector3 NetPosition { get; set; }
    [Export] public float NetYaw { get; set; }
    [Export] public int Health { get; set; } = 70;

    NavigationAgent3D _agent;
    Node3D _head;
    readonly float _gravity = (float)ProjectSettings.GetSetting("physics/3d/default_gravity");
    readonly RandomNumberGenerator _rng = new();

    // Solo servidor
    Player _target;
    Vector3 _lastKnown;
    double _lastSeen = -100, _spottedAt = -100, _nextShot, _nextLook, _strafeFlip;
    float _strafe = 1;
    Vector3 _goal;
    bool _hasGoal;
    public bool Dead;
    Vector3 _stuckCheckPos;
    double _stuckCheckAt;

    public override void _Ready()
    {
        SetMultiplayerAuthority(1);
        _agent = GetNode<NavigationAgent3D>("Agent");
        _head = GetNode<Node3D>("Head");
        _rng.Randomize();
        GetNode<MeshInstance3D>("Visor").Mesh = new BoxMesh
        {
            Size = new Vector3(0.5f, 0.12f, 0.12f),
            Material = new StandardMaterial3D { AlbedoColor = new Color(1, 0.5f, 0.1f), EmissionEnabled = true, Emission = new Color(1, 0.4f, 0) },
        };
        if (Multiplayer.IsServer()) NetPosition = Position;
        else Position = NetPosition;
    }

    public override void _Process(double delta)
    {
        if (Multiplayer.IsServer()) return;
        float t = 1f - Mathf.Exp(-18f * (float)delta);
        Position = Position.DistanceTo(NetPosition) > 5 ? NetPosition : Position.Lerp(NetPosition, t);
        Rotation = Rotation with { Y = Mathf.LerpAngle(Rotation.Y, NetYaw, t) };
    }

    public override void _PhysicsProcess(double delta)
    {
        if (!Multiplayer.IsServer() || Dead) return;
        Think();
        NetPosition = Position;
        NetYaw = Rotation.Y;
    }

    void Think()
    {
        double now = Net.Now;
        if (now >= _nextLook)
        {
            _nextLook = now + 0.2;
            var seen = FindTarget();
            if (seen != null)
            {
                // Tiempo de reacción: al verlo de nuevo tarda en apuntar, y los primeros tiros salen peor.
                if (now - _lastSeen > 0.5) { _spottedAt = now; _nextShot = Mathf.Max(_nextShot, now + _rng.RandfRange(0.45f, 0.9f)); }
                _target = seen; _lastSeen = now; _lastKnown = seen.GlobalPosition;
            }
        }
        if (_target != null && (!IsInstanceValid(_target) || _target.Dead)) _target = null;

        Vector3 moveTo;
        float speed;
        bool seeing = _target != null && now - _lastSeen < 0.5;
        if (seeing)
        {
            var toT = _target.GlobalPosition - GlobalPosition;
            FaceTowards(_target.GlobalPosition);
            if (now > _strafeFlip) { _strafe = -_strafe; _strafeFlip = now + _rng.RandfRange(0.8f, 2f); }
            var side = toT.Cross(Vector3.Up).Normalized() * _strafe * 3f;
            moveTo = toT.Length() > PreferredRange ? _target.GlobalPosition : GlobalPosition + side;
            speed = ChaseSpeed;
            if (now >= _nextShot)
            {
                _nextShot = now + _rng.RandfRange(0.35f, 0.7f);
                Shoot();
            }
        }
        else if (_target != null && now - _lastSeen < ForgetAfter)
        {
            moveTo = _lastKnown;   // ir a donde lo vio por última vez
            speed = ChaseSpeed;
        }
        else
        {
            _target = null;
            // Atascado: si en 3 s no avanzó ni un metro, buscar otro destino.
            if (now >= _stuckCheckAt)
            {
                if (_hasGoal && GlobalPosition.DistanceTo(_stuckCheckPos) < 1f) _hasGoal = false;
                _stuckCheckPos = GlobalPosition;
                _stuckCheckAt = now + 3;
            }
            if (!_hasGoal || GlobalPosition.DistanceTo(_goal) < 2f || _agent.IsNavigationFinished())
            {
                _goal = Raid.I.RandomNavPoint();
                _hasGoal = true;
            }
            moveTo = _goal;
            speed = PatrolSpeed;
        }

        if (_agent.TargetPosition.DistanceTo(moveTo) > 1f) _agent.TargetPosition = moveTo;
        var next = _agent.GetNextPathPosition();
        var dir = next - GlobalPosition;
        dir.Y = 0;
        var v = Velocity;
        if (_agent.IsNavigationFinished() || dir.LengthSquared() < 0.01f) { v.X = 0; v.Z = 0; }
        else
        {
            dir = dir.Normalized();
            v.X = dir.X * speed;
            v.Z = dir.Z * speed;
            if (!seeing) FaceTowards(GlobalPosition + dir);
        }
        v.Y = IsOnFloor() ? 0 : v.Y - _gravity * (1f / Engine.PhysicsTicksPerSecond);
        Velocity = v;
        MoveAndSlide();
        if (GlobalPosition.Y < -20) Raid.I.BotDied(this, "la caída");
    }

    void FaceTowards(Vector3 p)
    {
        var d = p - GlobalPosition;
        if (d.LengthSquared() > 0.01f) Rotation = Rotation with { Y = Mathf.Atan2(-d.X, -d.Z) };
    }

    Player FindTarget()
    {
        Player best = null;
        float bestDist = SightRange;
        var forward = -GlobalTransform.Basis.Z;
        foreach (var p in Raid.I.AlivePlayers())
        {
            var to = p.EyePosition - _head.GlobalPosition;
            float dist = to.Length();
            if (dist > bestDist) continue;
            // Lo ve si está adelante, o muy cerca (lo oye).
            if (dist > 3 && forward.Dot(to / dist) < FovDot && p != _target) continue;
            if (!Raid.LineOfSight(this, _head.GlobalPosition, p.EyePosition, p)) continue;
            best = p;
            bestDist = dist;
        }
        return best;
    }

    void Shoot()
    {
        var from = _head.GlobalPosition;
        var aim = _target.GlobalPosition + new Vector3(0, 1.2f, 0);
        float dist = from.DistanceTo(aim);
        // Más lejos, más dispersión. Moverse rápido también la sube.
        float spread = 0.025f + dist * 0.0028f + (_target.Velocity.Length() > 6 ? 0.03f : 0);
        // Recién lo vio: más errático durante un segundo y medio.
        spread += Mathf.Max(0, 1.5f - (float)(Net.Now - _spottedAt)) * 0.04f;
        var dir = (aim - from).Normalized();
        dir = (dir + new Vector3(_rng.Randfn(0, spread), _rng.Randfn(0, spread), _rng.Randfn(0, spread))).Normalized();
        Raid.I.FireRay(this, from, dir, Damage, 0, "un bot");
    }

    /// Oyó un disparo: si no está peleando, va hacia ahí (de cerca se da vuelta enseguida).
    public void HearShot(Player shooter, Vector3 pos)
    {
        if (Dead) return;
        float d = GlobalPosition.DistanceTo(pos);
        if (d > 55 || (_target != null && Net.Now - _lastSeen < 0.5)) return;
        _target = shooter;
        _lastKnown = pos + new Vector3(_rng.RandfRange(-4, 4), 0, _rng.RandfRange(-4, 4)) * (d / 30f);
        _lastSeen = Net.Now - 0.6;   // sabe más o menos dónde, pero no lo está viendo
        if (d < 20) FaceTowards(pos);
    }

    public void TakeDamage(int amount, long attackerPeer, string attackerName)
    {
        if (Dead) return;
        Health -= amount;
        // Si le pegan, se da vuelta hacia el que tiró.
        if (attackerPeer != 0 && Raid.I.PlayerOf(attackerPeer) is { } p)
        {
            _target = p;
            _lastKnown = p.GlobalPosition;
            _lastSeen = Net.Now - 0.4;
            FaceTowards(p.GlobalPosition);
        }
        GD.Print($"[combate] {attackerName} → bot {Name}: {amount}, vida {Health}");
        if (Health <= 0) Raid.I.BotDied(this, attackerName, attackerPeer);
    }
}
