using System.Text.Json;

namespace Kontraband.Physics.Tests;

public sealed class ControlShaperTests
{
    private const double Dt = 0.01;
    private const double Wheelbase = 2.472;
    private const double MaxSteer = 0.549;

    private static string DataPath(string file) =>
        Path.Combine(AppContext.BaseDirectory, "data", file);

    private static ControlConfig Config(params (string Key, double Value)[] overrides)
    {
        var p = ParamSet.Parse(File.ReadAllText(DataPath("driver.json")));
        foreach (var (key, value) in overrides)
            p[key] = value;
        return ControlConfig.From(p);
    }

    private static void Drive(ControlShaper s, VehicleInputs output, DriverCommands raw, double forwardSpeed, double seconds)
    {
        int steps = (int)Math.Round(seconds / Dt);
        for (int i = 0; i < steps; i++)
            s.Step(raw, forwardSpeed, Wheelbase, MaxSteer, Dt, output);
    }

    // Jedno stlačenie: povel na jeden krok, potom uvoľnenie na jeden krok.
    private static void Press(ControlShaper s, VehicleInputs output, DriverCommands pressed)
    {
        Drive(s, output, pressed, 0, Dt);
        Drive(s, output, new DriverCommands(), 0, Dt);
    }

    [Fact]
    public void Throttle_RisesAndFallsAtConfiguredRate()
    {
        var s = new ControlShaper(Config());
        var output = new VehicleInputs();

        Drive(s, output, new DriverCommands { Throttle = 1 }, 0, 0.2);
        Assert.InRange(output.Throttle, 0.499, 0.501);

        Drive(s, output, new DriverCommands(), 0, 0.1);
        Assert.InRange(output.Throttle, -0.001, 0.001);
    }

    [Fact]
    public void Throttle_AndBrakeTogether_BothApplied()
    {
        var s = new ControlShaper(Config());
        var output = new VehicleInputs();

        Drive(s, output, new DriverCommands { Throttle = 1, Brake = 1, Steer = 0 }, 0, 0.2);

        Assert.InRange(output.Throttle, 0.499, 0.501);
        Assert.InRange(output.Brake, 0.499, 0.501);
        Assert.InRange(output.Steer, -1e-9, 1e-9);
    }

    [Fact]
    public void Steer_FullLockAtStandstill()
    {
        var s = new ControlShaper(Config());
        var output = new VehicleInputs();

        Drive(s, output, new DriverCommands { Steer = 1 }, 0, 1.0);
        Assert.InRange(output.Steer, 1 - 1e-3, 1 + 1e-3);
    }

    [Fact]
    public void Steer_FullLockBelowOneMetrePerSecond()
    {
        var s = new ControlShaper(Config());
        var output = new VehicleInputs();

        Drive(s, output, new DriverCommands { Steer = 1 }, 0.5, 1.0);
        Assert.InRange(output.Steer, 1 - 1e-3, 1 + 1e-3);
    }

    [Fact]
    public void Steer_LimitedAtSpeed()
    {
        var s = new ControlShaper(Config());
        var output = new VehicleInputs();

        Drive(s, output, new DriverCommands { Steer = 1 }, 25, 2.0);

        // Limit: (atan(rázvor · bočné zrýchlenie / v²) + šmykový rezerv) / maxSteerAngle, bočné zrýchlenie 9 m/s².
        double expected = (Math.Atan(Wheelbase * 9 / (25.0 * 25.0)) + 0.15) / MaxSteer;
        Assert.InRange(output.Steer, expected - 0.001, expected + 0.001);
    }

    [Fact]
    public void Steer_LimitDisabledByZeroSteerLimit()
    {
        var s = new ControlShaper(Config(("keyboard.steerLimit", 0)));
        var output = new VehicleInputs();

        Drive(s, output, new DriverCommands { Steer = 1 }, 25, 2.0);
        Assert.InRange(output.Steer, 1 - 1e-3, 1 + 1e-3);
    }

    [Fact]
    public void Steer_ReversalStopsAtZeroFirst()
    {
        var s = new ControlShaper(Config());
        var output = new VehicleInputs();

        Drive(s, output, new DriverCommands { Steer = 1 }, 0, 1.0);
        Assert.InRange(output.Steer, 1 - 1e-3, 1 + 1e-3);

        var values = new List<double> { output.Steer };
        for (int i = 0; i < 200; i++)
        {
            s.Step(new DriverCommands { Steer = -1 }, 0, Wheelbase, MaxSteer, Dt, output);
            values.Add(output.Steer);
        }

        Assert.Contains(values, v => v == 0);
        for (int i = 1; i < values.Count; i++)
        {
            bool crossed = (values[i - 1] > 0 && values[i] < 0) || (values[i - 1] < 0 && values[i] > 0);
            Assert.False(crossed, $"volant preskočil nulu medzi krokmi {i - 1} a {i}: {values[i - 1]:F4} → {values[i]:F4}");
        }
        Assert.True(values[^1] < 0, $"volant po zastavení na nule nepokračoval doľava, konečná hodnota {values[^1]:F4}");
    }

    [Fact]
    public void Shift_OnlyOnRisingEdge()
    {
        var s = new ControlShaper(Config());
        var output = new VehicleInputs();
        output.TargetGear = 0;

        // Jeden krok bez povelu nastaví pamäť hrán, potom držanie 1 s.
        Drive(s, output, new DriverCommands(), 0, Dt);
        Drive(s, output, new DriverCommands { ShiftUp = true }, 0, 1.0);

        Assert.Equal(1, output.TargetGear);
    }

    [Fact]
    public void Shift_ClampsRange()
    {
        var s = new ControlShaper(Config());
        var output = new VehicleInputs();
        output.TargetGear = 0;

        for (int i = 0; i < 10; i++)
            Press(s, output, new DriverCommands { ShiftUp = true });
        Assert.Equal(5, output.TargetGear);

        for (int i = 0; i < 10; i++)
            Press(s, output, new DriverCommands { ShiftDown = true });
        Assert.Equal(-1, output.TargetGear);
    }

    [Fact]
    public void Reset_KeepsEdgeMemory_HeldKeyDoesNotShift()
    {
        var s = new ControlShaper(Config());
        var output = new VehicleInputs();
        output.TargetGear = 0;

        Drive(s, output, new DriverCommands(), 0, Dt);
        Drive(s, output, new DriverCommands { ShiftUp = true }, 0, Dt);
        Assert.Equal(1, output.TargetGear);

        s.Reset();
        Drive(s, output, new DriverCommands { ShiftUp = true }, 0, 0.5);
        Assert.Equal(1, output.TargetGear);
    }

    [Fact]
    public void Reset_ZeroesPedalsAndSteer()
    {
        var s = new ControlShaper(Config());
        var output = new VehicleInputs();

        Drive(s, output, new DriverCommands { Throttle = 1, Brake = 1, Handbrake = 1, Steer = 1 }, 0, 0.5);
        Assert.True(output.Throttle > 0.5 && output.Brake > 0.5 && output.Handbrake > 0.5 && output.Steer > 0.5,
            "pred Reset musia byť hodnoty naplnené");

        s.Reset();
        Drive(s, output, new DriverCommands(), 0, Dt);

        Assert.InRange(output.Throttle, -1e-9, 1e-9);
        Assert.InRange(output.Brake, -1e-9, 1e-9);
        Assert.InRange(output.Handbrake, -1e-9, 1e-9);
        Assert.InRange(output.Steer, -1e-9, 1e-9);
    }

    [Fact]
    public void Starter_PassesThrough()
    {
        var s = new ControlShaper(Config());
        var output = new VehicleInputs();

        Drive(s, output, new DriverCommands { Starter = true }, 0, Dt);
        Assert.True(output.Starter);

        Drive(s, output, new DriverCommands { Starter = false }, 0, Dt);
        Assert.False(output.Starter);
    }

    [Fact]
    public void Config_InvalidRate_ThrowsWithKey()
    {
        var ex = Assert.ThrowsAny<ArgumentException>(() => Config(("keyboard.steerRate", 0)));
        Assert.Contains("keyboard.steerRate", ex.Message);
    }

    [Fact]
    public void Config_NegativeRate_ThrowsWithKey()
    {
        var ex = Assert.ThrowsAny<ArgumentException>(() => Config(("keyboard.throttleRise", -1)));
        Assert.Contains("keyboard.throttleRise", ex.Message);
    }

    [Fact]
    public void Config_SteerLimitZero_IsAccepted()
    {
        Assert.Null(Record.Exception(() => Config(("keyboard.steerLimit", 0))));
    }

    [Fact]
    public void DriverFile_AndSurfacesFile_HaveSourceOrEstimate()
    {
        AssertEveryNumericEntryHasSourceOrEstimate(DataPath("driver.json"));
        AssertEveryNumericEntryHasSourceOrEstimate(DataPath("surfaces.json"));
    }

    // Každý JSON objekt s číselným údajom musí mať neprázdne "source" alebo "estimate".
    private static void AssertEveryNumericEntryHasSourceOrEstimate(string path)
    {
        Assert.True(File.Exists(path), $"súbor {path} neexistuje");

        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var checkedEntries = new List<string>();
        var missing = new List<string>();
        Walk(doc.RootElement, "", checkedEntries, missing);

        Assert.True(checkedEntries.Count > 0, $"{path}: nenašiel sa žiadny číselný údaj");
        Assert.True(missing.Count == 0, $"{path}: bez zdroja alebo odhadu: {string.Join(", ", missing)}");
    }

    private static void Walk(JsonElement element, string path, List<string> checkedEntries, List<string> missing)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
                Walk(item, path, checkedEntries, missing);
            return;
        }
        if (element.ValueKind != JsonValueKind.Object)
            return;

        bool hasNumber = element.EnumerateObject().Any(p => p.Value.ValueKind == JsonValueKind.Number);
        if (hasNumber)
        {
            checkedEntries.Add(path);
            bool hasSource = element.EnumerateObject().Any(p =>
                (p.Name == "source" || p.Name == "estimate")
                && p.Value.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(p.Value.GetString()));
            if (!hasSource)
                missing.Add(path.Length == 0 ? "(koreň)" : path);
        }

        foreach (var property in element.EnumerateObject())
            Walk(property.Value, path.Length == 0 ? property.Name : $"{path}.{property.Name}", checkedEntries, missing);
    }
}
