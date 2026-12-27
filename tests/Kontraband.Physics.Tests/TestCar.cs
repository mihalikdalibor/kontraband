namespace Kontraband.Physics.Tests;

internal static class TestCar
{
    public const double Dt = 0.001;

    public static string SedanJson() =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "data", "vehicles", "sedan14.json"));

    public static VehicleConfig Load(params (string Key, double Value)[] overrides)
    {
        var p = ParamSet.Parse(SedanJson());
        foreach (var (key, value) in overrides)
            p[key] = value;
        return VehicleConfig.From(p);
    }

    public static Vehicle Create(IGround? ground = null, double heading = 0, params (string Key, double Value)[] overrides)
    {
        var v = new Vehicle(Load(overrides), ground ?? new PlaneGround());
        v.PlaceOnGround(0, 0, heading);
        Run(v, 1.0);
        return v;
    }

    // Vracia uplynutý čas; before vracia true, keď má beh skončiť.
    public static double Run(Vehicle v, double seconds, Func<Vehicle, double, bool>? before = null)
    {
        int steps = (int)Math.Round(seconds / Dt);
        for (int i = 0; i < steps; i++)
        {
            double t = i * Dt;
            if (before != null && before(v, t))
                return t;
            v.Step(Dt);
        }
        return steps * Dt;
    }
}

internal sealed class ModulatedBrake
{
    private double _pedal;

    public void Apply(Vehicle v)
    {
        double worst = double.NegativeInfinity;
        for (int i = 0; i < 4; i++)
            worst = Math.Max(worst, -v.GetWheel(i).SlipRatio);

        _pedal += Math.Clamp(8 * (0.12 - worst) / 0.12, -5, 5) * TestCar.Dt;
        _pedal = Math.Clamp(_pedal, 0, 1);
        v.Inputs.Brake = _pedal;
    }
}
