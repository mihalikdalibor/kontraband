namespace Kontraband.Physics;

public readonly record struct GroundSample(double Height, Vec3 Normal, double FrictionScale);

public interface IGround
{
    GroundSample Sample(double x, double z);
}

public sealed class PlaneGround : IGround
{
    private readonly double _slope;
    private readonly double _frictionScale;
    private readonly Vec3 _normal;

    public PlaneGround(double slope = 0, double frictionScale = 1)
    {
        _slope = slope;
        _frictionScale = frictionScale;
        _normal = new Vec3(0, 1, slope).Normalized();
    }

    // Výška klesá s rastúcim Z, takže -Z ide do kopca.
    public GroundSample Sample(double x, double z) => new(-_slope * z, _normal, _frictionScale);
}
