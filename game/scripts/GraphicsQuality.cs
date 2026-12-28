using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;

namespace Kontraband.Game;

// Jedna úroveň kvality grafiky z game/data/quality.json. Odberatelia (SceneLook, GrassField, Undergrowth, TreeStand,
// FallingLeaves, FogPatches) ju berú v ApplyQuality. Msaa je počet vzoriek (0 vypnuté, 2 alebo 4), Ssao 0 je vypnuté a 1 až 3 nízka
// až vysoká kvalita, FogVolume 0 je bez objemovej hmly, inak veľkosť mriežky v pixeloch. Gamma je násobok grade.gamma.
public sealed record GraphicsLevel(string Id, string Label, double GrassDensity, double GrassDistance, double PlantRange,
    double TreeNear, double TreeFar, double TreeShadow, double ShadowDistance, int ShadowSize, int Msaa, double RenderScale, int MaxLines,
    int Ssao, bool Ssil, int FogVolume, bool FogPatches, bool Glow, int Leaves, double Gamma);

// Voľba kvality (kláves F3): úrovne z quality.json, aktuálna úroveň a uloženie voľby do user://grafika.json.
// Zmena vyvolá Changed. Ukladanie je vypnuté, keď savePath je null (skúška a snímka).
public sealed class GraphicsQuality
{
    public const string LevelsPath = "res://data/quality.json";
    public const string SavedPath = "user://grafika.json";
    public const string DefaultId = "medium";
    // Najmenšia mierka 3D obrazu: pod ňou by sa obraz pri veľkom okne (MaxLines) stal nečitateľným.
    public const double MinRenderScale = 0.35;
    private static readonly string[] RequiredIds = ["low", "medium", "high", "ultra"];

    private readonly IReadOnlyList<GraphicsLevel> _levels;
    private readonly string? _savePath;
    private int _index;

    public GraphicsQuality(IReadOnlyList<GraphicsLevel> levels, int index, string? savePath)
    {
        ArgumentNullException.ThrowIfNull(levels);
        if ((uint)index >= (uint)levels.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }

        _levels = levels;
        _index = index;
        _savePath = savePath;
    }

    public event Action<GraphicsLevel>? Changed;

    public GraphicsLevel Current => _levels[_index];

    // Načíta úrovne z quality.json. Chýbajúce alebo zlé pole je FormatException so slovenskou správou; štyri úrovne musia byť každá raz.
    public static IReadOnlyList<GraphicsLevel> LoadLevels(string path)
    {
        string text = Godot.FileAccess.GetFileAsString(path);
        if (string.IsNullOrEmpty(text))
        {
            throw new FormatException($"Dátový súbor {path} sa nedá prečítať ({Godot.FileAccess.GetOpenError()}).");
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(text);
        }
        catch (JsonException e)
        {
            throw new FormatException($"Dátový súbor {path} nie je platný JSON ({e.Message}).", e);
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("levels", out var items)
                || items.ValueKind != JsonValueKind.Array)
            {
                throw new FormatException($"Dátový súbor {path} nemá pole \"levels\".");
            }

            var levels = new List<GraphicsLevel>();
            foreach (var item in items.EnumerateArray())
            {
                levels.Add(ReadLevel(item, levels.Count + 1, path));
            }

            foreach (string id in RequiredIds)
            {
                if (levels.FindAll(level => level.Id == id).Count != 1)
                {
                    throw new FormatException($"Dátový súbor {path} musí mať presne jednu úroveň \"{id}\".");
                }
            }

            return levels;
        }
    }

    // Uloženú voľbu načíta z user://grafika.json. Chýbajúci, poškodený alebo neznámy súbor dá strednú kvalitu.
    public static int LoadChoice(string? savePath, IReadOnlyList<GraphicsLevel> levels)
    {
        ArgumentNullException.ThrowIfNull(levels);
        int medium = IndexOf(levels, DefaultId);
        if (medium < 0)
        {
            throw new ArgumentException($"Úrovne nemajú úroveň \"{DefaultId}\".", nameof(levels));
        }

        if (savePath is null || !Godot.FileAccess.FileExists(savePath))
        {
            return medium;
        }

        try
        {
            using var document = JsonDocument.Parse(Godot.FileAccess.GetFileAsString(savePath));
            if (document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("level", out var value)
                && value.ValueKind == JsonValueKind.String)
            {
                int index = IndexOf(levels, value.GetString() ?? "");
                if (index >= 0)
                {
                    return index;
                }
            }
        }
        catch (JsonException)
        {
            GD.PushWarning($"Uložená voľba grafiky {savePath} je poškodená, používa sa stredná kvalita.");
        }

        return medium;
    }

    // Poradie úrovne v zozname podľa id, −1 ak chýba.
    public static int IndexOf(IReadOnlyList<GraphicsLevel> levels, string id)
    {
        for (int i = 0; i < levels.Count; i++)
        {
            if (levels[i].Id == id)
            {
                return i;
            }
        }

        return -1;
    }

    // Mierka 3D obrazu (1 = bez zmeny): menšia z mierky úrovne a MaxLines delené výškou okna, najmenej MinRenderScale.
    // MaxLines 0 nemá strop. Obraz sa tak pri väčšom okne neráta na viac riadkov, než zvládne úroveň.
    public static float RenderScaleFor(GraphicsLevel level, int windowHeight)
    {
        double scale = level.RenderScale;
        if (level.MaxLines > 0)
        {
            scale = Math.Min(scale, level.MaxLines / (double)Math.Max(windowHeight, 1));
        }

        return (float)Math.Clamp(scale, MinRenderScale, 1);
    }

    // Prepne na ďalšiu úroveň (za poslednou je prvá), uloží voľbu a vyvolá Changed. Vráti false, ak sa voľbu nepodarilo uložiť.
    public bool Next()
    {
        _index = (_index + 1) % _levels.Count;
        bool saved = Save();
        Changed?.Invoke(Current);
        return saved;
    }

    private bool Save()
    {
        if (_savePath is null)
        {
            return true;
        }

        var file = Godot.FileAccess.Open(_savePath, Godot.FileAccess.ModeFlags.Write);
        if (file is null)
        {
            GD.PushWarning($"Voľbu grafiky sa nepodarilo uložiť do {_savePath} ({Godot.FileAccess.GetOpenError()}).");
            return false;
        }

        file.StoreString(JsonSerializer.Serialize(new Dictionary<string, string> { ["level"] = Current.Id }));
        file.Close();
        return true;
    }

    private static GraphicsLevel ReadLevel(JsonElement item, int position, string path)
    {
        string where = $"Dátový súbor {path}, úroveň č. {position}";
        if (item.ValueKind != JsonValueKind.Object)
        {
            throw new FormatException($"{where} nie je objekt.");
        }

        int msaa = Whole(item, "msaa", where);
        if (msaa != 0 && msaa != 2 && msaa != 4)
        {
            throw new FormatException($"{where}: pole \"msaa\" má byť 0, 2 alebo 4.");
        }

        int ssao = Whole(item, "ssao", where);
        if (ssao < 0 || ssao > 3)
        {
            throw new FormatException($"{where}: pole \"ssao\" má byť od 0 do 3.");
        }

        double renderScale = Number(item, "renderScale", where);
        if (renderScale <= 0 || renderScale > 1)
        {
            throw new FormatException($"{where}: pole \"renderScale\" má byť väčšie než 0 a najviac 1.");
        }

        double gamma = Number(item, "gamma", where);
        if (gamma <= 0)
        {
            throw new FormatException($"{where}: pole \"gamma\" má byť kladné.");
        }

        int leaves = Whole(item, "leaves", where);
        if (leaves < 1)
        {
            throw new FormatException($"{where}: pole \"leaves\" má byť aspoň 1.");
        }

        double treeNear = NonNegative(item, "treeNear", where);
        if (treeNear <= 0)
        {
            throw new FormatException($"{where}: pole \"treeNear\" má byť väčšie než 0.");
        }

        double treeFar = NonNegative(item, "treeFar", where);
        if (treeFar <= treeNear)
        {
            throw new FormatException($"{where}: pole \"treeFar\" má byť väčšie než \"treeNear\".");
        }

        double treeShadow = NonNegative(item, "treeShadow", where);
        if (treeShadow <= 0)
        {
            throw new FormatException($"{where}: pole \"treeShadow\" má byť väčšie než 0.");
        }

        int shadowSize = NonNegativeWhole(item, "shadowSize", where);
        if (shadowSize < 256 || shadowSize > 8192 || (shadowSize & (shadowSize - 1)) != 0)
        {
            throw new FormatException($"{where}: pole \"shadowSize\" má byť mocnina dvoch od 256 do 8192.");
        }

        int fogVolume = NonNegativeWhole(item, "fogVolume", where);
        if (fogVolume != 0 && (fogVolume < 16 || fogVolume > 256))
        {
            throw new FormatException($"{where}: pole \"fogVolume\" má byť 0 alebo od 16 do 256.");
        }

        return new GraphicsLevel(
            Text(item, "id", where),
            Text(item, "label", where),
            NonNegative(item, "grassDensity", where),
            NonNegative(item, "grassDistance", where),
            NonNegative(item, "plantRange", where),
            treeNear,
            treeFar,
            treeShadow,
            NonNegative(item, "shadowDistance", where),
            shadowSize,
            msaa,
            renderScale,
            NonNegativeWhole(item, "maxLines", where),
            ssao,
            Flag(item, "ssil", where),
            fogVolume,
            Flag(item, "fogPatches", where),
            Flag(item, "glow", where),
            leaves,
            gamma);
    }

    private static JsonElement Field(JsonElement item, string name, string where) =>
        item.TryGetProperty(name, out var value) ? value : throw new FormatException($"{where} chýba pole \"{name}\".");

    private static string Text(JsonElement item, string name, string where)
    {
        var value = Field(item, name, where);
        return value.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(value.GetString())
            ? value.GetString()!
            : throw new FormatException($"{where}: pole \"{name}\" nie je text.");
    }

    private static double Number(JsonElement item, string name, string where)
    {
        var value = Field(item, name, where);
        return value.ValueKind == JsonValueKind.Number
            ? value.GetDouble()
            : throw new FormatException($"{where}: pole \"{name}\" nie je číslo.");
    }

    private static double NonNegative(JsonElement item, string name, string where)
    {
        double number = Number(item, name, where);
        return number >= 0 ? number : throw new FormatException($"{where}: pole \"{name}\" je záporné.");
    }

    private static int Whole(JsonElement item, string name, string where)
    {
        var value = Field(item, name, where);
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number)
            ? number
            : throw new FormatException($"{where}: pole \"{name}\" nie je celé číslo.");
    }

    private static int NonNegativeWhole(JsonElement item, string name, string where)
    {
        int number = Whole(item, name, where);
        return number >= 0 ? number : throw new FormatException($"{where}: pole \"{name}\" je záporné.");
    }

    private static bool Flag(JsonElement item, string name, string where)
    {
        var value = Field(item, name, where);
        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => throw new FormatException($"{where}: pole \"{name}\" nie je áno alebo nie (true alebo false)."),
        };
    }
}
