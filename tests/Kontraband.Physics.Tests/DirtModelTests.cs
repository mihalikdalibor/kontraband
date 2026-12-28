namespace Kontraband.Physics.Tests;

public sealed class DirtModelTests
{
    private const double Dt = 0.01;

    private static double[] Each(double value) => [value, value, value, value];

    private static double[] Only(int wheel, double value)
    {
        var values = new double[DirtModel.Zones];
        values[wheel] = value;
        return values;
    }

    private static void Drive(DirtModel dirt, double seconds, double dt, double speed, double[] slip, double[] sinkage, double[] moisture)
    {
        int steps = (int)Math.Round(seconds / dt);
        for (int i = 0; i < steps; i++)
            dirt.Step(dt, speed, slip, sinkage, moisture);
    }

    [Fact]
    public void Mud_RaisesZoneOfSpinningWheel()
    {
        var dirt = new DirtModel();
        Drive(dirt, 10, Dt, 5, [5, 0, 0, 0], Each(0.05), Each(0.8));

        Assert.True(dirt.Zone(0) > 0.3, $"Zóna preklzujúceho kolesa je {dirt.Zone(0):F3}.");
        for (int i = 1; i < DirtModel.Zones; i++)
            Assert.True(dirt.Zone(i) < dirt.Zone(0), $"Zóna kolesa {i} je {dirt.Zone(i):F3}, nie je menšia ako {dirt.Zone(0):F3}.");
    }

    [Fact]
    public void HardGround_StaysClean()
    {
        var dirt = new DirtModel();
        Drive(dirt, 60, Dt, 25, Each(5), Each(0), Each(0.8));

        for (int i = 0; i < DirtModel.Zones; i++)
            Assert.Equal(0, dirt.Zone(i));
        Assert.Equal(0, dirt.Body);
    }

    [Fact]
    public void Wetter_IsDirtier()
    {
        var wet = new DirtModel();
        var dry = new DirtModel();
        Drive(wet, 10, Dt, 10, Each(2), Each(0.05), Each(0.8));
        Drive(dry, 10, Dt, 10, Each(2), Each(0.05), Each(0.3));

        for (int i = 0; i < DirtModel.Zones; i++)
            Assert.True(wet.Zone(i) > dry.Zone(i), $"Koleso {i}: vlhké {wet.Zone(i):F3}, suché {dry.Zone(i):F3}.");
        Assert.True(wet.Body > dry.Body, $"Karoséria: vlhké {wet.Body:F3}, suché {dry.Body:F3}.");
    }

    [Fact]
    public void SpinningInPlace_DirtiesBody()
    {
        var dirt = new DirtModel();
        Drive(dirt, 8, Dt, 0, [6, 6, 0, 0], Each(0.05), Each(0.9));

        Assert.True(dirt.Body >= 0.15 && dirt.Body <= 0.40, $"Karoséria po 8 s točenia na mieste je {dirt.Body:F3}.");
    }

    [Fact]
    public void StandingStill_StaysClean()
    {
        var dirt = new DirtModel();
        Drive(dirt, 60, Dt, 0, Each(0), Each(0.05), Each(0.9));

        for (int i = 0; i < DirtModel.Zones; i++)
            Assert.Equal(0, dirt.Zone(i));
        Assert.Equal(0, dirt.Body);
    }

    [Fact]
    public void FastInWetMud_DirtiesBodyMoreThanSlow()
    {
        var fast = new DirtModel();
        var slow = new DirtModel();
        Drive(fast, 10, Dt, 10, Each(0), Each(0.05), Each(0.8));
        Drive(slow, 10, Dt, 2, Each(0), Each(0.05), Each(0.8));

        Assert.True(fast.Body > slow.Body, $"Karoséria: 10 m/s {fast.Body:F3}, 2 m/s {slow.Body:F3}.");
    }

    [Fact]
    public void NeverExceedsOne()
    {
        var dirt = new DirtModel();
        Drive(dirt, 3600, Dt, 30, Each(10), Each(0.05), Each(1));

        for (int i = 0; i < DirtModel.Zones; i++)
        {
            Assert.True(double.IsFinite(dirt.Zone(i)), $"Zóna {i} nie je konečná.");
            Assert.InRange(dirt.Zone(i), 0, 1);
        }
        Assert.True(double.IsFinite(dirt.Body), "Karoséria nie je konečná.");
        Assert.InRange(dirt.Body, 0, 1);
    }

    [Fact]
    public void LargeStep_StaysWithinOne()
    {
        var dirt = new DirtModel();
        dirt.Step(100, 15, Each(6), Each(0.05), Each(1));

        for (int i = 0; i < DirtModel.Zones; i++)
            Assert.InRange(dirt.Zone(i), 0, 1);
        Assert.InRange(dirt.Body, 0, 1);
    }

    [Fact]
    public void Clean_Resets()
    {
        var dirt = new DirtModel();
        Drive(dirt, 10, Dt, 10, Each(5), Each(0.05), Each(0.8));
        Assert.True(dirt.Body > 0, "Karoséria sa pred čistením nezašpinila.");

        dirt.Clean();

        for (int i = 0; i < DirtModel.Zones; i++)
            Assert.Equal(0, dirt.Zone(i));
        Assert.Equal(0, dirt.Body);
    }

    [Fact]
    public void InvalidInput()
    {
        var withNaN = new DirtModel();
        var withZero = new DirtModel();
        withNaN.Step(Dt, double.NaN, [5, double.NaN, 5, 5], Each(0.05), Each(0.8));
        withZero.Step(Dt, 0, [5, 0, 5, 5], Each(0.05), Each(0.8));
        for (int i = 0; i < DirtModel.Zones; i++)
            Assert.Equal(withZero.Zone(i), withNaN.Zone(i));
        Assert.Equal(withZero.Body, withNaN.Body);

        var dirt = new DirtModel();
        Drive(dirt, 5, Dt, 10, Each(5), Each(0.05), Each(0.8));
        double[] before = Enumerable.Range(0, DirtModel.Zones).Select(dirt.Zone).ToArray();
        double bodyBefore = dirt.Body;
        dirt.Step(-1, 10, Each(5), Each(0.05), Each(0.8));
        dirt.Step(double.NaN, 10, Each(5), Each(0.05), Each(0.8));
        for (int i = 0; i < DirtModel.Zones; i++)
            Assert.Equal(before[i], dirt.Zone(i));
        Assert.Equal(bodyBefore, dirt.Body);

        Assert.ThrowsAny<ArgumentException>(() => dirt.Step(Dt, 10, new double[3], new double[3], new double[3]));
    }

    [Fact]
    public void StepSize_DoesNotMatter()
    {
        var fine = new DirtModel();
        var coarse = new DirtModel();
        Drive(fine, 10, 0.01, 10, Each(5), Each(0.05), Each(0.8));
        Drive(coarse, 10, 0.02, 10, Each(5), Each(0.05), Each(0.8));

        for (int i = 0; i < DirtModel.Zones; i++)
        {
            Assert.True(fine.Zone(i) > 0, $"Zóna {i} sa nezašpinila.");
            Assert.InRange(Math.Abs(fine.Zone(i) - coarse.Zone(i)) / fine.Zone(i), 0, 0.01);
        }
        Assert.True(fine.Body > 0, "Karoséria sa nezašpinila.");
        Assert.InRange(Math.Abs(fine.Body - coarse.Body) / fine.Body, 0, 0.01);
    }

    [Fact]
    public void ZeroGain_StaysClean()
    {
        var dirt = new DirtModel { GainRate = 0 };
        Drive(dirt, 10, Dt, 5, [5, 0, 0, 0], Each(0.05), Each(0.8));

        for (int i = 0; i < DirtModel.Zones; i++)
            Assert.Equal(0, dirt.Zone(i));
        Assert.Equal(0, dirt.Body);
    }

    [Fact]
    public void HigherGain_IsDirtier()
    {
        var low = new DirtModel { GainRate = 1 };
        var high = new DirtModel { GainRate = 2 };
        Drive(low, 10, Dt, 5, [5, 0, 0, 0], Each(0.05), Each(0.8));
        Drive(high, 10, Dt, 5, [5, 0, 0, 0], Each(0.05), Each(0.8));

        Assert.True(high.Zone(0) > low.Zone(0), $"Zóna kolesa 0: prísun 2 {high.Zone(0):F3}, prísun 1 {low.Zone(0):F3}.");
        Assert.True(high.Body > low.Body, $"Karoséria: prísun 2 {high.Body:F3}, prísun 1 {low.Body:F3}.");
    }

    [Fact]
    public void SplashSpeed_ChangesBodyDirt()
    {
        var near = new DirtModel { SplashSpeed = 4 };
        var far = new DirtModel { SplashSpeed = 16 };
        Drive(near, 10, Dt, 4, Each(0), Each(0.05), Each(0.8));
        Drive(far, 10, Dt, 4, Each(0), Each(0.05), Each(0.8));

        Assert.True(near.Body > far.Body, $"Karoséria: striekance pri 4 m/s {near.Body:F3}, pri 16 m/s {far.Body:F3}.");
    }

    [Fact]
    public void Sinkage_SoftensGradually()
    {
        double ZoneAt(double sinkage)
        {
            var dirt = new DirtModel();
            Drive(dirt, 10, Dt, 0, [5, 0, 0, 0], Each(sinkage), Each(0.8));
            return dirt.Zone(0);
        }

        double shallow = ZoneAt(0.005);
        double middle = ZoneAt(0.01);
        double deep = ZoneAt(0.02);

        Assert.True(shallow < middle, $"Zóna pri zaborení 0,005 m {shallow:F3}, pri 0,01 m {middle:F3}.");
        Assert.True(middle < deep, $"Zóna pri zaborení 0,01 m {middle:F3}, pri 0,02 m {deep:F3}.");
    }

    [Fact]
    public void EachWheel_SoilsOnlyItsOwnZone()
    {
        for (int wheel = 0; wheel < DirtModel.Zones; wheel++)
        {
            var dirt = new DirtModel();
            Drive(dirt, 5, Dt, 5, Only(wheel, 5), Only(wheel, 0.05), Each(0.8));

            Assert.True(dirt.Zone(wheel) > 0, $"Zóna kolesa {wheel} sa nezašpinila.");
            for (int i = 0; i < DirtModel.Zones; i++)
                if (i != wheel)
                    Assert.Equal(0, dirt.Zone(i));
        }
    }

    [Fact]
    public void SlipBeyondCap_SoilsNoMore()
    {
        var moderate = new DirtModel();
        var extreme = new DirtModel();
        Drive(moderate, 10, Dt, 0, [6, 0, 0, 0], Each(0.05), Each(0.8));
        Drive(extreme, 10, Dt, 0, [60, 0, 0, 0], Each(0.05), Each(0.8));

        Assert.Equal(moderate.Zone(0), extreme.Zone(0));
        Assert.Equal(moderate.Body, extreme.Body);
    }

    [Fact]
    public void SpeedBeyondCap_SoilsNoMore()
    {
        var normal = new DirtModel();
        var fast = new DirtModel();
        Drive(normal, 10, Dt, 15, Each(0), Each(0.05), Each(0.8));
        Drive(fast, 10, Dt, 150, Each(0), Each(0.05), Each(0.8));

        Assert.Equal(normal.Zone(0), fast.Zone(0));
        Assert.Equal(normal.Body, fast.Body);
    }

    [Fact]
    public void SplashGrowsWithSlip()
    {
        // Karoséria sa v tomto teste mení takmer lineárne v čase: pri 10 s je najviac 0,12,
        // takže nasýtenie nemení pomer. Pri vzorci splash = slip / 4 je pomer 1:16, pri splash = 1 by bol 1:4.
        var slow = new DirtModel();
        var hard = new DirtModel();
        Drive(slow, 10, Dt, 0, [1, 0, 0, 0], Each(0.05), Each(0.8));
        Drive(hard, 10, Dt, 0, [4, 0, 0, 0], Each(0.05), Each(0.8));

        Assert.True(hard.Body > 10 * slow.Body, $"Karoséria: šmyk 4 {hard.Body:F4}, šmyk 1 {slow.Body:F4}.");
    }

    [Fact]
    public void Settings_RejectInvalidValues()
    {
        var dirt = new DirtModel();

        Assert.Throws<ArgumentOutOfRangeException>(() => dirt.GainRate = -1);
        Assert.Throws<ArgumentOutOfRangeException>(() => dirt.GainRate = double.NaN);
        Assert.Throws<ArgumentOutOfRangeException>(() => dirt.SplashSpeed = 0);
        Assert.Throws<ArgumentOutOfRangeException>(() => dirt.SplashSpeed = double.PositiveInfinity);
        Assert.Throws<ArgumentOutOfRangeException>(() => dirt.Zone(DirtModel.Zones));
    }
}
