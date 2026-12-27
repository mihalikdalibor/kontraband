namespace Kontraband.Physics;

internal struct TyreState
{
    public double DeflectionX, DeflectionY;
}

internal readonly record struct TyreForce(double Fx, double Fy, double Saturation);

internal static class TyreModel
{
    // Hranica, od ktorej sa kefa nasýti (násobok šmykovej medze mF).
    private const double SaturationLimit = 3;

    public static TyreForce Step(ref TyreState s, VehicleConfig c, double fz, double vx, double vy, double wheelSurfaceSpeed, double frictionScale, double dt)
    {
        // !(fz > 1) chytí aj NaN
        if (!(fz > 1))
        {
            s = default;
            return new TyreForce(0, 0, 0);
        }

        double sx = wheelSurfaceSpeed - vx;
        double sy = -vy;
        double vs = Math.Sqrt(sx * sx + sy * sy);
        double vr = Math.Max(Math.Abs(vx), Math.Abs(wheelSurfaceSpeed));

        double loadRatio = fz / c.TyreReferenceLoad;
        double load = c.TyreReferenceLoad * Math.Pow(loadRatio, c.TyreStiffnessLoadExponent);
        double cx = c.TyreLongitudinalStiffness * load;
        double cy = c.TyreCorneringStiffness * load;
        double mF = fz * c.TyreFriction * frictionScale
            * Math.Max(0.5, 1 - c.TyreFrictionLoadSensitivity * (loadRatio - 1))
            * (c.TyreSlideRatio + (1 - c.TyreSlideRatio) * Math.Exp(-vs / c.TyreSlideSpeed));

        if (!(mF > 0))
        {
            s = default;
            return new TyreForce(0, 0, 0);
        }

        double relaxX = c.TyreRelaxationLongitudinal;
        double relaxY = c.TyreRelaxationLateral;
        double u = (s.DeflectionX + sx * dt) / (1 + vr * dt / relaxX);
        double v = (s.DeflectionY + sy * dt) / (1 + vr * dt / relaxY);

        double ax = cx * (u / relaxX) / mF;
        double ay = cy * (v / relaxY) / mF;
        double m = Math.Sqrt(ax * ax + ay * ay);
        double saturation = m / SaturationLimit;

        if (m > SaturationLimit)
        {
            // Pri veľkom sklze sila smeruje proti rýchlosti sklzu, nie podľa tuhostí.
            double cxs = cx * sx;
            double cys = cy * sy;
            double ss = Math.Sqrt(cxs * cxs + cys * cys) / Math.Max(vr, 0.1) / mF;
            double w = Math.Clamp((ss - SaturationLimit) / SaturationLimit, 0, 1);
            double vsSafe = Math.Max(vs, 1e-9);
            double dx = (1 - w) * ax / m + w * sx / vsSafe;
            double dy = (1 - w) * ay / m + w * sy / vsSafe;
            double len = Math.Sqrt(dx * dx + dy * dy);
            if (len < 1e-9)
            {
                dx = ax / m;
                dy = ay / m;
            }
            else
            {
                dx /= len;
                dy /= len;
            }

            ax = SaturationLimit * dx;
            ay = SaturationLimit * dy;
            u = ax * mF * relaxX / cx;
            v = ay * mF * relaxY / cy;
        }

        s.DeflectionX = u;
        s.DeflectionY = v;

        // Útlm pri nízkej rýchlosti drží auto v kľude, nad lowSpeedLimit je vypnutý.
        double fade = Math.Max(0, 1 - vr / c.TyreLowSpeedLimit) * c.TyreLowSpeedDamping;
        ax += cx * fade * sx / mF;
        ay += cy * fade * sy / mF;

        m = Math.Sqrt(ax * ax + ay * ay);
        if (!(m >= 1e-12))
        {
            return new TyreForce(0, 0, saturation);
        }

        double q = Math.Min(m, SaturationLimit);
        double force = mF * (q - q * q / 3 + q * q * q / 27);
        return new TyreForce(force * ax / m, force * ay / m, saturation);
    }
}
