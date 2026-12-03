using System.Collections.Generic;
using Godot;

namespace Extraction;

public enum ItemKind { Loot, Medkit, Weapon, Ammo }

/// Rounds = balas por caja (solo munición). Weight = probabilidad relativa en el loot.
public record ItemDef(string Id, string Name, int Value, int Weight, Color Color, ItemKind Kind = ItemKind.Loot, int Rounds = 0);

/// Catálogo de objetos. Las armas tienen además sus stats en Weapons.
public static class Items
{
    public const string Medkit = "botiquin";
    public const int MedkitHeal = 40;

    public static readonly ItemDef[] List =
    {
        new("chatarra",   "Chatarra",            50, 34, new Color(0.55f, 0.5f, 0.45f)),
        new("cables",     "Cables",             120, 22, new Color(0.8f, 0.45f, 0.2f)),
        new(Medkit,       "Botiquín",           250, 10, new Color(0.9f, 0.2f, 0.2f), ItemKind.Medkit),
        new("bateria",    "Batería",            300, 10, new Color(0.3f, 0.7f, 0.3f)),
        new("placa",      "Placa de circuito",  800,  5, new Color(0.2f, 0.6f, 0.4f)),
        new("disco",      "Disco duro",        1500,  3, new Color(0.3f, 0.3f, 0.8f)),
        new("lingote",    "Lingote de oro",    5000,  1, new Color(1f, 0.8f, 0.2f)),

        new("mun_9mm",    "Munición 9 mm",       60, 14, new Color(0.8f, 0.7f, 0.3f), ItemKind.Ammo, 30),
        new("mun_556",    "Munición 5.56",      120,  8, new Color(0.8f, 0.7f, 0.3f), ItemKind.Ammo, 30),
        new("mun_12",     "Cartuchos cal. 12",   90,  7, new Color(0.8f, 0.3f, 0.2f), ItemKind.Ammo, 12),
        new("mun_762",    "Munición 7.62",      200,  4, new Color(0.8f, 0.7f, 0.3f), ItemKind.Ammo, 20),

        new("pistola",    "Pistola",            200,  5, new Color(0.2f, 0.2f, 0.22f), ItemKind.Weapon),
        new("subfusil",   "Subfusil",           700,  3, new Color(0.25f, 0.25f, 0.2f), ItemKind.Weapon),
        new("escopeta",   "Escopeta",           650,  3, new Color(0.35f, 0.25f, 0.15f), ItemKind.Weapon),
        new("rifle",      "Rifle de asalto",   1400,  2, new Color(0.2f, 0.25f, 0.2f), ItemKind.Weapon),
        new("tirador",    "Rifle de tirador",  2200,  1, new Color(0.3f, 0.3f, 0.25f), ItemKind.Weapon),
    };

    static readonly Dictionary<string, ItemDef> ById = new();
    static int _totalWeight;

    static Items()
    {
        foreach (var d in List) { ById[d.Id] = d; _totalWeight += d.Weight; }
    }

    public static ItemDef Get(string id) =>
        ById.TryGetValue(id, out var d) ? d : new ItemDef(id, id, 0, 0, Colors.White);

    public static string RandomId(RandomNumberGenerator rng)
    {
        int r = rng.RandiRange(1, _totalWeight);
        foreach (var d in List)
        {
            r -= d.Weight;
            if (r <= 0) return d.Id;
        }
        return List[0].Id;
    }

    public static int TotalValue(IEnumerable<string> ids)
    {
        int v = 0;
        foreach (var id in ids) v += Get(id).Value;
        return v;
    }

    /// "3× Chatarra (150)" en orden de valor, para listas en pantalla.
    public static List<string> Summary(IEnumerable<string> ids)
    {
        var count = new Dictionary<string, int>();
        foreach (var id in ids) count[id] = count.GetValueOrDefault(id) + 1;
        var keys = new List<string>(count.Keys);
        keys.Sort((a, b) => Get(b).Value.CompareTo(Get(a).Value));
        var lines = new List<string>();
        foreach (var k in keys)
        {
            var d = Get(k);
            string extra = d.Kind == ItemKind.Ammo ? $" ×{d.Rounds}" : "";
            lines.Add($"{count[k]}× {d.Name}{extra}  ({Fmt(d.Value * count[k])})");
        }
        return lines;
    }

    /// Números con espacio de miles: 12 500.
    public static string Fmt(int n) =>
        n.ToString("#,0", new System.Globalization.NumberFormatInfo { NumberGroupSeparator = " " });
}
