using Godot;
using System.Collections.Generic;

namespace Extraction;

/// Pueblo rural habitado: caminos, casas con interior, galpones, objetos y vegetación.
/// Texturas de ambientCG y modelos de Poly Haven (CC0). Se genera igual en todos los equipos.
public class Village
{
    readonly Node3D _nav;      // lo sólido (entra al navmesh)
    readonly Node3D _deco;       // lo que se atraviesa
    readonly RandomNumberGenerator _rng;
    readonly List<(Vector2 c, Vector2 half, float yaw)> _lots = new();
    readonly float _half;

    public Village(Node3D nav, Node3D deco, RandomNumberGenerator rng, float mapHalf)
    {
        _nav = nav; _deco = deco; _rng = rng; _half = mapHalf;
    }

    // ---------- materiales ----------
    static StandardMaterial3D Siding(int v) => v switch
    {
        0 => Graphics.Tex("WoodSiding008", 2.5f),
        1 => Graphics.Tex("WoodSiding005", 2.5f, new Color(0.85f, 0.8f, 0.75f)),
        2 => Graphics.Tex("PaintedWood007C", 2f, new Color(0.75f, 0.82f, 0.85f)),
        3 => Graphics.Tex("Plaster001", 3f, new Color(0.92f, 0.86f, 0.74f)),
        _ => Graphics.Tex("Bricks105", 2.5f),
    };
    static StandardMaterial3D Roof(bool metal) => metal
        ? Graphics.Tex("CorrugatedSteel007A", 2f, new Color(0.55f, 0.45f, 0.4f))
        : Graphics.Tex("RoofingTiles013A", 2f, new Color(0.75f, 0.6f, 0.55f));
    static StandardMaterial3D Trim => Graphics.Tex("PaintedWood007C", 1.5f, new Color(0.95f, 0.93f, 0.88f));
    static StandardMaterial3D Floor => Graphics.Tex("WoodFloor051", 2f);
    static StandardMaterial3D Planks => Graphics.Tex("Planks037A", 2f);
    static StandardMaterial3D Concrete => Graphics.Tex("Concrete034", 3f, new Color(0.75f, 0.73f, 0.7f));
    public static StandardMaterial3D Ground => Graphics.Tex("Ground037", 4f, new Color(0.85f, 0.82f, 0.72f));
    static StandardMaterial3D Road => Graphics.Tex("Ground054", 3f, new Color(0.8f, 0.75f, 0.68f));
    static StandardMaterial3D Gravel => Graphics.Tex("Gravel023", 1.5f, new Color(0.65f, 0.62f, 0.58f));
    static StandardMaterial3D Bark => Graphics.Tex("Bark014", 1.2f);

    // ---------- piezas ----------
    void Solid(Node3D parent, Transform3D xf, Vector3 size, Material mat, bool shadow = true)
    {
        var body = new StaticBody3D { Transform = xf };
        body.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = size } });
        body.AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = size },
            MaterialOverride = mat,
            CastShadow = shadow ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off,
        });
        parent.AddChild(body);
    }

    static void Visual(Node3D parent, Transform3D xf, Mesh mesh, Material mat)
    {
        parent.AddChild(new MeshInstance3D { Transform = xf, Mesh = mesh, MaterialOverride = mat });
    }

    record struct Hole(float X, float W, float Bottom, float Top);

    /// Pared a lo largo de X (centrada en el origen local), con aberturas.
    void Wall(Node3D parent, Transform3D xf, float len, float h, float t, Hole[] holes, Material mat)
    {
        float x = -len / 2;
        System.Array.Sort(holes, (a, b) => a.X.CompareTo(b.X));
        foreach (var o in holes)
        {
            float l = o.X - o.W / 2;
            if (l - x > 0.01f) Solid(parent, xf * T(new Vector3((x + l) / 2, h / 2, 0)), new Vector3(l - x, h, t), mat);
            if (o.Bottom > 0.01f) Solid(parent, xf * T(new Vector3(o.X, o.Bottom / 2, 0)), new Vector3(o.W, o.Bottom, t), mat);
            if (h - o.Top > 0.01f) Solid(parent, xf * T(new Vector3(o.X, (o.Top + h) / 2, 0)), new Vector3(o.W, h - o.Top, t), mat);
            // Marco
            float ft = t + 0.06f, fw = 0.08f;
            Visual(parent, xf * T(new Vector3(o.X - o.W / 2 - fw / 2, (o.Bottom + o.Top) / 2, 0)), new BoxMesh { Size = new Vector3(fw, o.Top - o.Bottom, ft) }, Trim);
            Visual(parent, xf * T(new Vector3(o.X + o.W / 2 + fw / 2, (o.Bottom + o.Top) / 2, 0)), new BoxMesh { Size = new Vector3(fw, o.Top - o.Bottom, ft) }, Trim);
            Visual(parent, xf * T(new Vector3(o.X, o.Top + fw / 2, 0)), new BoxMesh { Size = new Vector3(o.W + fw * 2, fw, ft) }, Trim);
            if (o.Bottom > 0.01f)
                Visual(parent, xf * T(new Vector3(o.X, o.Bottom - fw / 2, 0)), new BoxMesh { Size = new Vector3(o.W + fw * 2, fw, ft + 0.08f) }, Trim);
            x = o.X + o.W / 2;
        }
        if (len / 2 - x > 0.01f) Solid(parent, xf * T(new Vector3((x + len / 2) / 2, h / 2, 0)), new Vector3(len / 2 - x, h, t), mat);
    }

    static Transform3D T(Vector3 p) => new(Basis.Identity, p);
    static Transform3D TR(Vector3 p, float yawDeg) => new(new Basis(Vector3.Up, Mathf.DegToRad(yawDeg)), p);

    // ---------- casa ----------
    /// Casa de una planta con puerta al frente (+Z local), ventanas, techo a dos aguas e interior amueblado.
    void House(Vector3 center, float yaw, float w, float d, bool barn)
    {
        var root = new Node3D { Position = center, RotationDegrees = new Vector3(0, yaw, 0) };
        _nav.AddChild(root);
        float h = barn ? 4.2f : 3f, t = 0.2f;
        var wall = barn ? Graphics.Tex("CorrugatedSteel007A", 2f, new Color(0.6f, 0.52f, 0.46f)) : Siding(_rng.RandiRange(0, 4));
        float doorW = barn ? 3.2f : 1.4f, doorH = barn ? 3.4f : 2.25f;

        // Base y piso
        Solid(root, T(new Vector3(0, 0.15f, 0)), new Vector3(w + 0.3f, 0.3f, d + 0.3f), Concrete);
        Visual(root, T(new Vector3(0, 0.31f, 0)), new BoxMesh { Size = new Vector3(w - t, 0.02f, d - t) }, barn ? Concrete : Floor);
        var up = T(new Vector3(0, 0.3f, 0));

        Hole Win(float x) => new(x, 1.1f, 0.95f, 2.15f);
        var front = new List<Hole> { new(barn ? 0 : -w / 4, doorW, 0, doorH) };
        if (!barn) front.Add(Win(w / 4));
        var back = new List<Hole>();
        if (!barn) { back.Add(Win(-w / 4)); back.Add(Win(w / 4)); }
        else back.Add(new Hole(0, 1.4f, 0, 2.25f));
        var side = barn ? new List<Hole> { new(0, 1.6f, 1.6f, 2.6f) } : new List<Hole> { Win(0) };

        Wall(root, up * T(new Vector3(0, 0, d / 2 - t / 2)), w, h, t, front.ToArray(), wall);
        Wall(root, up * TR(new Vector3(0, 0, -d / 2 + t / 2), 180), w, h, t, back.ToArray(), wall);
        Wall(root, up * TR(new Vector3(w / 2 - t / 2, 0, 0), 90), d - t * 2, h, t, side.ToArray(), wall);
        Wall(root, up * TR(new Vector3(-w / 2 + t / 2, 0, 0), -90), d - t * 2, h, t, side.ToArray(), wall);
        // Paredes internas en casas grandes
        if (!barn && w > 9)
            Wall(root, up * TR(new Vector3(w / 8, 0, -d / 4 + 0.1f), 90), d / 2 - 0.2f, h, 0.15f, new[] { new Hole(-d / 8 + 0.1f, 1.2f, 0, 2.2f) }, Siding(3));

        // Techo a dos aguas (cumbrera a lo largo de X) con aleros
        float rise = barn ? 2.2f : 1.7f, over = 0.45f;
        float slopeLen = Mathf.Sqrt(d * d / 4 + rise * rise) + over;
        float ang = Mathf.Atan2(rise, d / 2);
        var roofMat = Roof(barn || _rng.Randf() < 0.3f);
        foreach (int sgn in new[] { 1, -1 })
        {
            var basis = new Basis(Vector3.Right, sgn * ang);
            var p = new Vector3(0, 0.3f + h + rise / 2, sgn * d / 4);
            // desplazar hacia afuera por el alero
            p += basis * new Vector3(0, 0, sgn * over / 2);
            Solid(root, new Transform3D(basis, p), new Vector3(w + over * 2, 0.12f, slopeLen), roofMat);
        }
        // Hastiales (triángulos) en los extremos
        foreach (int sgn in new[] { 1, -1 })
            Visual(root, TR(new Vector3(sgn * (w / 2 - t / 2), 0.3f + h + rise / 2, 0), 90),
                new PrismMesh { Size = new Vector3(d, rise, t) }, wall);
        // Escalón de entrada
        Solid(root, T(new Vector3(barn ? 0 : -w / 4, 0.08f, d / 2 + 0.5f)), new Vector3(doorW + 0.6f, 0.16f, 0.8f), Concrete);

        Furnish(root, w, d, barn);
        bool rotated = Mathf.Abs(Mathf.Sin(Mathf.DegToRad(yaw))) > 0.5f;
        _lots.Add((new Vector2(center.X, center.Z), (rotated ? new Vector2(d, w) : new Vector2(w, d)) / 2 + Vector2.One * 1.5f, yaw));
    }

    void Furnish(Node3D root, float w, float d, bool barn)
    {
        float y = 0.32f;
        Vector3 P(float fx, float fz) => new(fx * (w / 2 - 1.1f), y, fz * (d / 2 - 1.1f));
        if (barn)
        {
            Prop(root, "steel_frame_shelves_01", P(-1, -1), 0, Models.Collision.Box);
            Prop(root, "wooden_barrels_01", P(1, -1), 30, Models.Collision.Box);
            Prop(root, "portable_generator", P(1, 0.2f), -90, Models.Collision.Box);
            Prop(root, "old_tyre", P(-1, 0.3f), 0, Models.Collision.None);
            Prop(root, "metal_jerrycan", P(-0.7f, -0.7f), 20, Models.Collision.None);
            Prop(root, "wooden_crate_02", P(0.6f, -1), 0, Models.Collision.Box);
            return;
        }
        Prop(root, "WoodenTable_01", P(0.4f, 0.2f), 0, Models.Collision.Box);
        Prop(root, "painted_wooden_chair_01", P(0.4f, 0.2f) + new Vector3(0.8f, 0, 0), -90, Models.Collision.None);
        Prop(root, "painted_wooden_chair_01", P(0.4f, 0.2f) + new Vector3(-0.8f, 0, 0), 90, Models.Collision.None);
        Prop(root, "sofa_02", P(-1, 0.4f), 90, Models.Collision.Box);
        Prop(root, "old_bed_frame", P(1, -1) + new Vector3(-0.3f, 0, 0.3f), 0, Models.Collision.Box);
        Prop(root, "steel_frame_shelves_01", P(-1, -1), 0, Models.Collision.Box);
        Prop(root, "cardboard_box_01", P(-0.6f, -1), 15, Models.Collision.None);
    }

    // Escala base de los que no vienen a tamaño real.
    static readonly Dictionary<string, float> BaseScale = new()
    {
        ["steel_frame_shelves_01"] = 0.1f, ["rock_07"] = 6f, ["rock_09"] = 12f, ["stone_01"] = 12f,
        ["shrub_03"] = 2.5f, ["weed_plant_02"] = 3f,
    };

    // Distancia a la que dejan de dibujarse (los chicos desaparecen antes; con niebla no se nota).
    static float DrawRange(string id) => id switch
    {
        "shrub_02" or "shrub_03" => 45,
        "covered_car" or "modular_chainlink_fence" or "concrete_road_barrier_02" or "dead_tree_trunk" => 0,
        _ when id.StartsWith("rock") || id.StartsWith("stone") || id.StartsWith("tree_") => 90,
        _ => 70,
    };

    Node3D Prop(Node3D parent, string id, Vector3 pos, float yaw, Models.Collision col, float scale = 1)
    {
        var n = Models.Place(parent, Models.Ph(id), -scale * BaseScale.GetValueOrDefault(id, 1f), pos, yaw, col);
        float range = DrawRange(id);
        bool shrub = id.StartsWith("shrub");
        foreach (var mi in Models.Meshes(n))
        {
            if (range > 0) { mi.VisibilityRangeEnd = range; mi.VisibilityRangeEndMargin = 5; mi.VisibilityRangeFadeMode = GeometryInstance3D.VisibilityRangeFadeModeEnum.Self; }
            if (shrub) mi.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        }
        return n;
    }

    // ---------- árbol ----------
    // Tronco y ramas con corteza, copa con tarjetas de follaje cruzadas (barato y se ve lleno).
    static StandardMaterial3D _leaves;
    static StandardMaterial3D Leaves => _leaves ??= new StandardMaterial3D
    {
        AlbedoTexture = GD.Load<Texture2D>("res://texturas/Follaje/follaje.png"),
        AlbedoColor = new Color(0.78f, 0.82f, 0.6f),
        Transparency = BaseMaterial3D.TransparencyEnum.AlphaScissor,
        AlphaScissorThreshold = 0.45f,
        AlphaAntialiasingMode = BaseMaterial3D.AlphaAntiAliasing.AlphaToCoverage,
        CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        Roughness = 0.85f,
        BacklightEnabled = true,
        Backlight = new Color(0.35f, 0.4f, 0.15f),
        TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
    };

    void Tree(Vector3 at)
    {
        float hgt = _rng.RandfRange(6, 10), r = _rng.RandfRange(0.22f, 0.35f);
        var root = new Node3D { Position = at, RotationDegrees = new Vector3(0, _rng.RandfRange(0, 360), 0) };
        _deco.AddChild(root);
        var wood = new SurfaceTool(); wood.Begin(Mesh.PrimitiveType.Triangles);
        var leaf = new SurfaceTool(); leaf.Begin(Mesh.PrimitiveType.Triangles);
        void Visual(Node3D _, Transform3D xf, PrimitiveMesh mesh, Material mat)
            => (mat == Leaves ? leaf : wood).AppendFrom(mesh, 0, xf);
        var trunk = new CylinderMesh { TopRadius = r * 0.55f, BottomRadius = r, Height = hgt * 0.75f, RadialSegments = 10 };
        Visual(root, T(new Vector3(0, hgt * 0.375f, 0)), trunk, Bark);
        // Ramas
        for (int i = 0; i < 4; i++)
        {
            float a = i * 90 + _rng.RandfRange(-25, 25), len = _rng.RandfRange(1.6f, 2.6f);
            var b = new Basis(Vector3.Up, Mathf.DegToRad(a)) * new Basis(Vector3.Right, Mathf.DegToRad(_rng.RandfRange(40, 60)));
            var basePos = new Vector3(0, hgt * _rng.RandfRange(0.45f, 0.65f), 0);
            Visual(root, new Transform3D(b, basePos + b * new Vector3(0, len / 2, 0)),
                new CylinderMesh { TopRadius = r * 0.2f, BottomRadius = r * 0.4f, Height = len, RadialSegments = 6 }, Bark);
        }
        // Copa: grupos de tarjetas cruzadas
        int clusters = _rng.RandiRange(9, 14);
        for (int i = 0; i < clusters; i++)
        {
            var c = new Vector3(_rng.RandfRange(-1, 1), 0, _rng.RandfRange(-1, 1)).Normalized() * _rng.RandfRange(0.3f, 2.4f);
            c.Y = hgt * _rng.RandfRange(0.62f, 0.98f);
            float s = _rng.RandfRange(2.2f, 3.4f);
            for (int k = 0; k < 3; k++)
            {
                var basis = new Basis(Vector3.Up, Mathf.DegToRad(k * 60 + _rng.RandfRange(0, 60)))
                          * new Basis(Vector3.Right, Mathf.DegToRad(_rng.RandfRange(-35, 35)));
                Visual(root, new Transform3D(basis, c), new QuadMesh { Size = new Vector2(s, s) }, Leaves);
            }
            // Una horizontal para que no se vea vacío desde abajo
            Visual(root, new Transform3D(new Basis(Vector3.Right, Mathf.DegToRad(90)), c), new QuadMesh { Size = new Vector2(s, s) }, Leaves);
        }
        root.AddChild(new MeshInstance3D { Mesh = wood.Commit(), MaterialOverride = Bark });
        root.AddChild(new MeshInstance3D { Mesh = leaf.Commit(), MaterialOverride = Leaves, VisibilityRangeEnd = 140 });
        var body = new StaticBody3D { Position = at + new Vector3(0, 1.5f, 0) };
        body.AddChild(new CollisionShape3D { Shape = new CylinderShape3D { Radius = r + 0.05f, Height = 3 } });
        _nav.AddChild(body);
    }

    // ---------- mapa ----------
    bool Free(Vector2 p, float r)
    {
        foreach (var e in Raid.Extracts)
            if (new Vector2(e.X, e.Z).DistanceTo(p) < r + 6) return false;
        if (Mathf.Abs(p.X) > _half - r - 1.5f || Mathf.Abs(p.Y) > _half - r - 1.5f) return false;
        foreach (var l in _lots)
            if (Mathf.Abs(p.X - l.c.X) < l.half.X + r + 0.5f && Mathf.Abs(p.Y - l.c.Y) < l.half.Y + r + 0.5f) return false;
        return true;
    }
    bool OnRoad(Vector2 p, float r) => Mathf.Abs(p.X) < 3.5f + r || Mathf.Abs(p.Y) < 3.5f + r;

    public void Build()
    {
        // Caminos en cruz y una calle de ripio
        Visual(_nav, T(new Vector3(0, 0.015f, 0)), new BoxMesh { Size = new Vector3(7, 0.03f, _half * 2) }, Road);
        Visual(_nav, T(new Vector3(0, 0.016f, 0)), new BoxMesh { Size = new Vector3(_half * 2, 0.03f, 7) }, Road);
        Visual(_nav, T(new Vector3(-25, 0.014f, 22)), new BoxMesh { Size = new Vector3(4, 0.03f, 30) }, Gravel);

        // Casas mirando a los caminos
        var spots = new (Vector2 p, float yaw)[]
        {
            (new(-11, 11), 180), (new(11, 11), 180), (new(-24, 11), 180), (new(24, 11), 180),
            (new(-11, -11), 0), (new(11, -11), 0), (new(24, -11), 0), (new(-24, -11), 0),
            (new(11, 26), -90), (new(-11, -26), 90), (new(11, -27), -90), (new(-11, 27), 90),
        };
        // yaw: el frente (+Z local) mira al camino
        foreach (var (p, yaw) in spots)
        {
            float w = _rng.RandfRange(8, 11), d = _rng.RandfRange(6.5f, 8);
            if (!Free(p, 0)) continue;
            // Girada 90°, el ancho corre a lo largo de Z: intercambiar para el lote.
            House(new Vector3(p.X, 0, p.Y), yaw, w, d, false);
        }
        // Galpones en las afueras
        foreach (var p in new Vector2[] { new(30, 30), new(-32, -30), new(32, -30), new(-34, 30) })
            if (Free(p, 6)) House(new Vector3(p.X, 0, p.Y), _rng.RandiRange(0, 3) * 90, 12, 9, true);

        // Objetos sueltos junto a las casas y en la calle
        string[] yard = { "Barrel_01", "barrel_03", "wooden_crate_01", "wooden_crate_02", "old_military_crate", "metal_jerrycan",
                          "propane_tank", "small_lpg_tank", "old_tyre", "metal_trash_can", "trashbag", "wooden_picnic_table",
                          "utility_box_01", "cardboard_box_01" };
        for (int i = 0; i < 90; i++)
        {
            var p = new Vector2(_rng.RandfRange(-46, 46), _rng.RandfRange(-46, 46));
            if (!Free(p, 0.6f) || OnRoad(p, 0)) continue;
            string id = yard[_rng.RandiRange(0, yard.Length - 1)];
            bool solid = id is "wooden_crate_01" or "wooden_crate_02" or "old_military_crate" or "wooden_picnic_table" or "utility_box_01" or "Barrel_01" or "barrel_03" or "propane_tank";
            Prop(_nav, id, new Vector3(p.X, 0, p.Y), _rng.RandfRange(0, 360), solid ? Models.Collision.Box : Models.Collision.None);
        }
        // Autos tapados y barreras en el camino
        for (int i = 0; i < 6; i++)
        {
            var p = new Vector2(_rng.RandfRange(-40, 40), 0);
            if (i % 2 == 1) p = new Vector2(0, p.X);
            p += new Vector2(i % 2 == 0 ? 0 : _rng.RandfRange(-2, 2), i % 2 == 0 ? _rng.RandfRange(-2, 2) : 0);
            if (!Free(p, 2.5f)) continue;
            Prop(_nav, i < 3 ? "covered_car" : "concrete_road_barrier_02", new Vector3(p.X, 0, p.Y), i % 2 == 0 ? 90 : 0, Models.Collision.Box);
        }
        // Alambrado en tramos
        for (int i = 0; i < 8; i++)
        {
            var p = new Vector2(_rng.RandfRange(-44, 44), _rng.RandfRange(-44, 44));
            if (!Free(p, 3) || OnRoad(p, 2)) continue;
            Prop(_nav, "modular_chainlink_fence", new Vector3(p.X, 0, p.Y), _rng.RandiRange(0, 1) * 90, Models.Collision.Box);
        }
        // Naturaleza
        for (int i = 0; i < 90; i++)
        {
            var p = new Vector2(_rng.RandfRange(-47, 47), _rng.RandfRange(-47, 47));
            if (!Free(p, 1.5f) || OnRoad(p, 1)) continue;
            Tree(new Vector3(p.X, 0, p.Y));
            _lots.Add((p, Vector2.One * 1.2f, 0));
        }
        string[] rocks = { "rock_07", "rock_09", "stone_01", "tree_stump_01", "dead_tree_trunk" };
        for (int i = 0; i < 22; i++)
        {
            var p = new Vector2(_rng.RandfRange(-46, 46), _rng.RandfRange(-46, 46));
            if (!Free(p, 1.5f) || OnRoad(p, 1)) continue;
            // Hundidas un poco: las rocas no tienen la base plana.
            Prop(_nav, rocks[_rng.RandiRange(0, rocks.Length - 1)], new Vector3(p.X, -0.2f, p.Y), _rng.RandfRange(0, 360), Models.Collision.Mesh, _rng.RandfRange(0.8f, 1.4f));
        }
        string[] shrubs = { "shrub_03", "shrub_03", "shrub_03", "shrub_02" };
        for (int i = 0; i < 160; i++)
        {
            var p = new Vector2(_rng.RandfRange(-48, 48), _rng.RandfRange(-48, 48));
            if (!Free(p, 0.3f) || OnRoad(p, 0.3f)) continue;
            Prop(_deco, shrubs[_rng.RandiRange(0, 2)], new Vector3(p.X, 0, p.Y), _rng.RandfRange(0, 360), Models.Collision.None, _rng.RandfRange(0.8f, 1.6f));
        }
    }
}
