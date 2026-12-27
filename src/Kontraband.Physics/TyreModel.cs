namespace Kontraband.Physics;

internal struct TyreState
{
    public double DeflectionX, DeflectionY;
}

internal readonly record struct TyreForce(double Fx, double Fy, double Saturation);

// Šmyková medza kolesa na mäkkej zemi: kapacita v oboch smeroch (N), podiel zeme na šmyku a pomer K / dĺžka styku (m).
internal readonly record struct SoftShear(double CapacityX, double CapacityY, double SoilShare, double ShearRatio);

internal static class TyreModel
{
    // Hranica, od ktorej sa kefa nasýti (násobok šmykovej medze mF).
    private const double SaturationLimit = 3;

    // Na mäkkej zemi sa hranica nasýtenia zvyšuje až na toto číslo podľa podielu zeme na šmyku.
    private const double SoilSaturationLimit = 12;

    // Na mäkkej zemi smer sklzu nadobudne plnú váhu, keď m prekročí hranicu o tento podiel hranice.
    private const double SoilSlideBand = 0.25;

    // stiffnessScale násobí pozdĺžnu a bočnú tuhosť gumy (tlak v pneumatike); soft je styk s mäkkou zemou.
    public static TyreForce Step(ref TyreState s, VehicleConfig c, double fz, double vx, double vy, double wheelSurfaceSpeed, double frictionScale, double dt, double stiffnessScale = 1, SoftShear? soft = null)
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
        double cx = c.TyreLongitudinalStiffness * load * stiffnessScale;
        double cy = c.TyreCorneringStiffness * load * stiffnessScale;
        double mF = fz * c.TyreFriction * frictionScale
            * Math.Max(0.5, 1 - c.TyreFrictionLoadSensitivity * (loadRatio - 1))
            * (c.TyreSlideRatio + (1 - c.TyreSlideRatio) * Math.Exp(-vs / c.TyreSlideSpeed));
        double limit = SaturationLimit;
        double yScale = 1;
        double soilShare = 0;
        bool onSoil = false;
        if (soft is { CapacityX: > 0 } shear)
        {
            onSoil = true;
            soilShare = shear.SoilShare;
            double slide = c.TyreSlideRatio + (1 - c.TyreSlideRatio) * Math.Exp(-vs / c.TyreSlideSpeed);
            mF = shear.CapacityX * (soilShare + (1 - soilShare) * slide);
            yScale = shear.CapacityY / shear.CapacityX;
            // Zem a guma sú za sebou, takže sa ich poddajnosti sčítajú.
            double soilStiffness = mF / (2 * shear.ShearRatio);
            cx = cx / (1 + soilShare * cx / soilStiffness);
            cy = cy / (1 + soilShare * cy / soilStiffness);
            limit = SaturationLimit + (SoilSaturationLimit - SaturationLimit) * soilShare;
        }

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
        double ay = cy * (v / relaxY) / (mF * yScale);
        double m = Math.Sqrt(ax * ax + ay * ay);
        double saturation = m / limit;

        if (m > limit)
        {
            // Pri veľkom sklze sila smeruje proti rýchlosti sklzu, nie podľa tuhostí.
            double cxs = cx * sx;
            double cys = cy * sy;
            double ss = Math.Sqrt(cxs * cxs + cys * cys) / Math.Max(vr, 0.1) / mF;
            double w = Math.Clamp((ss - limit) / limit, 0, 1);
            if (onSoil)
            {
                // Hranica nasýtenia sa na mäkkej zemi mení s podielom zeme a m ju môže prekročiť o pár percent,
                // preto smer sklzu preberá plynulo podľa toho, ako ďaleko m hranicu prekročilo.
                w *= Math.Min(1, (m - limit) / (SoilSlideBand * limit));
            }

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

            ax = limit * dx;
            ay = limit * dy;
            u = ax * mF * relaxX / cx;
            v = ay * mF * yScale * relaxY / cy;
        }

        s.DeflectionX = u;
        s.DeflectionY = v;

        // Útlm pri nízkej rýchlosti drží auto v kľude, nad lowSpeedLimit je vypnutý.
        double fade = Math.Max(0, 1 - vr / c.TyreLowSpeedLimit) * c.TyreLowSpeedDamping;
        ax += cx * fade * sx / mF;
        ay += cy * fade * sy / (mF * yScale);

        m = Math.Sqrt(ax * ax + ay * ay);
        if (!(m >= 1e-12))
        {
            return new TyreForce(0, 0, saturation);
        }

        double q = Math.Min(m, SaturationLimit);
        double curve = q - q * q / 3 + q * q * q / 27;
        if (soilShare > 0)
        {
            // Zem sa šmýka podľa Janosi-Hanamota, guma podľa kefy; krivky sa miešajú podľa podielu zeme.
            double jq = 2 * m;
            double janosi = jq < 1e-4 ? jq / 2 : 1 - (1 - Math.Exp(-jq)) / jq;
            curve += (janosi - curve) * soilShare;
        }

        double force = mF * curve;
        return new TyreForce(force * ax / m, force * yScale * ay / m, saturation);
    }
}
