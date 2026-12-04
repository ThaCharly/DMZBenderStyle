using System.Collections.Generic;
using System.Linq;
using Godot;

namespace Extraction;

/// Armas del jugador.
///
/// Servidor: decide todo. Qué arma está en la mano, cuántas balas hay en cada
/// cargador, cuándo termina una recarga, si un disparo vale y adónde va.
/// La munición son cajas en la mochila; al recargar se abre una caja y lo que
/// sobra queda "suelto" (se pierde al morir o extraer).
///
/// Cliente dueño: muestra el arma, aplica el retroceso a su mira, hace zoom al
/// apuntar y pide disparar/recargar/cambiar. Lo que ve del cargador es lo que
/// le mandó el servidor (WeaponState).
public partial class Player
{
    // Para los demás: qué arma tiene en la mano (se replica).
    [Export] public string HeldWeapon { get; set; } = "";

    // ---------- servidor ----------
    string _equipped;
    readonly Dictionary<string, int> _mags = new();
    readonly Dictionary<string, int> _loose = new();
    double _reloadEnd = -1;
    double _nextShotServer;
    readonly RandomNumberGenerator _srvRng = new();

    // ---------- cliente dueño ----------
    WeaponDef _cw;
    int _cMag, _cReserve;
    double _cReloadUntil;
    string[] _cWeapons = System.Array.Empty<string>();
    double _nextShotClient;
    bool _ads, _triggerWasDown, _testWantFire;
    float _kick;            // retroceso visual del modelo
    Node3D _viewmodel;
    OmniLight3D _flash;
    double _flashUntil;

    // =====================================================================
    // Servidor
    // =====================================================================

    List<string> OwnedWeapons() =>
        Inventory.Where(Weapons.IsWeapon).Distinct()
                 .OrderBy(id => Weapons.Get(id).Slot).ToList();

    int Reserve(string ammo) =>
        _loose.GetValueOrDefault(ammo) + Inventory.Count(i => i == ammo) * Items.Get(ammo).Rounds;

    /// Llamar cada vez que cambia la mochila (loot, botiquín, recarga, entrada).
    public void OnInventoryChanged()
    {
        foreach (var w in OwnedWeapons())
            if (!_mags.ContainsKey(w)) _mags[w] = Weapons.Get(w).Mag;   // arma nueva: viene cargada
        if (_equipped == null || !Inventory.Contains(_equipped))
        {
            var owned = OwnedWeapons();
            Equip(owned.Count > 0 ? owned[0] : null);
        }
        SendWeaponState();
    }

    void Equip(string id)
    {
        _equipped = id;
        _reloadEnd = -1;
        HeldWeapon = id ?? "";
        _nextShotServer = Net.Now + 0.35;   // sacar el arma tarda un poco
    }

    void SendWeaponState()
    {
        var w = Weapons.Get(_equipped);
        Net.ToPeer(this, OwnerId, MethodName.WeaponState,
            _equipped ?? "", w == null ? 0 : _mags.GetValueOrDefault(_equipped),
            w == null ? 0 : Reserve(w.Ammo),
            _reloadEnd > 0 ? (float)(_reloadEnd - Net.Now) : 0f,
            OwnedWeapons().ToArray());
    }

    void ServerWeaponTick()
    {
        if (_reloadEnd < 0 || Net.Now < _reloadEnd || Dead) return;
        _reloadEnd = -1;
        var w = Weapons.Get(_equipped);
        if (w == null) return;
        int need = w.Mag - _mags.GetValueOrDefault(_equipped);
        bool openedBox = false;
        while (need > 0)
        {
            int loose = _loose.GetValueOrDefault(w.Ammo);
            if (loose == 0)
            {
                if (!Inventory.Remove(w.Ammo)) break;
                loose = Items.Get(w.Ammo).Rounds;
                openedBox = true;
            }
            int take = Mathf.Min(need, loose);
            _loose[w.Ammo] = loose - take;
            _mags[_equipped] += take;
            need -= take;
        }
        if (openedBox) Raid.I.SendInventory(this);   // también manda el estado del arma
        else SendWeaponState();
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    void ServerShoot(float yaw, float pitch, bool ads)
    {
        if (!Multiplayer.IsServer() || Net.Sender(this) != OwnerId || Dead) return;
        var w = Weapons.Get(_equipped);
        double now = Net.Now;
        if (w == null || _reloadEnd > 0) return;
        if (now < _nextShotServer - 0.03) return;          // más rápido que el arma: ignorar
        if (_mags.GetValueOrDefault(_equipped) <= 0) { SendWeaponState(); return; }
        _nextShotServer = now + w.Interval;
        _mags[_equipped]--;

        float spread = ads ? w.SpreadAds : w.SpreadHip;
        if (new Vector2(Velocity.X, Velocity.Z).Length() > 1f) spread += w.SpreadMove;
        if (!_grounded) spread += 0.05f;
        var forward = LookDir(yaw, pitch);
        for (int i = 0; i < w.Pellets; i++)
        {
            var dir = (forward + new Vector3(_srvRng.Randfn(0, spread), _srvRng.Randfn(0, spread), _srvRng.Randfn(0, spread))).Normalized();
            Raid.I.FireRay(this, EyePosition, dir, w.Damage, OwnerId, DisplayName, w);
        }
        SendWeaponState();
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    void ServerReload()
    {
        if (!Multiplayer.IsServer() || Net.Sender(this) != OwnerId || Dead) return;
        var w = Weapons.Get(_equipped);
        if (w == null || _reloadEnd > 0) return;
        if (_mags.GetValueOrDefault(_equipped) >= w.Mag || Reserve(w.Ammo) == 0) return;
        _reloadEnd = Net.Now + w.Reload;
        SendWeaponState();
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    void ServerEquip(string id)
    {
        if (!Multiplayer.IsServer() || Net.Sender(this) != OwnerId || Dead) return;
        if (id == _equipped || !Weapons.IsWeapon(id) || !Inventory.Contains(id)) return;
        Equip(id);
        SendWeaponState();
    }

    // =====================================================================
    // Cliente dueño
    // =====================================================================

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    void WeaponState(string id, int mag, int reserve, float reloadLeft, string[] owned)
    {
        var prev = _cw;
        _cw = Weapons.Get(id);
        _cMag = mag;
        _cReserve = reserve;
        _cReloadUntil = Net.Now + reloadLeft;
        _cWeapons = owned;
        if (prev != _cw) UpdateViewmodel();
    }

    void HandleWeaponInput(InputEvent e)
    {
        if (e.IsActionPressed("reload")) RequestReload();
        else if (e.IsActionPressed("weapon_next")) Cycle(1);
        else if (e.IsActionPressed("weapon_prev")) Cycle(-1);
        else
            for (int i = 0; i < 5; i++)
                if (e.IsActionPressed($"weapon_{i + 1}") && i < _cWeapons.Length)
                    Net.ToServer(this, MethodName.ServerEquip, _cWeapons[i]);
    }

    void Cycle(int dir)
    {
        if (_cWeapons.Length < 2 || _cw == null) return;
        int i = System.Array.IndexOf(_cWeapons, _cw.Id);
        Net.ToServer(this, MethodName.ServerEquip, _cWeapons[(i + dir + _cWeapons.Length) % _cWeapons.Length]);
    }

    void RequestReload()
    {
        if (_cw != null && Net.Now >= _cReloadUntil && _cMag < _cw.Mag && _cReserve > 0)
            Net.ToServer(this, MethodName.ServerReload);
    }

    /// Cada tick de física del dueño: gatillo.
    void ClientWeaponTick()
    {
        bool captured = Input.MouseMode == Input.MouseModeEnum.Captured;
        _ads = !TestBot && captured && Input.IsActionPressed("aim") && _cw != null;
        bool down = TestBot ? _testWantFire : captured && Input.IsActionPressed("shoot");
        bool pressed = down && !_triggerWasDown;
        _triggerWasDown = down;
        if (_cw == null || !down || Net.Now < _cReloadUntil) return;
        if (!_cw.Auto && !pressed && !TestBot) return;
        if (Net.Now < _nextShotClient) return;
        if (_cMag <= 0) { if (pressed || TestBot) RequestReload(); return; }
        _nextShotClient = Net.Now + _cw.Interval;
        _cMag--;   // se corrige con el próximo WeaponState
        Net.ToServer(this, MethodName.ServerShoot, _yaw, _pitch, _ads);
        // Retroceso: la mira sube (y un poco al costado). Apuntando, menos.
        float r = _cw.Recoil * (_ads ? 0.6f : 1f);
        _pitch = Mathf.Clamp(_pitch + r, -MaxPitch, MaxPitch);
        _yaw += (float)GD.RandRange(-r, r) * 0.35f;
        _kick = 1f;
        _flashUntil = Net.Now + 0.04;
    }

    /// Cada frame del dueño: zoom, modelo del arma, HUD.
    void ClientWeaponProcess(float delta)
    {
        float fov = _ads && _cw != null ? _cw.AdsFov : 80f;
        _camera.Fov = Mathf.Lerp(_camera.Fov, fov, 1f - Mathf.Exp(-14f * delta));
        _kick = Mathf.MoveToward(_kick, 0, delta * 8f);
        bool reloading = Net.Now < _cReloadUntil;
        if (_viewmodel != null)
        {
            var hip = new Vector3(0.26f, -0.26f, -0.55f);
            // Miras (lo más alto del arma) apenas debajo del centro de la cámara.
            var ads = new Vector3(0, -_gunTop - 0.012f, -0.38f);
            var pos = _ads ? ads : hip;
            if (reloading) pos += new Vector3(0, -0.15f, 0.05f);
            pos += new Vector3(0, 0, 0.06f * _kick);
            _viewmodel.Position = _viewmodel.Position.Lerp(pos, 1f - Mathf.Exp(-16f * delta));
            _viewmodel.Rotation = new Vector3(0.08f * _kick + (reloading ? -0.5f : 0), 0, reloading ? 0.6f : 0);
            // Con el tirador apuntando, ocultar el modelo (mira telescópica).
            _viewmodel.Visible = _cw != null && !(_ads && _cw.Id == "tirador" && _camera.Fov < 40);
            _flash.Visible = Net.Now < _flashUntil;
        }
        Hud.I.SetWeapon(_cw == null ? null : Items.Get(_cw.Id).Name, _cMag, _cw?.Mag ?? 0, _cReserve,
            reloading ? (float)(_cReloadUntil - Net.Now) : 0, _ads && _cw?.Id == "tirador");
    }

    void BuildViewmodel()
    {
        _viewmodel = new Node3D { Position = new Vector3(0.26f, -0.26f, -0.55f), Visible = false };
        _camera.AddChild(_viewmodel);
        _flash = new OmniLight3D { LightColor = new Color(1, 0.8f, 0.4f), OmniRange = 4, LightEnergy = 3, Visible = false };
        _viewmodel.AddChild(_flash);
    }

    static readonly System.Collections.Generic.Dictionary<string, string> GunModels = new()
    {
        ["pistola"] = "polyhaven:service_pistol", ["subfusil"] = "armas/P90.fbx", ["escopeta"] = "armas/Shotgun.fbx",
        ["rifle"] = "armas/Rifle.fbx", ["tirador"] = "polyhaven:bolt_action_rifle_7_62",
    };

    /// Modelo del arma centrado, con el caño hacia -Z y el largo de ModelSize.Z.
    public static Node3D GunModel(WeaponDef w, bool shadows)
    {
        string path = GunModels[w.Id];
        if (path.StartsWith("polyhaven:"))
        {
            // Poly Haven: Y arriba, largo a lo largo de X; se gira para que el caño (+X) mire a -Z.
            string id = path["polyhaven:".Length..];
            string[] keep = id == "service_pistol"
                ? new[] { "service_pistol_pistol_a", "service_pistol_slide_a", "service_pistol_hammer_a", "service_pistol_trigger_a" }
                : new[] { "bolt_action_rifle_7_62", "bolt_action_rifle_7_62_scope", "bolt_action_rifle_7_62_bolt_a", "bolt_action_rifle_7_62_trigger" };
            var pm = Models.Make(Models.Ph(id), w.ModelSize.Z, byLength: true, keep: keep);
            pm.Position = new Vector3(0, -w.ModelSize.Y * 0.4f, 0);
            var ph = new Node3D();
            var r = new Node3D { RotationDegrees = new Vector3(0, PhGunYaw, 0) };
            r.AddChild(pm);
            ph.AddChild(r);
            foreach (var mi in Models.Meshes(pm))
                mi.CastShadow = shadows ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off;
            return ph;
        }
        // Quaternius: quedan con el caño hacia -Y y la parte de arriba hacia -Z: se acuestan.
        // El P90 y la escopeta traen el esqueleto escalado: el tamaño medido no es el que se ve.
        float fix = w.Id switch { "subfusil" => 1 / 3.13f, "escopeta" => 1 / 4.96f, _ => 1f };
        var m = Models.Make(path, w.ModelSize.Z * fix);
        m.Position = new Vector3(0, -w.ModelSize.Z * fix * 0.5f, 0);
        var holder = new Node3D();
        var rot = new Node3D { RotationDegrees = new Vector3(90, 0, 0) };
        rot.AddChild(m);
        holder.AddChild(rot);
        foreach (var mi in Models.Meshes(m))
            mi.CastShadow = shadows ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off;
        return holder;
    }

    public static float PhGunYaw = 90;
    Node3D _gunModel;
    float _gunTop = 0.13f;

    void UpdateViewmodel()
    {
        if (_viewmodel == null) return;
        _gunModel?.QueueFree();
        _gunModel = null;
        if (_cw == null) { _viewmodel.Visible = false; return; }
        _gunModel = GunModel(_cw, false);
        _viewmodel.AddChild(_gunModel);
        var b = Models.Bounds(_gunModel);
        _gunTop = b.End.Y;
        _flash.Position = new Vector3(0, 0.02f, -_cw.ModelSize.Z / 2 - 0.05f);
    }

    // Arma de los demás jugadores (solo para verla).
    Node3D _remoteGun;
    string _remoteGunId;

    void BuildRemoteGun()
    {
        _remoteGun = new Node3D { Position = new Vector3(0.25f, -0.25f, -0.35f) };
        GetNode<Node3D>("Head").AddChild(_remoteGun);
    }

    void UpdateRemoteGun()
    {
        if (_remoteGun == null || _remoteGunId == HeldWeapon) return;
        _remoteGunId = HeldWeapon;
        var w = Weapons.Get(HeldWeapon);
        _remoteGun.Visible = w != null;
        foreach (var c in _remoteGun.GetChildren()) c.QueueFree();
        if (w != null) _remoteGun.AddChild(GunModel(w, true));
    }
}
