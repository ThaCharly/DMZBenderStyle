using System.Collections.Generic;
using System.Linq;
using Godot;

namespace Extraction;

/// Reglas de la partida. Casi todo corre en el servidor:
///   - perfiles (nombre + stash guardado en disco),
///   - entrar a la incursión, morir, extraer, quedarse sin tiempo,
///   - cajas de loot, bolsas de caídos y bots.
/// El mundo es continuo: cada jugador tiene su propio reloj desde que entra,
/// las cajas vacías se rellenan y los bots muertos vuelven al rato.
public partial class Raid : Node
{
    public static Raid I { get; private set; }

    public const int Capacity = 16;
    public const int AmmoBoxesIn = 3;   // cajas de munición que se llevan por arma
    public const int MedkitsIn = 2;
    public const double RaidSeconds = 15 * 60;
    public const float ExtractSeconds = 6f;
    const float ExtractRadius = 4f;
    const int LootBoxCount = 28, BotCount = 7;
    const double RefillSeconds = 240, BotRespawnSeconds = 45, BagSeconds = 600;
    const float SpawnMinDistFromExtract = 25f;

    /// Zonas de extracción (mismas en todos los equipos; Main las dibuja).
    public static readonly Vector3[] Extracts =
    {
        // En calles cerca de los bordes de la ciudad (ver City).
        new(-45, 0, 62), new(45, 0, -62), new(62, 0, 40), new(-62, 0, -40),
    };

    static readonly PackedScene PlayerScene = GD.Load<PackedScene>("res://player.tscn");
    static readonly PackedScene LootScene = GD.Load<PackedScene>("res://lootbox.tscn");
    static readonly PackedScene BotScene = GD.Load<PackedScene>("res://bot.tscn");

    class Profile
    {
        public string Name;
        public List<string> Stash = new();
        public Player Player;
        public double RaidEnd;
        public float Extract;
        public int Kills;
    }

    readonly Dictionary<long, Profile> _profiles = new();
    readonly List<double> _botRespawns = new();
    readonly RandomNumberGenerator _rng = new();
    Node3D _players, _loot, _bots;
    bool _worldReady;
    double _nextClock, _nextSlow;
    int _counter;

    public static bool TestBot;     // cliente de prueba: entra solo
    public static bool TestCombat;  // servidor de prueba: pone un bot cerca de cada jugador que entra

    public override void _Ready()
    {
        I = this;
        _rng.Randomize();
        _players = GetNode<Node3D>("../Players");
        _loot = GetNode<Node3D>("../Loot");
        _bots = GetNode<Node3D>("../Bots");
    }

    // =====================================================================
    // Perfiles y base
    // =====================================================================

    /// Cliente → servidor, apenas se conecta.
    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    public void Register(string name)
    {
        if (!Multiplayer.IsServer()) return;
        long id = Net.Sender(this);
        name = SanitizeName(name);
        if (_profiles.Values.Any(p => p.Name == name)) name += "_" + (id % 1000);
        var prof = new Profile { Name = name, Stash = LoadStash(name) };
        _profiles[id] = prof;
        GD.Print($"[raid] {name} ({id}) entra a la base con {prof.Stash.Count} objetos");
        SendLobby(id, "Bienvenido. Entrá, juntá lo que puedas y salí por una zona verde.");
    }

    void SendLobby(long id, string result)
    {
        var prof = _profiles[id];
        var preview = TakeLoadout(new List<string>(prof.Stash));
        Net.ToPeer(this, id, MethodName.ShowLobby, prof.Name, result, prof.Stash.ToArray(), preview.ToArray());
    }

    /// Lo que un jugador lleva al entrar, sacado del stash (que se modifica):
    /// la mejor arma principal y una pistola, con hasta 3 cajas de munición de
    /// cada una, y hasta 2 botiquines. Sin armas en el stash: pistola y 2 cajas
    /// de 9 mm de regalo, para no quedarse nunca sin poder jugar.
    static List<string> TakeLoadout(List<string> stash)
    {
        var kit = new List<string>();
        var weapons = stash.Where(Weapons.IsWeapon).Distinct().ToList();
        var primary = weapons.Where(w => Weapons.Get(w).Slot == 1).OrderByDescending(w => Items.Get(w).Value).FirstOrDefault();
        var pistol = weapons.FirstOrDefault(w => Weapons.Get(w).Slot == 2);
        if (primary == null && pistol == null)
        {
            kit.Add(Weapons.Starter);
            kit.Add(Weapons.Get(Weapons.Starter).Ammo);
            kit.Add(Weapons.Get(Weapons.Starter).Ammo);
        }
        var ammoTaken = new Dictionary<string, int>();
        foreach (var w in new[] { primary, pistol })
        {
            if (w == null || !stash.Remove(w)) continue;
            kit.Add(w);
            var ammo = Weapons.Get(w).Ammo;
            int already = ammoTaken.GetValueOrDefault(ammo);
            for (int i = already; i < AmmoBoxesIn && stash.Remove(ammo); i++) { kit.Add(ammo); ammoTaken[ammo] = i + 1; }
        }
        for (int i = 0; i < MedkitsIn && stash.Remove(Items.Medkit); i++) kit.Add(Items.Medkit);
        return kit;
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    void ShowLobby(string name, string result, string[] stash, string[] loadout)
    {
        GD.Print($"[base] {result}");
        Hud.I.ShowLobby(name, result, stash, loadout);
        if (TestBot) GetTree().CreateTimer(1.0).Timeout += RequestDeployFromUi;
    }

    public void RequestDeployFromUi() => Net.ToServer(this, MethodName.RequestDeploy);

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    void RequestDeploy()
    {
        if (!Multiplayer.IsServer()) return;
        long id = Net.Sender(this);
        if (!_profiles.TryGetValue(id, out var prof) || prof.Player != null) return;
        if (!_worldReady) { SendLobby(id, "El mapa todavía se está preparando, probá de nuevo en un segundo."); return; }

        var start = TakeLoadout(prof.Stash);
        SaveStash(prof);

        var p = PlayerScene.Instantiate<Player>();
        p.Name = id.ToString();
        p.Position = PlayerSpawnPoint();
        p.NetYaw = _rng.RandfRange(-Mathf.Pi, Mathf.Pi);
        p.Rotation = new Vector3(0, p.NetYaw, 0);
        p.DisplayName = prof.Name;
        p.Inventory.AddRange(start);
        _players.AddChild(p, true);
        prof.Player = p;
        prof.RaidEnd = Net.Now + RaidSeconds;
        prof.Extract = 0;
        prof.Kills = 0;
        Net.ToPeer(this, id, MethodName.EnteredRaid);
        SendInventory(p);
        Broadcast($"{prof.Name} entró a la zona");
        if (TestCombat)
        {
            var b = BotScene.Instantiate<Bot>();
            b.Name = $"Bot{_counter++}";
            b.Position = (p.Position - p.Transform.Basis.Z * 12) with { Y = 0 };
            b.Position = NavigationServer3D.MapGetClosestPoint(GetViewport().FindWorld3D().NavigationMap, b.Position) + Vector3.Up * 0.1f;
            _bots.AddChild(b, true);
        }
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    void EnteredRaid() => Hud.I.HideLobby();

    public void OnPeerLeft(long id)
    {
        if (!_profiles.TryGetValue(id, out var prof)) return;
        if (prof.Player != null) PlayerDied(prof.Player, "desconexión", 0);
        _profiles.Remove(id);
    }

    // =====================================================================
    // Loop del servidor
    // =====================================================================

    public override void _PhysicsProcess(double delta)
    {
        if (!Multiplayer.IsServer() || Multiplayer.MultiplayerPeer == null) return;
        double now = Net.Now;

        if (!_worldReady)
        {
            var map = GetViewport().FindWorld3D().NavigationMap;
            // Esperar a que el navmesh horneado ya esté en el mapa (un par de frames).
            if (NavigationServer3D.MapGetIterationId(map) == 0 ||
                NavigationServer3D.MapGetRandomPoint(map, 1, true) == Vector3.Zero) return;
            _worldReady = true;
            for (int i = 0; i < LootBoxCount; i++) SpawnLootBox();
            for (int i = 0; i < BotCount; i++) SpawnBot();
            GD.Print($"[raid] mundo listo: {LootBoxCount} cajas, {BotCount} bots");
        }

        foreach (var (id, prof) in _profiles.ToList())
        {
            var p = prof.Player;
            if (p == null) continue;
            if (now >= prof.RaidEnd) { PlayerDied(p, "se acabó el tiempo", 0); continue; }
            bool inZone = Extracts.Any(e => Flat(p.GlobalPosition).DistanceTo(Flat(e)) < ExtractRadius);
            prof.Extract = inZone ? prof.Extract + (float)delta : 0;
            if (prof.Extract >= ExtractSeconds) { Extracted(id, prof); continue; }
            if (now >= _nextClock)
                Net.ToPeer(this, id, MethodName.Clock, (float)(prof.RaidEnd - now), prof.Extract, inZone);
        }
        if (now >= _nextClock) _nextClock = now + 0.2;

        if (now >= _nextSlow)
        {
            _nextSlow = now + 1;
            foreach (var box in _loot.GetChildren().OfType<LootBox>())
            {
                if (box.IsBag && box.DespawnAt > 0 && now >= box.DespawnAt) box.QueueFree();
                else if (!box.IsBag && box.Items.Length == 0)
                {
                    if (box.RefillAt < 0) box.RefillAt = now + RefillSeconds;
                    else if (now >= box.RefillAt) { box.Items = RollLoot(1, 4); box.RefillAt = -1; }
                }
            }
            for (int i = _botRespawns.Count - 1; i >= 0; i--)
                if (now >= _botRespawns[i]) { _botRespawns.RemoveAt(i); SpawnBot(); }
        }
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.UnreliableOrdered)]
    void Clock(float secondsLeft, float extract, bool inZone) => Hud.I.SetClock(secondsLeft, extract, inZone);

    static Vector3 Flat(Vector3 v) => new(v.X, 0, v.Z);

    // =====================================================================
    // Salir: extraer o morir
    // =====================================================================

    void Extracted(long id, Profile prof)
    {
        var p = prof.Player;
        int value = Items.TotalValue(p.Inventory);
        prof.Stash.AddRange(p.Inventory);
        SaveStash(prof);
        prof.Player = null;
        RemovePlayerSoon(p);
        Broadcast($"{prof.Name} extrajo ({Items.Fmt(value)})");
        GD.Print($"[raid] {prof.Name} extrajo {p.Inventory.Count} objetos por {value}");
        SendLobby(id, $"¡EXTRAÍDO! Trajiste {p.Inventory.Count} objetos por {Items.Fmt(value)}. Bajas: {prof.Kills}.");
    }

    public void PlayerDied(Player p, string by, long killerPeer)
    {
        if (p.Dead) return;
        p.Dead = true;
        long id = p.Name.ToString().ToInt();
        if (p.Inventory.Count > 0) SpawnBag(p.GlobalPosition, p.Inventory.ToArray(), p.DisplayName);
        if (killerPeer != 0 && killerPeer != id && _profiles.TryGetValue(killerPeer, out var k)) k.Kills++;
        int lost = p.Inventory.Count;
        RemovePlayerSoon(p);
        Broadcast($"{p.DisplayName} murió ({by})");
        GD.Print($"[raid] {p.DisplayName} murió ({by})");
        if (_profiles.TryGetValue(id, out var prof))
        {
            prof.Player = null;
            SendLobby(id, lost == 0
                ? $"MORISTE ({by}). No llevabas nada."
                : $"MORISTE ({by}). Perdiste {lost} objetos; quedaron en una bolsa donde caíste.");
        }
    }

    /// El cliente deja de mandar entradas cuando ve la base; esperar un poco antes
    /// de borrar el nodo para que no lleguen paquetes a un jugador inexistente.
    void RemovePlayerSoon(Player p)
    {
        p.Dead = true;
        p.Visible = false;
        p.CollisionLayer = 0;
        GetTree().CreateTimer(0.5).Timeout += () => { if (IsInstanceValid(p)) p.QueueFree(); };
    }

    public void BotDied(Bot b, string by, long killerPeer = 0)
    {
        if (b.Dead) return;
        if (killerPeer != 0 && _profiles.TryGetValue(killerPeer, out var k)) k.Kills++;
        b.Dead = true;
        SpawnBag(b.GlobalPosition, RollLoot(1, 3), "un bot");
        b.QueueFree();
        _botRespawns.Add(Net.Now + BotRespawnSeconds);
        Broadcast($"{by} eliminó a un bot");
    }

    // =====================================================================
    // Loot e inventario
    // =====================================================================

    string[] RollLoot(int min, int max)
    {
        int n = _rng.RandiRange(min, max);
        var list = new string[n];
        for (int i = 0; i < n; i++) list[i] = Items.RandomId(_rng);
        return list;
    }

    void SpawnLootBox()
    {
        var box = LootScene.Instantiate<LootBox>();
        box.Name = $"Caja{_counter++}";
        box.Position = RandomNavPoint();
        box.RotationDegrees = new Vector3(0, _rng.RandfRange(0, 360), 0);
        box.Items = RollLoot(1, 4);
        _loot.AddChild(box, true);
    }

    void SpawnBag(Vector3 at, string[] items, string owner)
    {
        if (items.Length == 0) return;
        var bag = LootScene.Instantiate<LootBox>();
        bag.Name = $"Bolsa{_counter++}";
        bag.IsBag = true;
        bag.OwnerName = owner;
        bag.Position = at with { Y = Mathf.Max(at.Y, 0) };
        bag.Items = items;
        bag.DespawnAt = Net.Now + BagSeconds;
        _loot.AddChild(bag, true);
    }

    /// El jugador agarra todo lo que entre de una caja o bolsa.
    public void Take(Player p, LootBox box)
    {
        var left = new List<string>(box.Items);
        int taken = 0;
        // Primero lo más valioso.
        left.Sort((a, b) => Items.Get(b).Value.CompareTo(Items.Get(a).Value));
        while (left.Count > 0 && p.Inventory.Count < Capacity)
        {
            p.Inventory.Add(left[0]);
            left.RemoveAt(0);
            taken++;
        }
        box.Items = left.ToArray();
        SendInventory(p);
        long id = p.Name.ToString().ToInt();
        string msg = taken == 0
            ? (box.Items.Length == 0 ? "Está vacía" : "Mochila llena")
            : $"Agarraste {taken}" + (left.Count > 0 ? $" (quedan {left.Count}: mochila llena)" : "");
        Net.ToPeer(this, id, MethodName.Notice, msg);
    }

    public void SendInventory(Player p)
    {
        Net.ToPeer(this, p.Name.ToString().ToInt(), MethodName.InventoryRpc, p.Inventory.ToArray());
        p.OnInventoryChanged();
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    void InventoryRpc(string[] items) => Hud.I.SetInventory(items, Capacity);

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    void Notice(string text) => Hud.I.AddMessage(text);

    // =====================================================================
    // Disparos (los usan jugadores y bots)
    // =====================================================================

    public void FireRay(CollisionObject3D shooter, Vector3 from, Vector3 dir, int damage, long shooterPeer, string shooterName, WeaponDef weapon = null)
    {
        float range = weapon == null ? 120f : weapon.FullRange * 3;
        var to = from + dir * range;
        var q = PhysicsRayQueryParameters3D.Create(from, to);
        q.Exclude = new Godot.Collections.Array<Rid> { shooter.GetRid() };
        var hit = shooter.GetWorld3D().DirectSpaceState.IntersectRay(q);
        var end = to;
        if (hit.Count > 0)
        {
            end = hit["position"].AsVector3();
            if (hit["collider"].As<GodotObject>() is IDamageable target and Node3D body)
            {
                // Cabeza: el último tramo de la cápsula (1.45 m a 1.8 m) vale doble.
                bool head = end.Y - body.GlobalPosition.Y > 1.45f;
                float mult = (head ? 2f : 1f) * (weapon == null ? 1f : Weapons.Falloff(weapon, from.DistanceTo(end)));
                target.TakeDamage(Mathf.RoundToInt(damage * mult), shooterPeer, shooterName);
                if (shooterPeer != 0) Net.ToPeer(this, shooterPeer, MethodName.HitConfirm, head);
                if (target is Player victim && long.TryParse(victim.Name, out long vp) && !victim.Dead)
                    Net.ToPeer(this, vp, MethodName.HurtFrom, from);
            }
        }
        // Los bots oyen los disparos de los jugadores y van a ver.
        if (shooterPeer != 0 && PlayerOf(shooterPeer) is { } sp)
            foreach (var b in _bots.GetChildren().OfType<Bot>()) b.HearShot(sp, from);
        Rpc(MethodName.ShotFx, from, end, shooterPeer != 0);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    void HitConfirm(bool head) => Hud.I.ShowHit(head);

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    void HurtFrom(Vector3 from) => Hud.I.ShowDamageFrom(from);

    static AudioStreamWav _shotSound;

    /// Estampido generado (ruido con caída rápida y un golpe grave): no hay archivos de audio.
    static AudioStreamWav ShotSound()
    {
        if (_shotSound != null) return _shotSound;
        const int rate = 22050; int n = (int)(rate * 0.45f);
        var data = new byte[n * 2];
        var rng = new RandomNumberGenerator { Seed = 7 };
        float lp = 0;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)rate;
            float noise = rng.RandfRange(-1, 1);
            lp += (noise - lp) * Mathf.Lerp(0.9f, 0.15f, Mathf.Min(1, t * 8));   // se oscurece al apagarse
            float body = Mathf.Sin(t * Mathf.Tau * 70) * Mathf.Exp(-t * 30);
            float v = (lp * Mathf.Exp(-t * 11) + body * 0.8f) * Mathf.Min(1, t * 2000);
            short sv = (short)(Mathf.Clamp(v, -1, 1) * 30000);
            data[i * 2] = (byte)(sv & 0xff); data[i * 2 + 1] = (byte)((sv >> 8) & 0xff);
        }
        return _shotSound = new AudioStreamWav { Data = data, Format = AudioStreamWav.FormatEnum.Format16Bits, MixRate = rate };
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = true, TransferMode = MultiplayerPeer.TransferModeEnum.Unreliable)]
    void ShotFx(Vector3 from, Vector3 to, bool byPlayer)
    {
        if (DisplayServer.GetName() == "headless") return;
        var snd = new AudioStreamPlayer3D
        {
            Stream = ShotSound(), Position = from, UnitSize = 12, MaxDistance = 150, VolumeDb = -2,
            PitchScale = (byPlayer ? 1f : 0.85f) * (float)GD.RandRange(0.92, 1.08),
            AttenuationFilterCutoffHz = 3000, AttenuationFilterDb = -18,
        };
        AddChild(snd);
        snd.Play();
        snd.Finished += snd.QueueFree;
        var mesh = new ImmediateMesh();
        var mat = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            AlbedoColor = byPlayer ? new Color(1, 0.9f, 0.5f) : new Color(1, 0.4f, 0.2f),
        };
        // Arranca un poco adelante para que no tape la vista del que dispara.
        var start = from + (to - from).Normalized() * 0.6f;
        mesh.SurfaceBegin(Mesh.PrimitiveType.Lines, mat);
        mesh.SurfaceAddVertex(start);
        mesh.SurfaceAddVertex(to);
        mesh.SurfaceEnd();
        var mi = new MeshInstance3D { Mesh = mesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        GetTree().CurrentScene.AddChild(mi);
        GetTree().CreateTimer(0.06).Timeout += mi.QueueFree;
    }

    public static bool LineOfSight(CollisionObject3D from, Vector3 a, Vector3 b, CollisionObject3D target)
    {
        var q = PhysicsRayQueryParameters3D.Create(a, b);
        q.Exclude = new Godot.Collections.Array<Rid> { from.GetRid() };
        var hit = from.GetWorld3D().DirectSpaceState.IntersectRay(q);
        return hit.Count == 0 || hit["collider"].As<GodotObject>() == target;
    }

    // =====================================================================
    // Mensajes, utilidades
    // =====================================================================

    void Broadcast(string text) => Rpc(MethodName.Message, text);

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = true, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    void Message(string text) { if (Hud.I != null) Hud.I.AddMessage(text); }

    public IEnumerable<Player> AlivePlayers() =>
        _players.GetChildren().OfType<Player>().Where(p => !p.Dead);

    public Player PlayerOf(long peer) => _profiles.TryGetValue(peer, out var p) ? p.Player : null;

    public Vector3 RandomNavPoint()
    {
        var map = GetViewport().FindWorld3D().NavigationMap;
        // El navmesh también cubre techos de cajas y paredes: quedarse con el piso.
        for (int i = 0; i < 30; i++)
        {
            var p = NavigationServer3D.MapGetRandomPoint(map, 1, true);
            if (p != Vector3.Zero && p.Y < 0.3f) return p;
        }
        return new Vector3(_rng.RandfRange(-40, 40), 1, _rng.RandfRange(-40, 40));
    }

    Vector3 PlayerSpawnPoint()
    {
        // Lejos de las extracciones y de los otros jugadores, si se puede.
        Vector3 best = RandomNavPoint();
        float bestScore = -1;
        for (int i = 0; i < 20; i++)
        {
            var c = RandomNavPoint();
            float dExtract = Extracts.Min(e => Flat(c).DistanceTo(Flat(e)));
            if (dExtract < SpawnMinDistFromExtract) continue;
            float dPlayer = AlivePlayers().Select(p => c.DistanceTo(p.GlobalPosition)).DefaultIfEmpty(100).Min();
            float dBot = _bots.GetChildren().OfType<Bot>().Select(b => c.DistanceTo(b.GlobalPosition)).DefaultIfEmpty(100).Min();
            float score = Mathf.Min(dPlayer, 40) + Mathf.Min(dBot, 20);
            if (score > bestScore) { bestScore = score; best = c; }
        }
        return best + new Vector3(0, 0.1f, 0);
    }

    void SpawnBot()
    {
        var b = BotScene.Instantiate<Bot>();
        b.Name = $"Bot{_counter++}";
        Vector3 pos = RandomNavPoint();
        for (int i = 0; i < 10; i++)
        {
            var c = RandomNavPoint();
            if (AlivePlayers().All(p => c.DistanceTo(p.GlobalPosition) > 30)) { pos = c; break; }
        }
        b.Position = pos + new Vector3(0, 0.1f, 0);
        _bots.AddChild(b, true);
    }

    // ---------- stash en disco (solo servidor) ----------

    static string SanitizeName(string name)
    {
        var clean = new string((name ?? "").Trim().Where(c => char.IsLetterOrDigit(c) || c == '_' || c == '-').ToArray());
        if (clean.Length == 0) clean = "Jugador";
        return clean.Length > 16 ? clean[..16] : clean;
    }

    static string StashPath(string name) => $"user://stashes/{name.ToLowerInvariant()}.json";

    static List<string> LoadStash(string name)
    {
        var path = StashPath(name);
        if (!FileAccess.FileExists(path)) return new List<string> { Items.Medkit, Items.Medkit, "mun_9mm" };
        var data = Json.ParseString(FileAccess.GetFileAsString(path));
        var list = new List<string>();
        if (data.VariantType == Variant.Type.Dictionary && data.AsGodotDictionary().TryGetValue("items", out var items))
            foreach (var v in items.AsGodotArray()) list.Add(v.AsString());
        return list;
    }

    static void SaveStash(Profile prof)
    {
        DirAccess.MakeDirRecursiveAbsolute("user://stashes");
        using var f = FileAccess.Open(StashPath(prof.Name), FileAccess.ModeFlags.Write);
        var arr = new Godot.Collections.Array();
        foreach (var s in prof.Stash) arr.Add(s);
        f.StoreString(Json.Stringify(new Godot.Collections.Dictionary { ["name"] = prof.Name, ["items"] = arr }, "  "));
    }
}
