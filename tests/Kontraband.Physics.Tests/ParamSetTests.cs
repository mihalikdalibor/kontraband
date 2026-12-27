using System.Text.RegularExpressions;

namespace Kontraband.Physics.Tests;

public sealed class ParamSetTests
{
    [Fact]
    public void SedanFile_EveryParameterHasSourceOrEstimate()
    {
        var p = ParamSet.Parse(TestCar.SedanJson());

        Assert.True(p.All.Count > 60, $"parametrov je len {p.All.Count}");
        foreach (var info in p.All)
        {
            bool hasOrigin = !string.IsNullOrWhiteSpace(info.Source) || !string.IsNullOrWhiteSpace(info.Estimate);
            Assert.True(hasOrigin, $"{info.Key} nemá source ani estimate");
        }
    }

    [Fact]
    public void SedanFile_LoadsWithoutError()
    {
        // Kontrola k testom, ktoré očakávajú chybu: nepoškodený súbor musí prejsť.
        var config = VehicleConfig.From(ParamSet.Parse(TestCar.SedanJson()));
        Assert.NotNull(config);
    }

    [Fact]
    public void SedanFile_MatchesReferenceCar()
    {
        var p = ParamSet.Parse(TestCar.SedanJson());

        Assert.InRange(p["mass.kerb"], 980.0 * 0.99, 980.0 * 1.01);
        Assert.InRange(p["body.wheelbase"], 2.472 - 1e-9, 2.472 + 1e-9);

        var torque = p.Table("engine.torque");
        double torque3750 = torque.Single(pt => pt.X == 3750).Y;
        Assert.InRange(torque3750, 127.0 - 1e-9, 127.0 + 1e-9);

        double torque6000 = torque.Single(pt => pt.X == 6000).Y;
        double kw = torque6000 * 6000 * 2 * Math.PI / 60 / 1000;
        Assert.InRange(kw, 72.0 * 0.99, 72.0 * 1.01);
    }

    [Fact]
    public void Parse_WithoutSourceAndEstimate_Throws()
    {
        const string json = "{\"name\":\"t\",\"params\":{\"mass.kerb\":{\"value\":980,\"unit\":\"kg\"}},\"tables\":{}}";

        var ex = Assert.Throws<FormatException>(() => ParamSet.Parse(json));
        Assert.Contains("mass.kerb", ex.Message);
    }

    [Fact]
    public void Parse_MissingUnit_Throws()
    {
        const string json = "{\"name\":\"t\",\"params\":{\"mass.kerb\":{\"value\":980,\"source\":\"x\"}},\"tables\":{}}";

        var ex = Assert.Throws<FormatException>(() => ParamSet.Parse(json));
        Assert.Contains("mass.kerb", ex.Message);
    }

    [Fact]
    public void UnknownKey_ThrowsWithName()
    {
        var p = ParamSet.Parse(TestCar.SedanJson());

        var ex = Assert.Throws<KeyNotFoundException>(() => { _ = p["no.such.key"]; });
        Assert.Contains("no.such.key", ex.Message);
    }

    [Fact]
    public void Set_NaN_Throws()
    {
        var p = ParamSet.Parse(TestCar.SedanJson());
        Assert.Throws<ArgumentException>(() => p["mass.kerb"] = double.NaN);
    }

    [Fact]
    public void Set_Infinity_Throws()
    {
        var p = ParamSet.Parse(TestCar.SedanJson());
        Assert.Throws<ArgumentException>(() => p["mass.kerb"] = double.PositiveInfinity);
    }

    [Theory]
    [InlineData("mass.kerb", 0.0)]
    [InlineData("body.frontShare", 1.2)]
    [InlineData("gearbox.efficiency", 0.0)]
    [InlineData("body.frontShare", 0.0)]
    [InlineData("gearbox.efficiency", 1.5)]
    [InlineData("engine.frictionBase", -1.0)]
    [InlineData("tyre.radius", 0.0)]
    [InlineData("tyre.width", 0.0)]
    [InlineData("tyre.width", 0.6)]
    [InlineData("engine.idleRpm", 99999.0)]
    [InlineData("engine.idleRpm", 300.0)]
    [InlineData("clutch.biteRpm", 440.0)]
    public void Config_InvalidValue_ThrowsWithKey(string key, double value)
    {
        var p = ParamSet.Parse(TestCar.SedanJson());
        p[key] = value;

        var ex = Assert.Throws<ArgumentException>(() => VehicleConfig.From(p));
        Assert.Contains(key, ex.Message);
    }

    [Fact]
    public void DriveShare_Negative_ThrowsWithKey()
    {
        var p = ParamSet.Parse(TestCar.SedanJson());
        p["drive.shareFL"] = -0.1;

        var ex = Assert.Throws<ArgumentException>(() => VehicleConfig.From(p));
        Assert.Contains("drive.shareFL", ex.Message);
    }

    [Fact]
    public void DriveShare_AllZero_ThrowsWithAllKeys()
    {
        var p = ParamSet.Parse(TestCar.SedanJson());
        p["drive.shareFL"] = 0.0;
        p["drive.shareFR"] = 0.0;

        var ex = Assert.Throws<ArgumentException>(() => VehicleConfig.From(p));
        foreach (var key in new[] { "drive.shareFL", "drive.shareFR", "drive.shareRL", "drive.shareRR" })
            Assert.Contains(key, ex.Message);
    }

    [Fact]
    public void DriveShare_IsNormalizedToSumOne()
    {
        var p = ParamSet.Parse(TestCar.SedanJson());
        p["drive.shareFL"] = 0.9;
        p["drive.shareFR"] = 0.5;

        var config = VehicleConfig.From(p);

        Assert.InRange(config.DriveShareFL, 0.9 / 1.4 - 1e-9, 0.9 / 1.4 + 1e-9);
        Assert.InRange(config.DriveShareFR, 0.5 / 1.4 - 1e-9, 0.5 / 1.4 + 1e-9);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-0.5)]
    [InlineData(1.3)]
    public void SteerMaxAngle_OutOfRange_ThrowsWithKey(double value)
    {
        var p = ParamSet.Parse(TestCar.SedanJson());
        p["steer.maxAngle"] = value;

        var ex = Assert.Throws<ArgumentException>(() => VehicleConfig.From(p));
        Assert.Contains("steer.maxAngle", ex.Message);
    }

    [Fact]
    public void SteerMaxAngle_AtUpperLimit_Accepted()
    {
        var p = ParamSet.Parse(TestCar.SedanJson());
        p["steer.maxAngle"] = 1.2;

        var config = VehicleConfig.From(p);

        Assert.Equal(1.2, config.SteerMaxAngle);
    }

    [Theory]
    [InlineData("[[800, 75]]")]
    [InlineData("[[800, 75], [800, 85]]")]
    [InlineData("[[800, 75], [700, 85]]")]
    public void Config_BadTorqueTable_Throws(string points)
    {
        string json = Regex.Replace(
            TestCar.SedanJson(),
            "\"points\"\\s*:\\s*\\[\\[.*?\\]\\]",
            "\"points\": " + points,
            RegexOptions.Singleline);

        Assert.Throws<ArgumentException>(() => { VehicleConfig.From(ParamSet.Parse(json)); });
    }

    [Fact]
    public void AllFiles_EveryParameterHasUniqueLabel()
    {
        string[] files = [Path.Combine("vehicles", "sedan14.json"), "driver.json", "surfaces.json"];
        foreach (var file in files)
        {
            var p = ParamSet.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "data", file)));
            foreach (var info in p.All)
            {
                Assert.False(string.IsNullOrWhiteSpace(info.Label), $"{file}: {info.Key} nemá názov");
            }

            var duplicates = p.All.GroupBy(info => info.Label).Where(group => group.Count() > 1).Select(group => group.Key).ToList();
            Assert.True(duplicates.Count == 0, $"{file}: duplicitné názvy {string.Join(", ", duplicates)}");
        }
    }

    [Fact]
    public void Parse_MissingLabel_GivesEmptyString()
    {
        const string json = "{\"name\":\"t\",\"params\":{\"mass.kerb\":{\"value\":980,\"unit\":\"kg\",\"source\":\"x\"}},\"tables\":{}}";

        var p = ParamSet.Parse(json);

        Assert.Equal("", p.All.Single().Label);
    }
}
