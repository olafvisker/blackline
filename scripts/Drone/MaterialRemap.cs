using Godot;

namespace Blackline.Drone;

/// <summary>
/// Gives an imported model its real materials: every surface whose material is named X gets
/// <see cref="MaterialDir"/>/X.tres when that file exists. Put it on the model's root node.
/// </summary>
[GlobalClass]
public partial class MaterialRemap : Node3D
{
    [Export(PropertyHint.Dir)] public string MaterialDir { get; set; } = "";

    public override void _Ready()
    {
        foreach (Node node in FindChildren("*", "MeshInstance3D", true, false))
        {
            var mesh = (MeshInstance3D)node;
            for (int i = 0; i < mesh.Mesh.GetSurfaceCount(); i++)
            {
                string name = mesh.Mesh.SurfaceGetMaterial(i)?.ResourceName;
                string path = $"{MaterialDir}/{name}.tres";
                if (!string.IsNullOrEmpty(name) && ResourceLoader.Exists(path))
                    mesh.SetSurfaceOverrideMaterial(i, GD.Load<Material>(path));
            }
        }
    }
}
