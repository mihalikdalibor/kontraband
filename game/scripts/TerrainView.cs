using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using Godot;
using Kontraband.Physics;

namespace Kontraband.Game;

// Zem na obrazovke. Pôvodná sieť (mriežka 1 m) pokrýva celú mapu; tam, kde sa zem zmenila, ju prekryje jemný blok 4 × 4 m
// so sieťou po 6.25 cm, ktorej výška ide z jadra (DeformableGround.CopyChunk). Pôvodná sieť sa v takom bloku nekreslí.
// Vzhľad dávajú materiály (tráva, lístie, cesta, blato, asfalt) podľa mapy zmesi; skladá ich ground_common.gdshaderinc.
public partial class TerrainView : Node3D
{
    // Najviac toľko blokov sa prekreslí za snímku; Flush spracuje všetky naraz.
    private const int MaxChunksPerFrame = 8;
    private const int MeshVertices = DeformableGround.ChunkCells + 1;
    private const int DetailSize = 512;

    // Materiály zeme: názov súborov v assets/ground; poradie je poradie uniformov v shaderi.
    private static readonly string[] SurfaceNames = ["grass", "litter", "road", "mud", "asphalt"];

    private readonly DeformableGround _ground;
    private readonly Func<double, double, Color> _colourAt;
    private readonly Func<double, double, GroundMix> _mixAt;
    // Pre každý materiál dvojica textúr: albedo s výškou v alfa kanáli a normála s drsnosťou.
    private readonly Texture2D[] _albedoHeight = new Texture2D[SurfaceNames.Length];
    private readonly Texture2D[] _normalRough = new Texture2D[SurfaceNames.Length];
    private readonly int _chunkColumns;
    private readonly int _chunkRows;
    private readonly FineChunk?[] _chunks;
    private readonly bool[] _pendingFlag;
    private readonly Queue<int> _pending = new();
    private readonly byte[] _mask;
    // Polia na kopírovanie sa vytvoria raz.
    private readonly float[] _copy = new float[DeformableGround.ChunkTexels * DeformableGround.ChunkTexels * 4];
    private readonly byte[] _copyBytes;
    private readonly Image _scratch = new();

    private Shader _chunkShader = null!;
    private ShaderMaterial _commonMaterial = null!;
    private ShaderMaterial _slickMaterial = null!;
    private ArrayMesh _chunkMesh = null!;
    private ImageTexture _colourTexture = null!;
    private ImageTexture _mixTexture = null!;
    private ImageTexture _normalTexture = null!;
    private ImageTexture _soilTexture = null!;
    private ImageTexture _detailTexture = null!;
    private ImageTexture _maskTexture = null!;
    private Image _soilImage = null!;
    private Image _maskImage = null!;
    private byte[] _soilBytes = null!;
    private int _visibleChunks;
    private bool _maskDirty;

    // Podklady materiálov sa načítajú tu, nie v _Ready, aby chyba prišla do Main a Main ju ohlási po slovensky.
    public TerrainView(DeformableGround ground, Func<double, double, Color> colourAt, Func<double, double, GroundMix> mixAt)
    {
        ArgumentNullException.ThrowIfNull(ground);
        ArgumentNullException.ThrowIfNull(colourAt);
        ArgumentNullException.ThrowIfNull(mixAt);
        _ground = ground;
        _colourAt = colourAt;
        _mixAt = mixAt;
        for (int i = 0; i < SurfaceNames.Length; i++)
        {
            _albedoHeight[i] = LoadSurface(SurfaceNames[i], "albedo_height.webp");
            _normalRough[i] = LoadSurface(SurfaceNames[i], "normal_rough.jpg");
        }

        _chunkColumns = ground.ChunkColumns;
        _chunkRows = ground.ChunkRows;
        _chunks = new FineChunk?[_chunkColumns * _chunkRows];
        _pendingFlag = new bool[_chunks.Length];
        _mask = new byte[_chunks.Length];
        _copyBytes = new byte[_copy.Length * sizeof(float)];
    }

    // Jemný blok (cx, cz) sa prekreslil alebo odstránil; počúva ho tráva, ktorá sa v ňom musí narovnať alebo doplniť.
    public event Action<int, int>? ChunkRedrawn;

    // Počet jemných blokov, ktoré sa teraz kreslia.
    public int VisibleChunks => _visibleChunks;

    // Počet zmenených blokov, ktoré ešte čakajú na prekreslenie.
    public int PendingChunks => _pending.Count;

    // Počet blokov prekreslených od štartu; skúška podľa neho vidí, že zem sa naozaj prekreslila.
    public int RedrawnChunks { get; private set; }

    public override void _Ready()
    {
        _detailTexture = BuildDetailTexture();
        BuildMaps();
        BuildMaskTexture();
        _chunkMesh = BuildChunkMesh();
        _chunkShader = GD.Load<Shader>("res://shaders/ground_chunk.gdshader");

        var groundShader = GD.Load<Shader>("res://shaders/ground.gdshader");
        _commonMaterial = NewMaterial(groundShader, 0.95f);
        _slickMaterial = NewMaterial(groundShader, 0.3f);
        _commonMaterial.SetShaderParameter("chunk_mask", _maskTexture);
        _slickMaterial.SetShaderParameter("chunk_mask", _maskTexture);
        AddChild(BuildBaseMesh());

        Flush();
    }

    public override void _Process(double delta) => Update(MaxChunksPerFrame);

    // Prekreslí všetky zmenené bloky hneď.
    public void Flush() => Update(int.MaxValue);

    // Mapa vlhkosti sa prekreslí z jadra (vlhkosť sa dá meniť za jazdy).
    public void RefreshMoisture()
    {
        FillSoilBytes();
        _soilImage.SetData(TestTrack.GridSize, TestTrack.GridSize, false, Image.Format.Rg8, _soilBytes);
        _soilImage.GenerateMipmaps();
        _soilTexture.Update(_soilImage);
    }

    private void Update(int limit)
    {
        while (_ground.TryTakeDirtyChunk(out int cx, out int cz))
        {
            int index = cz * _chunkColumns + cx;
            if (!_pendingFlag[index])
            {
                _pendingFlag[index] = true;
                _pending.Enqueue(index);
            }
        }

        for (int done = 0; done < limit && _pending.Count > 0; done++)
        {
            int index = _pending.Dequeue();
            _pendingFlag[index] = false;
            int cx = index % _chunkColumns;
            int cz = index / _chunkColumns;
            UpdateChunk(cx, cz);
            RedrawnChunks++;
            ChunkRedrawn?.Invoke(cx, cz);
        }

        if (_maskDirty)
        {
            _maskDirty = false;
            _maskImage.SetData(_chunkColumns, _chunkRows, false, Image.Format.R8, _mask);
            _maskTexture.Update(_maskImage);
        }
    }

    private void UpdateChunk(int cx, int cz)
    {
        // Blok celý za okrajom mriežky nemá čo kresliť.
        double x0 = TestTrack.GridOrigin + cx * DeformableGround.ChunkSize;
        double z0 = TestTrack.GridOrigin + cz * DeformableGround.ChunkSize;
        double end = TestTrack.GridOrigin + TestTrack.GridSize - 1;
        if (x0 >= end || z0 >= end)
        {
            return;
        }

        _ground.CopyChunk(cx, cz, _copy);
        int index = cz * _chunkColumns + cx;
        if (!Scan(out float minHeight, out float maxHeight))
        {
            // Blok sa vrátil k pôvodnému tvaru; pôvodná sieť ho kreslí tiež dobre.
            RemoveChunk(index);
            return;
        }

        var chunk = _chunks[index];
        Buffer.BlockCopy(_copy, 0, _copyBytes, 0, _copyBytes.Length);
        _scratch.SetData(DeformableGround.ChunkTexels, DeformableGround.ChunkTexels, false, Image.Format.Rgbaf, _copyBytes);
        if (chunk is null)
        {
            chunk = NewChunk(x0, z0);
            _chunks[index] = chunk;
            chunk.Texture = ImageTexture.CreateFromImage(_scratch);
            chunk.Material.SetShaderParameter("height_map", chunk.Texture);
            AddChild(chunk.Instance);
            _visibleChunks++;
            _mask[index] = 255;
            _maskDirty = true;
        }
        else
        {
            chunk.Texture!.Update(_scratch);
        }

        // Obálka podľa najnižšej a najvyššej výšky bloku; sieť je v počiatku plochá, výšku dáva shader.
        chunk.Instance.CustomAabb = new Aabb(
            new Vector3(0, minHeight - 0.05f, 0),
            new Vector3((float)DeformableGround.ChunkSize, maxHeight - minHeight + 0.1f, (float)DeformableGround.ChunkSize));
    }

    // Vráti false, ak sa blok nelíši od pôvodného tvaru (žiadna zmena výšky ani rozbahnenie).
    private bool Scan(out float minHeight, out float maxHeight)
    {
        minHeight = float.MaxValue;
        maxHeight = float.MinValue;
        bool changed = false;
        for (int k = 0; k < _copy.Length; k += 4)
        {
            float height = _copy[k];
            minHeight = Math.Min(minHeight, height);
            maxHeight = Math.Max(maxHeight, height);
            if (_copy[k + 1] != 0 || _copy[k + 2] != 0)
            {
                changed = true;
            }
        }

        return changed;
    }

    private void RemoveChunk(int index)
    {
        var chunk = _chunks[index];
        if (chunk is null)
        {
            return;
        }

        RemoveChild(chunk.Instance);
        chunk.Instance.QueueFree();
        _chunks[index] = null;
        _visibleChunks--;
        _mask[index] = 0;
        _maskDirty = true;
    }

    private FineChunk NewChunk(double x0, double z0)
    {
        var material = new ShaderMaterial { Shader = _chunkShader };
        ApplyCommonParameters(material);
        var instance = new MeshInstance3D
        {
            Mesh = _chunkMesh,
            MaterialOverride = material,
            Position = new Vector3((float)x0, 0, (float)z0),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        return new FineChunk(instance, material);
    }

    private ShaderMaterial NewMaterial(Shader shader, float roughness)
    {
        var material = new ShaderMaterial { Shader = shader };
        ApplyCommonParameters(material);
        material.SetShaderParameter("base_roughness", roughness);
        material.SetShaderParameter("chunk_size", (float)DeformableGround.ChunkSize);
        return material;
    }

    private void ApplyCommonParameters(ShaderMaterial material)
    {
        material.SetShaderParameter("colour_map", _colourTexture);
        material.SetShaderParameter("mix_map", _mixTexture);
        material.SetShaderParameter("base_normal_map", _normalTexture);
        material.SetShaderParameter("soil_map", _soilTexture);
        for (int i = 0; i < SurfaceNames.Length; i++)
        {
            material.SetShaderParameter(SurfaceNames[i] + "_ah", _albedoHeight[i]);
            material.SetShaderParameter(SurfaceNames[i] + "_nr", _normalRough[i]);
        }

        material.SetShaderParameter("detail_map", _detailTexture);
        material.SetShaderParameter("map_origin", new Vector2((float)TestTrack.GridOrigin, (float)TestTrack.GridOrigin));
        material.SetShaderParameter("map_size", (float)TestTrack.GridSize);
    }

    private static Texture2D LoadSurface(string name, string kind)
    {
        string path = $"res://assets/ground/{name}_{kind}";
        return GD.Load<Texture2D>(path)
            ?? throw new InvalidOperationException($"Podklad {path} sa nedá načítať; spusti hru cez spusti.sh, ktorý podklady naimportuje.");
    }

    // Farba, zmes povrchov a vlhkosť s mäkkosťou: jeden pixel na vrchol mriežky.
    private void BuildMaps()
    {
        int size = TestTrack.GridSize;
        var colours = new byte[size * size * 3];
        var mixes = new byte[size * size * 4];
        var normals = new byte[size * size * 4];
        for (int row = 0; row < size; row++)
        {
            for (int column = 0; column < size; column++)
            {
                double x = TestTrack.GridOrigin + column;
                double z = TestTrack.GridOrigin + row;
                var colour = _colourAt(x, z);
                int k = (row * size + column) * 3;
                colours[k] = ToByte(colour.R);
                colours[k + 1] = ToByte(colour.G);
                colours[k + 2] = ToByte(colour.B);

                var mix = _mixAt(x, z);
                int m = (row * size + column) * 4;
                mixes[m] = ToByte((float)mix.Grass);
                mixes[m + 1] = ToByte((float)mix.Litter);
                mixes[m + 2] = ToByte((float)mix.Road);
                mixes[m + 3] = ToByte((float)mix.Mud);

                // Normála pôvodnej siete ako dve polovičné čísla (x, z); y sa v shaderi dopočíta.
                var normal = GodotConvert.ToGodot(_ground.Sample(x, z).Normal);
                BinaryPrimitives.WriteUInt16LittleEndian(normals.AsSpan(m), BitConverter.HalfToUInt16Bits((Half)normal.X));
                BinaryPrimitives.WriteUInt16LittleEndian(normals.AsSpan(m + 2), BitConverter.HalfToUInt16Bits((Half)normal.Z));
            }
        }

        var colourImage = Image.CreateFromData(size, size, false, Image.Format.Rgb8, colours);
        colourImage.GenerateMipmaps();
        _colourTexture = ImageTexture.CreateFromImage(colourImage);

        var mixImage = Image.CreateFromData(size, size, false, Image.Format.Rgba8, mixes);
        mixImage.GenerateMipmaps();
        _mixTexture = ImageTexture.CreateFromImage(mixImage);

        _normalTexture = ImageTexture.CreateFromImage(Image.CreateFromData(size, size, false, Image.Format.Rgh, normals));

        _soilBytes = new byte[size * size * 2];
        FillSoilBytes();
        _soilImage = Image.CreateFromData(size, size, false, Image.Format.Rg8, _soilBytes);
        _soilImage.GenerateMipmaps();
        _soilTexture = ImageTexture.CreateFromImage(_soilImage);
    }

    private void FillSoilBytes()
    {
        int size = TestTrack.GridSize;
        for (int row = 0; row < size; row++)
        {
            for (int column = 0; column < size; column++)
            {
                double x = TestTrack.GridOrigin + column;
                double z = TestTrack.GridOrigin + row;
                int k = (row * size + column) * 2;
                _soilBytes[k] = ToByte((float)_ground.MoistureAt(x, z));
                _soilBytes[k + 1] = _ground.IsSoft(x, z) ? (byte)255 : (byte)0;
            }
        }
    }

    private void BuildMaskTexture()
    {
        _maskImage = Image.CreateFromData(_chunkColumns, _chunkRows, false, Image.Format.R8, _mask);
        _maskTexture = ImageTexture.CreateFromImage(_maskImage);
    }

    private static byte ToByte(float value) => (byte)Math.Round(Math.Clamp(value, 0, 1) * 255);

    // Šum 512 × 512 sa opakuje; ground_common.gdshaderinc ho číta ako hrubú premenlivosť farby a váhy druhej mierky materiálov.
    private static ImageTexture BuildDetailTexture()
    {
        var noise = new FastNoiseLite { Frequency = 0.03f, Seed = 11 };
        var image = noise.GetSeamlessImage(DetailSize, DetailSize);
        image.Convert(Image.Format.L8);
        image.GenerateMipmaps();
        return ImageTexture.CreateFromImage(image);
    }

    // Spoločná plochá sieť jemného bloku: 65 × 65 vrcholov po 6.25 cm, výšku dáva shader.
    private static ArrayMesh BuildChunkMesh()
    {
        var vertices = new Vector3[MeshVertices * MeshVertices];
        var normals = new Vector3[vertices.Length];
        for (int j = 0; j < MeshVertices; j++)
        {
            for (int i = 0; i < MeshVertices; i++)
            {
                vertices[j * MeshVertices + i] = new Vector3((float)(i * DeformableGround.FineCell), 0, (float)(j * DeformableGround.FineCell));
                normals[j * MeshVertices + i] = Vector3.Up;
            }
        }

        var indices = new List<int>();
        for (int j = 0; j < MeshVertices - 1; j++)
        {
            for (int i = 0; i < MeshVertices - 1; i++)
            {
                int a = j * MeshVertices + i;
                int b = a + 1;
                int c = a + MeshVertices;
                int d = c + 1;
                // Rovnaké poradie ako v pôvodnej sieti (Godot má prednú stranu v smere hodinových ručičiek zhora): (a, b, d) a (a, d, c).
                indices.AddRange([a, b, d, a, d, c]);
            }
        }

        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, SurfaceArrays(vertices, normals, indices.ToArray()));
        return mesh;
    }

    // Pôvodná sieť: klzká plocha ide do vlastnej plochy s lesklejším materiálom, ostatné trojuholníky do prvej.
    private MeshInstance3D BuildBaseMesh()
    {
        int size = TestTrack.GridSize;
        var vertices = new Vector3[size * size];
        var normals = new Vector3[vertices.Length];
        var surfaces = new byte[vertices.Length];
        for (int row = 0; row < size; row++)
        {
            for (int column = 0; column < size; column++)
            {
                int i = row * size + column;
                double x = TestTrack.GridOrigin + column;
                double z = TestTrack.GridOrigin + row;
                vertices[i] = new Vector3((float)x, (float)_ground.BaseHeight(x, z), (float)z);
                normals[i] = GodotConvert.ToGodot(_ground.Sample(x, z).Normal);
                surfaces[i] = _ground.GetSurface(x, z);
            }
        }

        var common = new List<int>();
        var slick = new List<int>();
        for (int row = 0; row < size - 1; row++)
        {
            for (int column = 0; column < size - 1; column++)
            {
                int a = row * size + column;
                int b = a + 1;
                int c = a + size;
                int d = c + 1;
                var target = surfaces[a] == TestTrack.Slick ? slick : common;
                target.AddRange([a, b, d, a, d, c]);
            }
        }

        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, SurfaceArrays(vertices, normals, common.ToArray()));
        var instance = new MeshInstance3D { Mesh = mesh };
        instance.SetSurfaceOverrideMaterial(0, _commonMaterial);
        if (slick.Count > 0)
        {
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, SurfaceArrays(vertices, normals, slick.ToArray()));
            instance.SetSurfaceOverrideMaterial(1, _slickMaterial);
        }

        return instance;
    }

    private static Godot.Collections.Array SurfaceArrays(Vector3[] vertices, Vector3[] normals, int[] indices)
    {
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = vertices;
        arrays[(int)Mesh.ArrayType.Normal] = normals;
        arrays[(int)Mesh.ArrayType.Index] = indices;
        return arrays;
    }

    // Uzol jemného bloku; textúra výšok sa vytvorí pri prvom naplnení.
    private sealed class FineChunk(MeshInstance3D instance, ShaderMaterial material)
    {
        public MeshInstance3D Instance { get; } = instance;

        public ShaderMaterial Material { get; } = material;

        public ImageTexture? Texture { get; set; }
    }
}
