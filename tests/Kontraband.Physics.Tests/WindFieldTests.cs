namespace Kontraband.Physics.Tests;

// Vietor (iterácia 4a: WindField). Poryvy sa posúvajú s vetrom, mení sa len cieľ, neplatné vstupy nič nemenia.
public sealed class WindFieldTests
{
    private const double Step = 0.001;

    // Vietor sa ustáli na cieli: prvý krok nastaví cieľ hneď, takže stačí jeden krok.
    private static WindField Settled(double speed, double degrees, double gust)
    {
        var field = new WindField();
        field.Step(Step, speed, degrees, gust);
        return field;
    }

    private static void Advance(WindField field, double seconds, double speed, double degrees, double gust)
    {
        int steps = (int)Math.Round(seconds / Step);
        for (int i = 0; i < steps; i++)
        {
            field.Step(Step, speed, degrees, gust);
        }
    }

    [Fact]
    public void MeanSpeed_IsWindSpeed()
    {
        var field = Settled(3, 60, 0.6);

        double sum = 0;
        int count = 0;
        for (int i = 0; i < 40; i++)
        {
            for (int j = 0; j < 40; j++)
            {
                sum += field.SpeedAt(i * 9.0, j * 9.0);
                count++;
            }
        }

        double mean = sum / count;
        Assert.InRange(mean, 2.7, 3.3);
    }

    [Fact]
    public void Speed_StaysWithinGust()
    {
        var field = Settled(3, 60, 0.6);

        for (int i = 0; i < 200; i++)
        {
            double speed = field.SpeedAt(i * 1.7, -i * 2.3);
            Assert.InRange(speed, 3 * 0.4 - 1e-9, 3 * 1.6 + 1e-9);
        }
    }

    [Fact]
    public void Pattern_MovesWithWind_AcrossPeriodWrap()
    {
        // Travel je 4606.5 m z 4608 m (perióda), takže sekunda vetra prejde cez hranu periódy.
        var field = new WindField();
        field.Step(1535.5, 3, 90, 0.6);
        Assert.InRange(field.TravelX, 4606, 4607);

        double x = 10.0;
        double z = -25.0;
        double before = field.SpeedAt(x, z);
        Advance(field, 1, 3, 90, 0.6);

        Assert.InRange(field.TravelX, 1, 2);
        Assert.Equal(before, field.SpeedAt(x + field.VectorX, z + field.VectorZ), 6);
    }

    [Fact]
    public void Pattern_MovesWithWind_Oblique()
    {
        var field = Settled(3, 60, 0.6);
        double x = 42.0;
        double z = 7.5;
        double before = field.SpeedAt(x, z);
        Advance(field, 1, 3, 60, 0.6);

        Assert.Equal(before, field.SpeedAt(x + field.VectorX, z + field.VectorZ), 6);
    }

    [Fact]
    public void Speed_IsContinuous()
    {
        var field = Settled(3, 60, 0.6);

        for (int i = 0; i < 100; i++)
        {
            double x = i * 3.1;
            double z = i * -1.9;
            double change = Math.Abs(field.SpeedAt(x + 0.01, z) - field.SpeedAt(x, z));
            Assert.True(change <= 0.02, $"posun o 1 cm zmenil rýchlosť o {change:F4} m/s pri ({x}; {z})");
        }
    }

    [Fact]
    public void TargetChange_DoesNotJump()
    {
        var field = Settled(3, 60, 0.6);
        var points = new[] { (1.0, 2.0), (50.0, -30.0), (120.0, 80.0) };
        var before = points.Select(p => field.SpeedAt(p.Item1, p.Item2)).ToArray();

        // 10 ms s novým cieľom 12 m/s a smerom 200°.
        for (int i = 0; i < 10; i++)
        {
            field.Step(Step, 12, 200, 0.9);
        }

        for (int i = 0; i < points.Length; i++)
        {
            double change = Math.Abs(field.SpeedAt(points[i].Item1, points[i].Item2) - before[i]);
            Assert.True(change <= 0.2, $"zmena cieľa zmenila rýchlosť o {change:F3} m/s");
        }
    }

    [Fact]
    public void TargetChange_ApproachesGradually()
    {
        // Vietor z 3 m/s smerom k −Z sa za 1.5 s (jedna časová konštanta) blíži k 12 m/s: zostáva 9 · e⁻¹ m/s od cieľa.
        var field = Settled(3, 0, 0.5);
        Advance(field, 1.5, 12, 0, 0.5);

        double expected = 12 - 9 * Math.Exp(-1);
        Assert.Equal(expected, -field.VectorZ, 2);
    }

    [Fact]
    public void ZeroWind_IsStill()
    {
        var field = Settled(0, 60, 0);
        Advance(field, 2, 0, 60, 0);

        Assert.Equal(0.0, field.SpeedAt(12, 34));
        Assert.Equal(0.0, field.SpeedAt(-200, 90));
        Assert.Equal(0.0, field.TravelX);
        Assert.Equal(0.0, field.TravelZ);
    }

    [Fact]
    public void Direction_ZeroIsMinusZ_NinetyIsPlusX()
    {
        var north = Settled(3, 0, 0);
        Assert.Equal(0, north.VectorX, 9);
        Assert.Equal(-3, north.VectorZ, 9);

        var east = Settled(3, 90, 0);
        Assert.Equal(3, east.VectorX, 9);
        Assert.Equal(0, east.VectorZ, 9);
    }

    [Fact]
    public void InvalidInput_ChangesNothing()
    {
        var field = Settled(3, 60, 0.6);
        field.Step(0.01, 3, 60, 0.6);
        double vx = field.VectorX;
        double vz = field.VectorZ;
        double tx = field.TravelX;
        double tz = field.TravelZ;
        double gust = field.Gust;

        field.Step(double.NaN, 12, 0, 1);
        field.Step(-1, 12, 0, 1);
        field.Step(0, 12, 0, 1);
        field.Step(double.PositiveInfinity, 12, 0, 1);
        field.Step(0.01, double.NaN, 0, 1);
        field.Step(0.01, 12, double.PositiveInfinity, 1);
        field.Step(0.01, 12, 0, double.NaN);

        Assert.Equal(vx, field.VectorX);
        Assert.Equal(vz, field.VectorZ);
        Assert.Equal(tx, field.TravelX);
        Assert.Equal(tz, field.TravelZ);
        Assert.Equal(gust, field.Gust);
    }

    [Fact]
    public void NegativeSpeed_IsZero_GustIsClamped()
    {
        var field = Settled(-5, 60, 3);

        Assert.Equal(0, field.VectorX, 9);
        Assert.Equal(0, field.VectorZ, 9);
        Assert.Equal(1, field.Gust, 9);
    }

    [Fact]
    public void Travel_StaysNonNegative()
    {
        // 180° fúka k +Z, potom 270° k −X, takže Travel X ide pod nulu a musí sa vrátiť do periódy.
        var field = Settled(3, 180, 0.2);
        Advance(field, 3, 3, 270, 0.2);

        Assert.InRange(field.TravelX, 0.0, WindField.Cells * WindField.CellSize);
        Assert.InRange(field.TravelZ, 0.0, WindField.Cells * WindField.CellSize);
    }

    [Fact]
    public void CellValue_IsInUnitRange()
    {
        for (int cx = -300; cx < 300; cx += 7)
        {
            for (int cz = -300; cz < 300; cz += 11)
            {
                double value = WindField.CellValue(cx, cz);
                Assert.InRange(value, 0.0, 1.0);
            }
        }
    }

    [Fact]
    public void Gusts_VarySpeedAcrossTheForest()
    {
        var field = Settled(3, 60, 0.6);

        double min = double.MaxValue;
        double max = double.MinValue;
        for (int i = 0; i < 40; i++)
        {
            for (int j = 0; j < 40; j++)
            {
                double speed = field.SpeedAt(i * 9.0, j * 9.0);
                min = Math.Min(min, speed);
                max = Math.Max(max, speed);
            }
        }

        Assert.True(max - min >= 1.5, $"rozdiel najväčšej a najmenšej rýchlosti je {max - min:F2} m/s");
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(1, 0, 29142)]
    [InlineData(0, 1, 42021)]
    [InlineData(17, 42, 28564)]
    [InlineData(-1, -1, 60387)]
    [InlineData(-3, 200, 55283)]
    [InlineData(255, 255, 60387)]
    [InlineData(256, 0, 0)]
    public void CellValue_MatchesFixedTable(int cx, int cz, int expected)
    {
        // Pevné hodnoty (celé číslo × 65535) sa zhodujú s kópiou hashu v shaderi wind.gdshaderinc.
        Assert.Equal(expected, (int)Math.Round(WindField.CellValue(cx, cz) * 65535));
    }
}
