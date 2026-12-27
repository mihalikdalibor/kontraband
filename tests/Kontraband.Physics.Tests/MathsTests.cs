namespace Kontraband.Physics.Tests;

public sealed class MathsTests
{
    [Fact]
    public void Rotate_ForwardAboutY90_PointsLeft()
    {
        // Pravotočivá rotácia okolo +Y o 90°: −Z sa otočí na −X.
        var r = Quat.FromAxisAngle(new Vec3(0, 1, 0), Math.PI / 2).Rotate(new Vec3(0, 0, -1));
        AssertNear(new Vec3(-1, 0, 0), r, 1e-12);
    }

    [Fact]
    public void Cross_XY_IsZ()
    {
        var c = new Vec3(1, 0, 0).Cross(new Vec3(0, 1, 0));
        Assert.Equal(new Vec3(0, 0, 1), c);
    }

    [Fact]
    public void QuaternionProduct_AppliesRightFirst()
    {
        var a = Quat.FromAxisAngle(new Vec3(0, 1, 0), 0.7);
        var b = Quat.FromAxisAngle(new Vec3(1, 0, 0), 0.4);
        var v = new Vec3(0.3, -1.2, 2.0);

        var product = (a * b).Rotate(v);
        var nested = a.Rotate(b.Rotate(v));
        AssertNear(nested, product, 1e-12);

        // Vektory musia rozlíšiť poradie, inak test nič nedokazuje.
        var reversed = b.Rotate(a.Rotate(v));
        Assert.True((reversed - nested).Length > 1e-3, "zvolené rotácie komutujú");
    }

    [Fact]
    public void Length_ThreeFourZero_IsFive()
    {
        Assert.InRange(new Vec3(3, 4, 0).Length, 5 - 1e-12, 5 + 1e-12);
    }

    [Fact]
    public void Quat_Conjugate_UndoesRotation()
    {
        var q = Quat.FromAxisAngle(new Vec3(0.2, 1, -0.5).Normalized(), 1.3);
        var v = new Vec3(0.3, -1.2, 2.0);
        AssertNear(v, q.Conjugate().Rotate(q.Rotate(v)), 1e-12);
    }

    private static void AssertNear(Vec3 expected, Vec3 actual, double tol)
    {
        Assert.InRange(actual.X, expected.X - tol, expected.X + tol);
        Assert.InRange(actual.Y, expected.Y - tol, expected.Y + tol);
        Assert.InRange(actual.Z, expected.Z - tol, expected.Z + tol);
    }
}
