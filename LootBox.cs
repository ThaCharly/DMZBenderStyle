using Godot;

namespace Extraction;

/// Caja de loot o bolsa de un caído. El contenido lo decide el servidor y se
/// replica (Items) para que los clientes vean cuánto queda.
public partial class LootBox : StaticBody3D
{
    [Export] public string[] Items { get; set; } = System.Array.Empty<string>();
    [Export] public bool IsBag { get; set; }
    [Export] public string OwnerName { get; set; } = "";

    // Solo servidor
    public double RefillAt = -1;
    public double DespawnAt = -1;

    Label3D _label;
    bool _built;

    public override void _Ready() => Build();

    void Build()
    {
        if (_built) return;
        _built = true;
        var size = IsBag ? new Vector3(0.7f, 0.35f, 0.5f) : new Vector3(1.2f, 0.8f, 0.7f);
        var color = IsBag ? new Color(0.15f, 0.15f, 0.12f) : new Color(0.45f, 0.3f, 0.15f);
        AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = size },
            Position = new Vector3(0, size.Y / 2, 0),
            MaterialOverride = new StandardMaterial3D { AlbedoColor = color },
        });
        AddChild(new CollisionShape3D
        {
            Shape = new BoxShape3D { Size = size },
            Position = new Vector3(0, size.Y / 2, 0),
        });
        _label = new Label3D
        {
            Position = new Vector3(0, size.Y + 0.35f, 0),
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            FontSize = 48,
            PixelSize = 0.004f,
            VisibilityRangeEnd = 7,
            NoDepthTest = true,
        };
        AddChild(_label);
    }

    public string Title => IsBag ? (OwnerName == "" ? "Bolsa" : $"Bolsa de {OwnerName}") : "Caja";

    public override void _Process(double delta)
    {
        _label.Text = Items.Length == 0 ? $"{Title} (vacía)" : $"{Title} ({Items.Length})";
        _label.Modulate = Items.Length == 0 ? new Color(1, 1, 1, 0.4f) : Colors.White;
    }
}
