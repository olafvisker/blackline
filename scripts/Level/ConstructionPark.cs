using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace Blackline.Level;

/// <summary>
/// Procedurally builds a dense construction district at real scale (1 unit = 1 m) from the greybox
/// pieces (4 x 4 m wall modules, doors, windows, fences) plus concrete slabs, columns and steel.
/// Lots on a tight street grid get staggered towers on podiums, car parks, warehouses, houses,
/// ruins and container yards; viaducts run over the streets and skybridges link the buildings.
/// Facades get balconies, bay boxes, fins and scaffolding so the volumes read in 3D.
/// Everything is deterministic for a given <see cref="Seed"/>. Rendering is batched into
/// MultiMeshes per 96 m chunk (frustum culling still works), collision is one static body per chunk.
/// </summary>
[GlobalClass]
public partial class ConstructionPark : LevelBuilder
{
    [Export] public int Seed { get; set; } = 1337;
    /// <summary>Lots per side of the park (odd, the center lot is the spawn plaza).</summary>
    [Export] public int LotsPerSide { get; set; } = 9;
    /// <summary>Lot pitch in metres, including the street.</summary>
    [Export] public float LotSize { get; set; } = 52f;

    private const float Cell = 4f;          // greybox wall module
    private const float Storey = 4f;
    private const float SlabThickness = 0.3f;
    private const float SlabEdge = 0.6f;    // slab overhang past the grid line (walls are 1 m thick)
    private const float ColumnSize = 1.1f;
    private const float PadHeight = 0.12f;  // lots are raised like a kerb above the asphalt
    private const float ViaductWidth = 9f;

    /// <summary>Occupied space (XZ rect, height range) and the storeys a skybridge may attach to.</summary>
    private readonly record struct Volume(Rect2 Area, float Bottom, float Top, int[] Levels);

    /// <summary>Colour scheme of one building: facade walls, painted add-ons and steelwork.</summary>
    private sealed record Style(Material Facade, Material Accent, Material Frame);

    /// <summary>Colour scheme of one district: one accent with a matching pastel facade and container.</summary>
    private sealed record District(Material Accent, Material Pastel, Material Container);

    private District[] _districts;
    private District _district;
    private Material[] _neutral;
    private Material _street, _plaza, _lawn;

    private readonly List<Volume> _volumes = new();
    private readonly List<(bool AlongX, float Line)> _viaducts = new();

    /// <summary>Use the seed chosen in the menu instead of <see cref="Seed"/>.</summary>
    [Export] public bool UseMenuSeed { get; set; } = true;

    protected override int LevelSeed() => UseMenuSeed ? Settings.UserSettings.MapSeed : Seed;

    protected override void Build()
    {
        _neutral = new[] { Mat("facade_cream"), Mat("facade_sand"), SlabMat };
        _districts = new District[]
        {
            new(Mat("paint_orange"), Mat("facade_terracotta"), Mat("container_orange")),
            new(Mat("paint_teal"), Mat("facade_teal"), Mat("container_blue")),
            new(Mat("paint_red"), Mat("facade_pink"), Mat("container_red")),
        };
        _district = _districts[0];
        _street = Mat("street");
        _plaza = Mat("polished_concrete");
        _lawn = Mat("lawn");
        float park = LotsPerSide * LotSize;
        int half = LotsPerSide / 2;

        var viaducts = new (bool AlongX, float Line, float Height, bool Unfinished)[]
        {
            (true, 0.5f * LotSize, 10f, false), (false, -1.5f * LotSize, 17f, false),
            (false, 2.5f * LotSize, 23f, true), (true, -2.5f * LotSize, 6.5f, true),
        };
        foreach (var v in viaducts)
            _viaducts.Add((v.AlongX, v.Line));

        Frame = Transform3D.Identity;
        Box(_street, new Vector3(0f, -0.5f, 0f), new Vector3(park + 900f, 1f, park + 900f));
        RoadMarkings(park, half);
        Plaza();
        for (int ix = -half; ix <= half; ix++)
        for (int iz = -half; iz <= half; iz++)
        {
            if (ix != 0 || iz != 0)
                BuildLot(new Vector3(ix * LotSize, 0f, iz * LotSize), Math.Max(Math.Abs(ix), Math.Abs(iz)));
        }
        foreach (var v in viaducts)
            Viaduct(v.AlongX, v.Line, v.Height, v.Unfinished);
        Bridges();
        Skyline(park);
        Dressing();
    }

    // ---------------------------------------------------------------- lots

    /// <summary>The park is split into three sectors around the spawn, each with its own accent colour.</summary>
    private District DistrictAt(Vector3 p) =>
        _districts[(int)((Mathf.Atan2(p.Z, p.X) + Mathf.Pi) / Mathf.Tau * _districts.Length) % _districts.Length];

    private Material DistrictFacade() => Rng.Randf() < 0.3f ? _district.Pastel : Pick(_neutral);

    private void BuildLot(Vector3 center, int ring)
    {
        _district = DistrictAt(center);
        float yaw = Rng.RandiRange(0, 3) * 90f;
        float roll = Rng.Randf();
        if (ring == 1)
            roll *= 0.6f; // keep the tallest stuff away from the spawn

        if (roll < 0.12f) HouseCluster(center);
        else if (roll < 0.23f) RuinCluster(center);
        else if (roll < 0.31f) ContainerYard(center, yaw);
        else if (roll < 0.57f) TowerSite(center, yaw, ring);
        else if (roll < 0.68f) Warehouse(center, yaw);
        else if (roll < 0.80f) Hall(center, yaw);
        else if (roll < 0.90f) ParkingDeck(center, yaw);
        else MixedSite(center, yaw);
    }

    private Style NewStyle() => new(DistrictFacade(), _district.Accent, Pick(new[] { White, Black, Steel, _district.Accent }));

    private void Pad(Vector3 center, Material mat)
    {
        Frame = Transform3D.Identity;
        float size = LotSize - 10f;
        Box(mat, center + Vector3.Up * (PadHeight - 0.25f), new Vector3(size, 0.5f, size));
    }

    private void Plaza()
    {
        Pad(Vector3.Zero, _plaza);
        Box(RubberPad, new Vector3(0f, PadHeight + 0.025f, 0f), new Vector3(1.2f, 0.05f, 1.2f));
        // Warm-up ring of painted columns and an arch.
        for (int i = 0; i < 6; i++)
        {
            float a = i / 6f * Mathf.Tau;
            Box(_districts[i % _districts.Length].Accent, new Vector3(Mathf.Cos(a) * 11f, PadHeight + 3f, Mathf.Sin(a) * 11f), new Vector3(ColumnSize, 6f, ColumnSize));
        }
        Box(ColumnMat, new Vector3(-3f, PadHeight + 2.5f, -17f), new Vector3(1f, 5f, 1f));
        Box(ColumnMat, new Vector3(3f, PadHeight + 2.5f, -17f), new Vector3(1f, 5f, 1f));
        Box(White, new Vector3(0f, PadHeight + 5.4f, -17f), new Vector3(8f, 0.8f, 1.2f));
        for (int i = 0; i < 4; i++)
            Prop("cone", Accents[0], new Vector3(-4f + i * 2.5f, PadHeight, 15f), 0f, 0.35f);
    }

    private void SetFrame(Vector3 center, float yawDeg, float width, float depth)
    {
        Frame = new Transform3D(Yaw(yawDeg), center) * new Transform3D(Basis.Identity, new Vector3(-width * 0.5f, 0f, -depth * 0.5f));
    }

    private bool NearViaduct(Vector3 world, float margin) =>
        _viaducts.Any(v => Mathf.Abs((v.AlongX ? world.Z : world.X) - v.Line) < ViaductWidth * 0.5f + margin);

    private void SiteFence(Vector3 center, float yaw)
    {
        int count = (int)((LotSize - 11f) / Cell);
        float span = count * Cell;
        SetFrame(center, yaw, span, span);
        int gate = Rng.RandiRange(2, count - 3);
        for (int i = 0; i < count; i++)
        {
            float x = (i + 0.5f) * Cell;
            var segments = new (Vector3 Pos, float Rot)[]
            {
                (new Vector3(x, PadHeight, 0f), 0f), (new Vector3(x, PadHeight, span), 0f),
                (new Vector3(0f, PadHeight, x), 90f), (new Vector3(span, PadHeight, x), 90f),
            };
            for (int s = 0; s < segments.Length; s++)
            {
                if ((s == 0 && (i == gate || i == gate + 1)) || (s > 0 && Rng.Randf() < 0.12f) || NearViaduct(Frame * segments[s].Pos, 1f))
                    continue;
                Piece("fence", Steel, segments[s].Pos, segments[s].Rot, true);
            }
        }
        for (int i = 0; i < 5; i++)
            Prop("cone", Accents[0], new Vector3((gate + Rng.Randf() * 2f) * Cell, PadHeight, 2f + Rng.Randf() * 2f), 0f, 0.35f);
    }

    // ---------------------------------------------------------------- structures

    /// <summary>
    /// Concrete skeleton under construction: a podium with skylights and a tower of staggered
    /// blocks that cantilever over each other, with a lift shaft, facades, scaffolding and a crane.
    /// </summary>
    private void TowerSite(Vector3 center, float yaw, int ring)
    {
        Pad(center, Dirt);
        SiteFence(center, yaw);
        Style style = NewStyle();
        int nx = Rng.RandiRange(6, 8), nz = Rng.RandiRange(6, 8);
        // Some podiums get an atrium: a void through the floors in between makes a 2-3 storey hall.
        bool atrium = Rng.Randf() < 0.45f;
        int podium = atrium ? Rng.RandiRange(2, 3) : Rng.RandiRange(1, 2);
        int tx = Rng.RandiRange(3, nx - 2), tz = Rng.RandiRange(3, nz - 2);
        // Outer rings get the high-rises: up to ~20 storeys (80 m) on the edge of the park.
        int floors = podium + Rng.RandiRange(5, 9) + Rng.RandiRange(0, ring * 2);
        SetFrame(center, yaw, nx * Cell, nz * Cell);

        var blocks = new List<(int From, int To, int X, int Z)>();
        int bx = Rng.RandiRange(0, nx - tx), bz = Rng.RandiRange(0, nz - tz);
        for (int from = podium + 1; from <= floors;)
        {
            int to = Math.Min(floors, from + Rng.RandiRange(1, 3));
            blocks.Add((from, to, bx, bz));
            from = to + 1;
            bx = Math.Clamp(bx + Rng.RandiRange(-1, 1), 0, nx - tx);
            bz = Math.Clamp(bz + Rng.RandiRange(-1, 1), 0, nz - tz);
        }
        bool InBlock((int From, int To, int X, int Z) b, int i, int k) => i >= b.X && i < b.X + tx && k >= b.Z && k < b.Z + tz;
        int shaftX = blocks[0].X + Rng.RandiRange(1, tx - 2), shaftZ = blocks[0].Z + Rng.RandiRange(1, tz - 2);
        var craneCells = new List<Vector2I>();
        for (int i = 0; i < nx; i++)
        for (int k = 0; k < nz; k++)
            if (!blocks.Any(b => InBlock(b, i, k)) && (i != shaftX || k != shaftZ))
                craneCells.Add(new Vector2I(i, k));
        Vector2I? crane = craneCells.Count > 0 && Rng.Randf() < 0.35f ? craneCells[Rng.RandiRange(0, craneCells.Count - 1)] : null;
        var top = blocks[^1];
        int built = top.X + Rng.RandiRange(tx / 2, tx); // top floor is only partly poured

        Slab(SlabMat, SlabThickness, Full(nx, nz), 0.6f);
        for (int s = 1; s <= floors; s++)
        {
            var mask = new bool[nx, nz];
            if (s <= podium)
            {
                mask = Full(nx, nz);
                if (s == podium)
                    CutHoles(mask, Rng.RandiRange(1, 3), 2);
                else if (atrium)
                    CutVoid(mask, 0, 0, nx, nz);
            }
            else
            {
                var b = blocks.First(b => s >= b.From && s <= b.To);
                for (int i = 0; i < nx; i++)
                for (int k = 0; k < nz; k++)
                    mask[i, k] = InBlock(b, i, k) && (s < floors || i < built);
                // Now and then a double-height floor: the slab between two storeys of a block
                // is cut back to a gallery.
                if (s > b.From && s < b.To && s < floors - 1 && Rng.Randf() < 0.18f)
                    CutVoid(mask, b.X, b.Z, tx, tz);
                else if (Rng.Randf() < 0.4f)
                    CutHoles(mask, 1, 1);
            }
            mask[shaftX, shaftZ] = false;
            if (crane is { } c)
                mask[c.X, c.Y] = false;
            Slab(SlabMat, s * Storey + SlabThickness, mask);
        }

        Columns(nx, nz, 0f, podium * Storey + SlabThickness - 0.01f, atrium ? 3 : 2);
        for (int n = 0; n < blocks.Count; n++)
        {
            var b = blocks[n];
            for (int i = 0; i <= tx; i++)
            for (int k = 0; k <= tz; k++)
            {
                if (!(i % 2 == 0 || i == tx) || !(k % 2 == 0 || k == tz))
                    continue;
                int gx = b.X + i, gz = b.Z + k;
                bool supported = n == 0 || (gx >= blocks[n - 1].X && gx <= blocks[n - 1].X + tx && gz >= blocks[n - 1].Z && gz <= blocks[n - 1].Z + tz);
                float bottom = (supported ? b.From - 1 : b.From) * Storey + SlabThickness;
                float topY = b.To * Storey + SlabThickness - 0.01f;
                if (topY - bottom > 0.5f)
                    Box(ColumnMat, new Vector3(gx * Cell, (bottom + topY) * 0.5f, gz * Cell), new Vector3(ColumnSize, topY - bottom, ColumnSize));
            }
        }

        if (Rng.Randf() < 0.7f)
            for (int s = 0; s < podium; s++)
                WallRing(style.Facade, s, nx, nz, s == 0 ? 0.3f : 0.05f, 0.45f, 0.15f);
        FacadeDetails(style, nx, nz, 0, podium);
        if (!atrium)
            Partition(style.Facade, Rng.RandiRange(0, podium - 1), nx, nz);
        bool striped = false;
        foreach (var b in blocks)
        {
            int last = b.To == floors ? b.To - 1 : b.To;
            if (Rng.Randf() < 0.5f)
            {
                for (int s = b.From; s < last; s++)
                    WallRing(style.Facade, s, tx, tz, 0.02f, 0.6f, 0.12f, b.X, b.Z);
                if (!striped && last > b.From)
                {
                    // Supergraphic: a tall painted stripe down the block's face.
                    striped = true;
                    float y0 = b.From * Storey + SlabThickness, y1 = last * Storey + SlabThickness;
                    Box(style.Accent, new Vector3((b.X + 0.5f) * Cell + 1.2f, (y0 + y1) * 0.5f, b.Z * Cell - 0.56f), new Vector3(1.4f, y1 - y0, 0.06f), null, false);
                }
            }
            else if (last > b.From)
                Partition(style.Facade, Rng.RandiRange(b.From, last - 1), tx, tz, b.X, b.Z);
            FacadeDetails(style, tx, tz, b.From, last, b.X, b.Z);
            Register(b.X * Cell, b.Z * Cell, tx * Cell, tz * Cell, b.To * Storey + 1f, Enumerable.Range(b.From, Math.Max(0, last - b.From + 1)).ToArray(), (b.From - 1) * Storey);
        }
        Register(0f, 0f, nx * Cell, nz * Cell, podium * Storey + SlabThickness + 0.5f, Enumerable.Range(1, podium).ToArray());

        if (Rng.Randf() < 0.5f)
            Scaffold(style.Frame, Vector3.Zero, nx * Cell, SlabThickness, podium + Rng.RandiRange(0, 1));
        for (int n = 0; n < 4; n++)
        {
            var p = new Vector3(Rng.RandfRange(top.X * Cell + 1f, built * Cell - 1f), floors * Storey + SlabThickness, Rng.RandfRange(top.Z * Cell + 1f, (top.Z + tz) * Cell - 1f));
            Box(Formwork, p + Vector3.Up * 0.4f, new Vector3(2.4f, 0.8f, 1.2f), Yaw(Rng.Randf() * 180f));
        }
        foreach (Vector2I cell in craneCells.Where(c => c != crane).Take(3))
            Rooftop(style, cell.X * Cell, cell.Y * Cell, Cell, Cell, podium * Storey + SlabThickness, false);
        for (int n = Rng.RandiRange(1, 2); n > 0; n--)
            Planks(new Vector3(nx * Cell + 2.6f, PadHeight, Rng.RandfRange(3f, nz * Cell - 3f)), 90f + Rng.RandfRange(-8f, 8f));
        if (crane is { } cc)
            Crane(new Vector3((cc.X + 0.5f) * Cell, 0f, (cc.Y + 0.5f) * Cell), floors * Storey + Rng.RandfRange(12f, 18f), Rng.RandfRange(0f, 360f));
    }

    /// <summary>Open multi-storey car park: long low gaps, column forests and ramps between levels.</summary>
    private void ParkingDeck(Vector3 center, float yaw)
    {
        Pad(center, _plaza);
        Style style = NewStyle();
        int nx = Rng.RandiRange(7, 8), nz = Rng.RandiRange(6, 8), levels = Rng.RandiRange(3, 4);
        SetFrame(center, yaw, nx * Cell, nz * Cell);
        Slab(SlabMat, SlabThickness, Full(nx, nz), 0.6f);
        for (int s = 1; s <= levels; s++)
        {
            bool[,] mask = Full(nx, nz);
            int rampK = s % 2 == 1 ? 1 : nz - 2;
            int rampI = s % 2 == 1 ? 1 : nx - 4;
            for (int i = rampI; i < rampI + 3; i++)
                mask[i, rampK] = false;
            if (Rng.Randf() < 0.5f)
                CutHoles(mask, 1);
            float top = s * Storey + SlabThickness;
            Slab(SlabMat, top, mask);

            float run = 3f * Cell;
            float angle = Mathf.Atan2(Storey, run) * (s % 2 == 1 ? 1f : -1f);
            var mid = new Vector3((rampI + 1.5f) * Cell, top - Storey * 0.5f - SlabThickness * 0.5f, (rampK + 0.5f) * Cell);
            Box(SlabMat, mid, new Vector3(Mathf.Sqrt(run * run + Storey * Storey), SlabThickness, Cell - 0.2f), Basis.FromEuler(new Vector3(0f, 0f, angle)));

            // Painted parapets, broken in places.
            float py = top + 0.5f;
            foreach ((Vector3 edge, float rot) in PerimeterEdges(nx, nz))
            {
                if (Rng.Randf() < 0.12f)
                    continue;
                Vector3 outward = Yaw(rot) * Vector3.Forward;
                Box(style.Accent, edge + outward * (SlabEdge - 0.15f) + Vector3.Up * py, new Vector3(Cell, 1f, 0.3f), Yaw(rot));
            }
        }
        Columns(nx, nz, 0f, levels * Storey + SlabThickness - 0.01f, 2);
        FacadeDetails(style, nx, nz, 0, levels, 0, 0, 0.6f);
        Register(0f, 0f, nx * Cell, nz * Cell, levels * Storey + 2f, Enumerable.Range(1, levels).ToArray());
        float roof = levels * Storey + SlabThickness;
        Rooftop(style, 0f, 0f, nx * Cell, nz * Cell, roof, true);
        for (int i = 2; i < nx; i += 3)
            Box(Black, new Vector3(i * Cell, roof + 3f, nz * Cell * 0.5f), new Vector3(0.2f, 6f, 0.2f));
    }

    /// <summary>Tall hall with big door openings, skylights, roof monitors and a mezzanine.</summary>
    private void Warehouse(Vector3 center, float yaw)
    {
        Pad(center, _plaza);
        Style style = NewStyle();
        int nx = Rng.RandiRange(7, 8), nz = Rng.RandiRange(5, 7), rows = Rng.RandiRange(2, 3);
        SetFrame(center, yaw, nx * Cell, nz * Cell);
        Slab(SlabMat, SlabThickness, Full(nx, nz), 0.6f);

        foreach ((Vector3 pos, float rot) in PerimeterEdges(nx, nz))
        {
            bool door = Rng.Randf() < 0.15f;
            for (int r = 0; r < rows; r++)
            {
                if ((door && r < 2) || (r == rows - 1 && Rng.Randf() < 0.1f))
                    continue;
                string piece = r == rows - 1 ? (Rng.Randf() < 0.6f ? "wall window" : "wall") : "wall";
                Piece(piece, style.Facade, pos + Vector3.Up * (r * Storey + SlabThickness - 0.02f), rot, piece == "wall");
            }
        }

        bool[,] roof = Full(nx, nz);
        for (int i = 1; i < nx - 1; i += 3)
        for (int k = 1; k < nz - 1; k += 2)
            roof[i, k] = false;
        CutHoles(roof, 1, 3);
        float roofTop = rows * Storey + SlabThickness;
        Slab(SlabMat, roofTop, roof);
        // Some warehouses are one clear span on trusses; the others have a column grid and a mezzanine.
        bool clearSpan = Rng.Randf() < 0.4f;
        if (clearSpan)
        {
            Columns(nx, nz, 0f, roofTop - 0.01f, 1000);
            RoofTrusses(style, nx, nz, roofTop);
        }
        else
            Columns(nx, nz, 0f, roofTop - 0.01f, 3);
        // Roof monitors: raised strips you can fly under.
        for (int k = 1; k < nz - 1; k += 3)
        {
            Box(style.Accent, new Vector3(nx * Cell * 0.5f, roofTop + 2.2f, (k + 0.5f) * Cell), new Vector3(nx * Cell - 6f, 0.4f, 3f));
            for (float x = 3.5f; x < nx * Cell - 3f; x += 4f)
                Box(style.Frame, new Vector3(x, roofTop + 1f, (k + 0.5f) * Cell), new Vector3(0.2f, 2f, 3f));
        }

        if (!clearSpan)
        {
            bool[,] mezzanine = new bool[nx, nz];
            for (int i = 0; i < nx; i++)
                mezzanine[i, 0] = mezzanine[i, 1] = true;
            Slab(SlabMat, Storey + SlabThickness, mezzanine);
            Piece("ladder1", Steel, new Vector3(Cell * 2f, SlabThickness, Cell * 2f + 0.7f), 0f);
            ContainerStacks(new Vector3(Cell * 3f, SlabThickness, Cell * 3.5f), 2, 2);
        }
        else
            ContainerStacks(new Vector3(nx * Cell - 7.5f, SlabThickness, Cell * 1.5f), Rng.RandiRange(1, 2), 2);
        FacadeDetails(style, nx, nz, 0, rows, 0, 0, 0.5f);
        Register(0f, 0f, nx * Cell, nz * Cell, roofTop + 2.5f, new[] { rows });
        // Supergraphic: a big diagonal slash across the front wall.
        Box(style.Accent, new Vector3(nx * Cell * 0.3f, rows * Storey * 0.5f, -0.56f), new Vector3(2.4f, rows * Storey * 1.02f, 0.06f), new Basis(Vector3.Back, Mathf.DegToRad(-28f)), false);
        if (Rng.Randf() < 0.6f)
            Billboard(style, new Vector3(nx * Cell * 0.5f, roofTop, 1f), 0f);
    }

    /// <summary>
    /// Big open hall (hangar / assembly shed): up to 40 x 40 m and 16-20 m high with no columns inside.
    /// Steel roof trusses carry the span; huge gates on two sides let you fly straight through.
    /// Inside: a gantry crane, a gallery along one wall and a few stacks near the walls, the middle stays open.
    /// </summary>
    private void Hall(Vector3 center, float yaw)
    {
        Pad(center, _plaza);
        Style style = NewStyle();
        int nx = Rng.RandiRange(8, 10), nz = Rng.RandiRange(8, 10), rows = Rng.RandiRange(4, 5);
        float width = nx * Cell, depth = nz * Cell;
        SetFrame(center, yaw, width, depth);
        Slab(SlabMat, SlabThickness, Full(nx, nz), 0.6f);

        // Gates: 3 cells wide and 3 storeys high in the middle of the front and back walls,
        // sometimes a smaller one on a side wall.
        int gate = nx / 2 - 1;
        const int gateRows = 3;
        int sideGate = Rng.Randf() < 0.6f ? nz / 2 : -1;
        foreach ((Vector3 pos, float rot) in PerimeterEdges(nx, nz))
        {
            bool frontOrBack = rot is 0f or 180f;
            int cell = (int)((frontOrBack ? pos.X : pos.Z) / Cell);
            bool inGate = frontOrBack && cell >= gate && cell < gate + 3;
            bool inSideGate = !frontOrBack && rot == 90f && (cell == sideGate || cell == sideGate - 1);
            for (int r = 0; r < rows; r++)
            {
                if ((inGate && r < gateRows) || (inSideGate && r < 2))
                    continue;
                string piece = r == rows - 1 ? (Rng.Randf() < 0.7f ? "wall window" : "wall") : r == rows - 2 && Rng.Randf() < 0.25f ? "wall window1" : "wall";
                Piece(piece, style.Facade, pos + Vector3.Up * (r * Storey + SlabThickness - 0.02f), rot, piece == "wall");
            }
        }
        // Painted gate frames.
        foreach (float z in new[] { -0.6f, depth + 0.6f })
        {
            Box(style.Accent, new Vector3((gate + 1.5f) * Cell, gateRows * Storey + SlabThickness - 0.3f, z), new Vector3(3f * Cell + 1f, 0.6f, 0.3f));
            foreach (float x in new[] { gate * Cell, (gate + 3) * Cell })
                Box(style.Accent, new Vector3(x, gateRows * Storey * 0.5f, z), new Vector3(0.6f, gateRows * Storey, 0.3f));
        }

        float roofTop = rows * Storey + SlabThickness;
        bool[,] roof = Full(nx, nz);
        for (int i = 2; i < nx - 2; i += 3)
            roof[i, nz / 2] = roof[i, nz / 2 - 1] = false; // skylight strip
        Slab(SlabMat, roofTop, roof);
        // Only the corners and the truss bearings have columns: the floor is one clear span.
        Columns(nx, nz, 0f, roofTop - 0.01f, 1000);

        RoofTrusses(style, nx, nz, roofTop);

        // Gantry crane: rails on brackets along the long walls, one bridge with a hanging hook.
        float railY = (rows - 1) * Storey;
        foreach (float z in new[] { 1.1f, depth - 1.1f })
            Box(style.Accent, new Vector3(width * 0.5f, railY, z), new Vector3(width - 1.5f, 0.6f, 0.5f));
        float bridgeX = Rng.RandfRange(0.25f, 0.75f) * width;
        Box(style.Accent, new Vector3(bridgeX, railY + 0.7f, depth * 0.5f), new Vector3(1.2f, 0.9f, depth - 2.2f));
        float hookZ = Rng.RandfRange(0.3f, 0.7f) * depth, drop = Rng.RandfRange(4f, 8f);
        Box(Black, new Vector3(bridgeX, railY + 0.2f - drop * 0.5f, hookZ), new Vector3(0.08f, drop, 0.08f), null, false);
        Box(Steel, new Vector3(bridgeX, railY - drop, hookZ), new Vector3(0.9f, 0.7f, 0.5f));

        // Gallery along the back wall, two storeys up (it crosses the back gate: fly under or over it).
        bool[,] gallery = new bool[nx, nz];
        for (int i = 0; i < nx; i++)
            gallery[i, nz - 1] = true;
        float galleryTop = 2 * Storey + SlabThickness;
        Slab(SlabMat, galleryTop, gallery);
        for (int i = 0; i < nx; i++)
            if (i < gate || i >= gate + 3)
                Box(Steel, new Vector3((i + 0.5f) * Cell, galleryTop + 0.5f, depth - Cell), new Vector3(Cell, 1f, 0.08f));

        // Stuff along the side walls; the middle of the floor stays open.
        ContainerStacks(new Vector3(width - 7.5f, SlabThickness, Cell * 1.5f), Rng.RandiRange(1, 3), 2);
        for (int n = Rng.RandiRange(1, 3); n > 0; n--)
            Planks(new Vector3(Rng.RandfRange(3f, 6f), SlabThickness, Rng.RandfRange(Cell * 2f, depth - Cell * 2.5f)), 90f + Rng.RandfRange(-10f, 10f));

        Register(0f, 0f, width, depth, roofTop + 1f, new[] { rows });
        // Supergraphic slash on the side wall without a gate.
        Box(style.Accent, new Vector3(width + 0.56f, rows * Storey * 0.5f, depth * 0.4f), new Vector3(0.06f, rows * Storey * 1.02f, 2.4f), new Basis(Vector3.Right, Mathf.DegToRad(28f)), false);
        if (Rng.Randf() < 0.5f)
            Billboard(style, new Vector3(width * 0.5f, roofTop, depth - 1f), 180f);
    }

    /// <summary>
    /// Steel trusses under a roof slab, across Z every 2 cells (chords, posts, diagonals), each resting
    /// on columns in the walls: they carry a clear span, so the floor below needs no columns.
    /// </summary>
    private void RoofTrusses(Style style, int nx, int nz, float roofTop)
    {
        const float trussDepth = 2.4f;
        float depth = nz * Cell;
        float chordTop = roofTop - SlabThickness - 0.2f, chordBottom = chordTop - trussDepth;
        float diagonal = Mathf.Sqrt(Cell * Cell + trussDepth * trussDepth);
        float diagonalAngle = Mathf.Atan2(trussDepth, Cell);
        for (int i = 2; i < nx; i += 2)
        {
            float x = i * Cell;
            Box(style.Frame, new Vector3(x, chordBottom, depth * 0.5f), new Vector3(0.35f, 0.35f, depth));
            Box(style.Frame, new Vector3(x, chordTop, depth * 0.5f), new Vector3(0.3f, 0.3f, depth));
            for (int k = 0; k < nz; k++)
            {
                if (k > 0)
                    Box(Steel, new Vector3(x, (chordTop + chordBottom) * 0.5f, k * Cell), new Vector3(0.18f, trussDepth, 0.18f));
                float tilt = k % 2 == 0 ? diagonalAngle : -diagonalAngle;
                Box(Steel, new Vector3(x, (chordTop + chordBottom) * 0.5f, (k + 0.5f) * Cell), new Vector3(0.14f, 0.14f, diagonal), new Basis(Vector3.Right, tilt));
            }
            foreach (float z in new[] { 0f, depth })
                Box(ColumnMat, new Vector3(x, roofTop * 0.5f, z), new Vector3(ColumnSize, roofTop - 0.01f, ColumnSize));
        }
    }

    /// <summary>
    /// A big void through a floor mask: at least 3 x 3 cells, keeping a ring of at least one cell
    /// (a gallery) where the grid allows. Turns stacked storeys into one tall open room.
    /// </summary>
    private void CutVoid(bool[,] mask, int ox, int oz, int nx, int nz)
    {
        int w = Rng.RandiRange(Math.Min(3, nx), Math.Max(3, nx - 2)), d = Rng.RandiRange(Math.Min(3, nz), Math.Max(3, nz - 2));
        int x0 = ox + Inset(nx - w), z0 = oz + Inset(nz - d);
        for (int i = x0; i < Math.Min(ox + nx, x0 + w); i++)
        for (int k = z0; k < Math.Min(oz + nz, z0 + d); k++)
            mask[i, k] = false;
    }

    /// <summary>Offset of a void with <paramref name="slack"/> cells to spare, away from the edges if possible.</summary>
    private int Inset(int slack) => slack >= 2 ? Rng.RandiRange(1, slack - 1) : Rng.RandiRange(0, Math.Max(0, slack));

    private void HouseCluster(Vector3 center)
    {
        Pad(center, _plaza);
        for (int q = 0; q < 4; q++)
        {
            if (Rng.Randf() < 0.15f)
                continue;
            var offset = new Vector3((q % 2 == 0 ? -1f : 1f) * 11f, 0f, (q < 2 ? -1f : 1f) * 11f);
            int nx = Rng.RandiRange(2, 3), nz = Rng.RandiRange(2, 3), floors = Rng.RandiRange(1, 3);
            Style style = NewStyle();
            SetFrame(center + offset, Rng.RandiRange(0, 3) * 90f, nx * Cell, nz * Cell);
            Slab(SlabMat, SlabThickness, Full(nx, nz), 0.6f);
            for (int s = 0; s < floors; s++)
            {
                WallRing(style.Facade, s, nx, nz, s == 0 ? 0.2f : 0f, 0.55f, 0.08f);
                bool[,] mask = Full(nx, nz);
                if (s == floors - 1 && Rng.Randf() < 0.5f)
                    CutHoles(mask, 1, 1);
                Slab(SlabMat, (s + 1) * Storey + SlabThickness, mask);
            }
            Columns(nx, nz, 0f, floors * Storey + SlabThickness - 0.01f, 1);
            FacadeDetails(style, nx, nz, 0, floors, 0, 0, 1.4f);
            Register(0f, 0f, nx * Cell, nz * Cell, floors * Storey + SlabThickness + 2f, Enumerable.Range(1, floors).ToArray());
            Rooftop(style, 0f, 0f, nx * Cell, nz * Cell, floors * Storey + SlabThickness, false);
        }
    }

    private void RuinCluster(Vector3 center)
    {
        Pad(center, Dirt);
        for (int q = 0; q < 3; q++)
        {
            var offset = new Vector3(Rng.RandfRange(-9f, 9f), 0f, Rng.RandfRange(-9f, 9f));
            int nx = Rng.RandiRange(3, 4), nz = Rng.RandiRange(2, 4);
            Material facade = DistrictFacade();
            SetFrame(center + offset, Rng.RandfRange(0f, 360f), nx * Cell, nz * Cell);
            Slab(Dark, SlabThickness, Full(nx, nz), 0.6f);
            foreach ((Vector3 pos, float rot) in PerimeterEdges(nx, nz))
            {
                int height = Rng.Randf() < 0.25f ? 0 : Rng.RandiRange(1, 3);
                for (int r = 0; r < height; r++)
                {
                    string piece = Rng.Randf() < 0.45f ? "wall window" : (Rng.Randf() < 0.3f ? "wall door" : "wall");
                    Piece(piece, r == 0 ? Dark : facade, pos + Vector3.Up * (r * Storey + SlabThickness - 0.02f), rot, piece == "wall");
                }
            }
            bool[,] upper = new bool[nx, nz];
            for (int i = 0; i < nx; i++)
            for (int k = 0; k < nz; k++)
                upper[i, k] = Rng.Randf() < 0.4f;
            Slab(Dark, Storey + SlabThickness, upper);
            Rubble(nx * Cell, nz * Cell, Rng.RandiRange(6, 12));
            Register(-2f, -2f, nx * Cell + 4f, nz * Cell + 4f, 3f * Storey + 1f, Array.Empty<int>());
        }
    }

    private void ContainerYard(Vector3 center, float yaw)
    {
        Pad(center, _plaza);
        SetFrame(center, yaw, 40f, 40f);
        Register(0f, 0f, 40f, 40f, 8f, Array.Empty<int>());
        for (float x = 0f; x < 36f; x += 6.1f + Rng.RandfRange(1.5f, 4f))
        {
            if (x > 14f && x < 24f)
                continue; // clearing for the crane
            ContainerStacks(new Vector3(x, PadHeight, 2f), Rng.RandiRange(4, 6), 3);
        }
        if (Rng.Randf() < 0.5f)
            Crane(new Vector3(20f, 0f, 20f), Rng.RandfRange(28f, 40f), Rng.RandfRange(0f, 360f));
    }

    /// <summary>Loose site: column grid with beams, a pipe rack and stacked materials.</summary>
    private void MixedSite(Vector3 center, float yaw)
    {
        Pad(center, Dirt);
        SiteFence(center, yaw);
        Style style = NewStyle();
        int nx = 8, nz = 6;
        SetFrame(center, yaw, nx * Cell, nz * Cell);
        Register(0f, -2f, nx * Cell, nz * Cell + 10f, 13f, Array.Empty<int>());
        Slab(SlabMat, SlabThickness, Full(nx, nz), 0.6f);
        for (int i = 0; i <= nx; i += 2)
        for (int k = 0; k <= nz; k += 2)
        {
            float h = Rng.RandfRange(4.5f, 12f);
            Box(ColumnMat, new Vector3(i * Cell, SlabThickness + h * 0.5f, k * Cell), new Vector3(ColumnSize, h, ColumnSize));
        }
        for (int i = 0; i < nx; i += 2)
            Box(style.Accent, new Vector3((i + 1) * Cell, SlabThickness + 3.4f, 0f), new Vector3(2f * Cell + ColumnSize, 0.8f, 0.6f));
        float rack = nz * Cell + 4f;
        for (int i = 0; i <= nx; i += 2)
        {
            Box(style.Frame, new Vector3(i * Cell, 3f, rack), new Vector3(0.3f, 6f, 0.3f));
            Box(style.Frame, new Vector3(i * Cell, 5.8f, rack), new Vector3(0.3f, 0.3f, 3f));
        }
        for (int p = -1; p <= 1; p++)
            Cylinder(Accents[(p + 1) % Accents.Length], new Vector3(nx * Cell * 0.5f, 6.35f, rack + p), 0.4f, nx * Cell, new Vector3(0f, 0f, 90f));
        Rubble(nx * Cell, nz * Cell, 5);
        Planks(new Vector3(Cell * 5f, SlabThickness, Cell * 3f), Rng.RandfRange(0f, 180f));
        Planks(new Vector3(Cell * 5f, SlabThickness, Cell * 4.2f), Rng.RandfRange(0f, 180f));
    }

    // ---------------------------------------------------------------- facade add-ons

    /// <summary>
    /// Balconies, bay boxes and fins on the outside of a cell grid (storeys from..to), so the
    /// buildings are not just extruded floor plans. <paramref name="density"/> scales the chance.
    /// </summary>
    private void FacadeDetails(Style style, int nx, int nz, int from, int to, int ox = 0, int oz = 0, float density = 1f)
    {
        if (to <= from)
            return;
        var offset = new Vector3(ox * Cell, 0f, oz * Cell);
        foreach ((Vector3 edge, float rot) in PerimeterEdges(nx, nz))
        {
            Vector3 pos = edge + offset;
            Basis basis = Yaw(rot);
            Vector3 outward = basis * Vector3.Forward;
            float r = Rng.Randf() / density;
            if (r < 0.14f)
            {
                float y = Rng.RandiRange(Math.Max(1, from), to) * Storey + SlabThickness;
                Box(style.Accent, pos + outward * 1.3f + Vector3.Up * (y - 0.15f), new Vector3(3.8f, 0.3f, 1.6f), basis);
                Box(style.Frame, pos + outward * 2.05f + Vector3.Up * (y + 0.5f), new Vector3(3.8f, 1f, 0.1f), basis);
            }
            else if (r < 0.22f)
            {
                int s = Rng.RandiRange(from, to - 1);
                float height = Math.Min(Rng.RandiRange(1, 3), to - s) * Storey - 0.3f;
                Box(style.Accent, pos + outward * 1.4f + Vector3.Up * (s * Storey + SlabThickness + height * 0.5f), new Vector3(3.4f, height, 1.8f), basis);
            }
            else if (r < 0.28f)
            {
                float y0 = from * Storey + SlabThickness, height = (to - from) * Storey;
                for (int f = -1; f <= 1; f++)
                    Box(style.Frame, pos + basis * new Vector3(f * 1.3f, 0f, 0f) + outward * 0.95f + Vector3.Up * (y0 + height * 0.5f), new Vector3(0.2f, height, 0.9f), basis);
            }
        }
    }

    /// <summary>Scaffold along +X from <paramref name="start"/>, standing off the facade towards -Z. Decks every 2 m.</summary>
    private void Scaffold(Material frame, Vector3 start, float length, float baseY, int levels)
    {
        float height = levels * Storey + 1.2f;
        for (float x = 0f; x <= length + 0.01f; x += 2.5f)
        for (int row = 0; row < 2; row++)
            Box(frame, start + new Vector3(x, baseY + height * 0.5f, -1.2f - row), new Vector3(0.1f, height, 0.1f));
        for (float y = baseY + 2f; y <= baseY + height - 1f; y += 2f)
        {
            Box(Wood, start + new Vector3(length * 0.5f, y - 0.04f, -1.7f), new Vector3(length, 0.08f, 0.9f));
            Box(frame, start + new Vector3(length * 0.5f, y + 1f, -2.2f), new Vector3(length, 0.06f, 0.06f));
        }
        for (float x = 0f; x + 2.5f <= length; x += 5f)
            Strut(frame, start + new Vector3(x, baseY, -2.2f), start + new Vector3(x + 2.5f, baseY + 2f, -2.2f), 0.08f);
    }

    /// <summary>Roof clutter: AC units, a water tank and sometimes a billboard.</summary>
    private void Rooftop(Style style, float x0, float z0, float width, float depth, float y, bool billboard)
    {
        for (int n = Rng.RandiRange(1, 3); n > 0; n--)
            Box(White, new Vector3(x0 + Rng.RandfRange(1f, width - 1f), y + 0.6f, z0 + Rng.RandfRange(1f, depth - 1f)), new Vector3(1.6f, 1.2f, 1f), Yaw(Rng.RandiRange(0, 1) * 90f));
        if (Rng.Randf() < 0.4f)
            Cylinder(style.Accent, new Vector3(x0 + width * 0.5f, y + 1.6f, z0 + depth * 0.5f), 1.1f, 3.2f, Vector3.Zero);
        if (billboard && Rng.Randf() < 0.6f)
            Billboard(style, new Vector3(x0 + width * 0.5f, y, z0 + 1f), 0f);
    }

    private void Billboard(Style style, Vector3 baseCenter, float yawDeg)
    {
        Basis rot = Yaw(yawDeg);
        for (int side = -1; side <= 1; side += 2)
            Box(style.Frame, baseCenter + rot * new Vector3(side * 3.5f, 2.5f, 0f), new Vector3(0.3f, 5f, 0.3f), rot);
        Box(style.Accent, baseCenter + rot * new Vector3(0f, 5.5f, 0f), new Vector3(9f, 3.5f, 0.25f), rot);
        Box(White, baseCenter + rot * new Vector3(0f, 5.5f, 0.15f), new Vector3(6f, 1.2f, 0.06f), rot);
    }

    // ---------------------------------------------------------------- building blocks

    private void Crane(Vector3 basePos, float height, float jibYaw)
    {
        const float mast = 2f, chord = 0.22f, brace = 0.1f;
        Box(SlabMat, basePos + Vector3.Up * 0.5f, new Vector3(3.6f, 1f, 3.6f));
        float h = mast * 0.5f;
        var corners = new[] { new Vector3(-h, 0, -h), new Vector3(h, 0, -h), new Vector3(h, 0, h), new Vector3(-h, 0, h) };
        foreach (Vector3 c in corners)
            Box(Yellow, basePos + c + Vector3.Up * (1f + height * 0.5f), new Vector3(chord, height, chord));
        for (float y = 1f; y < height; y += mast)
        {
            for (int n = 0; n < 4; n++)
            {
                Vector3 a = basePos + corners[n] + Vector3.Up * y, b = basePos + corners[(n + 1) % 4] + Vector3.Up * y;
                Strut(Yellow, a, b, brace);
                Strut(Yellow, a, b + Vector3.Up * mast, brace);
            }
        }
        Vector3 world = Frame * basePos;
        _volumes.Add(new Volume(new Rect2(world.X - 2f, world.Z - 2f, 4f, 4f), 0f, height + 8f, Array.Empty<int>()));

        // Slewing jib (slowly turns back and forth) with a swinging hook and load.
        float top = height + 1f;
        float length = Rng.RandfRange(30f, 45f), counter = 12f;
        AnimatableBody3D jib = BeginGroup(new Transform3D(Yaw(jibYaw), basePos + Vector3.Up * top), "CraneJib");
        Box(Yellow, new Vector3(0f, 1.2f, 0f), new Vector3(2.4f, 2.4f, 2.4f));
        Strut(Yellow, new Vector3(0f, 2.4f, 0f), new Vector3(0f, 7f, 0f), 0.3f);
        Strut(Yellow, new Vector3(-counter, 0f, -0.8f), new Vector3(length, 0f, -0.8f), chord);
        Strut(Yellow, new Vector3(-counter, 0f, 0.8f), new Vector3(length, 0f, 0.8f), chord);
        Strut(Yellow, new Vector3(-counter, 1.6f, 0f), new Vector3(length, 1.6f, 0f), chord);
        for (float x = -counter; x < length; x += 2.5f)
        {
            Strut(Yellow, new Vector3(x, 0f, -0.8f), new Vector3(x, 0f, 0.8f), brace);
            Strut(Yellow, new Vector3(x, 0f, -0.8f), new Vector3(x + 1.25f, 1.6f, 0f), brace);
            Strut(Yellow, new Vector3(x, 0f, 0.8f), new Vector3(x + 1.25f, 1.6f, 0f), brace);
        }
        Strut(Steel, new Vector3(0f, 7f, 0f), new Vector3(length * 0.6f, 1.6f, 0f), 0.06f);
        Strut(Steel, new Vector3(0f, 7f, 0f), new Vector3(-counter, 1.6f, 0f), 0.06f);
        Box(Dark, new Vector3(-counter + 2f, -1.2f, 0f), new Vector3(3f, 2.4f, 2.2f));
        float trolley = Rng.RandfRange(10f, length - 4f), drop = Rng.RandfRange(6f, Mathf.Max(8f, top * 0.4f));
        Box(Yellow, new Vector3(trolley, -0.3f, 0f), new Vector3(1.2f, 0.5f, 1.8f));
        AnimatableBody3D hook = BeginGroup(new Transform3D(Basis.Identity, new Vector3(trolley, -0.5f, 0f)), "CraneHook");
        Strut(Steel, Vector3.Zero, new Vector3(0f, -drop, 0f), 0.04f);
        Box(Yellow, new Vector3(0f, -drop - 0.4f, 0f), new Vector3(0.6f, 0.8f, 0.4f));
        Box(Formwork, new Vector3(0f, -drop - 1.6f, 0f), new Vector3(3f, 1.2f, 2f));
        EndGroup();
        EndGroup();

        Transform3D jibRest = jib.Transform, hookRest = hook.Transform;
        float swing = Rng.RandfRange(25f, 70f), period = Rng.RandfRange(90f, 160f), phase = Rng.Randf() * Mathf.Tau;
        AddMover(t =>
        {
            jib.Transform = new Transform3D(jibRest.Basis * Yaw(swing * Mathf.Sin(t / period * Mathf.Tau + phase)), jibRest.Origin);
            var sway = new Vector3(0.035f * Mathf.Sin(t * 0.8f + phase), 0f, 0.025f * Mathf.Sin(t * 0.63f + phase * 2f));
            hook.Transform = new Transform3D(Basis.FromEuler(sway), hookRest.Origin);
        });
    }

    private void ContainerStacks(Vector3 origin, int count, int maxHeight)
    {
        var size = new Vector3(6.06f, 2.59f, 2.44f);
        float z = origin.Z;
        for (int n = 0; n < count; n++)
        {
            int stack = Rng.RandiRange(1, maxHeight);
            for (int s = 0; s < stack; s++)
            {
                var p = new Vector3(origin.X + size.X * 0.5f + Rng.RandfRange(-0.15f, 0.15f), origin.Y + s * size.Y + size.Y * 0.5f, z + size.Z * 0.5f);
                Box(Rng.Randf() < 0.5f ? _district.Container : Containers[4], p, size, Yaw(Rng.RandfRange(-2f, 2f)));
            }
            z += size.Z + (Rng.Randf() < 0.35f ? Rng.RandfRange(1.2f, 3f) : 0.05f);
        }
    }

    private void Rubble(float width, float depth, int count)
    {
        for (int n = 0; n < count; n++)
        {
            var s = new Vector3(Rng.RandfRange(0.4f, 2.5f), Rng.RandfRange(0.3f, 1.2f), Rng.RandfRange(0.4f, 2.5f));
            var p = new Vector3(Rng.RandfRange(-2f, width + 2f), SlabThickness + s.Y * 0.3f, Rng.RandfRange(-2f, depth + 2f));
            var tilt = new Vector3(Rng.RandfRange(-0.4f, 0.4f), Rng.RandfRange(0f, Mathf.Tau), Rng.RandfRange(-0.4f, 0.4f));
            Box(Dark, p, s, Basis.FromEuler(tilt));
        }
    }

    private void Planks(Vector3 pos, float yawDeg)
    {
        Basis rot = Yaw(yawDeg);
        int layers = Rng.RandiRange(3, 7);
        void Plank(Vector3 local, Vector3 size) =>
            Visual(Wood, new Transform3D(rot * Basis.FromScale(size), pos + rot * local));
        for (int l = 0; l < layers; l++)
        {
            for (int n = 0; n < 5; n++)
                Plank(new Vector3(0f, l * 0.12f + 0.095f, (n - 2) * 0.27f), new Vector3(4f, 0.05f, 0.24f));
            Plank(new Vector3(-1.5f, l * 0.12f + 0.035f, 0f), new Vector3(0.08f, 0.07f, 1.4f));
            Plank(new Vector3(1.5f, l * 0.12f + 0.035f, 0f), new Vector3(0.08f, 0.07f, 1.4f));
        }
        float height = layers * 0.12f;
        Shape(new BoxShape3D { Size = new Vector3(4f, height, 1.4f) }, new Transform3D(rot, pos + Vector3.Up * height * 0.5f));
    }

    /// <summary>Columns on grid points every <paramref name="spacing"/> cells (and on the outline).</summary>
    private void Columns(int nx, int nz, float bottom, float top, int spacing, int ox = 0, int oz = 0)
    {
        for (int i = 0; i <= nx; i++)
        for (int k = 0; k <= nz; k++)
        {
            if ((i % spacing == 0 || i == nx) && (k % spacing == 0 || k == nz))
                Box(ColumnMat, new Vector3((i + ox) * Cell, (bottom + top) * 0.5f, (k + oz) * Cell), new Vector3(ColumnSize, top - bottom, ColumnSize));
        }
    }

    /// <summary>Outer walls of one storey. Rest of the probability goes to plain walls.</summary>
    private void WallRing(Material mat, int storey, int nx, int nz, float door, float window, float gap, int ox = 0, int oz = 0)
    {
        float y = storey * Storey + SlabThickness - 0.02f;
        var offset = new Vector3(ox * Cell, 0f, oz * Cell);
        foreach ((Vector3 edge, float rot) in PerimeterEdges(nx, nz))
        {
            float r = Rng.Randf();
            if (r < gap)
                continue;
            string piece = r < gap + door ? "wall door" : r < gap + door + window ? (Rng.Randf() < 0.5f ? "wall window" : "wall window1") : "wall";
            Piece(piece, mat, edge + offset + Vector3.Up * y, rot, piece == "wall");
        }
    }

    /// <summary>An interior wall line with doorways: turns an open floor into corridors.</summary>
    private void Partition(Material mat, int storey, int nx, int nz, int ox = 0, int oz = 0)
    {
        float y = storey * Storey + SlabThickness - 0.02f;
        bool alongX = Rng.Randf() < 0.5f;
        int line = alongX ? Rng.RandiRange(1, nz - 1) : Rng.RandiRange(1, nx - 1);
        int length = alongX ? nx : nz;
        for (int n = 0; n < length; n++)
        {
            string piece = n % 3 == 1 ? "wall door" : (Rng.Randf() < 0.15f ? null : "wall");
            if (piece == null)
                continue;
            Vector3 pos = alongX ? new Vector3((n + 0.5f) * Cell, y, line * Cell) : new Vector3(line * Cell, y, (n + 0.5f) * Cell);
            Piece(piece, mat, pos + new Vector3(ox * Cell, 0f, oz * Cell), alongX ? 0f : 90f, piece == "wall");
        }
    }

    /// <summary>Cell edges on the outline with the yaw that turns a wall's -Z face outwards.</summary>
    private static IEnumerable<(Vector3, float)> PerimeterEdges(int nx, int nz)
    {
        for (int i = 0; i < nx; i++)
        {
            yield return (new Vector3((i + 0.5f) * Cell, 0f, 0f), 0f);
            yield return (new Vector3((i + 0.5f) * Cell, 0f, nz * Cell), 180f);
        }
        for (int k = 0; k < nz; k++)
        {
            yield return (new Vector3(0f, 0f, (k + 0.5f) * Cell), 90f);
            yield return (new Vector3(nx * Cell, 0f, (k + 0.5f) * Cell), 270f);
        }
    }

    private static bool[,] Full(int nx, int nz)
    {
        var mask = new bool[nx, nz];
        for (int i = 0; i < nx; i++)
        for (int k = 0; k < nz; k++)
            mask[i, k] = true;
        return mask;
    }

    private void CutHoles(bool[,] mask, int count, int maxSize = 2)
    {
        int nx = mask.GetLength(0), nz = mask.GetLength(1);
        for (int n = 0; n < count; n++)
        {
            int w = Rng.RandiRange(1, maxSize), d = Rng.RandiRange(1, maxSize);
            int x0 = Rng.RandiRange(0, Math.Max(0, nx - w)), z0 = Rng.RandiRange(0, Math.Max(0, nz - d));
            for (int i = x0; i < Math.Min(nx, x0 + w); i++)
            for (int k = z0; k < Math.Min(nz, z0 + d); k++)
                mask[i, k] = false;
        }
    }

    /// <summary>Floor slab over the solid cells, merged into as few boxes as possible per row.</summary>
    private void Slab(Material mat, float top, bool[,] solid, float thickness = SlabThickness)
    {
        int nx = solid.GetLength(0), nz = solid.GetLength(1);
        for (int k = 0; k < nz; k++)
        {
            int i = 0;
            while (i < nx)
            {
                if (!solid[i, k]) { i++; continue; }
                int start = i;
                while (i < nx && solid[i, k])
                    i++;
                float x0 = start * Cell - (start == 0 ? SlabEdge : 0f), x1 = i * Cell + (i == nx ? SlabEdge : 0f);
                float z0 = k * Cell - (k == 0 ? SlabEdge : 0f), z1 = (k + 1) * Cell + (k == nz - 1 ? SlabEdge : 0f);
                Box(mat, new Vector3((x0 + x1) * 0.5f, top - thickness * 0.5f, (z0 + z1) * 0.5f), new Vector3(x1 - x0, thickness, z1 - z0));
            }
        }
        // Light strips under the floors above ground, so interiors are not black.
        if (mat != SlabMat || top < Storey)
            return;
        for (int i = 0; i < nx; i++)
        for (int k = 0; k < nz; k++)
            if (solid[i, k] && (i + k) % 2 == 0)
                LightStrip(new Vector3((i + 0.5f) * Cell, top - thickness - 0.035f, (k + 0.5f) * Cell), 1.6f, i % 2 == 0 && k % 2 == 0);
    }

    // ---------------------------------------------------------------- connections

    /// <summary>Records a frame-local rectangle as an occupied world volume.</summary>
    private void Register(float x, float z, float width, float depth, float top, int[] levels, float bottom = 0f)
    {
        Vector3 a = Frame * new Vector3(x - SlabEdge, 0f, z - SlabEdge), b = Frame * new Vector3(x + width + SlabEdge, 0f, z + depth + SlabEdge);
        var min = new Vector2(Mathf.Min(a.X, b.X), Mathf.Min(a.Z, b.Z));
        var max = new Vector2(Mathf.Max(a.X, b.X), Mathf.Max(a.Z, b.Z));
        _volumes.Add(new Volume(new Rect2(min, max - min), bottom, top, levels));
    }

    private bool IsFree(Rect2 area, float bottom, float top) =>
        !_volumes.Any(v => v.Area.Intersects(area) && v.Bottom < top && v.Top > bottom);

    /// <summary>
    /// Elevated road along a street line, ramping down to the ground at the park edges.
    /// An unfinished one has a missing span in the middle.
    /// </summary>
    private void Viaduct(bool alongX, float line, float height, bool unfinished)
    {
        Frame = Transform3D.Identity;
        const float span = 16f, rampLength = 90f;
        float extent = LotsPerSide * LotSize * 0.5f;
        Vector3 At(float t, float y) => alongX ? new Vector3(t, y, line) : new Vector3(line, y, t);
        float H(float t)
        {
            float u = Mathf.Clamp((extent - Mathf.Abs(t)) / rampLength, 0f, 1f);
            return height * u * u * (3f - 2f * u);
        }
        Vector3 lateral = alongX ? Vector3.Back : Vector3.Right;
        int segments = Mathf.CeilToInt(extent * 2f / span);
        int gap = unfinished ? segments / 2 + Rng.RandiRange(-3, 3) : -1;
        for (int n = 0; n < segments; n++)
        {
            float t0 = -extent + n * span, t1 = Mathf.Min(t0 + span, extent);
            if (n == gap || n == gap + 1)
                continue;
            Vector3 a = At(t0, H(t0)), b = At(t1, H(t1));
            Beam(SlabMat, a + Vector3.Down * 0.5f, b + Vector3.Down * 0.5f, ViaductWidth, 1f);
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 offset = lateral * side * (ViaductWidth * 0.5f - 0.15f) + Vector3.Up * 0.55f;
                Beam(White, a + offset, b + offset, 0.3f, 1.1f);
                Beam(Accents[0], a + offset + Vector3.Up * 0.6f, b + offset + Vector3.Up * 0.6f, 0.34f, 0.12f);
            }
            float h = H(t0);
            if (h > 5f && !_viaducts.Any(v => v.AlongX != alongX && Mathf.Abs(v.Line - t0) < 8f))
            {
                for (int side = -1; side <= 1; side += 2)
                    Box(ColumnMat, At(t0, (h - 1.6f) * 0.5f) + lateral * side * 3f, new Vector3(1.4f, h - 1.6f, 1.4f));
                Box(ColumnMat, At(t0, h - 1.6f), alongX ? new Vector3(1.6f, 1.2f, ViaductWidth - 1f) : new Vector3(ViaductWidth - 1f, 1.2f, 1.6f));
            }
        }

        if (!unfinished)
            Traffic(alongX, line, extent, H);

        float flat = extent - rampLength;
        Vector2 Corner(float t, float side) => alongX ? new Vector2(t, line + side) : new Vector2(line + side, t);
        void Add(float t0, float t1, float bottom)
        {
            Vector2 p = Corner(t0, -ViaductWidth * 0.5f), q = Corner(t1, ViaductWidth * 0.5f);
            _volumes.Add(new Volume(new Rect2(p, q - p).Abs(), bottom, height + 1.5f, Array.Empty<int>()));
        }
        Add(-flat, flat, height - 2.5f);
        Add(-extent, -flat, 0f);
        Add(flat, extent, 0f);
    }

    /// <summary>Cars and trucks driving both ways along a viaduct (they wrap around at the ends).</summary>
    private void Traffic(bool alongX, float line, float extent, Func<float, float> deckHeight)
    {
        Vector3 lateral = alongX ? Vector3.Back : Vector3.Right;
        for (int lane = -1; lane <= 1; lane += 2)
        for (int n = 0; n < 5; n++)
        {
            bool truck = Rng.Randf() < 0.3f;
            AnimatableBody3D vehicle = BeginGroup(Transform3D.Identity, truck ? "Truck" : "Car");
            Material paint = Rng.Randf() < 0.4f ? White : Pick(_districts).Accent;
            if (truck)
            {
                Box(paint, new Vector3(-1.2f, 1.75f, 0f), new Vector3(6.5f, 2.9f, 2.45f));
                Box(White, new Vector3(3.3f, 1.4f, 0f), new Vector3(2f, 2.2f, 2.4f));
                Box(Black, new Vector3(4.25f, 1.8f, 0f), new Vector3(0.1f, 0.9f, 2.2f), null, false);
            }
            else
            {
                Box(paint, new Vector3(0f, 0.7f, 0f), new Vector3(4.4f, 0.8f, 1.85f));
                Box(Black, new Vector3(-0.3f, 1.4f, 0f), new Vector3(2.3f, 0.65f, 1.65f));
            }
            EndGroup();

            float direction = lane, speed = Rng.RandfRange(11f, 16f);
            float start = -extent + (n + Rng.Randf() * 0.5f) / 5f * extent * 2f;
            // Local +X is the front; drive on the right-hand side of the deck.
            float heading = alongX ? (direction > 0f ? 0f : 180f) : (direction > 0f ? -90f : 90f);
            Vector3 right = Yaw(heading) * Vector3.Back;
            AddMover(time =>
            {
                float s = Mathf.PosMod(start + direction * speed * time + extent, extent * 2f) - extent;
                float slope = (deckHeight(s + 1f) - deckHeight(s - 1f)) * 0.5f * direction;
                var position = (alongX ? new Vector3(s, deckHeight(s), line) : new Vector3(line, deckHeight(s), s)) + right * 2.2f;
                vehicle.Transform = new Transform3D(Yaw(heading) * new Basis(Vector3.Back, Mathf.Atan(slope)), position);
            });
        }
    }

    /// <summary>Skybridges between neighbouring buildings on storeys they share.</summary>
    private void Bridges()
    {
        Frame = Transform3D.Identity;
        Volume[] buildings = _volumes.Where(v => v.Levels.Length > 0).ToArray();
        foreach (Volume a in buildings)
        foreach (Volume b in buildings)
        for (int axis = 0; axis < 2; axis++)
        {
            float from = axis == 0 ? a.Area.End.X : a.Area.End.Y;
            float to = axis == 0 ? b.Area.Position.X : b.Area.Position.Y;
            if (to - from < 3f || to - from > 36f)
                continue;
            float lo = Mathf.Max(axis == 0 ? a.Area.Position.Y : a.Area.Position.X, axis == 0 ? b.Area.Position.Y : b.Area.Position.X) + 2.5f;
            float hi = Mathf.Min(axis == 0 ? a.Area.End.Y : a.Area.End.X, axis == 0 ? b.Area.End.Y : b.Area.End.X) - 2.5f;
            int[] common = a.Levels.Intersect(b.Levels).ToArray();
            if (hi < lo || common.Length == 0)
                continue;
            for (int attempt = common.Length > 3 ? 2 : 1; attempt > 0; attempt--)
            {
                if (Rng.Randf() > 0.85f)
                    continue;
                float y = common[Rng.RandiRange(0, common.Length - 1)] * Storey + SlabThickness;
                float across = Rng.RandfRange(lo, hi);
                Rect2 area = axis == 0
                    ? new Rect2(from + 0.1f, across - 2f, to - from - 0.2f, 4f)
                    : new Rect2(across - 2f, from + 0.1f, 4f, to - from - 0.2f);
                if (!IsFree(area, y - 1f, y + 3.6f))
                    continue;
                Bridge(axis, from - SlabEdge - 0.2f, to + SlabEdge + 0.2f, across, y);
                _volumes.Add(new Volume(area, y - 1f, y + 3.6f, Array.Empty<int>()));
            }
        }
    }

    private void Bridge(int axis, float from, float to, float across, float y)
    {
        const float width = 3.6f;
        Vector3 At(float t, float h, float side) => axis == 0 ? new Vector3(t, h, across + side) : new Vector3(across + side, h, t);
        Vector3 Size(float length, float h, float w) => axis == 0 ? new Vector3(length, h, w) : new Vector3(w, h, length);
        float length = to - from, mid = (from + to) * 0.5f;
        Box(SlabMat, At(mid, y - 0.25f, 0f), Size(length, 0.5f, width));
        Material frame = Rng.Randf() < 0.5f ? White : Black;
        if (Rng.Randf() < 0.5f)
        {
            // Covered walkway: a tube of portal frames.
            for (float t = from + 1.5f; t < to - 1f; t += 3f)
            {
                for (int side = -1; side <= 1; side += 2)
                    Box(frame, At(t, y + 1.5f, side * (width * 0.5f - 0.12f)), new Vector3(0.22f, 3f, 0.22f));
                Box(frame, At(t, y + 3.1f, 0f), Size(0.22f, 0.22f, width));
            }
            for (int side = -1; side <= 1; side += 2)
                Box(frame, At(mid, y + 3.1f, side * (width * 0.5f - 0.12f)), Size(length, 0.22f, 0.22f));
        }
        else
        {
            Material parapet = DistrictAt(axis == 0 ? new Vector3(mid, y, across) : new Vector3(across, y, mid)).Accent;
            for (int side = -1; side <= 1; side += 2)
                Box(parapet, At(mid, y + 0.5f, side * (width * 0.5f - 0.1f)), Size(length, 1f, 0.2f));
        }
    }

    // ---------------------------------------------------------------- surroundings

    private void RoadMarkings(float park, int half)
    {
        Frame = Transform3D.Identity;
        for (int i = -half; i < half; i++)
        {
            float line = (i + 0.5f) * LotSize;
            for (float t = -park * 0.5f; t < park * 0.5f; t += 6f)
            {
                Visual(White, new Transform3D(Basis.FromScale(new Vector3(3f, 0.02f, 0.15f)), new Vector3(t, 0.01f, line)));
                Visual(White, new Transform3D(Basis.FromScale(new Vector3(0.15f, 0.02f, 3f)), new Vector3(line, 0.01f, t)));
            }
        }
    }

    /// <summary>A ring of city blocks beyond the park so the horizon is not empty.</summary>
    private void Skyline(float park)
    {
        Frame = Transform3D.Identity;
        for (int n = 0; n < 90; n++)
        {
            float angle = n / 90f * Mathf.Tau + Rng.RandfRange(-0.03f, 0.03f);
            float radius = park * 0.5f + Rng.RandfRange(70f, 260f);
            var size = new Vector3(Rng.RandfRange(20f, 45f), Rng.RandfRange(25f, 140f), Rng.RandfRange(20f, 45f));
            var p = new Vector3(Mathf.Cos(angle) * radius, size.Y * 0.5f, Mathf.Sin(angle) * radius);
            Basis rot = Yaw(-Mathf.RadToDeg(angle));
            Box(Pick(_neutral), p, size, rot);
            Box(DistrictAt(p).Accent, p + Vector3.Up * (size.Y * 0.5f + 0.4f), new Vector3(size.X * 0.6f, 0.8f, size.Z * 0.6f), rot);
        }
    }

    /// <summary>A few slim trees on the lot corners, bushes and rocks.</summary>
    private void Dressing()
    {
        Frame = Transform3D.Identity;
        int half = LotsPerSide / 2;
        float corner = LotSize * 0.5f - 7f;
        for (int ix = -half; ix <= half; ix++)
        for (int iz = -half; iz <= half; iz++)
        for (int c = 0; c < 4; c++)
        {
            var p = new Vector3(ix * LotSize + (c % 2 == 0 ? -corner : corner), PadHeight, iz * LotSize + (c < 2 ? -corner : corner));
            if (Rng.Randf() > 0.6f || NearViaduct(p, 3f) || !IsFree(new Rect2(p.X - 4f, p.Z - 4f, 8f, 8f), 0f, 25f))
                continue;
            // Lawn patch with a tree or two and some bushes.
            var lawn = new Vector2(Rng.RandfRange(6f, 8.5f), Rng.RandfRange(6f, 8.5f));
            Box(_lawn, p + Vector3.Up * 0.05f, new Vector3(lawn.X, 0.1f, lawn.Y));
            p += Vector3.Up * 0.1f;
            Tree(p);
            if (Rng.Randf() < 0.5f)
                Tree(p + new Vector3(lawn.X * 0.3f, 0f, -lawn.Y * 0.25f));
            for (int b = Rng.RandiRange(1, 3); b > 0; b--)
                Decor(Pick(Bushes), p + new Vector3(Rng.RandfRange(-2.5f, 2.5f), 0f, Rng.RandfRange(-2.5f, 2.5f)), Rng.RandfRange(0.7f, 1.2f), 0f, false, true);
        }
        float edge = half * LotSize;
        for (int n = 0; n < 25; n++)
        {
            var p = new Vector3(Rng.RandfRange(-edge, edge), PadHeight, Rng.RandfRange(-edge, edge));
            if (p.Length() > 25f && !NearViaduct(p, 2f) && IsFree(new Rect2(p.X - 1.5f, p.Z - 1.5f, 3f, 3f), 0f, 3f))
                Decor(Pick(Rocks), p, Rng.RandfRange(0.2f, 0.45f), 0.35f);
        }
        // Lawn planters with trees around the spawn plaza.
        foreach (Vector3 planter in new[] { new Vector3(-15f, 0f, 15f), new Vector3(15f, 0f, 15f), new Vector3(-15f, 0f, -11f), new Vector3(15f, 0f, -11f) })
        {
            Box(_lawn, planter + Vector3.Up * (PadHeight + 0.05f), new Vector3(7f, 0.1f, 5f));
            Tree(planter + Vector3.Up * (PadHeight + 0.1f));
            Decor(Pick(Bushes), planter + new Vector3(2f, PadHeight + 0.1f, 1f), 1f, 0f, false, true);
        }
        for (int n = 0; n < 5; n++)
            Decor(Pick(Bushes), new Vector3(-14f + n * 7f, PadHeight, 18f), 1f, 0f, false, true);
    }

}
