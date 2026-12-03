using System.Collections.Generic;
using Godot;

namespace Extraction;

/// Stats de cada arma. El Id es el mismo que su objeto en Items.
///   Spread*: dispersión en radianes (desvío típico) al tirar desde la cadera,
///   apuntando, y cuánto suma moverse.
///   Recoil: cuánto sube la mira por disparo (radianes). Lo aplica el cliente.
///   FullRange: hasta acá hace daño completo; después baja hasta 50 % a 2× esa distancia.
public record WeaponDef(
    string Id, string Ammo, int Damage, int Pellets, double Interval, bool Auto,
    int Mag, double Reload, float SpreadHip, float SpreadAds, float SpreadMove,
    float Recoil, float AdsFov, float FullRange, int Slot, Vector3 ModelSize);

public static class Weapons
{
    public const string Starter = "pistola";

    public static readonly WeaponDef[] List =
    {
        //   id          munición   daño perd  interv  auto   carg recarga hip    ads    mov    retro  fov  alcance slot  modelo
        new("pistola",  "mun_9mm",   28, 1,  0.16,  false, 12,  1.4,  0.020f, 0.006f, 0.02f, 0.020f, 65,  20, 2, new Vector3(0.05f, 0.12f, 0.22f)),
        new("subfusil", "mun_9mm",   20, 1,  0.075, true,  30,  2.0,  0.030f, 0.012f, 0.02f, 0.012f, 62,  22, 1, new Vector3(0.06f, 0.14f, 0.45f)),
        new("escopeta", "mun_12",    12, 9,  0.85,  false,  6,  2.6,  0.065f, 0.050f, 0.01f, 0.060f, 65,  12, 1, new Vector3(0.06f, 0.10f, 0.75f)),
        new("rifle",    "mun_556",   26, 1,  0.10,  true,  30,  2.3,  0.028f, 0.004f, 0.03f, 0.014f, 55,  45, 1, new Vector3(0.06f, 0.14f, 0.65f)),
        new("tirador",  "mun_762",   75, 1,  0.55,  false, 10,  2.8,  0.050f, 0.001f, 0.05f, 0.045f, 28, 100, 1, new Vector3(0.06f, 0.13f, 0.9f)),
    };

    static readonly Dictionary<string, WeaponDef> ById = new();
    static Weapons() { foreach (var w in List) ById[w.Id] = w; }

    public static WeaponDef Get(string id) => id != null && ById.TryGetValue(id, out var w) ? w : null;
    public static bool IsWeapon(string id) => id != null && ById.ContainsKey(id);

    /// Daño según distancia: completo hasta FullRange, baja a 50 % en 2× FullRange.
    public static float Falloff(WeaponDef w, float dist) =>
        dist <= w.FullRange ? 1f : Mathf.Max(0.5f, 1f - 0.5f * (dist - w.FullRange) / w.FullRange);
}
