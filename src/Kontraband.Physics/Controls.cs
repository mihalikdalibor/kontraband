namespace Kontraband.Physics;

// Surový povel zo zariadenia: plyn, brzda a ručná 0 až 1, volant −1 až 1 (kladný doprava).
public struct DriverCommands
{
    public double Throttle, Brake, Steer, Handbrake;
    public bool ShiftUp, ShiftDown, Starter;
}

public sealed class ControlConfig
{
    public double ThrottleRise { get; }
    public double ThrottleFall { get; }
    public double BrakeRise { get; }
    public double BrakeFall { get; }
    public double HandbrakeRise { get; }
    public double HandbrakeFall { get; }
    public double SteerRate { get; }
    public double SteerReturnRate { get; }
    public double SteerLimit { get; }
    public double SteerLateralAccel { get; }
    public double SteerSlipAllowance { get; }

    private ControlConfig(ParamSet p)
    {
        ThrottleRise = p["keyboard.throttleRise"];
        ThrottleFall = p["keyboard.throttleFall"];
        BrakeRise = p["keyboard.brakeRise"];
        BrakeFall = p["keyboard.brakeFall"];
        HandbrakeRise = p["keyboard.handbrakeRise"];
        HandbrakeFall = p["keyboard.handbrakeFall"];
        SteerRate = p["keyboard.steerRate"];
        SteerReturnRate = p["keyboard.steerReturnRate"];
        SteerLimit = p["keyboard.steerLimit"];
        SteerLateralAccel = p["keyboard.steerLateralAccel"];
        SteerSlipAllowance = p["keyboard.steerSlipAllowance"];
    }

    public static ControlConfig From(ParamSet p)
    {
        ArgumentNullException.ThrowIfNull(p);
        var config = new ControlConfig(p);
        config.Validate();
        return config;
    }

    private void Validate()
    {
        Positive(ThrottleRise, "keyboard.throttleRise");
        Positive(ThrottleFall, "keyboard.throttleFall");
        Positive(BrakeRise, "keyboard.brakeRise");
        Positive(BrakeFall, "keyboard.brakeFall");
        Positive(HandbrakeRise, "keyboard.handbrakeRise");
        Positive(HandbrakeFall, "keyboard.handbrakeFall");
        Positive(SteerRate, "keyboard.steerRate");
        Positive(SteerReturnRate, "keyboard.steerReturnRate");
        NotNegative(SteerLimit, "keyboard.steerLimit");
        Positive(SteerLateralAccel, "keyboard.steerLateralAccel");
        Positive(SteerSlipAllowance, "keyboard.steerSlipAllowance");
    }

    private static void Positive(double value, string key)
    {
        // !(value > 0) chytí aj NaN
        if (!(value > 0))
        {
            throw Invalid(key, "musí byť väčšie ako 0");
        }
    }

    private static void NotNegative(double value, string key)
    {
        if (!(value >= 0))
        {
            throw Invalid(key, "nesmie byť záporné");
        }
    }

    private static ArgumentException Invalid(string key, string reason) =>
        new($"Neplatná hodnota \"{key}\": {reason}.");
}

// Tvarovanie surových povelov: plyn, brzda a ručná sa menia konečnou rýchlosťou, volant sa obmedzuje podľa rýchlosti.
public sealed class ControlShaper
{
    private const int MinGear = -1;
    private const int MaxGear = 5;
    // Volant sa pri veľkom obmedzení nepohybuje pomalšie než touto časťou steerRate.
    private const double MinSteerScale = 0.35;
    // Pod touto rýchlosťou (m/s) sa volant neobmedzuje.
    private const double SteerLimitMinSpeed = 1;
    private const double SteerLimitThreshold = 0.5;

    private ControlConfig _config;
    private double _throttle;
    private double _brake;
    private double _handbrake;
    private double _steer;
    // Pamäť hrán radenia: držaný kláves nepreraďuje opakovane.
    private bool _shiftUpHeld;
    private bool _shiftDownHeld;

    public ControlShaper(ControlConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        _config = config;
    }

    public void Configure(ControlConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        _config = config;
    }

    // Pamäť hrán ostáva: držaný kláves po prenesení nepreradí.
    public void Reset()
    {
        _throttle = 0;
        _brake = 0;
        _handbrake = 0;
        _steer = 0;
    }

    public void Step(in DriverCommands raw, double forwardSpeed, double wheelbase, double maxSteerAngle, double dt, VehicleInputs output)
    {
        ArgumentNullException.ThrowIfNull(output);
        if (!(dt > 0 && double.IsFinite(dt)))
        {
            throw new ArgumentOutOfRangeException(nameof(dt), dt, "dt musí byť konečné číslo väčšie ako 0.");
        }

        if (!(maxSteerAngle > 0 && double.IsFinite(maxSteerAngle)))
        {
            throw new ArgumentOutOfRangeException(nameof(maxSteerAngle), maxSteerAngle, "Maximálny uhol volantu musí byť konečné číslo väčšie ako 0.");
        }

        var c = _config;
        _throttle = MoveToward(_throttle, Clamp(raw.Throttle, 0, 1), c.ThrottleRise * dt, c.ThrottleFall * dt);
        _brake = MoveToward(_brake, Clamp(raw.Brake, 0, 1), c.BrakeRise * dt, c.BrakeFall * dt);
        _handbrake = MoveToward(_handbrake, Clamp(raw.Handbrake, 0, 1), c.HandbrakeRise * dt, c.HandbrakeFall * dt);
        output.Throttle = _throttle;
        output.Brake = _brake;
        output.Handbrake = _handbrake;

        _steer = StepSteer(c, Clamp(raw.Steer, -1, 1), forwardSpeed, wheelbase, maxSteerAngle, dt);
        output.Steer = _steer;

        if (raw.ShiftUp && !_shiftUpHeld)
        {
            output.TargetGear = Math.Clamp(output.TargetGear + 1, MinGear, MaxGear);
        }

        _shiftUpHeld = raw.ShiftUp;
        if (raw.ShiftDown && !_shiftDownHeld)
        {
            output.TargetGear = Math.Clamp(output.TargetGear - 1, MinGear, MaxGear);
        }

        _shiftDownHeld = raw.ShiftDown;
        output.Starter = raw.Starter;
    }

    private double StepSteer(ControlConfig c, double command, double forwardSpeed, double wheelbase, double maxSteerAngle, double dt)
    {
        double limit = SteerLimitFraction(c, forwardSpeed, wheelbase, maxSteerAngle);
        double goal = command * limit;
        // Volant sa vracia k nule alebo mení stranu: použije sa rýchlosť vrátenia.
        bool returning = Math.Abs(goal) < Math.Abs(_steer) || _steer * goal < 0;
        double rate = (returning ? c.SteerReturnRate : c.SteerRate) * Math.Max(limit, MinSteerScale);
        double next = _steer + Math.Clamp(goal - _steer, -rate * dt, rate * dt);

        // Pri prechode cez nulu sa v jednom kroku nepreskočí na opačnú stranu.
        if (_steer * next < 0)
        {
            return 0;
        }

        return next;
    }

    // Najväčší povolený zlomok plného natočenia pri danej rýchlosti (bicyklový model s rezervou na šmyk).
    private static double SteerLimitFraction(ControlConfig c, double forwardSpeed, double wheelbase, double maxSteerAngle)
    {
        double speed = Math.Abs(forwardSpeed);
        // !(speed >= …) chytí aj NaN
        if (c.SteerLimit < SteerLimitThreshold || !(speed >= SteerLimitMinSpeed))
        {
            return 1;
        }

        double angle = Math.Atan(wheelbase * c.SteerLateralAccel / (speed * speed)) + c.SteerSlipAllowance;
        return Math.Min(1, angle / maxSteerAngle);
    }

    private static double MoveToward(double current, double target, double up, double down)
    {
        if (target > current)
        {
            return Math.Min(target, current + up);
        }

        return Math.Max(target, current - down);
    }

    private static double Clamp(double value, double min, double max) =>
        double.IsNaN(value) ? 0 : Math.Clamp(value, min, max);
}
