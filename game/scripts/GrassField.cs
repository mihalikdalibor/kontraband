using System;
using System.Collections.Generic;
using System.Diagnostics;
using Godot;
using Kontraband.Physics;

namespace Kontraband.Game;

// Tráva okolo kamery. Zem sa delí na záplaty 4 × 4 m presne po blokoch jadra (cx, cz ako v DeformableGround); každá záplata
// v dohľade je jeden MultiMeshInstance3D s trsmi stebiel. Trsy sa rozmiestnia z pevného hashu podľa hustoty trávy v mieste,
// výška ide z jadra. Kde je zem pretlačená alebo rozbahnená, trs je nízky a ležiaci, v bahne zmizne; záplata sa prepočíta
// po každom prekreslení bloku zeme (OnChunkRedrawn). Záplaty ďalej než FarStart používajú jednoduchšiu sieť.
// Vytvára sa iba s grafikou, v --headless sa nepoužíva.
public partial class GrassField : Node3D
{
    private const double PatchSize = DeformableGround.ChunkSize;
    private const int MaxTufts = 130;
    // Záplaty sa stavajú alebo prepočítavajú najbližšie prvé, kým sa za snímku nepoužije rozpočet času (ms), najmenej 2 a najviac 40.
    // Ak chýba viac než JumpPatches záplat (skok na iné miesto), rozpočet je JumpBudgetMs, aby tráva pri skoku dorástla rýchlejšie.
    private const double BuildBudgetMs = 2.0;
    private const double JumpBudgetMs = 6.0;
    private const int JumpPatches = 100;
    private const int MinBuildsPerFrame = 2;
    private const int MaxBuildsPerFrame = 40;
    // Záplata ďalej než FarStart (m) má jednoduchú sieť; FarHysteresis (m) bráni prepínaniu tam a späť.
    private const double FarStart = 22;
    private const double FarHysteresis = 2;
    // Záplata je v dohľade, ak jej stred je bližšie než dohľad a polovica uhlopriečky (m); odíde o ReleaseMargin ďalej.
    private const double PatchReach = PatchSize * 0.71;
    private const double ReleaseMargin = 4;
    // Prístup k zemi: ležiaci trs má túto časť výšky a je natočený o FlatTilt (rad) k zemi.
    private const double FlatDelta = -0.015;
    private const double FlatKneading = 0.2;
    private const double VanishKneading = 0.5;
    private const double FlatHeight = 0.2;
    private const double FlatTilt = 1.2;
    // Trs sa zapustí do zeme, aby pri svahu nelietal.
    private const double Sink = 0.02;
    private const int FloatsPerInstance = 12;

    private const byte Missing = 0;
    private const byte Built = 1;
    private const byte Stale = 2;

    // Trs: priemer 0.14 m, steblá po 0.18 až 0.45 m.
    private const double TuftRadius = 0.07;
    private const double GoldenAngle = 2.399963;
    private const double NormalUpShare = 0.6;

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
    private double _distance;
    private double _density;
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
        _nearMesh = BuildTuft(9, true);
        _farMesh = BuildTuft(5, false);
        const string shaderPath = "res://shaders/grass.gdshader";
        var shader = GD.Load<Shader>(shaderPath)
            ?? throw new InvalidOperationException($"Shader {shaderPath} sa nedá načítať.");
        _material = new ShaderMaterial { Shader = shader };
        _distance = look["grass.distance"];
        _density = look["grass.density"];
        _material.SetShaderParameter("fade_distance", (float)_distance);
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

    // Hodnoty z ladenia: dohľad ide hneď do shadera, zmena hustoty prepočíta všetky záplaty.
    private void SyncLook()
    {
        double distance = _look["grass.distance"];
        if (distance != _distance)
        {
            _distance = distance;
            _material.SetShaderParameter("fade_distance", (float)distance);
        }

        double density = _look["grass.density"];
        if (density != _density)
        {
            _density = density;
            foreach (int index in _built)
            {
                _state[index] = Stale;
            }
        }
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
        int candidates = (int)Math.Ceiling(MaxTufts * Math.Clamp(_density, 0, 2));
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
            if (grass <= 0 || Hash01(cx, cz, k, 2) >= grass)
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
            double width = 0.8 + 0.5 * Hash01(cx, cz, k, 3);
            double height = (0.75 + 0.6 * Hash01(cx, cz, k, 4)) * (flat ? FlatHeight : 1);
            var basis = new Basis(Vector3.Up, (float)(Math.PI * 2 * Hash01(cx, cz, k, 5)));
            if (flat)
            {
                basis *= new Basis(Vector3.Right, (float)FlatTilt);
            }

            basis *= Basis.FromScale(new Vector3((float)width, (float)height, (float)width));
            WriteTransform(_scratch, count * FloatsPerInstance, basis, new Vector3((float)(x - x0), (float)y, (float)(z - z0)));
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
        // Obálka: záplata plus okraj na steblá (do 0.5 m široké a 0.8 m vysoké).
        node.CustomAabb = new Aabb(
            new Vector3(-0.5f, (float)(minY - 0.1), -0.5f),
            new Vector3((float)PatchSize + 1, (float)(maxY - minY + 0.9), (float)PatchSize + 1));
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
            Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D },
            MaterialOverride = _material,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(node);
        return node;
    }

    // Poradie čísel v bufferi MultiMeshu: riadky matice 3 × 4, v každom tri čísla bázy a posun.
    private static void WriteTransform(float[] buffer, int offset, Basis basis, Vector3 origin)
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

    // Trs z kódu: každé steblo je zúžená pásika z troch trojuholníkov (päť vrcholov) ohnutá do strany; jednoduchá sieť má jeden
    // trojuholník na steblo. UV.y je výška steblá 0 až 1 (podľa nej sa farbí a vietor), COLOR.r je náhodné číslo steblá.
    // Normála každého steblá je naklonená nahor o NormalUpShare, aby sa tráva svietila ako celok a nie ako jednotlivé pásiky.
    private static ArrayMesh BuildTuft(int blades, bool full)
    {
        var vertices = new List<Vector3>();
        var normals = new List<Vector3>();
        var uvs = new List<Vector2>();
        var colours = new List<Color>();
        var indices = new List<int>();
        for (int i = 0; i < blades; i++)
        {
            double angle = i * GoldenAngle;
            double radius = TuftRadius * Math.Sqrt((i + 0.5) / blades);
            var root = new Vector3((float)(Math.Cos(angle) * radius), 0, (float)(Math.Sin(angle) * radius));
            double facing = Math.PI * 2 * Hash01(i, blades, 1, 90);
            double height = full ? 0.18 + 0.27 * Hash01(i, blades, 2, 90) : 0.2 + 0.25 * Hash01(i, blades, 2, 90);
            double halfWidth = (full ? 0.010 : 0.016) + 0.006 * Hash01(i, blades, 3, 90);
            double leanAngle = angle + (Hash01(i, blades, 4, 90) - 0.5) * 1.6;
            double lean = (0.2 + 0.35 * Hash01(i, blades, 5, 90)) * height;
            var side = new Vector3((float)Math.Cos(facing), 0, (float)Math.Sin(facing));
            var leanDirection = new Vector3((float)Math.Cos(leanAngle), 0, (float)Math.Sin(leanAngle));
            var tip = root + leanDirection * (float)lean + Vector3.Up * (float)(height * 0.94);

            // Normála plochy steblá je kolmá na jeho šírku a smer; obrátená tak, aby mierila od stredu trsu.
            var along = (tip - root).Normalized();
            var face = side.Cross(along).Normalized();
            if (face.Dot(root + leanDirection) < 0)
            {
                face = -face;
            }

            var normal = (face * (float)(1 - NormalUpShare) + Vector3.Up * (float)NormalUpShare).Normalized();
            float tone = (float)Hash01(i, blades, 6, 90);
            var tint = new Color(tone, 0, 0);
            int first = vertices.Count;
            AddVertex(root - side * (float)halfWidth, new Vector2(0, 0));
            AddVertex(root + side * (float)halfWidth, new Vector2(1, 0));
            if (full)
            {
                var middle = root + leanDirection * (float)(lean * 0.28) + Vector3.Up * (float)(height * 0.5);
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
