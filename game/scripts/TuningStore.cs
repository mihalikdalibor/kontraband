using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using Godot;
using Kontraband.Physics;

namespace Kontraband.Game;

// Ladenie za jazdy: drží štyri dátové súbory (auto, vodič, povrchy, vzhľad) a ich pôvodné hodnoty. Zmena sa najprv zloží
// do konfigurácie a až potom sa zapíše; chybná hodnota sa vráti späť a hláška ostane v Status. Do auta sa zmeny prenesú
// v najbližšom kroku sveta (ApplyPending), lebo zmena výšky ťažiska posúva teleso v Jolte. Vzhľad nič neskladá,
// SceneLook číta svoje hodnoty priamo pri každom Apply.
public sealed class TuningStore
{
    public const string VehicleSection = "sedan14";
    public const string DriverSection = "driver";
    public const string SurfaceSection = "surfaces";
    public const string LookSection = "look";
    public const string SavedFileName = "ladenie.json";
    public const string SelfTestFileName = "ladenie-test.json";

    private static readonly string[] Sections = [VehicleSection, DriverSection, SurfaceSection, LookSection];
    // Rozsahy zorného uhla (°). Súčet so pridaním pri rýchlosti môže byť až 160°, kamera ho ohraničí na 150°.
    private const int CameraFovMin = 30;
    private const int CameraFovMax = 120;
    private const int CameraFovSpeedGainMax = 40;

    private readonly ParamSet _vehicle;
    private readonly ParamSet _driver;
    private readonly ParamSet _surfaces;
    private readonly ParamSet _look;
    private readonly string? _fileName;
    private readonly List<TuningEntry> _entries = new();
    private readonly Dictionary<(string Section, string Key), TuningEntry> _byKey = new();
    private bool _vehicleDirty;
    private bool _controlsDirty;
    private bool _surfacesDirty;

    // Súbor je relatívny k user://; null znamená, že ukladanie a načítanie sú vypnuté (--shot).
    public TuningStore(ParamSet vehicle, ParamSet driver, ParamSet surfaces, ParamSet look, string? fileName)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        ArgumentNullException.ThrowIfNull(driver);
        ArgumentNullException.ThrowIfNull(surfaces);
        ArgumentNullException.ThrowIfNull(look);
        _vehicle = vehicle;
        _driver = driver;
        _surfaces = surfaces;
        _look = look;
        _fileName = fileName;
        Config = VehicleConfig.From(vehicle);
        Controls = ControlConfig.From(driver);
        Soil = SoilConfig.From(surfaces);
        AddEntries(VehicleSection, vehicle);
        AddEntries(DriverSection, driver);
        AddEntries(SurfaceSection, surfaces);
        AddEntries(LookSection, look);
    }

    public VehicleConfig Config { get; private set; }

    public ControlConfig Controls { get; private set; }

    // Zem a povrchy; overené pri každej zmene, takže ApplyPending ju môže bez kontroly poslať do zeme.
    public SoilConfig Soil { get; private set; }

    // Vzhľad (look.json); hodnoty číta SceneLook.Apply, ktoré Main volá po každej zmene.
    public ParamSet Look => _look;

    public IReadOnlyList<TuningEntry> Entries => _entries;

    public string? SavePath => _fileName is null ? null : "user://" + _fileName;

    public string Status { get; private set; } = "";

    public bool StatusIsError { get; private set; }

    // Rastie pri každej prijatej zmene, obnovení a načítaní; panel podľa neho prekreslí hodnoty.
    public int Version { get; private set; }

    public int ChangedCount
    {
        get
        {
            int count = 0;
            foreach (var entry in _entries)
            {
                if (entry.Changed)
                {
                    count++;
                }
            }

            return count;
        }
    }

    public TuningEntry Find(string section, string key) =>
        _byKey.TryGetValue((section, key), out var entry)
            ? entry
            : throw new KeyNotFoundException($"Neznámy parameter \"{key}\" v časti \"{section}\".");

    // Vráti null, ak sa zmena prijala, inak text chyby. Pri chybe ostane stará hodnota.
    public string? Set(string section, string key, double value)
    {
        var entry = Find(section, key);
        if (entry.Value == value)
        {
            return null;
        }

        string? error = TryApply(entry, value);
        if (error is null)
        {
            Version++;
            SetStatus($"Zmenených hodnôt: {ChangedCount}.", false);
        }
        else
        {
            SetStatus(error, true);
        }

        return error;
    }

    // Hlásenie z panela (napr. text, ktorý nie je číslo); zobrazí sa v tom istom riadku stavu ako ostatné hlásenia.
    public void Report(string text, bool isError) => SetStatus(text, isError);

    // Volá sa z _PhysicsProcess pred autom, takže sa zmeny nedostanú do Jolt mimo kroku sveta.
    public void ApplyPending(CarBody car, DeformableGround ground)
    {
        if (_vehicleDirty)
        {
            _vehicleDirty = false;
            car.ApplyConfig(Config);
        }

        if (_controlsDirty)
        {
            _controlsDirty = false;
            car.Shaper.Configure(Controls);
        }

        if (_surfacesDirty)
        {
            _surfacesDirty = false;
            ground.Configure(Soil);
        }
    }

    // Vráti všetky pôvodné hodnoty a zmaže uložené ladenie.
    public void ResetAll()
    {
        foreach (var entry in _entries)
        {
            ParamsOf(entry.Section)[entry.Key] = entry.Original;
        }

        Config = VehicleConfig.From(_vehicle);
        Controls = ControlConfig.From(_driver);
        Soil = SoilConfig.From(_surfaces);
        _vehicleDirty = true;
        _controlsDirty = true;
        _surfacesDirty = true;
        DeleteSaved();
        Version++;
        SetStatus("Pôvodné hodnoty sú obnovené.", false);
    }

    // Zapíše iba zmenené hodnoty, rozdelené podľa dátových súborov.
    public bool Save()
    {
        if (_fileName is null)
        {
            SetStatus("Ukladanie je v tejto skúške vypnuté.", true);
            return false;
        }

        var sections = new Dictionary<string, Dictionary<string, double>>();
        foreach (var section in Sections)
        {
            sections[section] = new Dictionary<string, double>();
        }

        int changed = 0;
        foreach (var entry in _entries)
        {
            if (entry.Changed)
            {
                sections[entry.Section][entry.Key] = entry.Value;
                changed++;
            }
        }

        string json = JsonSerializer.Serialize(sections, new JsonSerializerOptions { WriteIndented = true });
        var file = Godot.FileAccess.Open("user://" + _fileName, Godot.FileAccess.ModeFlags.Write);
        if (file is null)
        {
            SetStatus($"Ladenie sa nedá uložiť ({Godot.FileAccess.GetOpenError()}).", true);
            return false;
        }

        file.StoreString(json);
        file.Close();
        SetStatus($"Uložené zmeny: {changed}, súbor {_fileName}.", false);
        return true;
    }

    // Načíta uložené ladenie. Poškodený súbor dá iba varovanie a nechá pôvodné hodnoty; zlý riadok sa preskočí.
    // Vracia true, ak sa súbor podarilo prečítať ako JSON objekt.
    public bool Load()
    {
        if (_fileName is null)
        {
            return false;
        }

        string path = "user://" + _fileName;
        if (!Godot.FileAccess.FileExists(path))
        {
            return false;
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(Godot.FileAccess.GetFileAsString(path));
        }
        catch (JsonException)
        {
            return Warn("uložené ladenie je poškodené, používajú sa pôvodné hodnoty.");
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return Warn("uložené ladenie nemá správny tvar, používajú sa pôvodné hodnoty.");
            }

            var assignments = new List<Assignment>();
            var problems = new List<string>();
            foreach (var sectionProperty in document.RootElement.EnumerateObject())
            {
                if (Array.IndexOf(Sections, sectionProperty.Name) < 0 || sectionProperty.Value.ValueKind != JsonValueKind.Object)
                {
                    problems.Add($"neznáma časť \"{sectionProperty.Name}\"");
                    continue;
                }

                foreach (var property in sectionProperty.Value.EnumerateObject())
                {
                    if (!_byKey.ContainsKey((sectionProperty.Name, property.Name)))
                    {
                        problems.Add($"neznámy parameter \"{property.Name}\"");
                        continue;
                    }

                    if (property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetDouble(out double number))
                    {
                        problems.Add($"hodnota \"{property.Name}\" nie je číslo");
                        continue;
                    }

                    assignments.Add(new Assignment(sectionProperty.Name, property.Name, number));
                }
            }

            // Hodnoty na sebe závisia (tlmenie dorazu a nezavesená hmotnosť), preto sa najprv overí celý súbor naraz.
            // Až ak to neprejde, skúšajú sa po jednej, a to opakovane, kým niečo ďalšie prejde.
            int applied = assignments.Count;
            if (!TryApplyTogether(assignments))
            {
                applied = ApplyOneByOne(assignments, problems);
            }

            Version++;
            foreach (var problem in problems)
            {
                GD.PushWarning($"Ladenie: {problem}");
            }

            SetStatus($"Načítané hodnoty: {applied}, preskočené: {problems.Count}.", problems.Count > 0);
            return true;
        }
    }

    // Zmaže uložený súbor; v skúške sa maže testovací súbor, takže hra ostane bez zvyškov.
    public void DeleteSaved()
    {
        if (_fileName is null || !Godot.FileAccess.FileExists("user://" + _fileName))
        {
            return;
        }

        var directory = Godot.DirAccess.Open("user://");
        if (directory is null || directory.Remove(_fileName) != Error.Ok)
        {
            SetStatus("Uložené ladenie sa nepodarilo zmazať.", true);
        }
    }

    private void AddEntries(string section, ParamSet set)
    {
        foreach (var info in set.All)
        {
            var entry = new TuningEntry(section, set, info);
            _entries.Add(entry);
            _byKey[(section, info.Key)] = entry;
        }
    }

    private string? TryApply(TuningEntry entry, double value)
    {
        var set = ParamsOf(entry.Section);
        double previous = entry.Value;
        try
        {
            CheckValue(entry, value);
            set[entry.Key] = value;
            Rebuild(entry.Section);
            return null;
        }
        catch (ArgumentException e)
        {
            set[entry.Key] = previous;
            return e.Message;
        }
    }

    // Všetky hodnoty naraz: nastavia sa, overia a konfigurácie sa zložia po jednom. Pri chybe sa všetko vráti na pôvodné.
    private bool TryApplyTogether(List<Assignment> assignments)
    {
        var previous = new List<(Assignment Item, double Value)>();
        foreach (var item in assignments)
        {
            previous.Add((item, ParamsOf(item.Section)[item.Key]));
        }

        try
        {
            foreach (var item in assignments)
            {
                CheckValue(Find(item.Section, item.Key), item.Value);
                ParamsOf(item.Section)[item.Key] = item.Value;
            }

            var sections = new HashSet<string>();
            foreach (var item in assignments)
            {
                sections.Add(item.Section);
            }

            var config = sections.Contains(VehicleSection) ? VehicleConfig.From(_vehicle) : null;
            var controls = sections.Contains(DriverSection) ? ControlConfig.From(_driver) : null;
            var soil = sections.Contains(SurfaceSection) ? SoilConfig.From(_surfaces) : null;
            if (config is not null)
            {
                Config = config;
                _vehicleDirty = true;
            }

            if (controls is not null)
            {
                Controls = controls;
                _controlsDirty = true;
            }

            if (soil is not null)
            {
                Soil = soil;
                _surfacesDirty = true;
            }

            return true;
        }
        catch (ArgumentException)
        {
            foreach (var (item, value) in previous)
            {
                ParamsOf(item.Section)[item.Key] = value;
            }

            return false;
        }
    }

    // Po jednej hodnote v poradí súboru. Odmietnuté sa skúšajú znova, kým prechod niečo prijme; vracia počet prijatých
    // a chyby posledných pokusov pridá do problems.
    private int ApplyOneByOne(List<Assignment> assignments, List<string> problems)
    {
        var pending = new List<(Assignment Item, string Error)>();
        foreach (var item in assignments)
        {
            pending.Add((item, string.Empty));
        }

        int accepted = 0;
        bool progress;
        do
        {
            progress = false;
            for (int i = 0; i < pending.Count; i++)
            {
                var item = pending[i].Item;
                string? error = TryApply(Find(item.Section, item.Key), item.Value);
                if (error is null)
                {
                    pending.RemoveAt(i--);
                    accepted++;
                    progress = true;
                }
                else
                {
                    pending[i] = (item, error);
                }
            }
        }
        while (progress && pending.Count > 0);

        foreach (var rejected in pending)
        {
            problems.Add(rejected.Error);
        }

        return accepted;
    }

    // Nová konfigurácia sa priradí až po úspešnom zložení; pri chybe sa zavolá TryApply s predošlou hodnotou.
    private void Rebuild(string section)
    {
        switch (section)
        {
            case VehicleSection:
                Config = VehicleConfig.From(_vehicle);
                _vehicleDirty = true;
                break;
            case DriverSection:
                Controls = ControlConfig.From(_driver);
                _controlsDirty = true;
                break;
            case LookSection:
                break;
            default:
                Soil = SoilConfig.From(_surfaces);
                _surfacesDirty = true;
                break;
        }
    }

    // Pravidlá nad rámec konfigurácií: kamera, zvuk a trenie majú vlastné rozsahy, prepínače sú 0 alebo 1 a ostatné
    // parametre smú byť najviac 10-násobok pôvodnej hodnoty (pri pôvodnej 0 najviac 1000), inak by zlý zápis
    // (napr. 1e13 kg) rozbil fyziku skôr, než sa dá vrátiť späť. Pri kladnej pôvodnej hodnote je záporné číslo mimo rozsah.
    private static void CheckValue(TuningEntry entry, double value)
    {
        string key = entry.Key;
        if (!double.IsFinite(value))
        {
            throw Invalid(key, "musí byť konečné číslo");
        }

        switch (key)
        {
            case "camera.distance":
                CheckRange(entry, value, 2, 15);
                break;
            case "camera.height":
                CheckRange(entry, value, 0.5, 10);
                break;
            case "camera.followRate":
            case "camera.lookRate":
                CheckRange(entry, value, 0.5, 30);
                break;
            case "camera.fov":
                if (value < CameraFovMin || value > CameraFovMax)
                {
                    throw Invalid(key, $"musí byť v rozsahu {CameraFovMin} až {CameraFovMax}");
                }

                break;
            case "camera.fovSpeedGain":
                if (value < 0 || value > CameraFovSpeedGainMax)
                {
                    throw Invalid(key, $"musí byť v rozsahu 0 až {CameraFovSpeedGainMax}");
                }

                break;
            case "audio.engineVolume":
            case "audio.tyreVolume":
                CheckRange(entry, value, 0, 1);
                break;
            case "audio.muffler":
                // Pod 200 Hz zvuk motora takmer zmizne, nad 8 kHz tlmič nič netlmí.
                CheckRange(entry, value, 200, 8000);
                break;
            case "mass.cargo":
                CheckRange(entry, value, 0, 1000);
                break;
            case "abs.enabled":
            case "keyboard.steerLimit":
                CheckRange(entry, value, 0, 1);
                break;
            case "susp.antiDiveFront":
            case "susp.antiLiftRear":
                // Tangens uhla bočného závesu: 1 je 45°, nad tým by náprava namiesto tlmenia nakláňania zdvíhala auto.
                CheckRange(entry, value, 0, 1);
                break;
            case "tyre.pressure":
            case "tyre.pressureNominal":
                CheckRange(entry, value, 0.5, 3);
                break;
            case "winch.range":
                CheckRange(entry, value, 1, 50);
                break;
            case "service.pressureRate":
                CheckRange(entry, value, 0.05, 2);
                break;
            case "tree.strength":
                // Kotva musí mať kladnú pevnosť, inak by navijak nepripol; najviac desaťnásobok pôvodnej hodnoty.
                CheckRange(entry, value, 1, 10 * entry.Original);
                break;
            case "soil.moistureOffset":
                CheckRange(entry, value, -1, 1);
                break;
            // Trenie dreva a kameňa je násobok trenia pneumatiky, ako trenie povrchov: 0 až 2.
            case "obstacle.wood":
            case "obstacle.stone":
                CheckRange(entry, value, 0, 2);
                break;
            // Vzhľad: výška slnka v stupňoch, mäkkosť tieňov ako násobok rozmazania, hmla (začiatok a koniec v metroch,
            // krivka a najväčšia sýtosť bez jednotky), expozícia, úprava farieb a krivka obrazu, dohľad trávy v metroch.
            case "sun.elevation":
                CheckRange(entry, value, 5, 90);
                break;
            case "sun.softness":
                CheckRange(entry, value, 0, 10);
                break;
            case "fog.opacity":
                CheckRange(entry, value, 0, 1);
                break;
            // Hustota hmly v pásoch ako násobok, 0 vypne pásy, 3 je najhustejšie.
            case "fog.patches":
                CheckRange(entry, value, 0, 3);
                break;
            case "fog.begin":
                CheckRange(entry, value, 0, 100);
                break;
            case "fog.end":
                CheckRange(entry, value, 5, 500);
                break;
            case "fog.curve":
                CheckRange(entry, value, 0.1, 4);
                break;
            case "grade.black":
                CheckRange(entry, value, 0, 0.4);
                break;
            case "grade.white":
                CheckRange(entry, value, 0.3, 1);
                break;
            case "grade.gamma":
                CheckRange(entry, value, 0.3, 3);
                break;
            case "exposure":
                CheckRange(entry, value, 0.1, 5);
                break;
            case "colour.saturation":
            case "colour.contrast":
            case "grass.density":
                CheckRange(entry, value, 0, 2);
                break;
            case "grass.distance":
                CheckRange(entry, value, 10, 80);
                break;
            // Vietor: sila v metroch za sekundu, poryvy ako pomer (0 bez poryvov, 1 až na nulu a dvojnásobok), smer v stupňoch.
            case "wind.speed":
                CheckRange(entry, value, 0, 25);
                break;
            case "wind.gust":
                CheckRange(entry, value, 0, 1);
                break;
            case "wind.direction":
                CheckRange(entry, value, 0, 360);
                break;
            default:
                // Súčinitele trenia povrchov; uhly zeme (soil.frictionAngle…) sú iné veličiny a stráži ich SoilConfig.
                if (entry.Section == SurfaceSection && (key.EndsWith(".friction") || key.EndsWith(".frictionWet")))
                {
                    CheckRange(entry, value, 0, 2);
                }
                else
                {
                    double limit = entry.Original == 0 ? 1000 : 10 * Math.Abs(entry.Original);
                    if (entry.Original < 0)
                    {
                        CheckRange(entry, value, -limit, 0);
                    }
                    else
                    {
                        CheckRange(entry, value, 0, limit);
                    }
                }

                break;
        }
    }

    private static void CheckRange(TuningEntry entry, double value, double min, double max)
    {
        if (value < min || value > max)
        {
            string name = string.IsNullOrWhiteSpace(entry.Label) ? entry.Key : entry.Label;
            throw Invalid(entry.Key, $"{name}: povolené je {Number(min)} až {Number(max)}");
        }
    }

    // Desatinná čiarka ako v slovenskej hláške; nevypisuje exponenciálny zápis pri veľkých hraniciach.
    private static string Number(double value) =>
        value.ToString("0.###############", CultureInfo.InvariantCulture).Replace('.', ',');

    private ParamSet ParamsOf(string section) => section switch
    {
        VehicleSection => _vehicle,
        DriverSection => _driver,
        LookSection => _look,
        _ => _surfaces,
    };

    private void SetStatus(string text, bool isError)
    {
        Status = text;
        StatusIsError = isError;
    }

    private bool Warn(string message)
    {
        GD.PushWarning($"Ladenie: {message}");
        SetStatus(message, true);
        return false;
    }

    private static ArgumentException Invalid(string key, string reason) =>
        new($"Neplatná hodnota \"{key}\": {reason}.");

    private readonly record struct Assignment(string Section, string Key, double Value);
}

// Jeden riadok ladenia: číselný parameter dátového súboru s pôvodnou hodnotou, zdrojom alebo odhadom.
public sealed class TuningEntry
{
    private readonly ParamSet _params;

    internal TuningEntry(string section, ParamSet set, ParamInfo info)
    {
        Section = section;
        Key = info.Key;
        Label = info.Label;
        Unit = info.Unit;
        Source = info.Source;
        Estimate = info.Estimate;
        Original = info.Value;
        _params = set;
    }

    public string Section { get; }

    public string Key { get; }

    public string Label { get; }

    public string Unit { get; }

    public string? Source { get; }

    public string? Estimate { get; }

    public double Original { get; }

    public double Value => _params[Key];

    public bool Changed => Value != Original;
}
