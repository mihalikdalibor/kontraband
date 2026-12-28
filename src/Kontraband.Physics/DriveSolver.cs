namespace Kontraband.Physics;

internal sealed class DriveSolver
{
    private const int Iterations = 10;

    public double EngineSpeed;
    public readonly double[] WheelSpeed = new double[4];

    // Impulzy sa pamätajú medzi krokmi, aby trenie držalo aj bez opakovaného rozbehu.
    private double _clutchImpulse;
    private double _engineFrictionImpulse;
    private readonly double[] _brakeImpulse = new double[4];
    private double _clutchTorque;

    public double ClutchTorque => _clutchTorque;

    // Podpísaný brzdný impulz posledného kroku v N·m·s (moment × čas); záporný brzdí koleso, ktoré sa točí vpred.
    public double BrakeImpulse(int wheel) => _brakeImpulse[wheel];

    public void Step(double dt, double engineInertia, double wheelInertia, double engineTorque, double engineFriction, double clutchCapacity, ReadOnlySpan<double> gearing, ReadOnlySpan<double> tyreTorque, ReadOnlySpan<double> brakeCapacity)
    {
        double ie = engineInertia;
        double iw = wheelInertia;

        double we = EngineSpeed + dt * engineTorque / ie;
        double gearingSquares = 0;
        for (int i = 0; i < 4; i++)
        {
            WheelSpeed[i] += dt * tyreTorque[i] / iw;
            gearingSquares += gearing[i] * gearing[i];
        }

        double k = 1 / ie + gearingSquares / iw;

        double clutchLimit = clutchCapacity * dt;
        double frictionLimit = engineFriction * dt;
        double clutch = Math.Clamp(_clutchImpulse, -clutchLimit, clutchLimit);
        double friction = Math.Clamp(_engineFrictionImpulse, -frictionLimit, frictionLimit);

        // Uložené impulzy z minulého kroku sa použijú hneď, iterácie ich len upravujú.
        we -= clutch / ie;
        we += friction / ie;
        for (int i = 0; i < 4; i++)
        {
            double limit = brakeCapacity[i] * dt;
            _brakeImpulse[i] = Math.Clamp(_brakeImpulse[i], -limit, limit);
            WheelSpeed[i] += (gearing[i] * clutch + _brakeImpulse[i]) / iw;
        }

        for (int iteration = 0; iteration < Iterations; iteration++)
        {
            double wheelsAtEngine = 0;
            for (int i = 0; i < 4; i++)
            {
                wheelsAtEngine += gearing[i] * WheelSpeed[i];
            }

            double next = Math.Clamp(clutch + (we - wheelsAtEngine) / k, -clutchLimit, clutchLimit);
            double delta = next - clutch;
            clutch = next;
            we -= delta / ie;
            for (int i = 0; i < 4; i++)
            {
                WheelSpeed[i] += gearing[i] * delta / iw;
            }

            next = Math.Clamp(friction - we * ie, -frictionLimit, frictionLimit);
            we += (next - friction) / ie;
            friction = next;

            for (int i = 0; i < 4; i++)
            {
                double limit = brakeCapacity[i] * dt;
                next = Math.Clamp(_brakeImpulse[i] - WheelSpeed[i] * iw, -limit, limit);
                WheelSpeed[i] += (next - _brakeImpulse[i]) / iw;
                _brakeImpulse[i] = next;

                // Coulombovo trenie: ak brzda nie je na medzi, kolo stojí presne.
                if (next > -limit && next < limit)
                {
                    WheelSpeed[i] = 0;
                }
            }
        }

        EngineSpeed = we;
        _clutchImpulse = clutch;
        _engineFrictionImpulse = friction;
        _clutchTorque = clutch / dt;
    }
}
