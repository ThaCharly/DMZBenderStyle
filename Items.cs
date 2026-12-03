using System.Collections.Generic;
using Godot;

namespace Extraction;

public record ItemDef(string Id, string Name, int Value, int Weight, Color Color);

/// Catálogo de objetos. Weight = probabilidad relativa de aparecer en una caja.
public static class Items
{
    public const string Medkit = "botiquin";
    public const int MedkitHeal = 40;

    public static readonly ItemDef[] List =
    {
        new("chatarra",   "Chatarra",          50,  40, new Color(0.55f, 0.5f, 0.45f)),
        new("cables",     "Cables",           120,  25, new Color(0.8f, 0.45f, 0.2f)),
        new(Medkit,       "Botiquín",         250,  12, new Color(0.9f, 0.2f, 0.2f)),
        new("bateria",    "Batería",          300,  12, new Color(0.3f, 0.7f, 0.3f)),
        new("placa",      "Placa de circuito", 800,  6, new Color(0.2f, 0.6f, 0.4f)),
        new("disco",      "Disco duro",       1500,  4, new Color(0.3f, 0.3f, 0.8f)),
        new("lingote",    "Lingote de oro",   5000,  1, new Color(1f, 0.8f, 0.2f)),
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

    /// "3× Chatarra" en orden de valor, para listas en pantalla.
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
            lines.Add($"{count[k]}× {d.Name}  ({Fmt(d.Value * count[k])})");
        }
        return lines;
    }

    /// Números con espacio de miles: 12 500.
    public static string Fmt(int n) =>
        n.ToString("#,0", new System.Globalization.NumberFormatInfo { NumberGroupSeparator = " " });
}
