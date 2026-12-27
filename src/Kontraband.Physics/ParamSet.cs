using System.Text.Json;

namespace Kontraband.Physics;

public sealed record ParamInfo(string Key, string Label, double Value, string Unit, string? Source, string? Estimate);

public sealed class ParamSet
{
    private readonly List<string> _order = new();
    private readonly Dictionary<string, ParamInfo> _params = new();
    private readonly Dictionary<string, IReadOnlyList<(double X, double Y)>> _tables = new();

    private ParamSet()
    {
    }

    public static ParamSet Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new FormatException("Koreň dátového súboru musí byť objekt.");
        }

        if (!root.TryGetProperty("params", out var paramsElement) || paramsElement.ValueKind != JsonValueKind.Object)
        {
            throw new FormatException("Chýba objekt \"params\".");
        }

        var set = new ParamSet();
        foreach (var property in paramsElement.EnumerateObject())
        {
            set.AddParam(property.Name, property.Value);
        }

        if (root.TryGetProperty("tables", out var tablesElement))
        {
            if (tablesElement.ValueKind != JsonValueKind.Object)
            {
                throw new FormatException("Pole \"tables\" musí byť objekt.");
            }

            foreach (var property in tablesElement.EnumerateObject())
            {
                if (set._tables.ContainsKey(property.Name))
                {
                    throw new FormatException($"Tabuľka \"{property.Name}\" je v súbore dvakrát.");
                }

                set._tables[property.Name] = ReadTable(property.Name, property.Value);
            }
        }

        return set;
    }

    public double this[string key]
    {
        get => Find(key).Value;
        set
        {
            var info = Find(key);
            if (!double.IsFinite(value))
            {
                throw new ArgumentException($"Hodnota \"{key}\" musí byť konečné číslo.", nameof(value));
            }

            _params[key] = info with { Value = value };
        }
    }

    public IReadOnlyList<ParamInfo> All => _order.Select(key => _params[key]).ToList();

    public IReadOnlyList<(double X, double Y)> Table(string key) =>
        _tables.TryGetValue(key, out var points) ? points : throw new KeyNotFoundException($"Neznáma tabuľka \"{key}\".");

    private ParamInfo Find(string key) =>
        _params.TryGetValue(key, out var info) ? info : throw new KeyNotFoundException($"Neznámy parameter \"{key}\".");

    private void AddParam(string key, JsonElement element)
    {
        if (_params.ContainsKey(key))
        {
            throw new FormatException($"Parameter \"{key}\" je v súbore dvakrát.");
        }

        if (element.ValueKind != JsonValueKind.Object)
        {
            throw Malformed(key, "chýba objekt s hodnotou");
        }

        if (!element.TryGetProperty("value", out var valueElement) || !valueElement.TryGetDouble(out var value) || !double.IsFinite(value))
        {
            throw Malformed(key, "chýba číselná hodnota \"value\"");
        }

        var label = ReadString(element, "label") ?? "";
        var unit = ReadString(element, "unit") ?? throw Malformed(key, "chýba textová \"unit\"");
        var source = ReadString(element, "source");
        var estimate = ReadString(element, "estimate");
        if (source is null && estimate is null)
        {
            throw Malformed(key, "chýba \"source\" aj \"estimate\"");
        }

        _order.Add(key);
        _params[key] = new ParamInfo(key, label, value, unit, source, estimate);
    }

    private static IReadOnlyList<(double X, double Y)> ReadTable(string key, JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty("points", out var points) || points.ValueKind != JsonValueKind.Array)
        {
            throw new FormatException($"Tabuľka \"{key}\": chýba pole \"points\".");
        }

        var list = new List<(double X, double Y)>();
        foreach (var point in points.EnumerateArray())
        {
            if (point.ValueKind != JsonValueKind.Array || point.GetArrayLength() != 2 || !point[0].TryGetDouble(out var x) || !point[1].TryGetDouble(out var y))
            {
                throw new FormatException($"Tabuľka \"{key}\": bod musí byť dvojica čísel.");
            }

            list.Add((x, y));
        }

        return list.AsReadOnly();
    }

    private static string? ReadString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static FormatException Malformed(string key, string reason) =>
        new($"Parameter \"{key}\": {reason}.");
}
