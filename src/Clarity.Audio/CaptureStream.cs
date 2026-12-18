namespace Clarity.Audio;

// Synchronous consumer. The route must copy into its own bounded queue
// before returning and discard pending samples on reset.
public interface IFrameSink
{
    void Write(ReadOnlySpan<float> frame);
    void Reset();
}

public sealed class CaptureStream(IFrameSink sink) : IDisposable
{
    private readonly FrameProcessor processor = new();
    private readonly float[] input = new float[FrameProcessor.Size];
    private readonly float[] output = new float[FrameProcessor.Size];
    private int filled;
    private bool stopped;
    public long Clipped { get; private set; }
    public long Discontinuities { get; private set; }

    private bool muted, bypass;
    public float InputPeak { get; private set; }
    public float OutputPeak { get; private set; }

    public void SetMode(bool mute, bool bypassed)
    {
        ObjectDisposedException.ThrowIf(stopped, this);
        if (muted == mute && bypass == bypassed) return;
        muted = mute;
        bypass = bypassed;
        Flush();
    }

    public void Push(ReadOnlySpan<float> packet, int channels, bool discontinuity = false)
    {
        ObjectDisposedException.ThrowIf(stopped, this);
        try
        {
            if (channels is not (1 or 2) || packet.Length % channels != 0)
                throw new ArgumentException("Expected interleaved mono or stereo.");
            if (discontinuity)
            {
                Discontinuities++;
                Flush();
            }
            for (int i = 0; i < packet.Length; i += channels)
            {
                float sample = Normalize(packet[i]);
                if (channels == 2) sample = (sample + Normalize(packet[i+1])) * .5f;
                input[filled++] = sample;
                if (filled != input.Length) continue;
                processor.Process(input, output, bypass, muted);
                InputPeak = Peak(input);
                OutputPeak = Peak(output);
                sink.Write(output);
                filled = 0;
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private static float Peak(float[] frame)
    {
        float peak = 0;
        foreach (float sample in frame) peak = Math.Max(peak, Math.Abs(sample));
        return peak;
    }

    private float Normalize(float sample)
    {
        if (!float.IsFinite(sample)) throw new InvalidDataException("Invalid microphone data.");
        if (Math.Abs(sample) >= 1) Clipped++;
        return Math.Clamp(sample, -1, 1);
    }

    private void Flush()
    {
        filled = 0;
        InputPeak = OutputPeak = 0;
        Array.Clear(input);
        processor.Process(input, output, mute: true);
        sink.Reset();
    }

    public void Dispose()
    {
        if (stopped) return;
        stopped = true;
        try { Flush(); }
        finally { processor.Dispose(); }
    }
}
