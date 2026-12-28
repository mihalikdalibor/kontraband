using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Kontraband.Physics;

namespace Kontraband.Game;

// Skúšky vzhľadu: look.json, hmla v ladení, klávesa L, špina na aute, podrast, tráva a stromy. V --headless nie sú svetlá,
// tráva ani obraz, takže sa overujú dáta a stav, nie obrázok.
public partial class SelfTest
{
    // Špina: po 8 s plného plynu na stanici 10 má zóna predného kolesa nad 0.3 a karoséria nad 0.1.
    private const double DirtSeconds = 8;
    private const double DirtWheelLimit = 0.3;
    private const double DirtBodyLimit = 0.1;
    // Sýtosť hmly (0 až 1), ktorou sa skúša zmena v ladení; pôvodná sa potom vráti.
    private const double TestFogOpacity = 0.5;
    // Hustota pásov hmly, ktorou sa skúša zmena v ladení (fog.patches), a najmenší dohľad trávy (m) na každej úrovni.
    private const double TestFogPatches = 1.5;
    private const double GrassReachLimit = 40;
    // Testovací súbor voľby grafiky (user://), ktorý skúška po sebe zmaže.
    private const string QualityTestFile = "skuska-grafika.json";
    // Pevné veci podrastu: najmenší odstup od osi cesty (m) a váha lúky, nad ktorou je miesto na lúke (ako v Undergrowth).
    private const double SolidRoadClearance = 4.5;
    private const double MeadowLimit = 0.5;
    // Miesta pozdĺž lesnej cesty (z v m), ďaleko od blatových úsekov; meria sa v stope kolies.
    private static readonly double[] TrackZ = [170, 120, 95, 70, 25, -5, -50, -100, -150, -180];

    // Look.json: každý parameter má názov a zdroj alebo odhad a každý kľúč, ktorý čítajú SceneLook, Wind a FogPatches,
    // v súbore je.
    private void LookParams()
    {
        var look = Tuning.Look;
        var unnamed = look.All
            .Where(p => string.IsNullOrWhiteSpace(p.Label) || (p.Source is null && p.Estimate is null))
            .Select(p => p.Key)
            .ToList();
        var missing = SceneLook.ReadKeys.Concat(Wind.ReadKeys).Concat(FogPatches.ReadKeys)
            .Where(key => !look.All.Any(p => p.Key == key)).ToList();
        Check(unnamed.Count == 0 && missing.Count == 0, "Vzhľad: look.json",
            $"parametrov {look.All.Count}, bez názvu alebo zdroja a odhadu: {Names(unnamed)}, kľúče SceneLook a vetra chýbajúce v súbore: {Names(missing)}");
    }

    private static string Names(List<string> names) => names.Count == 0 ? "žiadne" : string.Join(", ", names);

    // Ladenie uložené starou verziou sa načíta: zrušené kľúče (fog.lowDensity a stará fog.density, ktorej význam je iný)
    // sa preskočia s hlásením a ostatné hodnoty sa použijú; chýbajúci kľúč (sun.specular) ostane na pôvodnej hodnote.
    private void OldLookSave()
    {
        var store = Tuning;
        var energy = store.Find(TuningStore.LookSection, "sun.energy");
        var specular = store.Find(TuningStore.LookSection, "sun.specular");
        var opacity = store.Find(TuningStore.LookSection, "fog.opacity");
        double originalSpecular = specular.Original;
        double originalOpacity = opacity.Original;
        var file = Godot.FileAccess.Open(store.SavePath!, Godot.FileAccess.ModeFlags.Write);
        file.StoreString("{ \"look\": { \"sun.energy\": 0.6, \"fog.lowDensity\": 0.05, \"fog.density\": 0.05 } }");
        file.Close();
        bool loaded = store.Load();
        bool skipped = store.StatusIsError && store.Status.Contains("preskočené: 2", StringComparison.Ordinal);
        Check(loaded && skipped && energy.Value == 0.6 && specular.Value == originalSpecular && opacity.Value == originalOpacity,
            "Vzhľad: starý súbor ladenia",
            $"načítané {loaded}, preskočené zrušené kľúče {skipped} (hlásenie má byť chyba s \"preskočené: 2\"), sila slnka {energy.Value:F2} (má byť 0.60), lesk {specular.Value:F2} (má zostať {originalSpecular:F2}), sýtosť hmly {opacity.Value:F2} (má zostať {originalOpacity:F2}), stav: {store.Status}");
        store.ResetAll();
    }

    // Sýtosť hmly v ladení: zmena sa prejaví v Tuning.Look a zvýši Tuning.Version, podľa ktorej Main prenesie vzhľad do prostredia.
    private void FogTuning()
    {
        var store = Tuning;
        var fog = store.Find(TuningStore.LookSection, "fog.opacity");
        double original = fog.Original;
        int version = store.Version;
        string? error = store.Set(TuningStore.LookSection, "fog.opacity", TestFogOpacity);
        bool raised = store.Version > version;
        double read = store.Look["fog.opacity"];
        Check(error is null && raised && read == TestFogOpacity, "Vzhľad: sýtosť hmly v ladení",
            $"chyba: {error ?? "žiadna"}, verzia ladenia {version} → {store.Version} (má sa zvýšiť), v Tuning.Look {read:F3} (má byť {TestFogOpacity:F3})");
        store.Set(TuningStore.LookSection, "fog.opacity", original);
    }

    // Hustota pásov hmly v ladení: nová hodnota sa dostane do Tuning.Look a v okne aj do uniformy patch_density. V --headless
    // sa hmla v pásoch nevytvára, takže sa overuje iba hodnota v ladení. Pôvodná sa potom vráti.
    private IEnumerator FogPatchesTuning()
    {
        var store = Tuning;
        double original = store.Find(TuningStore.LookSection, "fog.patches").Original;
        string? error = store.Set(TuningStore.LookSection, "fog.patches", TestFogPatches);
        double read = store.Look["fog.patches"];
        yield return Wait(0.1);

        var fog = _main.GetChildren().OfType<FogPatches>().FirstOrDefault();
        double shader = fog?.Material is ShaderMaterial material ? (float)material.GetShaderParameter("patch_density") : double.NaN;
        bool reached = fog is null || Math.Abs(shader - TestFogPatches) < 1e-6;
        Check(error is null && read == TestFogPatches && reached, "Vzhľad: hustota hmly v pásoch v ladení",
            $"chyba: {error ?? "žiadna"}, v Tuning.Look {read:F2} (má byť {TestFogPatches:F2}), uniforma patch_density {(fog is null ? "nie je (--headless)" : shader.ToString("F2"))} (má byť {TestFogPatches:F2})");
        store.Set(TuningStore.LookSection, "fog.patches", original);
    }

    // Kvalita grafiky (F3): úrovne z quality.json v poradí low, medium, high, ultra; Next prejde všetky a vráti sa na začiatok,
    // každá voľba sa uloží a načíta; chýbajúci a poškodený súbor voľby dá strednú; každá úroveň má dosť trávy a mierka
    // obrazu sa riadi výškou okna. Testovací súbor sa na konci zmaže.
    private void QualityLevels()
    {
        var levels = GraphicsQuality.LoadLevels(GraphicsQuality.LevelsPath);
        string order = string.Join(", ", levels.Select(level => level.Id));
        Check(order == "low, medium, high, ultra", "Kvalita: poradie úrovní", $"úrovne {order} (má byť low, medium, high, ultra)");

        string path = "user://" + QualityTestFile;
        RemoveUserFile(QualityTestFile);
        var quality = new GraphicsQuality(levels, 0, path);
        var visited = new List<string>();
        var loaded = new List<string>();
        for (int step = 0; step < levels.Count; step++)
        {
            quality.Next();
            visited.Add(quality.Current.Id);
            loaded.Add(levels[GraphicsQuality.LoadChoice(path, levels)].Id);
        }

        string walk = string.Join(" → ", visited);
        Check(visited.SequenceEqual(new[] { "medium", "high", "ultra", "low" }) && loaded.SequenceEqual(visited), "Kvalita: prechod F3",
            $"po každom stlačení F3 {walk}, načítaná voľba {string.Join(" ", loaded)} (má byť rovnaká; po štvrtom stlačení sa vráti na low)");

        RemoveUserFile(QualityTestFile);
        int missing = GraphicsQuality.LoadChoice(path, levels);
        var damaged = Godot.FileAccess.Open(path, Godot.FileAccess.ModeFlags.Write);
        damaged.StoreString("{ \"level\": ");
        damaged.Close();
        int broken = GraphicsQuality.LoadChoice(path, levels);
        RemoveUserFile(QualityTestFile);
        Check(levels[missing].Id == GraphicsQuality.DefaultId && levels[broken].Id == GraphicsQuality.DefaultId,
            "Kvalita: chýbajúca a poškodená voľba", $"chýbajúci súbor dá {levels[missing].Id}, poškodený {levels[broken].Id} (má byť medium)");

        double grassDistance = Tuning.Look["grass.distance"];
        string density = string.Join(" ", levels.Select(level => $"{level.Id} {level.GrassDensity:F2}"));
        string reach = string.Join(" ", levels.Select(level => $"{level.Id} {level.GrassDistance * grassDistance:F1}"));
        var medium = levels[GraphicsQuality.IndexOf(levels, GraphicsQuality.DefaultId)];
        bool denseEnough = levels.All(level => level.GrassDensity >= 1) && medium.GrassDensity >= 1.5;
        Check(denseEnough, "Kvalita: hustota trávy", $"hustota {density} (každá aspoň 1, stredná aspoň 1.5 ako dnes)");
        bool farEnough = levels.All(level => level.GrassDistance * grassDistance >= GrassReachLimit);
        Check(farEnough, "Kvalita: dohľad trávy", $"dohľad v metroch {reach} (každý aspoň 40 m)");

        double at1800 = GraphicsQuality.RenderScaleFor(medium, 1800);
        double at1080 = GraphicsQuality.RenderScaleFor(medium, 1080);
        Check(Math.Abs(at1800 - 0.6) < 1e-3 && Math.Abs(at1080 - 1) < 1e-3, "Kvalita: mierka obrazu podľa okna",
            $"stredná pri výške 1800 px {at1800:F2} (má byť 0.60), pri 1080 px {at1080:F2} (má byť 1)");

        RemoveUserFile(QualityTestFile);
        Check(!Godot.FileAccess.FileExists(path), "Kvalita: testovací súbor zmazaný", path);
    }

    private static void RemoveUserFile(string name)
    {
        if (Godot.FileAccess.FileExists("user://" + name))
        {
            Godot.DirAccess.Open("user://")?.Remove(name);
        }
    }

    // Vietor: uzol sa hýbe. Vzor ide s vetrom, takže za 1 s sa prejdená dráha vzduchu (Travel) zmení o rýchlosť z look.json
    // (3 m/s ± 10 %). Posun sa počíta modulo perióda, lebo vzor sa môže za sekundu preklopiť cez jej hranu.
    private IEnumerator WindMoves()
    {
        var field = _main.Wind.Field;
        yield return Wait(1);
        double startX = field.TravelX;
        double startZ = field.TravelZ;
        yield return Wait(1);

        double period = WindField.Cells * WindField.CellSize;
        double dx = field.TravelX - startX;
        double dz = field.TravelZ - startZ;
        dx -= period * Math.Round(dx / period);
        dz -= period * Math.Round(dz / period);
        double moved = Math.Sqrt(dx * dx + dz * dz);
        double speed = Tuning.Look["wind.speed"];
        Check(Math.Abs(moved - speed) <= 0.1 * speed, "Vietor: uzol sa hýbe",
            $"posun vzoru za 1 s {moved:F2} m (má byť {speed:F2} m ± 10 %, teda sila vetra z look.json)");
    }

    // Klávesa L: stlačenie ako od systému prepne svetlomety a druhé stlačenie ich vráti.
    private IEnumerator HeadlightKey()
    {
        bool before = _main.HeadlightsOn;
        PressKey(Key.L);
        yield return Wait(0.05);
        bool once = _main.HeadlightsOn;
        PressKey(Key.L);
        yield return Wait(0.05);
        bool twice = _main.HeadlightsOn;
        Check(once != before && twice == before, "Klávesa L: svetlomety",
            $"pred {before}, po prvom stlačení {once}, po druhom {twice} (má sa prepnúť a vrátiť)");
    }

    // Stlačenie a pustenie klávesy ako udalosť od systému; pustenie ostane, aby sa klávesa nezasekla.
    private static void PressKey(Key key)
    {
        Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = key, Keycode = key, Pressed = true });
        Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = key, Keycode = key, Pressed = false });
    }

    // Špina na aute: po 8 s plného plynu v blate na stanici 10 má zóna predného kolesa nad 0.3 a karoséria nad 0.1;
    // návrat na stanicu ju zmyje, všetky hodnoty sú 0. Meria sa hneď v kroku, v ktorom sa auto prenieslo: na blate sa
    // auto o chvíľu usadí a zašpiní sa o zlomky, to je nová špina, nie zvyšok. Na konci sa zem vyrovná ako pri F5.
    private IEnumerator DirtOnCar()
    {
        var dirt = _main.Dirt;
        _command = default;
        PressKey(Key.Key0);
        yield return Wait(0.05);
        yield return ShiftToGear(1);
        _command = new DriverCommands { Throttle = 1 };
        yield return Wait(DirtSeconds);
        _command = default;

        double front = Math.Max(dirt.Zone(0), dirt.Zone(1));
        Check(front > DirtWheelLimit && dirt.Body > DirtBodyLimit, "Špina: blato na aute v jame",
            $"zóny predných kolies {dirt.Zone(0):F2} a {dirt.Zone(1):F2} (väčšia má byť nad 0.3), karoséria {dirt.Body:F2} (nad 0.1) po {DirtSeconds:F0} s plného plynu na stanici 10");

        PressKey(Key.Key0);
        yield return null;
        bool clean = dirt.Body == 0 && Enumerable.Range(0, DirtModel.Zones).All(i => dirt.Zone(i) == 0);
        Check(clean, "Špina: návrat na stanicu",
            $"zóny {string.Join(" ", Enumerable.Range(0, DirtModel.Zones).Select(i => dirt.Zone(i).ToString("G3")))}, karoséria {dirt.Body:G3} (všetko má byť 0)");
        FlattenForest();
    }

    // Podrast: pevné veci (kamene, pne, kmene) sú aspoň 4.5 m od osi cesty a nie na lúke; lúka má len trsy a kamienky.
    private void UndergrowthClearance()
    {
        var solids = _main.Undergrowth.SolidOrigins;
        double nearest = double.PositiveInfinity;
        int onMeadow = 0;
        foreach (var origin in solids)
        {
            nearest = Math.Min(nearest, Math.Abs(origin.X - ForestArea.RoadCentre(origin.Z)));
            if (ForestArea.MeadowAt(origin.X, origin.Z) > MeadowLimit)
            {
                onMeadow++;
            }
        }

        Check(solids.Count > 0 && nearest >= SolidRoadClearance && onMeadow == 0, "Podrast: pevné veci pri ceste",
            $"pevných vecí {solids.Count}, najbližšia {nearest:F2} m od osi (aspoň 4.5 m), na lúke {onMeadow} (má byť 0)");
    }

    // Tráva: v stope kolies pozdĺž lesnej cesty (±polovica rozchodu od osi, mimo blata) je 0; na lúke je nad 0.
    private void GrassInTracks()
    {
        double half = _main.Config.BodyTrackFront / 2;
        double highest = 0;
        int muddy = 0;
        foreach (double z in TrackZ)
        {
            double axis = ForestArea.RoadCentre(z);
            foreach (double side in new[] { -half, half })
            {
                double x = axis + side;
                highest = Math.Max(highest, TestTrack.GrassAt(x, z));
                if (TestTrack.MixAt(x, z).Mud > 0)
                {
                    muddy++;
                }
            }
        }

        Check(highest == 0 && muddy == 0, "Tráva: koľaje lesnej cesty",
            $"najvyššia tráva v stopách {highest:F3} (má byť 0; {TrackZ.Length * 2} miest po ±{half:F3} m od osi), v blate {muddy} (má byť 0)");

        var meadow = TestTrack.Stations[MeadowStation];
        double lawn = TestTrack.GrassAt(meadow.X, meadow.Z);
        Check(lawn > 0, "Tráva: lúka", $"tráva na stanici {meadow.Name} {lawn:F2} (nad 0)");
    }

    // Stromy: každý strom má druh s modelom (res://assets/trees/<názov>.gltf) a nestojí na ceste: od osi je aspoň
    // polovica šírky cesty plus jeho polomer.
    private void TreesBesideRoad()
    {
        var trees = ForestArea.Trees;
        int noModel = 0;
        int onRoad = 0;
        for (int i = 0; i < trees.Count; i++)
        {
            var spot = trees[i];
            string name = TreeSpecies.Pick(i, spot).Name;
            if (string.IsNullOrEmpty(name) || !Godot.FileAccess.FileExists($"res://assets/trees/{name}.gltf"))
            {
                noModel++;
            }

            if (Math.Abs(spot.X - ForestArea.RoadCentre(spot.Z)) < ForestArea.RoadHalfWidth + spot.Radius)
            {
                onRoad++;
            }
        }

        Check(trees.Count > 0 && noModel == 0 && onRoad == 0, "Stromy: model a cesta",
            $"stromov {trees.Count}, bez modelu {noModel} (má byť 0), na ceste {onRoad} (má byť 0; od osi aspoň 1.9 m + polomer)");
    }
}
