using Xunit.Abstractions;
using static Kontraband.Physics.Tests.TestSoil;
using static Kontraband.Physics.Tests.TestSoilDrive;

namespace Kontraband.Physics.Tests;

// Karoséria na mäkkej zemi (iterácia 3: BodyGroundLoad).
public sealed class BodyGroundTests
{
    private readonly ITestOutputHelper _out;

    public BodyGroundTests(ITestOutputHelper output)
    {
        _out = output;
    }

    [Theory]
    [InlineData(0.2)]
    [InlineData(0.8)]
    public void OnRoof_RestsOnMud(double moisture) => RestsAfterDrop(moisture, Math.PI, "na streche");

    [Theory]
    [InlineData(0.2)]
    [InlineData(0.8)]
    public void OnSide_RestsOnMud(double moisture) => RestsAfterDrop(moisture, Math.PI / 2, "na boku");

    private void RestsAfterDrop(double moisture, double roll, string name)
    {
        var ground = Flat(moisture);
        var car = Make(ground);
        car.Orientation = Quat.FromAxisAngle(new Vec3(0, 0, 1), roll);
        car.Position += new Vec3(0, 1, 0);
        Run(car, 6);

        var rest = car.Position;
        Run(car, 1);
        double drift = (car.Position - rest).Length;
        double height = car.Position.Y - ground.Sample(car.Position.X, car.Position.Z).Height;

        _out.WriteLine($"auto {name} na vlhkosti {moisture}: posun za 1 s {drift * 1000:F1} mm, ťažisko {height:F2} m nad zemou");
        Assert.True(drift < 0.020, $"auto {name} sa za 1 s posunulo o {drift * 1000:F1} mm");
        Assert.InRange(height, 0.3, 1.4);
    }

    [Fact]
    public void RandomDrops_StayFinite()
    {
        // Rovnaký zdroj náhody a rovnaké poradie losovania ako „nahodne“ v prototype.
        var rnd = new Random(5);
        for (int run = 0; run < 40; run++)
        {
            double moisture = rnd.NextDouble();
            double slope = rnd.NextDouble() * 0.6;
            var ground = Flat(moisture, slope);
            var car = Make(ground, 0.6 + rnd.NextDouble() * 2.4, settleSeconds: 0);
            var axis = new Vec3(rnd.NextDouble() - 0.5, rnd.NextDouble() - 0.5, rnd.NextDouble() - 0.5);
            car.Orientation = Quat.FromAxisAngle(axis, rnd.NextDouble() * 2 * Math.PI);
            car.Position += new Vec3(0, 1 + rnd.NextDouble() * 2, 0);
            car.LinearVelocity = new Vec3(rnd.NextDouble() * 20 - 10, 0, rnd.NextDouble() * 20 - 10);

            double worstSpeed = 0;
            bool finite = true;
            Run(car, 6, (v, _) =>
            {
                if (rnd.Next(30) == 0)
                {
                    v.Inputs.Throttle = rnd.NextDouble();
                    v.Inputs.Brake = rnd.Next(4) == 0 ? 1 : 0;
                    v.Inputs.Steer = rnd.NextDouble() * 2 - 1;
                    v.Inputs.TargetGear = rnd.Next(-1, 3);
                }

                finite &= Finite(v);
                worstSpeed = Math.Max(worstSpeed, v.LinearVelocity.Length);
            });

            double depth = car.Position.Y - ground.Sample(car.Position.X, car.Position.Z).Height;
            Assert.True(finite, $"beh {run}: NaN alebo nekonečno");
            Assert.True(worstSpeed < 40, $"beh {run}: rýchlosť {worstSpeed:F1} m/s");
            Assert.True(depth > -1.0, $"beh {run}: ťažisko {depth:F2} m pod zemou");
        }
    }

    [Theory]
    [InlineData(0.2)]
    [InlineData(0.8)]
    public void Nose_NoNaN(double moisture)
    {
        // Auto kolmo, nosom dole: otočenie −90° okolo X.
        var ground = Flat(moisture);
        var car = Make(ground, settleSeconds: 0);
        car.Orientation = Quat.FromAxisAngle(new Vec3(1, 0, 0), -Math.PI / 2);
        car.Position += new Vec3(0, 1, 0);

        bool finite = true;
        Run(car, 6, (v, _) => finite &= Finite(v));

        _out.WriteLine($"auto nosom dole na vlhkosti {moisture}: rýchlosť po 6 s {car.LinearVelocity.Length:F3} m/s");
        Assert.True(finite, "auto nosom dole: NaN alebo nekonečno");
        Assert.True(car.LinearVelocity.Length < 0.05, $"auto sa neustálilo, rýchlosť {car.LinearVelocity.Length:F3} m/s");
    }
}
