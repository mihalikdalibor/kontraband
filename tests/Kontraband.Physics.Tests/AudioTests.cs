namespace Kontraband.Physics.Tests;

public sealed class AudioTests
{
    private const int Rate = 44100;

    private static int Samples(double seconds) => (int)Math.Round(seconds * Rate);

    private static float[] Engine(double rpm, double load, double seconds, bool running = true)
    {
        var synth = new EngineSynth(Rate);
        var buffer = new float[Samples(seconds)];
        synth.Fill(buffer, rpm, load, running);
        return buffer;
    }

    private static double Rms(ReadOnlySpan<float> x)
    {
        double sum = 0;
        foreach (float v in x)
            sum += v * v;
        return Math.Sqrt(sum / x.Length);
    }

    // Goertzel: jeden bin DFT na zadanej frekvencii, bez potreby celého spektra.
    private static double DftMagnitude(ReadOnlySpan<float> x, double freq)
    {
        double coeff = 2 * Math.Cos(2 * Math.PI * freq / Rate);
        double s1 = 0, s2 = 0;
        foreach (float sample in x)
        {
            double s = sample + coeff * s1 - s2;
            s2 = s1;
            s1 = s;
        }
        double power = s1 * s1 + s2 * s2 - coeff * s1 * s2;
        return Math.Sqrt(Math.Max(power, 0));
    }

    private static double StrongestFrequency(ReadOnlySpan<float> x, int fromHz, int toHz)
    {
        double bestFreq = fromHz, bestMagnitude = -1;
        for (int f = fromHz; f <= toHz; f++)
        {
            double m = DftMagnitude(x, f);
            if (m > bestMagnitude)
            {
                bestMagnitude = m;
                bestFreq = f;
            }
        }
        return bestFreq;
    }

    // Energia pásma: súčet štvorcov DFT po krokoch 100 Hz, aby sa pásma dali porovnať aj s rôznou šírkou.
    private static double BandEnergy(ReadOnlySpan<float> x, int fromHz, int toHz)
    {
        double sum = 0;
        for (int f = fromHz; f <= toHz; f += 100)
        {
            double m = DftMagnitude(x, f);
            sum += m * m;
        }
        return sum;
    }

    private static float[] EngineWithMuffler(double rpm, double load, double seconds, double cutoff)
    {
        var synth = new EngineSynth(Rate) { MufflerCutoff = cutoff };
        var buffer = new float[Samples(seconds)];
        synth.Fill(buffer, rpm, load, true);
        return buffer;
    }

    [Fact]
    public void Engine_FundamentalFollowsRpm()
    {
        var x = Engine(3000, 1, 1.0);

        double freq = StrongestFrequency(x, 20, 400);
        Assert.InRange(freq, 98, 102);
    }

    [Fact]
    public void Engine_OutputBoundedAndFinite()
    {
        double[] rpms = { 0, 800, 7000, double.NaN };
        double[] loads = { 0, 1, double.NaN };

        foreach (double rpm in rpms)
            foreach (double load in loads)
            {
                var x = Engine(rpm, load, 0.1);
                foreach (float v in x)
                {
                    Assert.True(float.IsFinite(v), $"výstup nie je konečný pri {rpm} ot./min, záťaž {load}");
                    Assert.True(Math.Abs(v) <= 1, $"|x| = {Math.Abs(v):F4} pri {rpm} ot./min, záťaž {load}");
                }
            }
    }

    [Fact]
    public void Engine_SilentWhenStopped()
    {
        var synth = new EngineSynth(Rate);
        var running = new float[Samples(1.0)];
        synth.Fill(running, 800, 1, true);

        var decay = new float[Samples(0.2)];
        synth.Fill(decay, 0, 1, false);

        var silent = new float[Samples(0.1)];
        synth.Fill(silent, 0, 1, false);

        double max = 0;
        foreach (float v in silent)
            max = Math.Max(max, Math.Abs(v));
        Assert.True(max < 0.001, $"motor zastavený, ale maximum je {max:G3}");
    }

    [Fact]
    public void Engine_LoadIsLouder()
    {
        double low = Rms(Engine(3000, 0, 0.5));
        double high = Rms(Engine(3000, 1, 0.5));

        Assert.True(high >= 1.5 * low, $"RMS pri záťaži 1 je {high:F4}, pri záťaži 0 {low:F4}");
    }

    [Fact]
    public void Engine_IsDeterministic()
    {
        var a = Engine(2500, 0.7, 0.5);
        var b = Engine(2500, 0.7, 0.5);

        Assert.Equal(a.Length, b.Length);
        for (int i = 0; i < a.Length; i++)
            Assert.True(a[i] == b[i], $"vzorka {i}: {a[i]} a {b[i]}");
    }

    [Fact]
    public void Engine_ChunkingDoesNotChangeOutput()
    {
        var whole = Engine(3000, 0.6, 1.0);

        var synth = new EngineSynth(Rate);
        var chunked = new float[whole.Length];
        int half = whole.Length / 2;
        synth.Fill(chunked.AsSpan(0, half), 3000, 0.6, true);
        synth.Fill(chunked.AsSpan(half), 3000, 0.6, true);

        double maxDiff = 0;
        for (int i = 0; i < whole.Length; i++)
            maxDiff = Math.Max(maxDiff, Math.Abs(whole[i] - chunked[i]));
        Assert.True(maxDiff <= 1e-6, $"najväčší rozdiel medzi jedným a dvoma volaniami je {maxDiff:G3}");
    }

    [Fact]
    public void Muffler_CutsHighsKeepsLows()
    {
        var open = Engine(3000, 0.3, 1.0);
        var muffled = EngineWithMuffler(3000, 0.3, 1.0, 900);

        double highDrop = 10 * Math.Log10(BandEnergy(open, 2000, 8000) / BandEnergy(muffled, 2000, 8000));
        double lowDrop = 10 * Math.Log10(BandEnergy(open, 100, 300) / BandEnergy(muffled, 100, 300));
        Assert.True(highDrop >= 6, $"na 2–8 kHz klesne energia o {highDrop:F1} dB, treba aspoň 6 dB");
        Assert.True(lowDrop <= 2, $"na 100–300 Hz klesne energia o {lowDrop:F1} dB, treba najviac 2 dB");
    }

    [Fact]
    public void Muffler_OffIsIdentical()
    {
        var plain = Engine(3000, 0.3, 0.5);
        var infinite = EngineWithMuffler(3000, 0.3, 0.5, double.PositiveInfinity);
        var huge = EngineWithMuffler(3000, 0.3, 0.5, 1e9);

        for (int i = 0; i < plain.Length; i++)
        {
            Assert.True(plain[i] == infinite[i], $"vzorka {i} s nekonečnou hranicou: {plain[i]} a {infinite[i]}");
            Assert.True(Math.Abs(plain[i] - huge[i]) <= 1e-6, $"vzorka {i} s hranicou 1 GHz: {plain[i]} a {huge[i]}");
        }
    }

    [Fact]
    public void Blocks_AreContinuous()
    {
        const int block = 1024;
        const int blocksAtEachRpm = 10;

        var synth = new EngineSynth(Rate);
        var x = new float[2 * blocksAtEachRpm * block];
        for (int b = 0; b < 2 * blocksAtEachRpm; b++)
        {
            double rpm = b < blocksAtEachRpm ? 3000 : 3200;
            synth.Fill(x.AsSpan(b * block, block), rpm, 0.5, true);
        }

        double maxInside = 0, maxBoundary = 0, rpmChangeJump = 0;
        for (int i = 0; i + 1 < x.Length; i++)
        {
            double jump = Math.Abs(x[i + 1] - x[i]);
            if ((i + 1) % block == 0)
            {
                maxBoundary = Math.Max(maxBoundary, jump);
                if (i + 1 == blocksAtEachRpm * block)
                    rpmChangeJump = jump;
            }
            else
                maxInside = Math.Max(maxInside, jump);
        }

        Assert.True(rpmChangeJump <= 1.5 * maxInside,
            $"skok na hranici 3000→3200 ot./min je {rpmChangeJump:F4}, najväčší skok vnútri blokov {maxInside:F4}");
        Assert.True(maxBoundary <= 1.5 * maxInside,
            $"najväčší skok na hraniciach blokov je {maxBoundary:F4}, najväčší skok vnútri blokov {maxInside:F4}");
    }

    [Fact]
    public void Tyre_SkidIsLouderThanRolling()
    {
        var skid = new float[Samples(0.5)];
        new TyreSynth(Rate).Fill(skid, 20, 1, 1);

        var rolling = new float[Samples(0.5)];
        new TyreSynth(Rate).Fill(rolling, 20, 0, 1);

        double skidRms = Rms(skid), rollingRms = Rms(rolling);
        Assert.True(skidRms >= 2 * rollingRms,
            $"RMS šmyku {skidRms:F4}, RMS kotúľania {rollingRms:F4}");
    }

    [Fact]
    public void Tyre_SilentAtRest()
    {
        var x = new float[Samples(0.5)];
        new TyreSynth(Rate).Fill(x, 0, 0, 1);

        double max = 0;
        foreach (float v in x)
            max = Math.Max(max, Math.Abs(v));
        Assert.True(max < 0.0001, $"stojace auto hrá s maximom {max:G3}");
    }

    [Fact]
    public void Tyre_SoftSurfaceDoesNotSqueal()
    {
        var hard = new float[Samples(0.5)];
        new TyreSynth(Rate).Fill(hard, 20, 1, 1);

        var soft = new float[Samples(0.5)];
        new TyreSynth(Rate).Fill(soft, 20, 1, 0);

        double hardPeak = 0, softPeak = 0;
        for (int f = 780; f <= 860; f++)
        {
            hardPeak = Math.Max(hardPeak, DftMagnitude(hard, f));
            softPeak = Math.Max(softPeak, DftMagnitude(soft, f));
        }

        Assert.True(softPeak <= 0.3 * hardPeak,
            $"na 780–860 Hz je na mäkkom povrchu {softPeak:F4}, na tvrdom {hardPeak:F4}");
    }

    [Fact]
    public void Tyre_OutputBoundedAndFinite()
    {
        double[] speeds = { 0, 5, 30, double.NaN };
        double[] skids = { 0, 1, double.NaN };
        double[] hardnesses = { 0, 1 };

        foreach (double speed in speeds)
            foreach (double skid in skids)
                foreach (double hardness in hardnesses)
                {
                    var x = new float[Samples(0.1)];
                    new TyreSynth(Rate).Fill(x, speed, skid, hardness);
                    foreach (float v in x)
                    {
                        Assert.True(float.IsFinite(v), $"výstup nie je konečný pri {speed} m/s, šmyk {skid}, tvrdosť {hardness}");
                        Assert.True(Math.Abs(v) <= 1, $"|x| = {Math.Abs(v):F4} pri {speed} m/s, šmyk {skid}, tvrdosť {hardness}");
                    }
                }
    }

    [Fact]
    public void Fill_DoesNotAllocate()
    {
        var engine = new EngineSynth(Rate);
        var tyre = new TyreSynth(Rate);
        var buffer = new float[1024];

        for (int i = 0; i < 100; i++)
        {
            engine.Fill(buffer, 3000, 0.5, true);
            tyre.Fill(buffer, 20, 1, 1);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
        {
            engine.Fill(buffer, 3000, 0.5, true);
            tyre.Fill(buffer, 20, 1, 1);
        }
        long after = GC.GetAllocatedBytesForCurrentThread();

        Assert.Equal(0L, after - before);
    }
}
