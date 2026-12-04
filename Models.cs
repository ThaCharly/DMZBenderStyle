using Godot;
using System.Collections.Generic;

namespace Extraction;

/// Carga los modelos de modelos/ (Quaternius, CC0): vienen en centímetros y con Z hacia arriba.
/// Los deja parados en Y, con la base en el origen y el alto pedido, y les ensucia los materiales.
public static class Models
{
    public enum Collision { None, Box, Mesh }

    static readonly Dictionary<string, PackedScene> Scenes = new();
    static readonly Dictionary<Material, Material> Dirty = new();

    /// Instancia un modelo normalizado. height: alto final en metros (o largo, si byLength).
    public static Node3D Make(string path, float height, bool byLength = false, bool zUp = true, string[] keep = null)
    {
        if (!Scenes.TryGetValue(path, out var scene))
            Scenes[path] = scene = GD.Load<PackedScene>("res://modelos/" + path);
        var model = scene.Instantiate<Node3D>();
        // Algunos archivos traen varias piezas sueltas (otra pistola, cargadores): quedarse con las pedidas.
        if (keep != null)
            foreach (var mi in new List<MeshInstance3D>(Meshes(model)))
                if (System.Array.IndexOf(keep, mi.Name.ToString()) < 0) { mi.GetParent().RemoveChild(mi); mi.Free(); }
        var fix = new Node3D();
        bool ph = path.StartsWith("polyhaven/");
        if (zUp && !ph && !path.StartsWith("naturaleza/")) fix.RotationDegrees = new Vector3(-90, 0, 0);
        fix.AddChild(model);
        var box = Bounds(fix);
        float size = byLength ? Mathf.Max(box.Size.X, box.Size.Z) : box.Size.Y;
        // height <= 0: tamaño real (los de Poly Haven vienen en metros); -height = factor de escala.
        float s = height > 0 ? (size > 0.0001f ? height / size : 1) : (height < 0 ? -height : 1);
        fix.Scale = Vector3.One * s;
        // Base en el piso y centrado en X/Z.
        var c = box.GetCenter();
        fix.Position = -new Vector3(c.X, box.Position.Y, c.Z) * s;
        var root = new Node3D();
        root.AddChild(fix);
        float value = path.StartsWith("armas/") ? 0.45f : 0.85f;
        if (!ph) foreach (var mi in Meshes(root)) Dirty_(mi, value);
        return root;
    }

    /// Ruta de un modelo de Poly Haven bajado en 1K.
    public static string Ph(string id) => $"polyhaven/{id}/{id}_1k.gltf";

    /// Crea el modelo como obstáculo estático (entra al navmesh) en la posición dada.
    public static Node3D Place(Node parent, string path, float height, Vector3 pos, float yaw, Collision col, bool byLength = false)
    {
        var model = Make(path, height, byLength);
        if (col == Collision.None)
        {
            model.Position = pos;
            model.RotationDegrees = new Vector3(0, yaw, 0);
            foreach (var mi in Meshes(model)) mi.CastShadow = GeometryInstance3D.ShadowCastingSetting.On;
            parent.AddChild(model);
            return model;
        }
        var body = new StaticBody3D { Position = pos, RotationDegrees = new Vector3(0, yaw, 0) };
        body.AddChild(model);
        parent.AddChild(body);
        if (col == Collision.Box)
        {
            var b = Bounds(model);
            body.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = b.Size }, Position = b.GetCenter() });
        }
        else
        {
            foreach (var mi in Meshes(model))
            {
                var xf = RelTo(mi, body);
                body.AddChild(new CollisionShape3D { Shape = mi.Mesh.CreateTrimeshShape(), Transform = xf });
            }
        }
        return body;
    }

    // Transform de n relativo a un ancestro.
    static Transform3D RelTo(Node3D n, Node ancestor)
    {
        var t = n.Transform;
        for (var p = n.GetParent(); p != ancestor && p is Node3D p3; p = p.GetParent()) t = p3.Transform * t;
        return t;
    }

    public static IEnumerable<MeshInstance3D> Meshes(Node n)
    {
        foreach (var c in n.GetChildren())
        {
            if (c is MeshInstance3D mi) yield return mi;
            foreach (var m in Meshes(c)) yield return m;
        }
    }

    /// Caja de las mallas en el espacio del padre de root (incluye la transformación de root).
    public static Aabb Bounds(Node3D root)
    {
        Aabb box = default; bool first = true;
        void Walk(Node n, Transform3D xf)
        {
            foreach (var c in n.GetChildren())
            {
                if (c is not Node3D c3) continue;
                var t = xf * c3.Transform;
                if (c is MeshInstance3D mi && mi.Mesh != null)
                {
                    var b = t * mi.GetAabb();
                    box = first ? b : box.Merge(b); first = false;
                }
                Walk(c, t);
            }
        }
        Walk(root, root.Transform);
        return box;
    }

    /// Copia cada material con mugre triplanar encima del color original.
    static void Dirty_(MeshInstance3D mi, float value)
    {
        var mesh = mi.Mesh;
        for (int i = 0; i < mesh.GetSurfaceCount(); i++)
        {
            var orig = mi.GetActiveMaterial(i);
            if (orig is not StandardMaterial3D sm) continue;
            if (!Dirty.TryGetValue(sm, out var dirty))
            {
                var d = (StandardMaterial3D)sm.Duplicate();
                var g = Graphics.Material(Graphics.Surface.Wood, Colors.White);
                d.AlbedoTexture = g.AlbedoTexture;
                d.NormalEnabled = true;
                d.NormalTexture = g.NormalTexture;
                d.NormalScale = 0.4f;
                d.Roughness = 0.9f;
                d.Metallic = 0;
                d.Uv1Triplanar = true;
                d.Uv1WorldTriplanar = true;
                d.Uv1Scale = Vector3.One * 0.3f;
                d.TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic;
                // Los colores de Quaternius son muy saturados: bajarlos al tono del mapa.
                var col = sm.AlbedoColor;
                float h = col.H, s = col.S, v = col.V;
                // Verdes (follaje) conservan más color y se oscurecen hacia oliva.
                bool green = h > 0.17f && h < 0.45f && s > 0.25f;
                d.AlbedoColor = green ? Color.FromHsv(h, s * 0.85f, v * 0.6f) : Color.FromHsv(h, s * 0.6f, v * value);
                if (value < 0.6f) { d.Metallic = 0.35f; d.Roughness = 0.55f; }
                Dirty[sm] = dirty = d;
            }
            mi.SetSurfaceOverrideMaterial(i, dirty);
        }
    }
}
