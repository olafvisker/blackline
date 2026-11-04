using System.Collections.Generic;
using Godot;

namespace Blackline.Level;

/// <summary>
/// The first (LOD0) mesh of an imported model scene, with a transform that moves its base center
/// to the origin (asset packs often lay models out at arbitrary spots of one big scene).
/// </summary>
public sealed record ModelMesh(Mesh Mesh, Transform3D Fix, Vector3 Size)
{
    private static readonly Shader WindShader = GD.Load<Shader>("res://assets/shaders/foliage_wind.gdshader");
    private static readonly Dictionary<(string, bool), ModelMesh> Cache = new();

    /// <param name="wind">Swap the materials for wind-swaying foliage (trees, bushes).</param>
    public static ModelMesh Load(string path, bool wind = false)
    {
        if (Cache.TryGetValue((path, wind), out ModelMesh cached))
            return cached;

        Node3D root = GD.Load<PackedScene>(path).Instantiate<Node3D>();
        var instance = (MeshInstance3D)root.FindChildren("*", "MeshInstance3D", true, false)[0];
        Transform3D meshTransform = Transform3D.Identity;
        for (Node n = instance; n != root; n = n.GetParent())
            meshTransform = ((Node3D)n).Transform * meshTransform;
        Aabb bounds = meshTransform * instance.GetAabb();
        Mesh mesh = instance.Mesh;
        root.Free();

        if (wind && mesh is ArrayMesh source)
        {
            var swaying = (ArrayMesh)source.Duplicate();
            for (int i = 0; i < swaying.GetSurfaceCount(); i++)
                swaying.SurfaceSetMaterial(i, WindMaterial(source.SurfaceGetMaterial(i) as BaseMaterial3D));
            mesh = swaying;
        }

        Vector3 c = bounds.GetCenter();
        var fix = new Transform3D(Basis.Identity, new Vector3(-c.X, -bounds.Position.Y, -c.Z)) * meshTransform;
        return Cache[(path, wind)] = new ModelMesh(mesh, fix, bounds.Size);
    }

    private static ShaderMaterial WindMaterial(BaseMaterial3D source)
    {
        var material = new ShaderMaterial { Shader = WindShader };
        if (source == null)
            return material;
        material.SetShaderParameter("albedo_color", source.AlbedoColor);
        if (source.AlbedoTexture != null)
            material.SetShaderParameter("albedo_texture", source.AlbedoTexture);
        material.SetShaderParameter("alpha_scissor", source.Transparency == BaseMaterial3D.TransparencyEnum.Disabled ? 0f : source.AlphaScissorThreshold);
        material.SetShaderParameter("roughness", source.Roughness);
        return material;
    }
}
