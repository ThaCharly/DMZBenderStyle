using Godot;
using System.Collections.Generic;

namespace Extraction;

/// Ciudad holandesa (estilo Ámsterdam): canal con muelles y puentes, calles de asfalto con veredas,
/// manzanas de casas angostas de ladrillo de 3 a 5 pisos con frontones, locales con interior y una plaza.
/// Cada casa se arma en pocas mallas combinadas (cuerpo, molduras, vidrio, techo) para que rinda.
public class City
{
    public const float Half = 70f;
    const float StreetW = 9f, Sidewalk = 1.8f, CanalHalf = 5f, Kade = 7f, WaterY = -1.1f, BedY = -1.8f;
    static readonly float[] StreetX = { -45, -15, 15, 45 };
    static readonly float[] StreetZ = { -40, 40 };

    readonly Node3D _nav, _deco;
    readonly RandomNumberGenerator _rng;
    readonly List<Rect2> _taken = new();

    public City(Node3D nav, Node3D deco, RandomNumberGenerator rng) { _nav = nav; _deco = deco; _rng = rng; }

    // ---------- materiales ----------
    static StandardMaterial3D Brick(int i) => (i % 6) switch
    {
        0 => Graphics.Tex("Bricks101", 2.2f),
        1 => Graphics.Tex("Bricks097", 2.2f, new Color(0.85f, 0.8f, 0.78f)),
        2 => Graphics.Tex("Bricks085", 2.2f, new Color(0.7f, 0.6f, 0.55f)),
        3 => Graphics.Tex("Bricks059", 2.2f, new Color(0.75f, 0.68f, 0.62f)),
        4 => Graphics.Tex("Bricks101", 2.2f, new Color(0.55f, 0.45f, 0.42f)),
        _ => Graphics.Tex("Plaster001", 3f, new Color(0.9f, 0.86f, 0.78f)),
    };
    static StandardMaterial3D Trim => Graphics.Tex("PaintedWood007C", 1.5f, new Color(1.05f, 1.05f, 1.02f));
    static StandardMaterial3D DarkTrim => Graphics.Tex("PaintedWood007C", 1.5f, new Color(0.18f, 0.22f, 0.2f));
    static StandardMaterial3D RoofTiles(int i) => i % 3 == 0
        ? Graphics.Tex("RoofingTiles014A", 2f, new Color(0.7f, 0.55f, 0.5f))
        : Graphics.Tex("RoofingTiles013A", 2f, new Color(0.6f, 0.55f, 0.55f));
    static StandardMaterial3D Asphalt => Graphics.Tex("Asphalt031", 4f, new Color(0.62f, 0.62f, 0.62f));
    static StandardMaterial3D Paving => Graphics.Tex("PavingStones046", 2f, new Color(0.8f, 0.78f, 0.76f));
    static StandardMaterial3D Cobble => Graphics.Tex("PavingStones138", 2f, new Color(0.75f, 0.73f, 0.7f));
    static StandardMaterial3D Square => Graphics.Tex("PavingStones150", 3f);
    static StandardMaterial3D QuayStone => Graphics.Tex("Bricks085", 2f, new Color(0.55f, 0.52f, 0.5f));
    static StandardMaterial3D ShopFloor => Graphics.Tex("Tiles074", 2f, new Color(0.8f, 0.8f, 0.8f));
    static StandardMaterial3D _paint;
    static StandardMaterial3D Paint => _paint ??= new() { AlbedoColor = new Color(0.85f, 0.85f, 0.8f), Roughness = 0.7f };

    static StandardMaterial3D _glass;
    static StandardMaterial3D Glass => _glass ??= new StandardMaterial3D
    {
        AlbedoColor = new Color(0.08f, 0.1f, 0.11f),
        Roughness = 0.06f,
        Metallic = 0.6f,
        MetallicSpecular = 0.8f,
    };

    static ShaderMaterial _water;
    static ShaderMaterial Water()
    {
        if (_water != null) return _water;
        var shader = new Shader
        {
            Code = @"shader_type spatial;
render_mode cull_disabled;
uniform sampler2D normal_a : hint_normal, repeat_enable, filter_linear_mipmap;
uniform sampler2D normal_b : hint_normal, repeat_enable, filter_linear_mipmap;
void fragment() {
    vec2 p = (INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xz;
    vec3 na = texture(normal_a, p * 0.08 + vec2(TIME * 0.012, TIME * 0.005)).rgb;
    vec3 nb = texture(normal_b, p * 0.13 - vec2(TIME * 0.008, -TIME * 0.011)).rgb;
    NORMAL_MAP = normalize(mix(na, nb, 0.5));
    NORMAL_MAP_DEPTH = 0.6;
    ALBEDO = vec3(0.035, 0.05, 0.045);
    ROUGHNESS = 0.04;
    METALLIC = 0.0;
    SPECULAR = 0.6;
}",
        };
        NoiseTexture2D N(int seed, float f) => new()
        {
            Width = 512, Height = 512, Seamless = true, AsNormalMap = true, BumpStrength = 3f, GenerateMipmaps = true,
            Noise = new FastNoiseLite { Frequency = f, FractalOctaves = 3, Seed = seed },
        };
        _water = new ShaderMaterial { Shader = shader };
        _water.SetShaderParameter("normal_a", N(3, 0.01f));
        _water.SetShaderParameter("normal_b", N(9, 0.018f));
        return _water;
    }

    // ---------- utilidades ----------
    static Transform3D T(Vector3 p) => new(Basis.Identity, p);
    static Transform3D TR(Vector3 p, float yawDeg) => new(new Basis(Vector3.Up, Mathf.DegToRad(yawDeg)), p);

    void Solid(Node3D parent, Transform3D xf, Vector3 size, Material mat, bool visible = true)
    {
        var body = new StaticBody3D { Transform = xf };
        body.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = size } });
        if (visible) body.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = size }, MaterialOverride = mat });
        parent.AddChild(body);
    }

    static void Visual(Node3D parent, Transform3D xf, Mesh mesh, Material mat, float range = 0)
        => parent.AddChild(new MeshInstance3D { Transform = xf, Mesh = mesh, MaterialOverride = mat, VisibilityRangeEnd = range });

    /// Junta muchas cajas del mismo material en una malla (una sola llamada de dibujo).
    sealed class Batch
    {
        readonly Dictionary<Material, SurfaceTool> _st = new();
        public void Box(Material m, Transform3D xf, Vector3 size) => Add(m, new BoxMesh { Size = size }, xf);
        public void Add(Material m, PrimitiveMesh mesh, Transform3D xf)
        {
            if (!_st.TryGetValue(m, out var st)) { st = new SurfaceTool(); st.Begin(Mesh.PrimitiveType.Triangles); _st[m] = st; }
            st.AppendFrom(mesh, 0, xf);
        }
        public void Commit(Node3D parent, float range = 0)
        {
            foreach (var (m, st) in _st)
                parent.AddChild(new MeshInstance3D
                {
                    Mesh = st.Commit(), MaterialOverride = m,
                    VisibilityRangeEnd = m == (Material)Glass ? 0 : range,
                });
        }
    }

    bool Taken(Rect2 r)
    {
        foreach (var t in _taken) if (t.Intersects(r)) return true;
        return false;
    }

    static bool NearExtract(Vector2 p, float r)
    {
        foreach (var e in Raid.Extracts)
            if (new Vector2(e.X, e.Z).DistanceTo(p) < r) return true;
        return false;
    }

    Node3D Prop(Node3D parent, string id, Vector3 pos, float yaw, Models.Collision col, float scale = 1, float range = 70)
    {
        var n = Models.Place(parent, Models.Ph(id), -scale, pos, yaw, col);
        foreach (var mi in Models.Meshes(n)) if (range > 0) mi.VisibilityRangeEnd = range;
        return n;
    }

    // ---------- casa de canal ----------
    /// Casa angosta. origin: centro del frente a nivel vereda; yaw: el frente (+Z local) mira a la calle.
    void RowHouse(Vector3 origin, float yaw, float w, float depth, int index)
    {
        var root = new Node3D { Position = origin, RotationDegrees = new Vector3(0, yaw, 0) };
        _nav.AddChild(root);
        var b = new Batch();
        int floors = _rng.RandiRange(3, 5);
        float gh = 3.4f, fh = 3.0f, H = gh + (floors - 1) * fh;
        var brick = Brick(_rng.RandiRange(0, 5));
        var trim = _rng.Randf() < 0.8f ? Trim : DarkTrim;
        bool shop = _rng.Randf() < 0.45f;
        bool enterable = shop && _rng.Randf() < 0.55f;
        // El cuerpo va de z=-depth a z=0 (frente).
        float zc = -depth / 2;

        if (enterable)
        {
            // Planta baja abierta: paredes con vidriera y puerta; arriba, cuerpo macizo.
            Solid(root, T(new Vector3(0, gh + (H - gh) / 2, zc)), new Vector3(w, H - gh, depth), brick, false);
            b.Box(brick, T(new Vector3(0, gh + (H - gh) / 2, zc)), new Vector3(w, H - gh, depth));
            float t = 0.25f, doorW = 1.3f;
            float doorX = w / 2 - 0.4f - doorW / 2 - 0.2f;
            // frente: pilar izq, vidriera, puerta
            float vitX0 = -w / 2 + 0.4f, vitX1 = doorX - doorW / 2 - 0.3f;
            Solid(root, T(new Vector3(-w / 2 + 0.2f, gh / 2, -t / 2)), new Vector3(0.4f, gh, t), brick);
            Solid(root, T(new Vector3((vitX1 + doorX - doorW / 2) / 2, gh / 2, -t / 2)), new Vector3(doorX - doorW / 2 - vitX1, gh, t), brick);
            Solid(root, T(new Vector3((doorX + doorW / 2 + w / 2) / 2, gh / 2, -t / 2)), new Vector3(w / 2 - doorX - doorW / 2, gh, t), brick);
            Solid(root, T(new Vector3((vitX0 + vitX1) / 2, 0.35f, -t / 2)), new Vector3(vitX1 - vitX0, 0.7f, t), brick);
            Solid(root, T(new Vector3((vitX0 + vitX1) / 2, (2.6f + gh) / 2, -t / 2)), new Vector3(vitX1 - vitX0, gh - 2.6f, t), brick);
            Solid(root, T(new Vector3(doorX, (2.3f + gh) / 2, -t / 2)), new Vector3(doorW, gh - 2.3f, t), brick);
            // vidriera con vidrio que se rompe a la vista (sin colisión: se puede entrar por la puerta)
            b.Box(trim, T(new Vector3((vitX0 + vitX1) / 2, 0.72f, -0.05f)), new Vector3(vitX1 - vitX0, 0.06f, 0.3f));
            // fondo y costados
            Solid(root, T(new Vector3(0, gh / 2, -depth + t / 2)), new Vector3(w, gh, t), brick);
            Solid(root, T(new Vector3(-w / 2 + t / 2, gh / 2, zc)), new Vector3(t, gh, depth), brick);
            Solid(root, T(new Vector3(w / 2 - t / 2, gh / 2, zc)), new Vector3(t, gh, depth), brick);
            b.Box(ShopFloor, T(new Vector3(0, 0.01f, zc)), new Vector3(w - 2 * t, 0.02f, depth - t));
            b.Box(Paint, T(new Vector3(0, gh - 0.01f, zc)), new Vector3(w - 2 * t, 0.02f, depth - t));
            // interior
            float y = 0.02f;
            Prop(root, "steel_frame_shelves_01", new Vector3(-w / 2 + 0.8f, y, -depth + 0.7f), 0, Models.Collision.Box, 0.1f, 40);
            Prop(root, "cardboard_box_01", new Vector3(0.3f, y, -depth + 1.2f), 20, Models.Collision.None, 1, 40);
            Prop(root, "WoodenTable_01", new Vector3(0, y, zc), 90, Models.Collision.Box, 1, 40);
            if (_rng.Randf() < 0.5f) Prop(root, "metal_trash_can", new Vector3(w / 2 - 0.7f, y, -depth + 0.8f), 0, Models.Collision.None, 1, 40);
            var lamp = new OmniLight3D { Position = new Vector3(0, gh - 0.4f, zc), LightColor = new Color(1, 0.85f, 0.65f), OmniRange = 6, LightEnergy = 0.6f, ShadowEnabled = false };
            root.AddChild(lamp);
        }
        else
        {
            Solid(root, T(new Vector3(0, H / 2, zc)), new Vector3(w, H, depth), brick, false);
            b.Box(brick, T(new Vector3(0, H / 2, zc)), new Vector3(w, H, depth));
            if (shop)
            {
                // Local cerrado con persiana metálica
                Prop(root, "rollershutter_door", new Vector3(-w / 4, 0, 0.02f), 0, Models.Collision.None, 1.15f, 60);
                b.Box(Glass, T(new Vector3(w / 4, 1.5f, 0.005f)), new Vector3(w / 2 - 0.6f, 2.0f, 0.01f));
                b.Box(trim, T(new Vector3(w / 4, 2.55f, 0.04f)), new Vector3(w / 2 - 0.4f, 0.1f, 0.08f));
            }
            else
            {
                // Puerta con escalones
                b.Box(DarkTrim, T(new Vector3(-w / 4, 1.2f, 0.01f)), new Vector3(1.1f, 2.3f, 0.04f));
                b.Box(trim, T(new Vector3(-w / 4, 2.4f, 0.04f)), new Vector3(1.3f, 0.12f, 0.08f));
                b.Box(Paving, T(new Vector3(-w / 4, 0.1f, 0.35f)), new Vector3(1.6f, 0.2f, 0.7f));
                b.Box(Glass, T(new Vector3(w / 5, 1.8f, 0.005f)), new Vector3(1.0f, 1.5f, 0.01f));
                b.Box(trim, T(new Vector3(w / 5, 1.02f, 0.04f)), new Vector3(1.15f, 0.08f, 0.1f));
            }
        }
        // Cartel de local
        if (shop) b.Box(DarkTrim, T(new Vector3(0, gh - 0.35f, 0.06f)), new Vector3(w - 0.4f, 0.45f, 0.08f));

        // Ventanas de los pisos altos (mismo dibujo en el frente y el fondo)
        int nWin = Mathf.Max(1, (int)(w / 1.9f));
        float step = w / nWin;
        foreach (float face in new[] { 0f, -depth })
        {
            float dir = face == 0 ? 1 : -1;
            for (int f = 1; f < floors; f++)
            {
                float y0 = gh + (f - 1) * fh;
                // cornisa del piso
                b.Box(trim, T(new Vector3(0, y0, face + dir * 0.03f)), new Vector3(w, 0.08f, 0.06f));
                for (int k = 0; k < nWin; k++)
                {
                    float x = -w / 2 + step * (k + 0.5f);
                    float wh = f == floors - 1 ? 1.4f : 1.75f, ww = 0.95f;
                    float yc = y0 + 0.95f + wh / 2;
                    b.Box(Glass, T(new Vector3(x, yc, face + dir * 0.005f)), new Vector3(ww, wh, 0.01f));
                    float ft = 0.07f, fz = face + dir * 0.035f;
                    b.Box(trim, T(new Vector3(x - ww / 2, yc, fz)), new Vector3(ft, wh + ft, 0.07f));
                    b.Box(trim, T(new Vector3(x + ww / 2, yc, fz)), new Vector3(ft, wh + ft, 0.07f));
                    b.Box(trim, T(new Vector3(x, yc + wh / 2, fz)), new Vector3(ww + ft, ft, 0.07f));
                    b.Box(trim, T(new Vector3(x, yc - wh / 2, fz + dir * 0.03f)), new Vector3(ww + 0.2f, ft, 0.13f));
                    b.Box(trim, T(new Vector3(x, yc + wh * 0.15f, fz)), new Vector3(ww, 0.05f, 0.04f));   // travesaño
                    b.Box(trim, T(new Vector3(x, yc, fz)), new Vector3(0.05f, wh, 0.04f));                  // parante
                }
            }
        }

        // Remate: frontón a dos aguas (cumbrera hacia el fondo) o cornisa plana
        int style = _rng.RandiRange(0, 2);
        if (style < 2)
        {
            float rise = Mathf.Min(w * 0.55f, 3.4f);
            // frontón de ladrillo en el frente y el fondo
            b.Add(brick, new PrismMesh { Size = new Vector3(w, rise, 0.3f) }, T(new Vector3(0, H + rise / 2, -0.15f)));
            b.Add(brick, new PrismMesh { Size = new Vector3(w, rise, 0.3f) }, T(new Vector3(0, H + rise / 2, -depth + 0.15f)));
            // techo
            float slope = Mathf.Sqrt(w * w / 4 + rise * rise);
            float ang = Mathf.Atan2(rise, w / 2);
            var roof = RoofTiles(index);
            foreach (int s in new[] { 1, -1 })
            {
                var basis = new Basis(Vector3.Forward, s * ang);
                b.Box(roof, new Transform3D(basis, new Vector3(s * w / 4, H + rise / 2 + 0.06f, zc)), new Vector3(slope + 0.1f, 0.1f, depth - 0.5f));
            }
            // remate de la punta y ventanita del altillo
            b.Box(trim, T(new Vector3(0, H + rise + 0.1f, -0.1f)), new Vector3(0.3f, 0.35f, 0.25f));
            b.Box(Glass, T(new Vector3(0, H + rise * 0.35f, 0.005f)), new Vector3(0.7f, 0.9f, 0.01f));
            b.Box(trim, T(new Vector3(0, H + rise * 0.35f, 0.03f)), new Vector3(0.82f, 1.02f, 0.03f));
            // gancho de mudanza (típico)
            b.Box(DarkTrim, T(new Vector3(0, H + rise * 0.75f, 0.4f)), new Vector3(0.12f, 0.12f, 0.8f));
        }
        else
        {
            b.Box(trim, T(new Vector3(0, H + 0.25f, zc)), new Vector3(w + 0.1f, 0.5f, depth + 0.1f));
            b.Box(RoofTiles(index), T(new Vector3(0, H + 0.52f, zc)), new Vector3(w - 0.2f, 0.05f, depth - 0.2f));
        }
        b.Commit(root);

        if (_rng.Randf() < 0.15f) Prop(root, "exterior_aircon_unit", new Vector3(w / 3, gh + 1.0f, -depth - 0.25f), 180, Models.Collision.None, 1, 50);
    }

    /// Fila de casas a lo largo de un lado de manzana. a→b es la línea de fachada; normal: hacia la calle.
    void Row(Vector2 a, Vector2 b, Vector2 normal, float depth)
    {
        float len = a.DistanceTo(b);
        var dir = (b - a) / len;
        float yaw = Mathf.RadToDeg(Mathf.Atan2(normal.X, normal.Y));
        float x = 0;
        int i = 0;
        while (x < len - 3.5f)
        {
            float w = Mathf.Min(_rng.RandfRange(5f, 7.5f), len - x);
            if (len - x - w < 3.5f) w = len - x;
            var c = a + dir * (x + w / 2);
            // Callejón cada tanto para entrar al patio de la manzana
            bool alley = i > 0 && _rng.Randf() < 0.12f && len - x > 12;
            if (!NearExtract(c, 9) && !alley)
                RowHouse(new Vector3(c.X, 0.15f, c.Y), yaw, w - 0.02f, depth, i);
            x += alley ? 3.5f : w;
            i++;
        }
    }

    // ---------- mapa ----------
    public void Build()
    {
        float edge = Half;
        var ground = new Batch();
        var water = Water();
        // Suelo: dos mitades de asfalto (norte y sur del canal) + lecho del canal
        foreach (int s in new[] { 1, -1 })
            Solid(_nav, T(new Vector3(0, -0.5f, s * (CanalHalf + (edge - CanalHalf) / 2))), new Vector3(edge * 2, 1, edge - CanalHalf), Asphalt, false);
        ground.Box(Asphalt, T(new Vector3(0, -0.01f, CanalHalf + (edge - CanalHalf) / 2)), new Vector3(edge * 2, 0.02f, edge - CanalHalf));
        ground.Box(Asphalt, T(new Vector3(0, -0.01f, -(CanalHalf + (edge - CanalHalf) / 2))), new Vector3(edge * 2, 0.02f, edge - CanalHalf));
        Solid(_nav, T(new Vector3(0, BedY - 0.5f, 0)), new Vector3(edge * 2, 1, CanalHalf * 2), QuayStone);
        // Muros del canal
        foreach (int s in new[] { 1, -1 })
            Solid(_nav, T(new Vector3(0, (BedY + 0.0f) / 2, s * (CanalHalf + 0.3f))), new Vector3(edge * 2, -BedY, 0.6f), QuayStone);
        // Agua
        Visual(_nav, T(new Vector3(0, WaterY, 0)), new PlaneMesh { Size = new Vector2(edge * 2, CanalHalf * 2) }, water);
        // Escaleras para salir del canal
        foreach (float x in new[] { -55f, -2f, 30f, 58f })
            foreach (int s in new[] { 1, -1 })
                for (int k = 0; k < 7; k++)
                {
                    float y = BedY + 0.25f * (k + 1);
                    Solid(_nav, T(new Vector3(x, y - 0.125f, s * (CanalHalf - 0.15f - (6 - k) * 0.3f))), new Vector3(2.2f, 0.25f, 0.3f), QuayStone);
                }
        // Puentes (con baranda)
        foreach (float x in new[] { -30f, 0f, 30f })
        {
            Solid(_nav, T(new Vector3(x, -0.2f, 0)), new Vector3(7, 0.4f, CanalHalf * 2 + 1.2f), QuayStone);
            ground.Box(Cobble, T(new Vector3(x, 0.01f, 0)), new Vector3(7, 0.02f, CanalHalf * 2 + 1.2f));
            foreach (int s in new[] { 1, -1 })
                Solid(_nav, T(new Vector3(x + s * 3.3f, 0.5f, 0)), new Vector3(0.4f, 1.0f, CanalHalf * 2 + 1.2f), QuayStone);
            // arco visual bajo el puente
            Visual(_nav, T(new Vector3(x, -0.9f, 0)), new BoxMesh { Size = new Vector3(7.2f, 1.0f, 0.6f) }, QuayStone);
        }
        // Muelles empedrados a los lados del canal, con bolardos y árboles
        foreach (int s in new[] { 1, -1 })
        {
            ground.Box(Cobble, T(new Vector3(0, 0.02f, s * (CanalHalf + Kade / 2))), new Vector3(edge * 2, 0.02f, Kade));
            for (float x = -edge + 6; x < edge - 4; x += 9)
            {
                if (Mathf.Abs(x - -30) < 5 || Mathf.Abs(x) < 5 || Mathf.Abs(x - 30) < 5) continue;
                Tree(new Vector3(x + _rng.RandfRange(-1, 1), 0, s * (CanalHalf + 1.5f)));
            }
            for (float x = -edge + 3; x < edge; x += 4.5f)
                ground.Box(DarkTrim, T(new Vector3(x, 0.4f, s * (CanalHalf + 0.75f))), new Vector3(0.18f, 0.8f, 0.18f));
        }
        // Marcas viales en las calles
        foreach (float x in StreetX)
            for (float z = -edge; z < edge; z += 6)
                if (Mathf.Abs(z) > CanalHalf + Kade) ground.Box(Paint, T(new Vector3(x, 0.005f, z)), new Vector3(0.15f, 0.01f, 3));
        foreach (float z in StreetZ)
            for (float x = -edge; x < edge; x += 6)
                ground.Box(Paint, T(new Vector3(x, 0.005f, z)), new Vector3(3, 0.01f, 0.15f));

        // Manzanas
        var xs = new List<(float a, float b)>();
        float prev = -edge;
        foreach (float sx in StreetX) { xs.Add((prev, sx - StreetW / 2)); prev = sx + StreetW / 2; }
        xs.Add((prev, edge));
        var zs = new List<(float a, float b)>
        {
            (-edge, StreetZ[0] - StreetW / 2), (StreetZ[0] + StreetW / 2, -(CanalHalf + Kade)),
            (CanalHalf + Kade, StreetZ[1] - StreetW / 2), (StreetZ[1] + StreetW / 2, edge),
        };
        foreach (var (x0, x1) in xs)
            foreach (var (z0, z1) in zs)
            {
                bool plaza = x0 > -15 && x1 < 15 && z0 > 0 && z0 < 20;
                // Vereda elevada (cordón de 15 cm)
                Solid(_nav, T(new Vector3((x0 + x1) / 2, 0.075f, (z0 + z1) / 2)), new Vector3(x1 - x0, 0.15f, z1 - z0), Paving, false);
                ground.Box(plaza ? Square : Paving, T(new Vector3((x0 + x1) / 2, 0.075f, (z0 + z1) / 2)), new Vector3(x1 - x0, 0.15f, z1 - z0));
                if (plaza) { Plaza(x0, x1, z0, z1); continue; }
                Block(x0, x1, z0, z1, edge);
            }
        ground.Commit(_nav);
        StreetProps(edge);
    }

    void Block(float x0, float x1, float z0, float z1, float edge)
    {
        const float depth = 9f;
        float s = Sidewalk;
        bool nOpen = z1 < edge - 0.5f, sOpen = z0 > -edge + 0.5f, eOpen = x1 < edge - 0.5f, wOpen = x0 > -edge + 0.5f;
        // Lados que dan a calle o muelle; los que dan al borde del mapa quedan como fondo.
        // Vector2.Down = (0, +1) = hacia +Z
        if (nOpen) Row(new Vector2(x0 + s, z1 - s), new Vector2(x1 - s, z1 - s), Vector2.Down, depth);
        if (sOpen) Row(new Vector2(x1 - s, z0 + s), new Vector2(x0 + s, z0 + s), Vector2.Up, depth);
        float zi0 = z0 + s + (sOpen ? depth : 0), zi1 = z1 - s - (nOpen ? depth : 0);
        if (zi1 - zi0 > 5)
        {
            if (eOpen) Row(new Vector2(x1 - s, zi1), new Vector2(x1 - s, zi0), Vector2.Right, depth);
            if (wOpen) Row(new Vector2(x0 + s, zi0), new Vector2(x0 + s, zi1), Vector2.Left, depth);
        }
        // Patio interior: cajones y contenedores, se llega por los callejones
        float cx = (x0 + x1) / 2, cz = (z0 + z1) / 2;
        for (int i = 0; i < 4; i++)
        {
            var p = new Vector3(cx + _rng.RandfRange(-3, 3), 0.15f, cz + _rng.RandfRange(-3, 3));
            Prop(_nav, i % 2 == 0 ? "wooden_crate_02" : "Barrel_01", p, _rng.RandfRange(0, 360), Models.Collision.Box, 1, 50);
        }
    }

    void Plaza(float x0, float x1, float z0, float z1)
    {
        float cx = (x0 + x1) / 2, cz = (z0 + z1) / 2;
        // Monumento central
        Solid(_nav, T(new Vector3(cx, 0.6f, cz)), new Vector3(3, 0.9f, 3), QuayStone);
        Solid(_nav, T(new Vector3(cx, 2.4f, cz)), new Vector3(1.2f, 2.8f, 1.2f), QuayStone);
        for (int i = 0; i < 6; i++)
        {
            float a = i * Mathf.Tau / 6;
            Tree(new Vector3(cx + Mathf.Cos(a) * 7, 0.15f, cz + Mathf.Sin(a) * 6));
            Prop(_nav, "modular_street_seating", new Vector3(cx + Mathf.Cos(a + 0.5f) * 5, 0.43f, cz + Mathf.Sin(a + 0.5f) * 4.5f),
                Mathf.RadToDeg(-a), Models.Collision.Box, 1, 60);
        }
        Prop(_nav, "planter_box_01", new Vector3(x0 + 2, 0.15f, z0 + 2), 0, Models.Collision.Box, 1.5f);
        Prop(_nav, "planter_box_01", new Vector3(x1 - 2, 0.15f, z0 + 2), 0, Models.Collision.Box, 1.5f);
    }

    void StreetProps(float edge)
    {
        // Faroles en las veredas de las calles
        foreach (float x in StreetX)
            for (float z = -edge + 8; z < edge; z += 14)
            {
                if (Mathf.Abs(z) < CanalHalf + Kade + 1) continue;
                Prop(_nav, "street_lamp_01", new Vector3(x - StreetW / 2 - 0.5f, 0.15f, z), 90, Models.Collision.Box, 1, 90);
                Prop(_nav, "street_lamp_01", new Vector3(x + StreetW / 2 + 0.5f, 0.15f, z + 7), -90, Models.Collision.Box, 1, 90);
            }
        // Autos estacionados, contenedores, tachos y barreras
        string[] side = { "covered_car", "covered_car", "metal_trash_can", "utility_box_01", "trashbag", "concrete_road_barrier_02", "planter_box_01" };
        for (int i = 0; i < 70; i++)
        {
            bool alongX = _rng.Randf() < 0.5f;
            float line = alongX ? StreetZ[_rng.RandiRange(0, 1)] : StreetX[_rng.RandiRange(0, 3)];
            float along = _rng.RandfRange(-edge + 4, edge - 4);
            if (Mathf.Abs(along) < CanalHalf + Kade + 2) continue;
            string id = side[_rng.RandiRange(0, side.Length - 1)];
            bool car = id == "covered_car";
            float off = (car ? StreetW / 2 - 1.3f : StreetW / 2 + 0.6f) * (_rng.Randf() < 0.5f ? 1 : -1);
            var p = alongX ? new Vector3(along, car ? 0 : 0.15f, line + off) : new Vector3(line + off, car ? 0 : 0.15f, along);
            if (NearExtract(new Vector2(p.X, p.Z), 6)) continue;
            var r = new Rect2(p.X - 2.4f, p.Z - 2.4f, 4.8f, 4.8f);
            if (Taken(r)) continue;
            _taken.Add(r);
            float yaw = alongX ? 90 : 0;
            if (!car) yaw += _rng.RandfRange(-20, 20);
            Prop(_nav, id, p, yaw, car || id.StartsWith("concrete") || id == "utility_box_01" ? Models.Collision.Box : Models.Collision.None);
        }
    }

    // ---------- árbol (tronco + tarjetas de follaje en dos mallas) ----------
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
        float hgt = _rng.RandfRange(7, 10), r = _rng.RandfRange(0.18f, 0.28f);
        var root = new Node3D { Position = at, RotationDegrees = new Vector3(0, _rng.RandfRange(0, 360), 0) };
        _deco.AddChild(root);
        var b = new Batch();
        var bark = Graphics.Tex("Bark014", 1.2f);
        b.Add(bark, new CylinderMesh { TopRadius = r * 0.55f, BottomRadius = r, Height = hgt * 0.75f, RadialSegments = 10 }, T(new Vector3(0, hgt * 0.375f, 0)));
        for (int i = 0; i < 4; i++)
        {
            float a = i * 90 + _rng.RandfRange(-25, 25), len = _rng.RandfRange(1.4f, 2.2f);
            var bs = new Basis(Vector3.Up, Mathf.DegToRad(a)) * new Basis(Vector3.Right, Mathf.DegToRad(_rng.RandfRange(35, 55)));
            var basePos = new Vector3(0, hgt * _rng.RandfRange(0.5f, 0.68f), 0);
            b.Add(bark, new CylinderMesh { TopRadius = r * 0.2f, BottomRadius = r * 0.4f, Height = len, RadialSegments = 6 }, new Transform3D(bs, basePos + bs * new Vector3(0, len / 2, 0)));
        }
        int clusters = _rng.RandiRange(9, 13);
        for (int i = 0; i < clusters; i++)
        {
            var c = new Vector3(_rng.RandfRange(-1, 1), 0, _rng.RandfRange(-1, 1)).Normalized() * _rng.RandfRange(0.3f, 2.0f);
            c.Y = hgt * _rng.RandfRange(0.66f, 0.98f);
            float s = _rng.RandfRange(2.0f, 3.0f);
            for (int k = 0; k < 3; k++)
            {
                var basis = new Basis(Vector3.Up, Mathf.DegToRad(k * 60 + _rng.RandfRange(0, 60))) * new Basis(Vector3.Right, Mathf.DegToRad(_rng.RandfRange(-35, 35)));
                b.Add(Leaves, new QuadMesh { Size = new Vector2(s, s) }, new Transform3D(basis, c));
            }
            b.Add(Leaves, new QuadMesh { Size = new Vector2(s, s) }, new Transform3D(new Basis(Vector3.Right, Mathf.DegToRad(90)), c));
        }
        b.Commit(root, 140);
        var body = new StaticBody3D { Position = at + new Vector3(0, 1.5f, 0) };
        body.AddChild(new CollisionShape3D { Shape = new CylinderShape3D { Radius = r + 0.05f, Height = 3 } });
        _nav.AddChild(body);
    }
}
