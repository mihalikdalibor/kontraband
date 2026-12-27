namespace Kontraband.Physics;

// Jedna jemná bunka zeme: zmena výšky oproti pôvodnému tvaru, stlačenie a rozbahnenie.
internal struct SoilCell
{
    public float Dh;
    public float Compaction;
    public float Kneading;
}

// Zem, ktorú vie zabárať a vyhrabať. Pôvodný tvar a trenie drží GridGround. Zmeny sú v jemnej mriežke
// (bunka 6,25 cm) uložené po blokoch 64 × 64 buniek, takže pamäť zaberajú iba dotknuté miesta.
public sealed class DeformableGround : IGround
{
    public const double FineCell = 0.0625;

    // Blok má 64 × 64 buniek, teda 4 × 4 m.
    public const int ChunkCells = 64;
    public const double ChunkSize = 4;

    // Blok sa kopíruje aj s jednou bunkou okraja na každú stranu: 67 × 67 buniek.
    public const int ChunkTexels = ChunkCells + 3;

    private const int ChunkShift = 6;
    private const int ChunkMask = ChunkCells - 1;
    private const int ChunkValues = 4;

    private static readonly SoilCell Empty = default;

    private readonly GridGround _grid;
    private readonly double _originX;
    private readonly double _originZ;
    private readonly double _cell;
    private readonly int _columns;
    private readonly int _rows;
    private readonly float[] _moisture;
    private readonly int _fineColumns;
    private readonly int _fineRows;
    private readonly SoilCell[]?[] _chunks;
    private readonly bool[] _queued;
    private readonly Queue<int> _dirty = new();
    private SoilConfig _config;
    private SoilCell _waste;
    private int _chunkCount;

    // Vlhkosť pre každý vrchol mriežky sa berie z moisture (0 až 1); posun z configu pridáva MoistureAt.
    public DeformableGround(double originX, double originZ, double cell, int columns, int rows, float[] heights, byte[] surfaces, float[] moisture, SoilConfig config)
    {
        ArgumentNullException.ThrowIfNull(heights);
        ArgumentNullException.ThrowIfNull(surfaces);
        ArgumentNullException.ThrowIfNull(moisture);
        ArgumentNullException.ThrowIfNull(config);
        if (moisture.Length != heights.Length)
        {
            throw new ArgumentException("Vlhkostí musí byť rovnako veľa ako výšok.", nameof(moisture));
        }

        foreach (float value in moisture)
        {
            if (!(value >= 0 && value <= 1))
            {
                throw new ArgumentException("Vlhkosť musí byť v intervale 0 až 1.", nameof(moisture));
            }
        }

        var friction = new double[SoilConfig.SurfaceCount];
        for (int surface = 0; surface < friction.Length; surface++)
        {
            friction[surface] = config.Friction((byte)surface);
        }

        _grid = new GridGround(originX, originZ, cell, columns, rows, heights, surfaces, friction);
        _originX = originX;
        _originZ = originZ;
        _cell = cell;
        _columns = columns;
        _rows = rows;
        _moisture = (float[])moisture.Clone();
        _fineColumns = FineCount((columns - 1) * cell);
        _fineRows = FineCount((rows - 1) * cell);
        ChunkColumns = (_fineColumns + ChunkCells - 1) / ChunkCells;
        ChunkRows = (_fineRows + ChunkCells - 1) / ChunkCells;
        _chunks = new SoilCell[ChunkColumns * ChunkRows][];
        _queued = new bool[ChunkColumns * ChunkRows];
        _config = config;
    }

    public int ChunkColumns { get; }

    public int ChunkRows { get; }

    // Počet blokov, v ktorých sú zmeny.
    public int ChunkCount => _chunkCount;

    internal SoilConfig Config => _config;

    public double BaseHeight(double x, double z) => BaseSample(x, z).Height;

    // Pôvodná výška plus zmena, pôvodná normála a suché trenie povrchu.
    public GroundSample Sample(double x, double z)
    {
        var s = BaseSample(x, z);
        return s with { Height = s.Height + DeltaAt(x, z) };
    }

    // Pôvodná výška, normála a trenie povrchu bez zmeny (Dh).
    internal GroundSample BaseSample(double x, double z) => _grid.Sample(x, z);

    public byte GetSurface(double x, double z) => _grid.GetSurface(x, z);

    public bool IsSoft(double x, double z) => SoilConfig.IsSoft(_grid.GetSurface(x, z));

    public double DeltaAt(double x, double z)
    {
        SampleCell(x, z, out double dh, out _, out _, out _, out _);
        return dh;
    }

    public double KneadingAt(double x, double z)
    {
        SampleCell(x, z, out _, out _, out double kneading, out _, out _);
        return kneading;
    }

    // Vlhkosť z vrcholov mriežky (bilineárne) s posunom zo SoilConfig, orezaná na 0 až 1.
    public double MoistureAt(double x, double z) => Math.Clamp(RawMoistureAt(x, z) + _config.MoistureOffset, 0, 1);

    // Prázdna bunka (nulová) je tam, kde nie je blok, alebo mimo mriežky.
    internal ref readonly SoilCell Peek(int i, int j)
    {
        if ((uint)i >= (uint)_fineColumns || (uint)j >= (uint)_fineRows)
        {
            return ref Empty;
        }

        var chunk = _chunks[(j >> ChunkShift) * ChunkColumns + (i >> ChunkShift)];
        if (chunk is null)
        {
            return ref Empty;
        }

        return ref chunk[((j & ChunkMask) << ChunkShift) + (i & ChunkMask)];
    }

    // Zápis do bunky vytvorí blok a označí ho. Mimo mriežky a na pevnom povrchu vráti odpadovú bunku, ktorá sa nikam nezapíše.
    internal ref SoilCell Edit(int i, int j)
    {
        _waste = default;
        if (!IsEditable(i, j))
        {
            return ref _waste;
        }

        int cx = i >> ChunkShift;
        int cz = j >> ChunkShift;
        int index = cz * ChunkColumns + cx;
        var chunk = _chunks[index];
        if (chunk is null)
        {
            chunk = new SoilCell[ChunkCells * ChunkCells];
            _chunks[index] = chunk;
            _chunkCount++;
        }

        MarkEdited(cx, cz, i & ChunkMask, j & ChunkMask);
        return ref chunk[((j & ChunkMask) << ChunkShift) + (i & ChunkMask)];
    }

    internal (int I, int J) CellOf(double x, double z) =>
        ((int)Math.Floor((x - _originX) / FineCell), (int)Math.Floor((z - _originZ) / FineCell));

    internal (double X, double Z) PositionOf(int i, int j) =>
        (_originX + i * FineCell, _originZ + j * FineCell);

    // Bilineárne z jemných buniek: zmena výšky, stlačenie, rozbahnenie a sklon zmeny výšky.
    internal void SampleCell(double x, double z, out double dh, out double compaction, out double kneading, out double slopeX, out double slopeZ)
    {
        double u = (x - _originX) / FineCell;
        double v = (z - _originZ) / FineCell;
        int i = (int)Math.Floor(u);
        int j = (int)Math.Floor(v);
        double tx = u - i;
        double tz = v - j;
        ref readonly var a = ref Peek(i, j);
        ref readonly var b = ref Peek(i + 1, j);
        ref readonly var c = ref Peek(i, j + 1);
        ref readonly var d = ref Peek(i + 1, j + 1);
        double wa = (1 - tx) * (1 - tz);
        double wb = tx * (1 - tz);
        double wc = (1 - tx) * tz;
        double wd = tx * tz;
        dh = a.Dh * wa + b.Dh * wb + c.Dh * wc + d.Dh * wd;
        compaction = a.Compaction * wa + b.Compaction * wb + c.Compaction * wc + d.Compaction * wd;
        kneading = a.Kneading * wa + b.Kneading * wb + c.Kneading * wc + d.Kneading * wd;
        slopeX = ((b.Dh - a.Dh) * (1 - tz) + (d.Dh - c.Dh) * tz) / FineCell;
        slopeZ = ((c.Dh - a.Dh) * (1 - tx) + (d.Dh - b.Dh) * tx) / FineCell;
    }

    // Jamka (delta < 0) alebo nános (delta > 0) okolo bodu pred jazdou. Profil 1,5·(1 − (r/radius)²), najviac 1.
    // Prekryté jamky sa nesčítajú: hlbší zásah vyhrá. Pevné bunky a miesta mimo mriežky sa vynechajú.
    public void Carve(double x, double z, double radius, double delta, double kneading)
    {
        if (!(double.IsFinite(x) && double.IsFinite(z) && double.IsFinite(delta)))
        {
            throw new ArgumentException("Súradnice a zmena výšky musia byť konečné čísla.");
        }

        if (!(radius > 0 && double.IsFinite(radius)))
        {
            throw new ArgumentException("Polomer musí byť konečné číslo väčšie ako 0.", nameof(radius));
        }

        if (!(kneading >= 0 && kneading <= 1))
        {
            throw new ArgumentException("Rozbahnenie musí byť v intervale 0 až 1.", nameof(kneading));
        }

        var (i0, j0) = CellOf(x - radius, z - radius);
        var (i1, j1) = CellOf(x + radius, z + radius);
        for (int j = Math.Max(j0, 0); j <= Math.Min(j1, _fineRows - 1); j++)
        {
            for (int i = Math.Max(i0, 0); i <= Math.Min(i1, _fineColumns - 1); i++)
            {
                var (px, pz) = PositionOf(i, j);
                double r = Math.Sqrt((px - x) * (px - x) + (pz - z) * (pz - z));
                if (r >= radius || !IsSoftCell(i, j))
                {
                    continue;
                }

                double t = Math.Min(1, 1.5 * (1 - (r / radius) * (r / radius)));
                ref readonly var current = ref Peek(i, j);
                double dh = current.Dh;
                if (delta < 0)
                {
                    dh = Math.Min(dh, delta * t);
                }
                else if (delta > 0)
                {
                    dh = Math.Max(dh, delta * t);
                }

                double kneadingNow = Math.Max(current.Kneading, kneading * t);
                if (dh == current.Dh && kneadingNow == current.Kneading)
                {
                    continue;
                }

                ref var cell = ref Edit(i, j);
                cell.Dh = (float)dh;
                cell.Kneading = (float)kneadingNow;
            }
        }
    }

    // Zahodí všetky zmeny; pôvodný tvar zeme ostane. Dotknuté bloky a ich susedia sa označia na prekreslenie.
    public void Reset()
    {
        for (int index = 0; index < _chunks.Length; index++)
        {
            if (_chunks[index] is null)
            {
                continue;
            }

            MarkNeighbourhood(index % ChunkColumns, index / ChunkColumns);
            _chunks[index] = null;
        }

        _chunkCount = 0;
    }

    // Nové hodnoty pre celú zem (zmena za jazdy): trenie pevných povrchov a vlhkosť. Existujúce bloky sa prekreslia.
    public void Configure(SoilConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        for (int surface = 0; surface < SoilConfig.SurfaceCount; surface++)
        {
            _grid.SetFriction(surface, config.Friction((byte)surface));
        }

        _config = config;
        for (int index = 0; index < _chunks.Length; index++)
        {
            if (_chunks[index] is not null)
            {
                MarkNeighbourhood(index % ChunkColumns, index / ChunkColumns);
            }
        }
    }

    // Vyberie ďalší zmenený blok na prekreslenie; každý blok je v rade najviac raz.
    public bool TryTakeDirtyChunk(out int cx, out int cz)
    {
        if (_dirty.Count == 0)
        {
            cx = 0;
            cz = 0;
            return false;
        }

        int index = _dirty.Dequeue();
        _queued[index] = false;
        cx = index % ChunkColumns;
        cz = index / ChunkColumns;
        return true;
    }

    // Blok s okrajom, 67 × 67 buniek po riadkoch. Každá bunka: výška vo svete, Dh, rozbahnenie, vlhkosť.
    // Mimo mriežky sa berie najbližšia platná bunka.
    public void CopyChunk(int cx, int cz, Span<float> target)
    {
        if ((uint)cx >= (uint)ChunkColumns)
        {
            throw new ArgumentOutOfRangeException(nameof(cx), cx, "Blok je mimo mriežky.");
        }

        if ((uint)cz >= (uint)ChunkRows)
        {
            throw new ArgumentOutOfRangeException(nameof(cz), cz, "Blok je mimo mriežky.");
        }

        if (target.Length < ChunkTexels * ChunkTexels * ChunkValues)
        {
            throw new ArgumentException("Cieľ je menší ako 67 × 67 × 4 hodnôt.", nameof(target));
        }

        int k = 0;
        for (int b = -1; b < ChunkTexels - 1; b++)
        {
            int j = Math.Clamp(cz * ChunkCells + b, 0, _fineRows - 1);
            for (int a = -1; a < ChunkTexels - 1; a++)
            {
                int i = Math.Clamp(cx * ChunkCells + a, 0, _fineColumns - 1);
                var (x, z) = PositionOf(i, j);
                ref readonly var cell = ref Peek(i, j);
                target[k++] = (float)Sample(x, z).Height;
                target[k++] = cell.Dh;
                target[k++] = cell.Kneading;
                target[k++] = (float)MoistureAt(x, z);
            }
        }
    }

    private static int FineCount(double extent) => (int)Math.Floor(extent / FineCell + 1e-9) + 1;

    // Do bunky sa dá zapisovať, iba ak leží v mriežke a na mäkkom povrchu; inak sa zápis zahodí.
    internal bool IsEditable(int i, int j) => InsideGrid(i, j) && IsSoftCell(i, j);

    private bool InsideGrid(int i, int j) => (uint)i < (uint)_fineColumns && (uint)j < (uint)_fineRows;

    private bool IsSoftCell(int i, int j)
    {
        var (x, z) = PositionOf(i, j);
        return IsSoft(x, z);
    }

    // Bunka na okraji bloku patrí aj do susedného bloku (jeho kopírovaný okraj), preto označíme aj ten.
    private void MarkEdited(int cx, int cz, int localI, int localJ)
    {
        int dx = localI <= 1 ? -1 : localI >= ChunkMask ? 1 : 0;
        int dz = localJ <= 1 ? -1 : localJ >= ChunkMask ? 1 : 0;
        MarkDirty(cx, cz);
        if (dx != 0)
        {
            MarkDirty(cx + dx, cz);
        }

        if (dz != 0)
        {
            MarkDirty(cx, cz + dz);
        }

        if (dx != 0 && dz != 0)
        {
            MarkDirty(cx + dx, cz + dz);
        }
    }

    private void MarkNeighbourhood(int cx, int cz)
    {
        for (int dz = -1; dz <= 1; dz++)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                MarkDirty(cx + dx, cz + dz);
            }
        }
    }

    private void MarkDirty(int cx, int cz)
    {
        if ((uint)cx >= (uint)ChunkColumns || (uint)cz >= (uint)ChunkRows)
        {
            return;
        }

        int index = cz * ChunkColumns + cx;
        if (_queued[index])
        {
            return;
        }

        _queued[index] = true;
        _dirty.Enqueue(index);
    }

    // Vlhkosť z vrcholov mriežky, bilineárne; mimo mriežky okrajová hodnota.
    private double RawMoistureAt(double x, double z)
    {
        double fx = ToGrid(x, _originX, _columns);
        double fz = ToGrid(z, _originZ, _rows);
        int column = Math.Min((int)fx, _columns - 2);
        int row = Math.Min((int)fz, _rows - 2);
        double tx = fx - column;
        double tz = fz - row;
        int i00 = row * _columns + column;
        int i10 = i00 + 1;
        int i01 = i00 + _columns;
        int i11 = i01 + 1;
        double low = _moisture[i00] + (_moisture[i10] - _moisture[i00]) * tx;
        double high = _moisture[i01] + (_moisture[i11] - _moisture[i01]) * tx;
        return low + (high - low) * tz;
    }

    private double ToGrid(double world, double origin, int count)
    {
        double f = (world - origin) / _cell;
        return double.IsNaN(f) ? 0 : Math.Clamp(f, 0, count - 1);
    }
}
