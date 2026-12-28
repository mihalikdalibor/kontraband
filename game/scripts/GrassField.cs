using System;
using System.Collections.Generic;
using System.Diagnostics;
using Godot;
using Kontraband.Physics;

namespace Kontraband.Game;

// Tráva okolo kamery. Zem sa delí na záplaty 4 × 4 m presne po blokoch jadra (cx, cz ako v DeformableGround); každá záplata
// v dohľade je jeden MultiMeshInstance3D s trsmi. Trs má tri vrstvy stebiel v jednej sieti: vysoké ohnuté steblá, nízky koberec
// okolo koreňa a tenké suché steblá; shader ich podľa údajov trsu zmenší alebo vypne, takže z toho istého trsu je vysoký
// trs, nízky koberec alebo trs so suchými steblami (a všetko v jednom volaní kreslenia na záplatu). Trsy sa rozmiestnia z pevného
// hashu podľa hustoty trávy v mieste (GrassAt) a porastu v mieste (GrowthAt, šum v škvrnách 3 až 11 m); výška ide z jadra.
// Kde je zem pretlačená alebo rozbahnená, trs je nízky a ležiaci, v bahne zmizne; záplata sa prepočíta po každom prekreslení bloku
// zeme (OnChunkRedrawn). Záplaty ďalej než FarStart používajú jednoduchšiu sieť. Vytvára sa iba s grafikou, v --headless sa nepoužíva.
public partial class GrassField : Node3D
{
    private const double PatchSize = DeformableGround.ChunkSize;
    private const int MaxTufts = 112;
    // Hustota sa orezáva nahor (aj po násobení úrovňou kvality); pri ultra a hustote 2 z ladenia by inak nedosiahla.
    private const double MaxDensity = 4;
    // Záplaty sa stavajú alebo prepočítavajú najbližšie prvé, kým sa za snímku nepoužije rozpočet času (ms), najmenej 2 a najviac 40.
    // Ak chýba viac než JumpPatches záplat (skok na iné miesto), rozpočet je JumpBudgetMs, aby tráva pri skoku dorástla rýchlejšie.
    private const double BuildBudgetMs = 2.0;
    private const double JumpBudgetMs = 6.0;
    private const int JumpPatches = 100;
    private const int MinBuildsPerFrame = 2;
    private const int MaxBuildsPerFrame = 40;
    // Záplata ďalej než FarStart (m) má jednoduchú sieť; FarHysteresis (m) bráni prepínaniu tam a späť.
    private const double FarStart = 14;
    private const double FarHysteresis = 2;
    // Záplata je v dohľade, ak jej stred je bližšie než dohľad a polovica uhlopriečky (m); odíde o ReleaseMargin ďalej.
    private const double PatchReach = PatchSize * 0.71;
    private const double ReleaseMargin = 4;
    // Prístup k zemi: ležiaci trs má túto časť výšky, je natočený o FlatTilt (rad) k zemi a má iba vysoké steblá.
    private const double FlatDelta = -0.015;
    private const double FlatKneading = 0.2;
    private const double VanishKneading = 0.5;
    private const double FlatHeight = 0.2;
    private const double FlatTilt = 1.2;
    // Trs sa zapustí do zeme, aby pri svahu nelietal.
    private const double Sink = 0.02;
    // Dvanásť čísel matice 3 × 4 a štyri čísla INSTANCE_CUSTOM: škvrna farby, podiel trávnatej zeme, príznaky vrstiev
    // (1 suché steblá, 2 ležiaci trs) a výška vysokých stebiel (násobok siete).
    private const int FloatsPerInstance = 16;

    private const byte Missing = 0;
    private const byte Built = 1;
    private const byte Stale = 2;

    // Trs v celom: šírka a výška (násobok siete), najväčší náklon stojaceho trsu (rad).
    private const double WidthMin = 0.8;
    private const double WidthMax = 1.4;
    private const double HeightMin = 0.8;
    private const double HeightMax = 1.25;
    private const double MaxTilt = 0.15;
    // Výška vysokých stebiel podľa podielu vysokého trsu v mieste (násobok siete): od TallLow pri TallFrom po TallHigh pri TallTo,
    // každý trs ešte ±20 %. Nízke miesta tak majú koberec a vysoké miesta vysoké ohnuté trsy.
    private const double TallLow = 0.3;
    private const double TallHigh = 1.1;
    private const double TallFrom = 0.15;
    private const double TallTo = 0.7;
    private const double TallJitter = 0.4;
    private const double TallMin = 0.2;
    private const double TallMax = 1.4;
    // Suché steblá majú iba trsy s vysokými steblami aspoň takej výšky.
    private const double StrawMinTall = 0.45;
    // Dohľad koberca a suchých stebiel (m, pri strednej kvalite; násobí sa úrovňou kvality): ďalej sa v shaderi zmenšia na nulu.
    private const double SkirtFade = 30;
    private const double StrawFade = 14;
    // Obálka záplaty: okraj do strán a nad zem (m) na steblá a vietor.
    private const double AabbMargin = 0.9;
    private const double AabbRise = 1.4;

    private const double GoldenAngle = 2.399963;
    // Ako veľmi sa špička steblá znižuje s ohnutím (podiel výšky na jednotku sklonu): ohnuté steblo viac, rovné menej.
    private const double BentDroop = 0.5;
    private const double StraightDroop = 0.35;
    // Vrstvy trsu v COLOR.g siete: číslo, podľa ktorého ich shader rozoznáva.
    private const float TallLayerId = 0f;
    private const float SkirtLayerId = 0.5f;
    private const float StrawLayerId = 1f;

    // Vrstva trsu: počet stebiel, či je steblo ohnuté (tri trojuholníky, inak jeden), polomer koreňov, výška a sklon steblá
    // (podiel výšky), polovica šírky pri koreni a jej rozptyl, podiel normály nahor, rozptyl smeru sklonu (rad; steblá
    // sa sklánajú od stredu trsu, pri Outward false všetky približne jedným smerom) a číslo vrstvy.
    private readonly record struct Layer(
        int Blades, bool Bent, double Radius, double HeightMin, double HeightMax, double LeanMin, double LeanMax,
        double HalfWidth, double HalfWidthSpread, double NormalUp, double Spread, bool Outward, float Id);

    private static readonly Layer[] NearLayers =
    [
        new(8, true, 0.13, 0.25, 0.55, 0.40, 1.00, 0.010, 0.006, 0.6, 1.6, true, TallLayerId),
        new(7, false, 0.34, 0.07, 0.17, 0.40, 0.90, 0.013, 0.005, 0.85, 2.2, true, SkirtLayerId),
        new(3, false, 0.05, 0.55, 0.90, 0.12, 0.30, 0.006, 0.003, 0.3, 0.8, false, StrawLayerId),
    ];

    // Vzdialená sieť nemá suché steblá, lebo tie sa kreslia najďalej do FarStart − FarHysteresis (12 m), čo je bližšie než FarStart.
    private static readonly Layer[] FarLayers =
    [
        new(4, false, 0.13, 0.22, 0.50, 0.30, 0.80, 0.020, 0.008, 0.6, 1.6, true, TallLayerId),
        new(4, false, 0.34, 0.07, 0.17, 0.40, 0.90, 0.036, 0.010, 0.85, 2.2, true, SkirtLayerId),
    ];

    private readonly DeformableGround _ground;
    private readonly Func<double, double, double> _densityAt;
    private readonly ParamSet _look;
    private readonly int _columns;
    private readonly int _rows;
    private readonly byte[] _state;
    private readonly MultiMeshInstance3D?[] _nodes;
    private readonly bool[] _far;
    private readonly List<int> _built = new();
    private readonly Stack<MultiMeshInstance3D> _pool = new();
    private readonly List<(double Distance, int Index)> _wanted = new();
    private readonly ShaderMaterial _material;
    private readonly ArrayMesh _nearMesh;
    private readonly ArrayMesh _farMesh;
    private float[] _scratch = new float[MaxTufts * FloatsPerInstance];
    // Dohľad a hustota, ktoré sa skutočne používajú (look.json násobený úrovňou kvality).
    private double _distance;
    private double _density;
    // Násobky z úrovne kvality; bez úrovne sú 1.
    private double _levelDistance = 1;
    private double _levelDensity = 1;
    private int _visible;

    // Shader sa načíta tu, nie v _Ready, aby chyba prišla do Main a Main ju ohlási po slovensky.
    public GrassField(DeformableGround ground, Func<double, double, double> densityAt, ParamSet look)
    {
        ArgumentNullException.ThrowIfNull(ground);
        ArgumentNullException.ThrowIfNull(densityAt);
        ArgumentNullException.ThrowIfNull(look);
        _ground = ground;
        _densityAt = densityAt;
        _look = look;
        _columns = ground.ChunkColumns;
        _rows = ground.ChunkRows;
        _state = new byte[_columns * _rows];
        _nodes = new MultiMeshInstance3D?[_state.Length];
        _far = new bool[_state.Length];
        _nearMesh = BuildTuft(NearLayers, 0);
        _farMesh = BuildTuft(FarLayers, 1);
        const string shaderPath = "res://shaders/grass.gdshader";
        var shader = GD.Load<Shader>(shaderPath)
            ?? throw new InvalidOperationException($"Shader {shaderPath} sa nedá načítať.");
        _material = new ShaderMaterial { Shader = shader };
        _distance = look["grass.distance"];
        _density = look["grass.density"];
        UpdateFade();
    }

    // Počet záplat, ktoré sa teraz kreslia (majú aspoň jeden trs).
    public int VisiblePatches => _visible;

    // Blok zeme (cx, cz) sa prekreslil: záplata nad ním sa prepočíta, aby sa tráva v stope poľahla alebo po zarovnaní narovnala.
    public void OnChunkRedrawn(int cx, int cz)
    {
        if ((uint)cx >= (uint)_columns || (uint)cz >= (uint)_rows)
        {
            return;
        }

        int index = cz * _columns + cx;
        if (_state[index] == Built)
        {
            _state[index] = Stale;
        }
    }

    public override void _Process(double delta)
    {
        var clock = Stopwatch.StartNew();
        var camera = GetViewport().GetCamera3D();
        if (camera is null)
        {
            return;
        }

        SyncLook();
        var position = camera.GlobalPosition;
        double reach = _distance + PatchReach;

        // Záplaty mimo dohľadu sa uvoľnia, ostatným sa podľa vzdialenosti vyberie jednoduchá alebo plná sieť.
        for (int i = _built.Count - 1; i >= 0; i--)
        {
            int index = _built[i];
            double distance = DistanceTo(index, position);
            if (distance > reach + ReleaseMargin)
            {
                Release(index);
                _built[i] = _built[^1];
                _built.RemoveAt(_built.Count - 1);
            }
            else
            {
                UpdateDetail(index, distance);
            }
        }

        int minX = Math.Max(0, (int)Math.Floor((position.X - reach - TestTrack.GridOrigin) / PatchSize));
        int maxX = Math.Min(_columns - 1, (int)Math.Floor((position.X + reach - TestTrack.GridOrigin) / PatchSize));
        int minZ = Math.Max(0, (int)Math.Floor((position.Z - reach - TestTrack.GridOrigin) / PatchSize));
        int maxZ = Math.Min(_rows - 1, (int)Math.Floor((position.Z + reach - TestTrack.GridOrigin) / PatchSize));
        _wanted.Clear();
        for (int cz = minZ; cz <= maxZ; cz++)
        {
            for (int cx = minX; cx <= maxX; cx++)
            {
                int index = cz * _columns + cx;
                if (_state[index] == Built)
                {
                    continue;
                }

                double distance = DistanceTo(index, position);
                if (distance <= reach)
                {
                    _wanted.Add((distance, index));
                }
            }
        }

        if (_wanted.Count == 0)
        {
            return;
        }

        _wanted.Sort((a, b) => a.Distance.CompareTo(b.Distance));
        double budgetMs = _wanted.Count > JumpPatches ? JumpBudgetMs : BuildBudgetMs;
        for (int i = 0; i < _wanted.Count && i < MaxBuildsPerFrame; i++)
        {
            if (i >= MinBuildsPerFrame && clock.Elapsed.TotalMilliseconds >= budgetMs)
            {
                break;
            }

            int index = _wanted[i].Index;
            bool known = _state[index] != Missing;
            Fill(index, _wanted[i].Distance);
            if (!known)
            {
                _built.Add(index);
            }
        }
    }

    // Kvalita (F3): dohľad a hustota sa násobia úrovňou; zmena sa prenesie ako zmena ladenia.
    public void ApplyQuality(GraphicsLevel level)
    {
        ArgumentNullException.ThrowIfNull(level);
        _levelDistance = level.GrassDistance;
        _levelDensity = level.GrassDensity;
        SyncLook();
    }

    // Hodnoty z ladenia a úrovne: dohľad ide hneď do shadera, zmena hustoty prepočíta všetky záplaty.
    private void SyncLook()
    {
        double distance = _look["grass.distance"] * _levelDistance;
        if (distance != _distance)
        {
            _distance = distance;
            UpdateFade();
        }

        double density = _look["grass.density"] * _levelDensity;
        if (density != _density)
        {
            _density = density;
            foreach (int index in _built)
            {
                _state[index] = Stale;
            }
        }
    }

    // Dohľad trávy ide do shadera; koberec má kratší (najviac SkirtFade násobené úrovňou kvality), suché steblá ešte kratší
    // (najviac StrawFade a FarStart − FarHysteresis, bez násobku úrovne), lebo ďaleká sieť suché steblá nemá a v hmle splynú so zemou.
    private void UpdateFade()
    {
        _material.SetShaderParameter("fade_distance", (float)_distance);
        _material.SetShaderParameter("skirt_fade", (float)Math.Min(_distance, SkirtFade * _levelDistance));
        _material.SetShaderParameter("straw_fade", (float)Math.Min(_distance, Math.Min(StrawFade, FarStart - FarHysteresis)));
    }

    private static double PatchX(int cx) => TestTrack.GridOrigin + cx * PatchSize;

    private double DistanceTo(int index, Vector3 position)
    {
        double dx = PatchX(index % _columns) + PatchSize / 2 - position.X;
        double dz = PatchX(index / _columns) + PatchSize / 2 - position.Z;
        return Math.Sqrt(dx * dx + dz * dz);
    }

    private void UpdateDetail(int index, double distance)
    {
        var node = _nodes[index];
        if (node is null)
        {
            return;
        }

        bool far = _far[index] ? distance > FarStart - FarHysteresis : distance > FarStart + FarHysteresis;
        if (far != _far[index])
        {
            _far[index] = far;
            node.Multimesh.Mesh = far ? _farMesh : _nearMesh;
        }
    }

    private void Release(int index)
    {
        var node = _nodes[index];
        if (node is not null)
        {
            node.Visible = false;
            _pool.Push(node);
            _nodes[index] = null;
            _visible--;
        }

        _state[index] = Missing;
    }

    // Postaví trsy záplaty (cx, cz) do uzla; prázdna záplata uzol nemá.
    private void Fill(int index, double distance)
    {
        int cx = index % _columns;
        int cz = index / _columns;
        double x0 = PatchX(cx);
        double z0 = PatchX(cz);
        double limit = TestTrack.GridOrigin + TestTrack.GridSize - 1;
        int candidates = (int)Math.Ceiling(MaxTufts * Math.Clamp(_density, 0, MaxDensity));
        if (candidates * FloatsPerInstance > _scratch.Length)
        {
            _scratch = new float[candidates * FloatsPerInstance];
        }

        int count = 0;
        double minY = double.MaxValue;
        double maxY = double.MinValue;
        for (int k = 0; k < candidates; k++)
        {
            double x = x0 + PatchSize * Hash01(cx, cz, k, 0);
            double z = z0 + PatchSize * Hash01(cx, cz, k, 1);
            if (x > limit || z > limit)
            {
                continue;
            }

            double grass = _densityAt(x, z);
            double roll = Hash01(cx, cz, k, 2);
            if (grass <= 0 || roll >= grass)
            {
                continue;
            }

            // Hustotu trsov určuje vyšší z podielu koberca a vysokého trsu; výšku vysokých stebiel podiel vysokého trsu.
            var growth = TestTrack.GrowthAt(x, z);
            if (roll >= grass * Math.Max(growth.Tall, growth.Carpet))
            {
                continue;
            }

            double kneading = _ground.KneadingAt(x, z);
            if (kneading > VanishKneading)
            {
                continue;
            }

            double delta = _ground.DeltaAt(x, z);
            bool flat = delta < FlatDelta || kneading > FlatKneading;
            double y = _ground.BaseHeight(x, z) + delta - Sink;
            double width = WidthMin + (WidthMax - WidthMin) * Hash01(cx, cz, k, 3);
            double height = (HeightMin + (HeightMax - HeightMin) * Hash01(cx, cz, k, 4)) * (flat ? FlatHeight : 1);
            var basis = new Basis(Vector3.Up, (float)(Math.PI * 2 * Hash01(cx, cz, k, 5)));
            if (flat)
            {
                basis *= new Basis(Vector3.Right, (float)FlatTilt);
            }
            else
            {
                basis *= new Basis(Vector3.Right, (float)(MaxTilt * Hash01(cx, cz, k, 6)));
            }

            basis *= Basis.FromScale(new Vector3((float)width, (float)height, (float)width));
            double tall = Lerp(TallLow, TallHigh, Smoothstep(TallFrom, TallTo, growth.Tall))
                * (1 - TallJitter / 2 + TallJitter * Hash01(cx, cz, k, 7));
            tall = flat ? 1 : Math.Clamp(tall, TallMin, TallMax);
            bool straw = !flat && tall >= StrawMinTall && Hash01(cx, cz, k, 8) < growth.Straw;
            WriteInstance(
                _scratch, count * FloatsPerInstance, basis, new Vector3((float)(x - x0), (float)y, (float)(z - z0)),
                (float)growth.Hue, (float)growth.Turf, (straw ? 1 : 0) + (flat ? 2 : 0), (float)tall);
            count++;
            minY = Math.Min(minY, y);
            maxY = Math.Max(maxY, y);
        }

        if (count == 0)
        {
            var empty = _nodes[index];
            if (empty is not null)
            {
                empty.Visible = false;
                _pool.Push(empty);
                _nodes[index] = null;
                _visible--;
            }

            _state[index] = Built;
            return;
        }

        var node = _nodes[index];
        if (node is null)
        {
            node = Acquire();
            _nodes[index] = node;
            _visible++;
        }

        bool far = distance > FarStart;
        _far[index] = far;
        var multimesh = node.Multimesh;
        multimesh.Mesh = far ? _farMesh : _nearMesh;
        multimesh.InstanceCount = count;
        multimesh.Buffer = _scratch.AsSpan(0, count * FloatsPerInstance).ToArray();
        node.Position = new Vector3((float)x0, 0, (float)z0);
        // Obálka: záplata plus okraj na steblá a vietor.
        node.CustomAabb = new Aabb(
            new Vector3((float)-AabbMargin, (float)(minY - 0.1), (float)-AabbMargin),
            new Vector3((float)(PatchSize + 2 * AabbMargin), (float)(maxY - minY + AabbRise), (float)(PatchSize + 2 * AabbMargin)));
        node.Visible = true;
        _state[index] = Built;
    }

    private MultiMeshInstance3D Acquire()
    {
        if (_pool.Count > 0)
        {
            return _pool.Pop();
        }

        var node = new MultiMeshInstance3D
        {
            Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true },
            MaterialOverride = _material,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(node);
        return node;
    }

    // Poradie čísel v bufferi MultiMeshu: riadky matice 3 × 4, v každom tri čísla bázy a posun; potom štyri čísla INSTANCE_CUSTOM.
    private static void WriteInstance(float[] buffer, int offset, Basis basis, Vector3 origin, float hue, float turf, float layers, float tall)
    {
        buffer[offset] = basis.Row0.X;
        buffer[offset + 1] = basis.Row0.Y;
        buffer[offset + 2] = basis.Row0.Z;
        buffer[offset + 3] = origin.X;
        buffer[offset + 4] = basis.Row1.X;
        buffer[offset + 5] = basis.Row1.Y;
        buffer[offset + 6] = basis.Row1.Z;
        buffer[offset + 7] = origin.Y;
        buffer[offset + 8] = basis.Row2.X;
        buffer[offset + 9] = basis.Row2.Y;
        buffer[offset + 10] = basis.Row2.Z;
        buffer[offset + 11] = origin.Z;
        buffer[offset + 12] = hue;
        buffer[offset + 13] = turf;
        buffer[offset + 14] = layers;
        buffer[offset + 15] = tall;
    }

    private static double Lerp(double a, double b, double t) => a + (b - a) * t;

    private static double Smoothstep(double a, double b, double x)
    {
        double t = Math.Clamp((x - a) / (b - a), 0, 1);
        return t * t * (3 - 2 * t);
    }

    // Pseudonáhodné číslo od 0 do 1 z celých čísel; rovnaké vstupy dávajú vždy rovnaký výsledok. Aritmetika je 32-bitová bez znamienka.
    internal static double Hash01(int a, int b, int c, int d)
    {
        unchecked
        {
            uint h = (uint)a * 374761393u + (uint)b * 668265263u + (uint)c * 2246822519u + (uint)d * 3266489917u + 1013904223u;
            h = (h ^ (h >> 15)) * 2246822519u;
            h = (h ^ (h >> 13)) * 3266489917u;
            h ^= h >> 16;
            return (h & 0xffffff) / 16777216.0;
        }
    }

    // Trs z kódu: každé steblo je zúžená pásika (ohnuté z troch trojuholníkov a piatich vrcholov, inak jeden trojuholník) sklonená
    // do strany. UV.y je výška steblá 0 až 1 (podľa nej sa farbí a vietor), COLOR.r je náhodné číslo steblá a COLOR.g číslo vrstvy.
    // Normála každého steblá je naklonená nahor o NormalUp, aby sa tráva svietila ako celok a nie ako jednotlivé pásiky.
    // Seed oddeľuje blízku a vzdialenú sieť.
    private static ArrayMesh BuildTuft(Layer[] layers, int seed)
    {
        var vertices = new List<Vector3>();
        var normals = new List<Vector3>();
        var uvs = new List<Vector2>();
        var colours = new List<Color>();
        var indices = new List<int>();
        for (int layerIndex = 0; layerIndex < layers.Length; layerIndex++)
        {
            var layer = layers[layerIndex];
            int blades = layer.Blades;
            int salt = 90 + seed * 4 + layerIndex;
            double commonLean = Math.PI * 2 * Hash01(blades, 0, 20, salt);
            for (int i = 0; i < blades; i++)
            {
                double angle = i * GoldenAngle;
                double radius = layer.Radius * Math.Sqrt((i + 0.5) / blades);
                var root = new Vector3((float)(Math.Cos(angle) * radius), 0, (float)(Math.Sin(angle) * radius));
                double facing = Math.PI * 2 * Hash01(i, blades, 1, salt);
                double height = layer.HeightMin + (layer.HeightMax - layer.HeightMin) * Hash01(i, blades, 2, salt);
                double halfWidth = layer.HalfWidth + layer.HalfWidthSpread * Hash01(i, blades, 3, salt);
                double leanAngle = (layer.Outward ? angle : commonLean) + (Hash01(i, blades, 4, salt) - 0.5) * layer.Spread;
                double leanShare = layer.LeanMin + (layer.LeanMax - layer.LeanMin) * Hash01(i, blades, 5, salt);
                double lean = leanShare * height;
                var side = new Vector3((float)Math.Cos(facing), 0, (float)Math.Sin(facing));
                var leanDirection = new Vector3((float)Math.Cos(leanAngle), 0, (float)Math.Sin(leanAngle));
                // Čím viac je steblo ohnuté, tým je jeho špička nižšie.
                double droop = layer.Bent ? BentDroop : StraightDroop;
                var tip = root + leanDirection * (float)lean + Vector3.Up * (float)(height * 0.94 * (1 - droop * leanShare));

                // Normála plochy steblá je kolmá na jeho šírku a smer; obrátená tak, aby mierila od stredu trsu.
                var along = (tip - root).Normalized();
                var face = side.Cross(along).Normalized();
                if (face.Dot(root + leanDirection) < 0)
                {
                    face = -face;
                }

                var normal = (face * (float)(1 - layer.NormalUp) + Vector3.Up * (float)layer.NormalUp).Normalized();
                var tint = new Color((float)Hash01(i, blades, 6, salt), layer.Id, 0);
                int first = vertices.Count;
                AddVertex(root - side * (float)halfWidth, new Vector2(0, 0));
                AddVertex(root + side * (float)halfWidth, new Vector2(1, 0));
                if (layer.Bent)
                {
                    var middle = root + leanDirection * (float)(lean * 0.2) + Vector3.Up * (float)(height * 0.5 * (1 - 0.1 * leanShare));
                    AddVertex(middle - side * (float)(halfWidth * 0.7), new Vector2(0, 0.5f));
                    AddVertex(middle + side * (float)(halfWidth * 0.7), new Vector2(1, 0.5f));
                    AddVertex(tip, new Vector2(0.5f, 1));
                    indices.AddRange([first, first + 1, first + 2, first + 1, first + 3, first + 2, first + 2, first + 3, first + 4]);
                }
                else
                {
                    AddVertex(tip, new Vector2(0.5f, 1));
                    indices.AddRange([first, first + 1, first + 2]);
                }

                void AddVertex(Vector3 position, Vector2 uv)
                {
                    vertices.Add(position);
                    normals.Add(normal);
                    uvs.Add(uv);
                    colours.Add(tint);
                }
            }
        }

        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = vertices.ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = normals.ToArray();
        arrays[(int)Mesh.ArrayType.Color] = colours.ToArray();
        arrays[(int)Mesh.ArrayType.TexUV] = uvs.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = indices.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }
}
