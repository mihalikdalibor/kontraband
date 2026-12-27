namespace Kontraband.Physics;

// Vrchol (stĺpec, riadok) leží v (originX + stĺpec·cell, originZ + riadok·cell); riadok rastie s +Z.
public sealed class GridGround : IGround
{
    private readonly double _originX;
    private readonly double _originZ;
    private readonly double _cell;
    private readonly int _columns;
    private readonly int _rows;
    private readonly float[] _heights;
    private readonly byte[] _surfaces;
    private readonly double[] _frictionBySurface;
    private readonly Vec3[] _normals;

    public GridGround(double originX, double originZ, double cell, int columns, int rows, float[] heights, byte[] surfaces, double[] frictionBySurface)
    {
        ArgumentNullException.ThrowIfNull(heights);
        ArgumentNullException.ThrowIfNull(surfaces);
        ArgumentNullException.ThrowIfNull(frictionBySurface);
        if (!(double.IsFinite(originX) && double.IsFinite(originZ)))
        {
            throw new ArgumentException("Počiatok mriežky musí byť konečné číslo.");
        }

        if (!(cell > 0 && double.IsFinite(cell)))
        {
            throw new ArgumentException("Veľkosť bunky musí byť konečné číslo väčšie ako 0.", nameof(cell));
        }

        if (columns < 2 || rows < 2)
        {
            throw new ArgumentException("Mriežka musí mať aspoň 2 stĺpce a 2 riadky.");
        }

        if ((long)columns * rows != heights.Length || surfaces.Length != heights.Length)
        {
            throw new ArgumentException("Polia výšok a povrchov musia mať columns × rows prvkov.");
        }

        for (int i = 0; i < heights.Length; i++)
        {
            if (!float.IsFinite(heights[i]))
            {
                throw new ArgumentException("Výška vrcholu musí byť konečné číslo.", nameof(heights));
            }

            if (surfaces[i] >= frictionBySurface.Length)
            {
                throw new ArgumentException("Vrchol má povrch, ktorý nemá trenie v poli frictionBySurface.", nameof(surfaces));
            }
        }

        foreach (double friction in frictionBySurface)
        {
            ValidateFriction(friction, nameof(frictionBySurface));
        }

        _originX = originX;
        _originZ = originZ;
        _cell = cell;
        _columns = columns;
        _rows = rows;
        _heights = (float[])heights.Clone();
        _surfaces = (byte[])surfaces.Clone();
        _frictionBySurface = (double[])frictionBySurface.Clone();

        _normals = new Vec3[heights.Length];
        for (int row = 0; row < rows; row++)
        {
            for (int column = 0; column < columns; column++)
            {
                _normals[row * columns + column] = VertexNormal(column, row);
            }
        }
    }

    public GroundSample Sample(double x, double z)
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

        double height = Lerp(
            Lerp(_heights[i00], _heights[i10], tx),
            Lerp(_heights[i01], _heights[i11], tx),
            tz);
        var normal = Lerp(
            Lerp(_normals[i00], _normals[i10], tx),
            Lerp(_normals[i01], _normals[i11], tx),
            tz).Normalized();

        return new GroundSample(height, normal, _frictionBySurface[_surfaces[NearestIndex(fx, fz)]]);
    }

    public double GetHeight(int column, int row)
    {
        if ((uint)column >= (uint)_columns)
        {
            throw new ArgumentOutOfRangeException(nameof(column), column, "Stĺpec je mimo mriežky.");
        }

        if ((uint)row >= (uint)_rows)
        {
            throw new ArgumentOutOfRangeException(nameof(row), row, "Riadok je mimo mriežky.");
        }

        return _heights[row * _columns + column];
    }

    public byte GetSurface(double x, double z) =>
        _surfaces[NearestIndex(ToGrid(x, _originX, _columns), ToGrid(z, _originZ, _rows))];

    public void SetFriction(int surface, double value)
    {
        if ((uint)surface >= (uint)_frictionBySurface.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(surface), surface, "Povrch nie je v mriežke.");
        }

        ValidateFriction(value, nameof(value));
        _frictionBySurface[surface] = value;
    }

    // Centrálny rozdiel; na okraji jednostranný. Oba sa delia skutočnou vzdialenosťou bodov (počet buniek medzi nimi).
    private Vec3 VertexNormal(int column, int row)
    {
        int west = Math.Max(column - 1, 0);
        int east = Math.Min(column + 1, _columns - 1);
        int north = Math.Max(row - 1, 0);
        int south = Math.Min(row + 1, _rows - 1);

        double dx = (GetHeight(east, row) - GetHeight(west, row)) / ((east - west) * _cell);
        double dz = (GetHeight(column, south) - GetHeight(column, north)) / ((south - north) * _cell);
        return new Vec3(-dx, 1, -dz).Normalized();
    }

    // Súradnica v mriežke ako desatinné číslo v rozsahu 0 až count − 1; NaN sa berie ako 0, ako vo Vehicle.Clamp.
    private double ToGrid(double world, double origin, int count)
    {
        double f = (world - origin) / _cell;
        return double.IsNaN(f) ? 0 : Math.Clamp(f, 0, count - 1);
    }

    private int NearestIndex(double fx, double fz) => (int)(fz + 0.5) * _columns + (int)(fx + 0.5);

    private static double Lerp(double a, double b, double t) => a + (b - a) * t;

    private static Vec3 Lerp(Vec3 a, Vec3 b, double t) => a + (b - a) * t;

    private static void ValidateFriction(double value, string paramName)
    {
        if (!(value >= 0 && double.IsFinite(value)))
        {
            throw new ArgumentException("Trenie musí byť konečné číslo, nie záporné.", paramName);
        }
    }
}
