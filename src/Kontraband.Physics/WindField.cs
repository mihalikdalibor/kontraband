namespace Kontraband.Physics;

// Vietor v lese: stredný vietor (vektor, m/s) a poryvy. Poryvy sú škvrny hodnotového šumu, ktoré s vetrom putujú po
// zemi a korunách rovnakým smerom: vzor sa posúva o prejdenú dráhu vzduchu (Travel), takže nie je v pevnom mieste.
// Hodnoty v rohoch buniek sa berú z hash funkcie, ktorá je rovnaká v shaderi (wind.gdshaderinc). Bez Godotu.
public sealed class WindField
{
    // Veľkosť bunky šumu (m), teda približná veľkosť škvrny poryvu.
    public const double CellSize = 18;
    // Perióda vzoru v bunkách; hash berie súradnice modulo 256.
    public const int Cells = 256;
    // Časová konštanta, s ktorou sa vietor a poryvy blížia k cieľu (s).
    public const double TimeConstant = 1.5;

    private const double Period = Cells * CellSize;

    private bool _started;

    // Stredný vietor v metroch za sekundu; 0° fúka k −Z, 90° k +X.
    public double VectorX { get; private set; }

    public double VectorZ { get; private set; }

    // Prejdená dráha vzduchu (m) v rozsahu 0 až Period; vzor sa posúva o ňu.
    public double TravelX { get; private set; }

    public double TravelZ { get; private set; }

    // Sila poryvov, 0 až 1.
    public double Gust { get; private set; }

    // Posunie vietor o dt sekúnd k cieľu: rýchlosť v m/s, smer v stupňoch a poryvy 0 až 1. Prvý krok nastaví cieľ hneď.
    // Neplatné dt (nula, záporné, NaN, nekonečno) alebo neplatný cieľ nič nezmení.
    public void Step(double dt, double targetSpeed, double targetDirectionDegrees, double targetGust)
    {
        if (!(dt > 0) || !double.IsFinite(dt)
            || !double.IsFinite(targetSpeed) || !double.IsFinite(targetDirectionDegrees) || !double.IsFinite(targetGust))
        {
            return;
        }

        double speed = Math.Max(0, targetSpeed);
        double radians = targetDirectionDegrees * Math.PI / 180;
        double goalX = speed * Math.Sin(radians);
        double goalZ = -speed * Math.Cos(radians);
        double goalGust = Math.Clamp(targetGust, 0, 1);

        if (_started)
        {
            double share = 1 - Math.Exp(-dt / TimeConstant);
            VectorX += (goalX - VectorX) * share;
            VectorZ += (goalZ - VectorZ) * share;
            Gust += (goalGust - Gust) * share;
        }
        else
        {
            VectorX = goalX;
            VectorZ = goalZ;
            Gust = goalGust;
            _started = true;
        }

        TravelX = Wrap(TravelX + VectorX * dt);
        TravelZ = Wrap(TravelZ + VectorZ * dt);
    }

    // Rýchlosť vetra (m/s) v mieste (x, z) vrátane poryvu.
    public double SpeedAt(double x, double z)
    {
        double px = (x - TravelX) / CellSize;
        double pz = (z - TravelZ) / CellSize;
        double floorX = Math.Floor(px);
        double floorZ = Math.Floor(pz);
        int cx = (int)floorX;
        int cz = (int)floorZ;
        double ux = Smooth(px - floorX);
        double uz = Smooth(pz - floorZ);

        double low = Lerp(CellValue(cx, cz), CellValue(cx + 1, cz), ux);
        double high = Lerp(CellValue(cx, cz + 1), CellValue(cx + 1, cz + 1), ux);
        double noise = Lerp(low, high, uz);

        double magnitude = Math.Sqrt(VectorX * VectorX + VectorZ * VectorZ);
        return magnitude * Math.Max(0, 1 + Gust * (2 * noise - 1));
    }

    // Hash bunky (cx, cz) v rozsahu 0 až 1; rovnaký výpočet je v shaderi, takže tráva a lístie vidia ten istý vzor.
    internal static double CellValue(int cx, int cz)
    {
        unchecked
        {
            uint h = (uint)(cx & 255) * 374761393u + (uint)(cz & 255) * 668265263u;
            h = (h ^ (h >> 13)) * 1274126177u;
            return ((h ^ (h >> 16)) & 65535u) / 65535.0;
        }
    }

    private static double Smooth(double f) => f * f * (3 - 2 * f);

    private static double Lerp(double a, double b, double t) => a + (b - a) * t;

    private static double Wrap(double value)
    {
        double wrapped = value % Period;
        if (wrapped < 0)
        {
            wrapped += Period;
        }

        return wrapped;
    }
}
