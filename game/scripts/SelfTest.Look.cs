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
    // Hustota hmly (1/m), ktorou sa skúša zmena v ladení; pôvodná sa potom vráti.
    private const double TestFogDensity = 0.02;
    // Pevné veci podrastu: najmenší odstup od osi cesty (m) a váha lúky, nad ktorou je miesto na lúke (ako v Undergrowth).
    private const double SolidRoadClearance = 4.5;
    private const double MeadowLimit = 0.5;
    // Miesta pozdĺž lesnej cesty (z v m), ďaleko od blatových úsekov; meria sa v stope kolies.
    private static readonly double[] TrackZ = [170, 120, 95, 70, 25, -5, -50, -100, -150, -180];

    // Look.json: každý parameter má názov a zdroj alebo odhad a každý kľúč, ktorý číta SceneLook, v súbore je.
    private void LookParams()
    {
        var look = Tuning.Look;
        var unnamed = look.All
            .Where(p => string.IsNullOrWhiteSpace(p.Label) || (p.Source is null && p.Estimate is null))
            .Select(p => p.Key)
            .ToList();
        var missing = SceneLook.ReadKeys.Where(key => !look.All.Any(p => p.Key == key)).ToList();
        Check(unnamed.Count == 0 && missing.Count == 0, "Vzhľad: look.json",
            $"parametrov {look.All.Count}, bez názvu alebo zdroja a odhadu: {Names(unnamed)}, kľúče SceneLook chýbajúce v súbore: {Names(missing)}");
    }

    private static string Names(List<string> names) => names.Count == 0 ? "žiadne" : string.Join(", ", names);

    // Ladenie uložené starou verziou (bez sun.specular) sa načíta bez chyby; chýbajúci kľúč ostane na pôvodnej hodnote.
    private void OldLookSave()
    {
        var store = Tuning;
        var energy = store.Find(TuningStore.LookSection, "sun.energy");
        var specular = store.Find(TuningStore.LookSection, "sun.specular");
        double originalSpecular = specular.Original;
        var file = Godot.FileAccess.Open(store.SavePath!, Godot.FileAccess.ModeFlags.Write);
        file.StoreString("{ \"look\": { \"sun.energy\": 0.6 } }");
        file.Close();
        bool loaded = store.Load();
        Check(loaded && !store.StatusIsError && energy.Value == 0.6 && specular.Value == originalSpecular, "Vzhľad: starý súbor ladenia",
            $"načítané {loaded}, sila slnka {energy.Value:F2} (má byť 0.60), lesk {specular.Value:F2} (má zostať {originalSpecular:F2}), stav: {store.Status}");
        store.ResetAll();
    }

    // Hmla v ladení: zmena hustoty sa prejaví v Tuning.Look a zvýši Tuning.Version, podľa ktorej Main prenesie vzhľad do prostredia.
    private void FogTuning()
    {
        var store = Tuning;
        var fog = store.Find(TuningStore.LookSection, "fog.density");
        double original = fog.Original;
        int version = store.Version;
        string? error = store.Set(TuningStore.LookSection, "fog.density", TestFogDensity);
        bool raised = store.Version > version;
        double read = store.Look["fog.density"];
        Check(error is null && raised && read == TestFogDensity, "Vzhľad: hustota hmly v ladení",
            $"chyba: {error ?? "žiadna"}, verzia ladenia {version} → {store.Version} (má sa zvýšiť), v Tuning.Look {read:F3} (má byť {TestFogDensity:F3})");
        store.Set(TuningStore.LookSection, "fog.density", original);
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
