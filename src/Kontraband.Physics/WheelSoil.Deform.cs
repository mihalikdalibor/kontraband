namespace Kontraband.Physics;

// Zem pod kolesom sa mení: odtlačok, valy z vyhrabanej zeme a zosypanie príliš strmých stien.
internal static partial class WheelSoil
{
    // Odtlačok je o štvrť bunky širší než koleso a siaha na tento podiel polomeru.
    private const double ImprintMarginCells = 0.25;
    private const double ImprintReach = 0.97;

    // Hrabanie: najmenší preklz (m/s), tlak (Pa), pri ktorom je hrabanie plné, a jeho horná medza ako násobok.
    private const double DigMinSlip = 0.2;
    private const double DigPressure = 40e3;
    private const double DigPressureMax = 1.5;

    // Polovica dĺžky styku (m) pre rozbahnenie jedným prejazdom.
    private const double KneadHalfLength = 0.18;

    // Zem s takým zvyškom pevnosti po rozbahnení sa bez stlačenia a hrabania nemení.
    private const double FirmRemould = 0.93;

    // Rozbahnenie, ktoré dostane nános.
    private const double BermKneading = 0.5;

    // Hrabanie slabne, keď jama prekročí hĺbku mäkkej vrstvy (soil.Depth): na tejto dĺžke (m) klesne na nulu.
    private const double DigDepthFade = 0.05;

    // Najmenšie hodnoty, od ktorých sa zápis do zeme berie za skutočný.
    private const double MinCompression = 1e-5;
    private const double MinDig = 1e-6;
    private const double MinKneading = 1e-5;
    private const double MinVolume = 1e-9;

    // Odtlačok kolesa do zeme na jednej polohe: stlačenie, rozbahnenie a hrabanie preklzom.
    // removed je objem vyhrabanej zeme, pushed objem vytlačenej do valov (m³); obe sa pripočítavajú.
    // Bunky, nad ktorými je vrch prekážky (obstacles), sa vynechajú: zem pod prekážkou koleso nevidí.
    public static void Imprint(DeformableGround ground, in SoilState soil, in WheelShape wheel, Vec3 hub, Vec3 forward, double lateralTilt, double speed, double climbSpeed, double slipSpeed, double dt, double pathStep, ref double removed, ref double pushed, ObstacleField? obstacles = null)
    {
        var along = Horizontal(forward);
        var side = new Vec3(-along.Z, 0, along.X);
        double kappa = Kappa(wheel);
        double halfWidth = wheel.Width / 2 + ImprintMarginCells * DeformableGround.FineCell;
        double reach = wheel.Radius * ImprintReach;
        var (i0, j0) = ground.CellOf(hub.X - reach, hub.Z - reach);
        var (i1, j1) = ground.CellOf(hub.X + reach, hub.Z + reach);
        double cellArea = DeformableGround.FineCell * DeformableGround.FineCell;
        double slip = Math.Abs(slipSpeed);
        for (int j = j0; j <= j1 + 1; j++)
        {
            for (int i = i0; i <= i1 + 1; i++)
            {
                var (px, pz) = ground.PositionOf(i, j);
                double dx = px - hub.X;
                double dz = pz - hub.Z;
                double s = dx * along.X + dz * along.Z;
                double t = dx * side.X + dz * side.Z;
                if (Math.Abs(t) > halfWidth || Math.Abs(s) > reach || !ground.IsEditable(i, j))
                {
                    continue;
                }

                double root = Math.Sqrt(wheel.Radius * wheel.Radius - s * s);
                double centreY = hub.Y - wheel.Support + t * lateralTilt + wheel.Radius - root;
                ref readonly var current = ref ground.Peek(i, j);
                double surface = ground.BaseHeight(px, pz) + current.Dh;
                double delta = surface - centreY;
                if (delta <= 0 || (obstacles is not null && obstacles.TopAt(px, pz, surface) > surface))
                {
                    continue;
                }

                double tan = s / root;
                Series(soil, kappa, Math.Min(delta, MaxCompression), current.Compaction, -current.Dh, current.Kneading, RateFactor(soil, speed * tan - climbSpeed), out double sunk, out double pressure);
                double dig = slip > DigMinSlip ? soil.Dig * slip * dt * Math.Clamp(pressure / DigPressure, 0, DigPressureMax) : 0;
                double depth = -current.Dh + sunk;
                dig *= Math.Clamp(1 - (depth - soil.Depth) / DigDepthFade, 0, 1);
                double knead = slip * dt * soil.KneadSlip + pathStep / (2 * KneadHalfLength) * soil.KneadPass;
                if (sunk < MinCompression && dig < MinDig && (knead < MinKneading || soil.Remould > FirmRemould))
                {
                    continue;
                }

                ref var cell = ref ground.Edit(i, j);
                cell.Dh -= (float)(sunk + dig);
                cell.Compaction = (float)Math.Max(0, cell.Compaction + sunk - dig);
                cell.Kneading += (float)((1 - cell.Kneading) * Math.Min(1, knead));
                pushed += sunk * cellArea * soil.Berm;
                removed += dig * cellArea;
            }
        }
    }

    // Nános objemu (m³) v kruhu s polomerom radius okolo bodu at; váha klesá od stredu, výška nánosu má strop.
    // Pevné bunky, miesta mimo mriežky a bunky pod prekážkou (obstacles) nános neprijmú, ich podiel sa rozdelí medzi ostatné.
    public static void Deposit(DeformableGround ground, in SoilState soil, Vec3 at, double volume, double radius, ObstacleField? obstacles = null)
    {
        if (volume <= MinVolume)
        {
            return;
        }

        var (i0, j0) = ground.CellOf(at.X - radius, at.Z - radius);
        int count = (int)(2 * radius / DeformableGround.FineCell) + 1;
        double total = 0;
        for (int j = j0; j <= j0 + count; j++)
        {
            for (int i = i0; i <= i0 + count; i++)
            {
                total += DepositWeight(ground, i, j, at, radius, obstacles);
            }
        }

        if (!(total > 0))
        {
            return;
        }

        double cellArea = DeformableGround.FineCell * DeformableGround.FineCell;
        for (int j = j0; j <= j0 + count; j++)
        {
            for (int i = i0; i <= i0 + count; i++)
            {
                double weight = DepositWeight(ground, i, j, at, radius, obstacles);
                if (weight <= 0)
                {
                    continue;
                }

                ref readonly var current = ref ground.Peek(i, j);
                double add = volume * weight / total / cellArea;
                add = Math.Min(add, Math.Max(0, soil.MaxBerm - current.Dh));
                if (add <= 0 && current.Kneading >= BermKneading)
                {
                    continue;
                }

                ref var cell = ref ground.Edit(i, j);
                cell.Dh += (float)add;
                cell.Compaction = (float)Math.Max(0, cell.Compaction - add);
                cell.Kneading = (float)Math.Max(cell.Kneading, BermKneading);
            }
        }
    }

    // Príliš strmé steny sa zosypú: výškový rozdiel susedných buniek nad MaxSlope sa z časti vyrovná.
    // Bunky pod vrchom prekážky (obstacles) a ich dvojice sa nemenia: zem pod prekážkou sa nehýbe.
    public static void Relax(DeformableGround ground, in SoilState soil, Vec3 at, double radius, ObstacleField? obstacles = null)
    {
        var (i0, j0) = ground.CellOf(at.X - radius, at.Z - radius);
        int count = (int)(2 * radius / DeformableGround.FineCell) + 1;
        float maxDifference = (float)(soil.MaxSlope * DeformableGround.FineCell);
        for (int j = j0; j <= j0 + count; j++)
        {
            for (int i = i0; i <= i0 + count; i++)
            {
                if (!ground.IsEditable(i, j) || IsCovered(ground, obstacles, i, j))
                {
                    continue;
                }

                float height = ground.Peek(i, j).Dh;
                for (int k = 0; k < 2; k++)
                {
                    int i2 = i + (k == 0 ? 1 : 0);
                    int j2 = j + (k == 1 ? 1 : 0);
                    if (!ground.IsEditable(i2, j2) || IsCovered(ground, obstacles, i2, j2))
                    {
                        continue;
                    }

                    float difference = height - ground.Peek(i2, j2).Dh;
                    float over = Math.Abs(difference) - maxDifference;
                    if (over <= 0)
                    {
                        continue;
                    }

                    float move = 0.25f * over * Math.Sign(difference);
                    ground.Edit(i, j).Dh -= move;
                    ground.Edit(i2, j2).Dh += move;
                    height -= move;
                }
            }
        }
    }

    // Nad bunkou je vrch prekážky vyššie než zem.
    private static bool IsCovered(DeformableGround ground, ObstacleField? obstacles, int i, int j)
    {
        if (obstacles is null)
        {
            return false;
        }

        var (px, pz) = ground.PositionOf(i, j);
        double surface = ground.BaseHeight(px, pz) + ground.Peek(i, j).Dh;
        return obstacles.TopAt(px, pz, surface) > surface;
    }

    private static double DepositWeight(DeformableGround ground, int i, int j, Vec3 at, double radius, ObstacleField? obstacles)
    {
        var (px, pz) = ground.PositionOf(i, j);
        double r2 = ((px - at.X) * (px - at.X) + (pz - at.Z) * (pz - at.Z)) / (radius * radius);
        if (r2 >= 1 || !ground.IsEditable(i, j))
        {
            return 0;
        }

        if (obstacles is not null)
        {
            double surface = ground.BaseHeight(px, pz) + ground.Peek(i, j).Dh;
            if (obstacles.TopAt(px, pz, surface) > surface)
            {
                return 0;
            }
        }

        return 1 - r2;
    }
}
