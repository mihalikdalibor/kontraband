namespace Kontraband.Physics;

internal sealed class Engine
{
    // Obmedzovač zapne zásah nad limiterRpm a pustí ho o toľko ot./min nižšie.
    private const double LimiterHysteresis = 100;
    private const double MaxIdleThrottle = 0.25;
    private const double IdleGain = 0.01;
    private const double RpmToRad = Math.PI / 30;

    public bool Running;

    private VehicleConfig _config;
    private bool _limiterCut;

    public Engine(VehicleConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        _config = config;
    }

    // Stav (beh, obmedzovač) ostáva.
    public void SetConfig(VehicleConfig c)
    {
        ArgumentNullException.ThrowIfNull(c);
        _config = c;
    }

    public double FullTorque(double rpm)
    {
        var table = _config.EngineTorque;
        var first = table[0];
        if (rpm <= first.X)
        {
            return first.X > 0 ? first.Y * Math.Max(rpm, 0) / first.X : 0;
        }

        for (int i = 1; i < table.Count; i++)
        {
            var low = table[i - 1];
            var high = table[i];
            if (rpm <= high.X)
            {
                return low.Y + (high.Y - low.Y) * (rpm - low.X) / (high.X - low.X);
            }
        }

        return 0;
    }

    public double Friction(double rpm) =>
        _config.EngineFrictionBase + _config.EngineFrictionPerKrpm * Math.Max(rpm, 0) / 1000;

    // Trenie motora sa tu neodčítava, rieši ho DriveSolver ako medzu.
    public double CombustionTorque(double rpm, double throttle, bool starter)
    {
        var c = _config;
        if (Running && rpm < c.EngineStallRpm)
        {
            Running = false;
        }

        if (!Running)
        {
            if (!starter)
            {
                return 0;
            }

            if (rpm >= c.EngineIdleRpm)
            {
                Running = true;
            }

            return c.EngineStarterTorque;
        }

        _limiterCut = rpm > c.EngineLimiterRpm || (_limiterCut && rpm > c.EngineLimiterRpm - LimiterHysteresis);
        if (_limiterCut)
        {
            return 0;
        }

        double full = FullTorque(rpm);
        double friction = Friction(rpm);
        double total = full + friction;
        if (total <= 0)
        {
            return 0;
        }

        double idleSpeed = c.EngineIdleRpm * RpmToRad;
        double idle = Math.Clamp(friction / total + IdleGain * (idleSpeed - rpm * RpmToRad), 0, MaxIdleThrottle);
        return Math.Max(throttle, idle) * total;
    }
}
