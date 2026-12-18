namespace Clarity.Audio;

// Test-only 2 ms energy bins on a common WASAPI QPC clock. No waveforms.
public sealed class SignalTrace(long origin100ns)
{
    private const int Bins = 5000;
    private readonly double[] energy = new double[Bins];
    private readonly int[] counts = new int[Bins];
    private double total;
    public int Samples { get; private set; }
    public double Rms => Math.Sqrt(total / Math.Max(1, Samples));
    public float Peak { get; private set; }

    public void Add(long time100ns, ReadOnlySpan<float> packet, int channels)
    {
        for (int i = 0; i < packet.Length; i += channels)
        {
            long offset = time100ns - origin100ns + (long)(i / channels) * 10000000 / 48000;
            if (offset < 0 || offset >= Bins * 20000L) continue;
            int bin = (int)(offset / 20000);
            double power = 0;
            for (int c = 0; c < channels; c++)
            {
                float value = packet[i+c];
                if (!float.IsFinite(value)) throw new InvalidDataException("Invalid endpoint sample.");
                Peak = Math.Max(Peak, Math.Abs(value));
                power += value * value / channels;
            }
            total += power;
            energy[bin] += power;
            counts[bin]++;
            Samples++;
        }
    }

    private double Level(int i) => Math.Sqrt(energy[i] / counts[i]);

    public (int DelayMs, double Correlation) Compare(SignalTrace output, int start, int length)
    {
        double best = 0;
        int delay = -1;
        for (int lag = 0; lag <= 250; lag++)
        {
            double x = 0, y = 0, xx = 0, yy = 0, xy = 0;
            int n = 0;
            for (int i = start; i < start + length; i++)
            {
                if (counts[i] == 0 || output.counts[i+lag] == 0) continue;
                double a = Level(i), b = output.Level(i+lag);
                x += a; y += b; xx += a*a; yy += b*b; xy += a*b; n++;
            }
            if (n < length * .95) continue;
            double vx = xx - x*x/n, vy = yy - y*y/n;
            if (vx <= 1e-10 || vy <= 1e-10) continue;
            double score = (xy - x*y/n) / Math.Sqrt(vx*vy);
            if (score > best) (delay, best) = (lag * 2, score);
        }
        return (delay, best);
    }
}
