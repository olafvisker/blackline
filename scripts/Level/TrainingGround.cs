using System.Collections.Generic;
using Godot;

namespace Blackline.Level;

/// <summary>
/// Training level: a clean white-and-red civic plaza on polished concrete with a race course
/// running through its architecture. Start arch, colonnade, rotating ring, rib tunnel, an atrium
/// tower with an open core, giant inclined beams, a reflecting pool with pillars, a pergola and a
/// canopy, joined by race gates. Flags, the ring and a rooftop rotor move; the trees sway.
/// </summary>
[GlobalClass]
public partial class TrainingGround : LevelBuilder
{
    [Export] public int Seed { get; set; } = 7;

    private Material _floor, _lawn, _red;

    protected override int LevelSeed() => Seed;

    protected override void Build()
    {
        _floor = Mat("polished_concrete");
        _lawn = Mat("lawn");
        _red = Mat("paint_red");

        Box(_floor, new Vector3(0f, -0.5f, 0f), new Vector3(2400f, 1f, 2400f));
        Box(RubberPad, new Vector3(0f, 0.025f, 0f), new Vector3(1.2f, 0.05f, 1.2f));

        StartArch(new Vector3(0f, 0f, -14f));
        Colonnade(-30f, -114f);
        Ring(new Vector3(0f, 0f, -138f), 7f);
        RibTunnel(new Vector3(16f, 0f, -138f), 70f);
        Atrium(new Vector3(116f, 0f, -138f));
        InclinedBeams(new Vector3(102f, 0f, -118f), new Vector3(102f, 0f, -30f));
        Pool(new Vector3(70f, 0f, -55f), new Vector2(36f, 30f));
        Pergola(new Vector3(56f, 0f, 22f), 6, 6);
        Canopy(new Vector3(0f, 0f, 42f));
        Flags();
        Windmill(new Vector3(-62f, 0f, 10f), 46f, 20f);
        Windmill(new Vector3(-150f, 0f, -170f), 60f, 25f);
        Windmill(new Vector3(190f, 0f, -40f), 55f, -30f);
        Course();
        Planting();
        Skyline();
    }

    // ---------------------------------------------------------------- architecture

    private void StartArch(Vector3 at)
    {
        for (int side = -1; side <= 1; side += 2)
            Box(White, at + new Vector3(side * 8f, 5f, 0f), new Vector3(3f, 10f, 3f));
        Box(White, at + new Vector3(0f, 11.25f, 0f), new Vector3(19f, 2.5f, 3f));
        // Red diagonal slash across the front, the level's signature.
        Box(_red, at + new Vector3(4f, 6.5f, -1.55f), new Vector3(1.4f, 15f, 0.1f), new Basis(Vector3.Back, Mathf.DegToRad(-32f)));
        Box(_red, at + new Vector3(6.2f, 6.5f, -1.55f), new Vector3(0.6f, 15f, 0.1f), new Basis(Vector3.Back, Mathf.DegToRad(-32f)));
    }

    /// <summary>Two rows of tall columns under a roof with a skylight slot.</summary>
    private void Colonnade(float zStart, float zEnd)
    {
        float length = zStart - zEnd, mid = (zStart + zEnd) * 0.5f;
        for (float z = zStart; z >= zEnd; z -= 6f)
        for (int side = -1; side <= 1; side += 2)
            Box(White, new Vector3(side * 6f, 4.5f, z), new Vector3(1f, 9f, 1f));
        for (int side = -1; side <= 1; side += 2)
        {
            Box(White, new Vector3(side * 4.25f, 9.3f, mid), new Vector3(5.5f, 0.6f, length + 2f));
            Box(_red, new Vector3(side * 7f, 9.3f, mid), new Vector3(0.1f, 0.62f, length + 2f), null, false);
        }
        for (float z = zStart - 3f; z > zEnd; z -= 6f)
        for (int side = -1; side <= 1; side += 2)
            LightStrip(new Vector3(side * 4f, 8.97f, z), 2f, true);
        Box(_red, new Vector3(0f, 0.01f, mid), new Vector3(0.3f, 0.02f, length), null, false);
    }

    /// <summary>Giant red ring on a mast that slowly turns: fly through it.</summary>
    private void Ring(Vector3 at, float radius)
    {
        AnimatableBody3D ring = BeginGroup(new Transform3D(Basis.Identity, at), "Ring");
        const int segments = 28;
        float centerY = radius + 3f;
        for (int i = 0; i < segments; i++)
        {
            float a0 = i / (float)segments * Mathf.Tau, a1 = (i + 1) / (float)segments * Mathf.Tau;
            var p0 = new Vector3(Mathf.Cos(a0) * radius, centerY + Mathf.Sin(a0) * radius, 0f);
            var p1 = new Vector3(Mathf.Cos(a1) * radius, centerY + Mathf.Sin(a1) * radius, 0f);
            Strut(i % 7 == 0 ? White : _red, p0, p1, 0.9f);
        }
        Box(White, new Vector3(0f, 1.5f, 0f), new Vector3(0.8f, 3f, 0.8f));
        EndGroup();
        Box(White, at + new Vector3(0f, 0.15f, 0f), new Vector3(4f, 0.3f, 4f));
        Transform3D rest = ring.Transform;
        AddMover(t => ring.Transform = new Transform3D(Yaw(t * 6f), rest.Origin));
    }

    /// <summary>A tunnel of portal frames along +X, every fourth one red.</summary>
    private void RibTunnel(Vector3 start, float length)
    {
        int n = 0;
        for (float x = 0f; x <= length; x += 4f, n++)
        {
            Material mat = n % 4 == 0 ? _red : White;
            for (int side = -1; side <= 1; side += 2)
                Box(mat, start + new Vector3(x, 3.5f, side * 4.3f), new Vector3(0.6f, 7f, 0.6f));
            Box(mat, start + new Vector3(x, 7.3f, 0f), new Vector3(0.6f, 0.6f, 9.2f));
        }
        for (int side = -1; side <= 1; side += 2)
            Box(White, start + new Vector3(length * 0.5f, 7.75f, side * 3f), new Vector3(length + 0.6f, 0.3f, 2.6f));
    }

    /// <summary>Square tower with ring floors around an open core and a turning rotor on the roof.</summary>
    private void Atrium(Vector3 center)
    {
        const float half = 12f, core = 6f, storey = 6f;
        const int floors = 5;
        for (int f = 1; f <= floors; f++)
        {
            float y = f * storey;
            Box(White, center + new Vector3(0f, y - 0.3f, -(half + core) * 0.5f), new Vector3(half * 2f, 0.6f, half - core));
            Box(White, center + new Vector3(0f, y - 0.3f, (half + core) * 0.5f), new Vector3(half * 2f, 0.6f, half - core));
            for (int side = -1; side <= 1; side += 2)
                Box(White, center + new Vector3(side * (half + core) * 0.5f, y - 0.3f, 0f), new Vector3(half - core, 0.6f, core * 2f));
            Box(_red, center + new Vector3(0f, y - 0.3f, half + 0.06f), new Vector3(half * 2f, 0.6f, 0.1f), null, false);
            for (float x = -half + 3f; x < half; x += 6f)
            {
                LightStrip(center + new Vector3(x, y - 0.64f, -half + 3f), 2f, true);
                LightStrip(center + new Vector3(x, y - 0.64f, half - 3f), 2f, true);
            }
        }
        for (int i = -1; i <= 1; i++)
        for (int k = -1; k <= 1; k++)
            if (i != 0 || k != 0)
                Box(White, center + new Vector3(i * half, floors * storey * 0.5f, k * half), new Vector3(1.2f, floors * storey, 1.2f));
        // Vertical fins on the north and east faces (gaps to thread through).
        for (float t = -half + 2f; t < half; t += 2f)
        {
            Box(White, center + new Vector3(t, storey * 2.5f + 3f, -half - 0.5f), new Vector3(0.2f, storey * 3f, 0.8f));
            Box(White, center + new Vector3(half + 0.5f, storey * 2.5f + 3f, t), new Vector3(0.8f, storey * 3f, 0.2f));
        }

        float roof = floors * storey;
        Box(White, center + new Vector3(0f, roof + 3f, half - 2f), new Vector3(0.6f, 6f, 0.6f));
        AnimatableBody3D rotor = BeginGroup(new Transform3D(Basis.Identity, center + new Vector3(0f, roof + 6.2f, half - 2f)), "Rotor");
        for (int b = 0; b < 3; b++)
            Box(b == 0 ? _red : White, Yaw(b * 120f) * new Vector3(4f, 0f, 0f), new Vector3(8f, 0.15f, 0.9f), Yaw(b * 120f));
        EndGroup();
        Transform3D rest = rotor.Transform;
        AddMover(t => rotor.Transform = new Transform3D(Yaw(t * 25f), rest.Origin));
    }

    /// <summary>Two massive inclined beams on piers, like a ramp from the sky (fly under and along).</summary>
    private void InclinedBeams(Vector3 high, Vector3 low)
    {
        for (int side = 0; side < 2; side++)
        {
            Vector3 offset = new Vector3(side * 18f, 0f, 0f);
            Vector3 top = high + offset + Vector3.Up * 26f, bottom = low + offset + Vector3.Up * 0.8f;
            Beam(White, top, bottom, 4.5f, 1.6f);
            Beam(_red, top + Vector3.Up * 0.85f, bottom + Vector3.Up * 0.85f, 4.52f, 0.12f);
            for (float t = 0.2f; t < 0.9f; t += 0.3f)
            {
                Vector3 p = top.Lerp(bottom, t);
                Box(White, new Vector3(p.X, (p.Y - 0.8f) * 0.5f, p.Z), new Vector3(2f, p.Y - 0.8f, 2f));
            }
        }
    }

    /// <summary>Reflecting pool with a slalom of pillars at different heights.</summary>
    private void Pool(Vector3 center, Vector2 size)
    {
        Box(Water, center + new Vector3(0f, 0.01f, 0f), new Vector3(size.X, 0.02f, size.Y));
        for (int side = -1; side <= 1; side += 2)
        {
            Box(White, center + new Vector3(0f, 0.2f, side * (size.Y * 0.5f + 0.5f)), new Vector3(size.X + 2f, 0.4f, 1f));
            Box(White, center + new Vector3(side * (size.X * 0.5f + 0.5f), 0.2f, 0f), new Vector3(1f, 0.4f, size.Y));
        }
        for (int n = 0; n < 12; n++)
        {
            var p = center + new Vector3(Rng.RandfRange(-size.X, size.X) * 0.4f, 0f, Rng.RandfRange(-size.Y, size.Y) * 0.4f);
            float h = Rng.RandfRange(3f, 14f), w = Rng.RandfRange(1.2f, 2.5f);
            Box(White, p + Vector3.Up * h * 0.5f, new Vector3(w, h, w));
            Box(_red, p + Vector3.Up * (h + 0.3f), new Vector3(w, 0.6f, w));
        }
    }

    /// <summary>Low slatted roof on a grid of slender posts.</summary>
    private void Pergola(Vector3 center, int nx, int nz)
    {
        const float spacing = 5f, height = 5f;
        Vector3 origin = center - new Vector3(nx * spacing, 0f, nz * spacing) * 0.5f;
        for (int i = 0; i <= nx; i++)
        for (int k = 0; k <= nz; k++)
            Box(White, origin + new Vector3(i * spacing, height * 0.5f, k * spacing), new Vector3(0.35f, height, 0.35f));
        for (int k = 0; k <= nz; k++)
            Box(White, origin + new Vector3(nx * spacing * 0.5f, height + 0.25f, k * spacing), new Vector3(nx * spacing + 0.4f, 0.5f, 0.3f));
        for (float x = 0.5f; x < nx * spacing; x += 1f)
            Box(x % 5f < 1f ? _red : White, origin + new Vector3(x, height + 0.65f, nz * spacing * 0.5f), new Vector3(0.12f, 0.3f, nz * spacing + 0.4f));
    }

    private void Canopy(Vector3 center)
    {
        Box(White, center + new Vector3(0f, 7.25f, 0f), new Vector3(36f, 0.5f, 18f));
        Box(_red, center + new Vector3(0f, 7.25f, -9.05f), new Vector3(36f, 0.5f, 0.1f), null, false);
        for (int i = -1; i <= 1; i += 2)
        for (int k = -1; k <= 1; k += 2)
            Box(White, center + new Vector3(i * 10f, 3.5f, k * 4f), new Vector3(0.8f, 7f, 0.8f));
        for (float x = -15f; x <= 15f; x += 5f)
            LightStrip(center + new Vector3(x, 6.97f, 0f), 3f, true);
        // Amphitheatre steps under the canopy.
        for (int s = 0; s < 5; s++)
            Box(White, center + new Vector3(0f, 0.25f + s * 0.5f, 3f + s * 1.2f), new Vector3(24f, 0.5f + s * 1f, 1.2f));
    }

    private void Flags()
    {
        for (int n = 0; n < 4; n++)
        {
            var pole = new Vector3(-14f + n * 4f, 0f, -6f);
            Box(White, pole + Vector3.Up * 4.5f, new Vector3(0.15f, 9f, 0.15f));
            AnimatableBody3D flag = BeginGroup(new Transform3D(Basis.Identity, pole + Vector3.Up * 7.6f), "Flag");
            Box(n % 2 == 0 ? _red : White, new Vector3(1.25f, 0f, 0f), new Vector3(2.4f, 1.4f, 0.04f), null, false);
            EndGroup();
            Transform3D rest = flag.Transform;
            float phase = n * 1.3f;
            AddMover(t => flag.Transform = new Transform3D(Yaw(-20f + 14f * Mathf.Sin(t * 1.4f + phase) + 5f * Mathf.Sin(t * 3.7f + phase)), rest.Origin));
        }
    }

    /// <summary>Minimal white wind turbine with three slim blades (red tips) turning slowly.</summary>
    private void Windmill(Vector3 at, float height, float yawDeg)
    {
        Cylinder(White, at + Vector3.Up * height * 0.5f, 1.1f, height, Vector3.Zero);
        Box(White, at + Vector3.Up * (height + 1f), new Vector3(2.2f, 2.2f, 6f), Yaw(yawDeg));
        var hubPosition = at + Vector3.Up * (height + 1f) + Yaw(yawDeg) * new Vector3(0f, 0f, -3.4f);
        AnimatableBody3D rotor = BeginGroup(new Transform3D(Yaw(yawDeg), hubPosition), "Windmill");
        Box(White, Vector3.Zero, new Vector3(1.6f, 1.6f, 1.6f));
        float blade = height * 0.4f;
        for (int b = 0; b < 3; b++)
        {
            var spin = new Basis(Vector3.Back, b * Mathf.Tau / 3f);
            Box(White, spin * new Vector3(0f, blade * 0.45f, 0f), new Vector3(1.1f, blade * 0.9f, 0.25f), spin);
            Box(_red, spin * new Vector3(0f, blade * 0.95f, 0f), new Vector3(0.9f, blade * 0.1f, 0.25f), spin);
        }
        EndGroup();
        Transform3D rest = rotor.Transform;
        float phase = Rng.Randf() * Mathf.Tau, speed = Rng.RandfRange(0.7f, 1f);
        AddMover(t => rotor.Transform = new Transform3D(rest.Basis * new Basis(Vector3.Back, t * speed + phase), rest.Origin));
    }

    // ---------------------------------------------------------------- course

    /// <summary>Race gates along the route, each turned to face the next one.</summary>
    private void Course()
    {
        var route = new List<(Vector3 Pos, float Size)>
        {
            (new Vector3(0f, 0f, -24f), 1.5f), (new Vector3(0f, 0f, -55f), 1.5f), (new Vector3(-2f, 0f, -85f), 1.5f),
            (new Vector3(0f, 4f, -108f), 2.5f), (new Vector3(30f, 0f, -138f), 1.5f), (new Vector3(66f, 0f, -138f), 1.5f),
            (new Vector3(104f, 6f, -138f), 2.5f), (new Vector3(108f, 2f, -80f), 3f), (new Vector3(84f, 0f, -62f), 1.5f),
            (new Vector3(60f, 0f, -45f), 1.5f), (new Vector3(56f, 0f, 10f), 1.5f), (new Vector3(54f, 0f, 30f), 1.5f),
            (new Vector3(20f, 0f, 44f), 1.5f), (new Vector3(-8f, 3f, 40f), 2.5f), (new Vector3(-6f, 0f, 14f), 1.5f),
        };
        for (int i = 0; i < route.Count; i++)
        {
            Vector3 next = route[(i + 1) % route.Count].Pos, prev = route[(i + route.Count - 1) % route.Count].Pos;
            Vector3 dir = (next - prev) with { Y = 0f };
            Gate(route[i].Pos, Mathf.RadToDeg(Mathf.Atan2(-dir.X, -dir.Z)), route[i].Size, i % 2 == 0 ? _red : Black);
        }
    }

    /// <summary>Square race gate; <paramref name="size"/> is the opening, its bottom at pos.Y + 0.5 m.</summary>
    private void Gate(Vector3 pos, float yawDeg, float size, Material accent)
    {
        Basis rot = Yaw(yawDeg);
        float bottom = pos.Y + 0.5f, top = bottom + size, half = size * 0.5f + 0.1f;
        for (int side = -1; side <= 1; side += 2)
            Box(White, new Vector3(pos.X, 0f, pos.Z) + rot * new Vector3(side * half, (top + 0.05f) * 0.5f, 0f), new Vector3(0.12f, top + 0.05f, 0.12f), rot);
        Box(accent, new Vector3(pos.X, top, pos.Z), new Vector3(size + 0.32f, 0.12f, 0.12f), rot);
        Box(accent, new Vector3(pos.X, bottom, pos.Z), new Vector3(size + 0.32f, 0.12f, 0.12f), rot);
    }

    // ---------------------------------------------------------------- surroundings

    private void Planting()
    {
        for (float z = -24f; z > -116f; z -= 11f)
        for (int side = -1; side <= 1; side += 2)
        {
            var p = new Vector3(side * 13f, 0f, z + Rng.RandfRange(-2f, 2f));
            Box(_lawn, p + Vector3.Up * 0.05f, new Vector3(5f, 0.1f, 5f));
            Tree(p + Vector3.Up * 0.1f, 0.6f, 0.9f);
            Decor(Pick(Bushes), p + new Vector3(1.5f, 0.1f, 1f), 1f, 0f, false, true);
        }
        for (int n = 0; n < 14; n++)
        {
            float a = n / 14f * Mathf.Tau;
            var p = new Vector3(70f + Mathf.Cos(a) * 27f, 0f, -55f + Mathf.Sin(a) * 23f);
            Tree(p, 0.6f, 0.95f);
        }
        Box(_lawn, new Vector3(-40f, 0.05f, -60f), new Vector3(40f, 0.1f, 60f));
        for (int n = 0; n < 18; n++)
            Tree(new Vector3(Rng.RandfRange(-58f, -22f), 0.1f, Rng.RandfRange(-88f, -32f)), 0.6f, 1f);
        for (int n = 0; n < 10; n++)
            Decor(Pick(Rocks), new Vector3(Rng.RandfRange(-58f, -22f), 0.1f, Rng.RandfRange(-88f, -32f)), Rng.RandfRange(0.2f, 0.4f), 0.35f);
    }

    /// <summary>Distant white blocks that fade into the haze.</summary>
    private void Skyline()
    {
        for (int n = 0; n < 70; n++)
        {
            float angle = n / 70f * Mathf.Tau + Rng.RandfRange(-0.04f, 0.04f);
            float radius = Rng.RandfRange(320f, 620f);
            var size = new Vector3(Rng.RandfRange(25f, 60f), Rng.RandfRange(20f, 110f), Rng.RandfRange(25f, 60f));
            var p = new Vector3(Mathf.Cos(angle) * radius, size.Y * 0.5f, Mathf.Sin(angle) * radius - 50f);
            Box(n % 9 == 0 ? _red : White, p, size, Yaw(-Mathf.RadToDeg(angle)));
        }
    }
}
