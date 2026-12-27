namespace Kontraband.Physics.Tests;

// Pomocník pre auto na mäkkej zemi (iterácia 2: Vehicle.DeformGround, TyrePressure).
internal static class TestSoilDrive
{
    // Auto z sedan14.json v (0, 0), smer −Z; pred meraním settleSeconds sekúnd ustálenia.
    public static Vehicle Make(IGround ground, double pressure = 2.2, bool handbrake = false, double settleSeconds = 1.0)
    {
        var v = new Vehicle(TestCar.Load(), ground);
        v.PlaceOnGround(0, 0, 0);
        v.TyrePressure = pressure;
        v.Inputs.Handbrake = handbrake ? 1 : 0;
        Run(v, settleSeconds);
        return v;
    }

    // Kroky sveta po 10 ms: 10 × Step(0.001), potom DeformGround(0.01); before beží pred každým krokom sveta.
    public static void Run(Vehicle v, double seconds, Action<Vehicle, double>? before = null)
    {
        int worlds = (int)Math.Round(seconds / 0.01);
        for (int i = 0; i < worlds; i++)
        {
            before?.Invoke(v, i * 0.01);
            for (int k = 0; k < 10; k++)
                v.Step(TestCar.Dt);
            v.DeformGround(0.01);
        }
    }

    // Držanie rýchlosti ako v prototype (.claude/harness/soil/run/Program.cs): plyn podľa chyby rýchlosti.
    public static void Hold(Vehicle v, double target, ref double throttle, int gear = 1)
    {
        v.Inputs.TargetGear = gear;
        double e = target - v.ForwardSpeed;
        throttle = Math.Clamp(throttle + e * 0.01, 0, 1);
        v.Inputs.Throttle = Math.Clamp(throttle + 0.4 * e, 0, 1);
    }

    public static void Gas(Vehicle v, double throttle)
    {
        v.Inputs.TargetGear = 1;
        v.Inputs.Throttle = throttle;
    }

    public static void Neutral(Vehicle v)
    {
        v.Inputs.TargetGear = 0;
        v.Inputs.Throttle = 0;
    }

    // Všetky čísla polohy, orientácie, rýchlosti a telemetrie kolies sú konečné.
    public static bool Finite(Vehicle v)
    {
        if (!Finite(v.Position) || !Finite(v.LinearVelocity) || !Finite(v.AngularVelocity))
            return false;
        var o = v.Orientation;
        if (!(double.IsFinite(o.W) && double.IsFinite(o.X) && double.IsFinite(o.Y) && double.IsFinite(o.Z)))
            return false;
        for (int i = 0; i < 4; i++)
        {
            var w = v.GetWheel(i);
            if (!(double.IsFinite(w.NormalForce) && double.IsFinite(w.LongitudinalForce) && double.IsFinite(w.LateralForce)
                && double.IsFinite(w.SlipRatio) && double.IsFinite(w.Sinkage) && double.IsFinite(w.GroundPressure)
                && double.IsFinite(w.SoilResistance) && double.IsFinite(w.SoilSlipSpeed)))
                return false;
        }

        return true;
    }

    private static bool Finite(Vec3 a) => double.IsFinite(a.X) && double.IsFinite(a.Y) && double.IsFinite(a.Z);
}
