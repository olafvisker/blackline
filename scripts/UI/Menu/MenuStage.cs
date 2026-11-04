using Blackline.Level;
using Godot;

namespace Blackline.UI.Menu;

/// <summary>
/// Small set built for the main menu shot: glossy floor, a giant inclined beam with a red face
/// rising behind the drone, a gate frame and soft shapes fading into the haze.
/// </summary>
[GlobalClass]
public partial class MenuStage : LevelBuilder
{
    protected override void Build()
    {
        Material floor = Mat("polished_concrete"), red = Mat("paint_red");
        Box(floor, new Vector3(0f, -0.5f, 0f), new Vector3(1200f, 1f, 1200f));

        // Giant inclined ramp rising behind the drone with a red band on both faces.
        Vector3 low = new(3f, 0.6f, -18f), high = new(24f, 30f, -44f);
        Beam(White, low, high, 6.5f, 1.6f);
        Vector3 along = (high - low).Normalized();
        Vector3 side = along.Cross(Vector3.Up).Normalized();
        Vector3 down = -side.Cross(along);
        Beam(red, low + down * 0.82f - side * 0.9f, high + down * 0.82f - side * 0.9f, 4.2f, 0.05f);
        Beam(red, low - down * 0.82f - side * 0.9f, high - down * 0.82f - side * 0.9f, 4.2f, 0.05f);
        for (float t = 0.3f; t < 0.95f; t += 0.3f)
        {
            Vector3 p = low.Lerp(high, t);
            Box(White, new Vector3(p.X + 3f, (p.Y - 1.5f) * 0.5f, p.Z - 2f), new Vector3(2.2f, p.Y - 1.5f, 2.2f));
        }

        // Gate frame on the left, a sloped block and distant shapes.
        Vector3 gate = new(-7f, 0f, -27f);
        for (int s = -1; s <= 1; s += 2)
            Box(White, gate + new Vector3(s * 4f, 2.8f, 0f), new Vector3(0.9f, 5.6f, 0.9f));
        Box(White, gate + new Vector3(0f, 5.9f, 0f), new Vector3(9f, 0.7f, 0.9f));
        Box(red, gate + new Vector3(-4f, 4.2f, -0.47f), new Vector3(0.92f, 2.8f, 0.05f), null, false);
        Box(red, gate + new Vector3(4f, 4.2f, -0.47f), new Vector3(0.92f, 2.8f, 0.05f), null, false);
        Box(White, new Vector3(-14f, 1.5f, -34f), new Vector3(5f, 3f, 3f), new Basis(Vector3.Back, 0.5f));
        for (int n = 0; n < 14; n++)
        {
            var size = new Vector3(Rng.RandfRange(3f, 10f), Rng.RandfRange(4f, 24f), Rng.RandfRange(3f, 10f));
            var p = new Vector3(Rng.RandfRange(-60f, 60f), size.Y * 0.5f, Rng.RandfRange(-140f, -50f));
            Box(n % 5 == 0 ? red : White, p, size);
        }
    }
}
