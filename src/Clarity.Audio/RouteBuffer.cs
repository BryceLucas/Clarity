namespace Clarity.Audio;

// Capture and render events share one worker. Bound drift by dropping old
// frames on overflow and zero filling underruns. Never replay old samples.
public sealed class RouteBuffer : IFrameSink
{
    private readonly float[] ring = new float[4 * FrameProcessor.Size];
    private int head;
    public int Count { get; private set; }
    public long Dropped { get; private set; }
    public long Underruns { get; private set; }
    public long Generation { get; private set; }

    public void Write(ReadOnlySpan<float> frame)
    {
        if (frame.Length != FrameProcessor.Size) throw new ArgumentException("Invalid frame.");
        if (Count + frame.Length > ring.Length)
        {
            head = (head + frame.Length) % ring.Length;
            Count -= frame.Length;
            Dropped++;
        }
        foreach (float sample in frame)
            ring[(head + Count++) % ring.Length] = sample;
    }

    public void Read(Span<float> destination, int channels, bool mute)
    {
        destination.Clear();
        if (channels is not (1 or 2) || destination.Length % channels != 0)
            throw new ArgumentException("Invalid render format.");
        if (mute)
        {
            if (Count != 0) Reset();
            return;
        }
        for (int i = 0; i < destination.Length; i += channels)
        {
            if (Count == 0) { Underruns++; break; }
            destination.Slice(i, channels).Fill(ring[head]);
            ring[head] = 0;
            head = (head + 1) % ring.Length;
            Count--;
        }
    }

    public void Reset()
    {
        Array.Clear(ring);
        Count = head = 0;
        Generation++;
    }
}
