using Godot;
using Quat = Kontraband.Physics.Quat;
using Vec3 = Kontraband.Physics.Vec3;

namespace Kontraband.Game;

// Jediné miesto, kde sa prevádzajú typy jadra (double) na typy Godotu (float).
public static class GodotConvert
{
    public static Vector3 ToGodot(Vec3 v) => new((float)v.X, (float)v.Y, (float)v.Z);

    // Jadro má poradie (W, X, Y, Z), Godot (X, Y, Z, W); normalizuje sa v double, aby float výsledok bol jednotkový.
    public static Quaternion ToGodot(Quat q)
    {
        var n = q.Normalized();
        return new Quaternion((float)n.X, (float)n.Y, (float)n.Z, (float)n.W);
    }

    public static Vec3 ToCore(Vector3 v) => new(v.X, v.Y, v.Z);

    public static Quat ToCore(Quaternion q) => new(q.W, q.X, q.Y, q.Z);
}
