using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace Blackline.Level;

/// <summary>
/// Base for levels generated in code. Collects boxes, greybox pieces and models, then draws them as
/// MultiMeshes per chunk (frustum culling keeps working) with one static body per chunk for
/// collision. Parts can also be built into a <see cref="BeginGroup">moving group</see> (an
/// AnimatableBody3D driven every physics frame) for cranes, traffic and sculptures.
/// All sizes are real metres. Randomness comes from <see cref="Rng"/> so a seed gives the same level.
/// </summary>
public abstract partial class LevelBuilder : Node3D
{
    protected const string PieceDir = "res://assets/models/greybox/";
    protected const string MaterialDir = "res://assets/materials/level/";
    protected const string RetroDir = "res://assets/models/retro/";
    protected static readonly string[] Trees = { "trees/Birch_A", "trees/Scoth_Pine_A" };
    protected static readonly string[] Rocks = { "rocks/Rock_01", "rocks/Rock_03", "rocks/RockB_01" };
    protected static readonly string[] Bushes = { "bushes/Bush_A", "bushes/Bush_C" };
    private const float ChunkSize = 96f;

    protected sealed record PieceData(Mesh Mesh, Transform3D Fix, Vector3 Size, Shape3D Trimesh);

    /// <summary>Where AddVisual / AddShape currently go: the static world or a moving group.</summary>
    private sealed class Sink
    {
        public readonly Dictionary<(Vector2I, Mesh, Material), List<Transform3D>> Batches = new();
        public readonly Dictionary<Vector2I, CollisionObject3D> Bodies = new();
        public Node3D Target;
        public CollisionObject3D GroupBody; // set for moving groups: everything goes into one body
    }

    protected RandomNumberGenerator Rng { get; private set; }
    /// <summary>Transform applied to everything placed (lets generators work in local coordinates).</summary>
    protected Transform3D Frame { get; set; } = Transform3D.Identity;

    private Sink _sink;
    private readonly Stack<(Sink, Transform3D)> _groups = new();
    private readonly List<Action<float>> _movers = new();
    private readonly Dictionary<string, PieceData> _pieces = new();
    private readonly Dictionary<Vector3I, BoxShape3D> _boxShapes = new();
    private readonly BoxMesh _box = new() { Size = Vector3.One };
    private readonly CylinderMesh _cylinder = new() { TopRadius = 0.5f, BottomRadius = 0.5f, Height = 1f, RadialSegments = 16, Rings = 1 };
    private float _time;

    protected Material Asphalt, Dirt, Tiles, SlabMat, ColumnMat, Dark, Formwork, Wood, Steel, White, Yellow, Black, RubberPad, Lamp, Water;
    protected Material[] Facades, Accents, Frames, Containers;

    public override void _Ready()
    {
        Rng = new RandomNumberGenerator { Seed = (ulong)LevelSeed() };
        CreateMaterials();
        _sink = new Sink { Target = this };
        Build();
        Flush(_sink);
        // Builders and caches are not needed once the level exists; drop the references.
        _pieces.Clear();
        _boxShapes.Clear();
    }

    public override void _PhysicsProcess(double delta)
    {
        _time += (float)delta;
        foreach (Action<float> mover in _movers)
            mover(_time);
    }

    protected virtual int LevelSeed() => 1;

    /// <summary>Generate the level here.</summary>
    protected abstract void Build();

    // ---------------------------------------------------------------- moving groups

    /// <summary>
    /// Starts a moving part: everything placed until <see cref="EndGroup"/> is attached to a new
    /// AnimatableBody3D at <paramref name="transform"/> (in the current frame), and coordinates
    /// become local to it. Returns the body so a mover can drive it.
    /// </summary>
    protected AnimatableBody3D BeginGroup(Transform3D transform, string name)
    {
        var body = new AnimatableBody3D { Name = name, Transform = Frame * transform, SyncToPhysics = true };
        _sink.Target.AddChild(body);
        _groups.Push((_sink, Frame));
        _sink = new Sink { Target = body, GroupBody = body };
        Frame = Transform3D.Identity;
        return body;
    }

    protected void EndGroup()
    {
        Flush(_sink);
        (_sink, Frame) = _groups.Pop();
    }

    /// <summary>Runs every physics frame with the level time in seconds.</summary>
    protected void AddMover(Action<float> mover) => _movers.Add(mover);

    // ---------------------------------------------------------------- primitives

    protected void Box(Material mat, Vector3 center, Vector3 size, Basis? rotation = null, bool collide = true)
    {
        Transform3D world = Frame * new Transform3D(rotation ?? Basis.Identity, center);
        AddVisual(_box, mat, world * new Transform3D(Basis.FromScale(size), Vector3.Zero));
        if (collide)
            AddShape(BoxShape(size), world);
    }

    /// <summary>Rectangular beam from a to b, <paramref name="width"/> sideways, <paramref name="thickness"/> up.</summary>
    protected void Beam(Material mat, Vector3 a, Vector3 b, float width, float thickness)
    {
        Vector3 x = b - a;
        float length = x.Length();
        x /= length;
        Vector3 z = x.Cross(Vector3.Up).Normalized();
        Vector3 y = z.Cross(x);
        Box(mat, (a + b) * 0.5f, new Vector3(length + 0.3f, thickness, width), new Basis(x, y, z));
    }

    /// <summary>Thin square strut from a to b.</summary>
    protected void Strut(Material mat, Vector3 a, Vector3 b, float thickness, bool collide = true)
    {
        Vector3 dir = b - a;
        float length = dir.Length();
        Vector3 y = dir / length;
        Vector3 x = (Mathf.Abs(y.Y) > 0.9f ? Vector3.Right : Vector3.Up).Cross(y).Normalized();
        Vector3 z = x.Cross(y);
        Box(mat, (a + b) * 0.5f, new Vector3(thickness, length, thickness), new Basis(x, y, z), collide);
    }

    protected void Cylinder(Material mat, Vector3 center, float radius, float length, Vector3 eulerDeg)
    {
        Transform3D world = Frame * new Transform3D(Basis.FromEuler(eulerDeg * (Mathf.Pi / 180f)), center);
        AddVisual(_cylinder, mat, world * new Transform3D(Basis.FromScale(new Vector3(radius * 2f, length, radius * 2f)), Vector3.Zero));
        AddShape(new CylinderShape3D { Radius = radius, Height = length }, world);
    }

    /// <summary>Greybox piece, unscaled (modelled in metres), base centered at <paramref name="pos"/>.</summary>
    protected void Piece(string name, Material mat, Vector3 pos, float yawDeg, bool boxCollision = false)
    {
        PieceData piece = LoadPiece(PieceDir + name + ".fbx");
        Transform3D world = Frame * new Transform3D(Yaw(yawDeg), pos);
        AddVisual(piece.Mesh, mat, world * piece.Fix);
        if (boxCollision)
            AddShape(BoxShape(piece.Size), world * new Transform3D(Basis.Identity, Vector3.Up * piece.Size.Y * 0.5f));
        else
            AddShape(piece.Trimesh, world);
    }

    /// <summary>Uniformly scaled greybox piece with a box collider.</summary>
    protected void Prop(string name, Material mat, Vector3 pos, float yawDeg, float scale)
    {
        PieceData piece = LoadPiece(PieceDir + name + ".fbx");
        Transform3D world = Frame * new Transform3D(Yaw(yawDeg), pos);
        AddVisual(piece.Mesh, mat, world * new Transform3D(Basis.FromScale(Vector3.One * scale), Vector3.Zero) * piece.Fix);
        AddShape(BoxShape(piece.Size * scale * 0.7f), world * new Transform3D(Basis.Identity, Vector3.Up * piece.Size.Y * scale * 0.35f));
    }

    /// <summary>Retro model with its own (wind-swaying) materials, sunk into the ground by <paramref name="sink"/> of its height.</summary>
    protected void Decor(string name, Vector3 pos, float scale, float sink, bool collide = true, bool wind = false)
    {
        ModelMesh model = ModelMesh.Load(RetroDir + name + ".glb", wind);
        pos.Y -= model.Size.Y * scale * sink;
        Transform3D world = Frame * new Transform3D(Yaw(Rng.RandfRange(0f, 360f)), pos);
        AddVisual(model.Mesh, null, world * new Transform3D(Basis.FromScale(Vector3.One * scale), Vector3.Zero) * model.Fix);
        if (collide)
            AddShape(BoxShape(model.Size * scale * 0.7f), world * new Transform3D(Basis.Identity, Vector3.Up * model.Size.Y * scale * 0.5f));
    }

    /// <summary>A slim tree that sways in the wind, with a trunk collider.</summary>
    protected void Tree(Vector3 pos, float minScale = 0.55f, float maxScale = 0.8f)
    {
        string name = Pick(Trees);
        float scale = Rng.RandfRange(minScale, maxScale);
        Decor(name, pos, scale, 0f, false, true);
        float trunk = ModelMesh.Load(RetroDir + name + ".glb", true).Size.Y * scale * 0.45f;
        AddShape(new CylinderShape3D { Radius = 0.25f * scale + 0.1f, Height = trunk }, Frame * new Transform3D(Basis.Identity, pos + Vector3.Up * trunk * 0.5f));
    }

    /// <summary>
    /// Warm ceiling light strip. With <paramref name="light"/> it also gets a real (unshadowed) omni
    /// light that fades out with distance, so rooms are actually lit and far ones cost nothing.
    /// </summary>
    protected void LightStrip(Vector3 center, float length = 1.6f, bool light = false)
    {
        Box(Lamp, center, new Vector3(length, 0.06f, 0.25f), null, false);
        if (!light)
            return;
        _sink.Target.AddChild(new OmniLight3D
        {
            Transform = Frame * new Transform3D(Basis.Identity, center + Vector3.Down * 0.3f),
            LightColor = new Color(1f, 0.9f, 0.76f),
            LightEnergy = 1.4f,
            LightSpecular = 0.3f,
            OmniRange = 7.5f,
            OmniAttenuation = 1.2f,
            ShadowEnabled = false,
            DistanceFadeEnabled = true,
            DistanceFadeBegin = 45f,
            DistanceFadeLength = 15f,
        });
    }

    /// <summary>Raw visual instance of the unit box (no collision).</summary>
    protected void Visual(Material mat, Transform3D transform) => AddVisual(_box, mat, Frame * transform);

    protected void Shape(Shape3D shape, Transform3D transform) => AddShape(shape, Frame * transform);

    protected static Basis Yaw(float degrees) => Basis.FromEuler(new Vector3(0f, Mathf.DegToRad(degrees), 0f));

    protected T Pick<T>(T[] items) => items[Rng.RandiRange(0, items.Length - 1)];

    protected PieceData LoadPiece(string path)
    {
        if (_pieces.TryGetValue(path, out PieceData cached))
            return cached;
        ModelMesh model = ModelMesh.Load(path);
        Vector3[] faces = model.Mesh.GetFaces();
        for (int i = 0; i < faces.Length; i++)
            faces[i] = model.Fix * faces[i];
        return _pieces[path] = new PieceData(model.Mesh, model.Fix, model.Size, new ConcavePolygonShape3D { Data = faces, BackfaceCollision = true });
    }

    // ---------------------------------------------------------------- batching

    private BoxShape3D BoxShape(Vector3 size)
    {
        var key = (Vector3I)(size * 100f).Round();
        if (!_boxShapes.TryGetValue(key, out BoxShape3D shape))
            _boxShapes[key] = shape = new BoxShape3D { Size = size };
        return shape;
    }

    private Vector2I ChunkOf(Vector3 p) =>
        _sink.GroupBody != null ? Vector2I.Zero : new(Mathf.FloorToInt(p.X / ChunkSize), Mathf.FloorToInt(p.Z / ChunkSize));

    private void AddVisual(Mesh mesh, Material mat, Transform3D transform)
    {
        var key = (ChunkOf(transform.Origin), mesh, mat);
        if (!_sink.Batches.TryGetValue(key, out List<Transform3D> list))
            _sink.Batches[key] = list = new List<Transform3D>();
        list.Add(transform);
    }

    private void AddShape(Shape3D shape, Transform3D transform)
    {
        Vector2I chunk = ChunkOf(transform.Origin);
        if (!_sink.Bodies.TryGetValue(chunk, out CollisionObject3D body))
            _sink.Bodies[chunk] = body = _sink.GroupBody ?? new StaticBody3D { Name = $"Collision_{chunk.X}_{chunk.Y}" };
        body.AddChild(new CollisionShape3D { Shape = shape, Transform = transform });
    }

    private static void Flush(Sink sink)
    {
        foreach (((Vector2I _, Mesh mesh, Material mat), List<Transform3D> list) in sink.Batches)
        {
            var multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = mesh, InstanceCount = list.Count };
            for (int i = 0; i < list.Count; i++)
                multimesh.SetInstanceTransform(i, list[i]);
            sink.Target.AddChild(new MultiMeshInstance3D { Multimesh = multimesh, MaterialOverride = mat });
        }
        foreach (CollisionObject3D body in sink.Bodies.Values.Distinct())
            if (body != sink.GroupBody)
                sink.Target.AddChild(body);
        sink.Batches.Clear();
        sink.Bodies.Clear();
    }

    // ---------------------------------------------------------------- materials

    private void CreateMaterials()
    {
        Asphalt = Mat("asphalt");
        Dirt = Mat("lot_dirt");
        Tiles = Mat("concrete_tiles");
        SlabMat = Mat("concrete_slab");
        ColumnMat = Mat("concrete_column");
        Dark = Mat("concrete_dark");
        Formwork = Mat("concrete_formwork");
        Wood = Mat("wood_planks");
        Steel = Mat("steel");
        White = Mat("paint_white");
        Yellow = Mat("paint_yellow");
        Black = Mat("paint_black");
        RubberPad = Mat("rubber_pad");
        Lamp = Mat("lamp");
        Water = Mat("water");
        Facades = new[] { "cream", "terracotta", "teal", "sky", "pink", "sand", "mint" }.Select(n => Mat("facade_" + n)).ToArray();
        Accents = new[] { "orange", "red", "teal", "yellow", "blue", "pink" }.Select(n => Mat("paint_" + n)).ToArray();
        Frames = new[] { White, Black, Mat("paint_red"), Yellow, Steel };
        Containers = new[] { "red", "blue", "green", "orange", "white" }.Select(n => Mat("container_" + n)).ToArray();
    }

    /// <summary>Level materials live in assets/materials/level (the concrete ones are world-space triplanar).</summary>
    protected static Material Mat(string name) => GD.Load<Material>(MaterialDir + name + ".tres");
}
