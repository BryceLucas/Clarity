using Clarity.Audio;

public class CaptureTests
{
    private sealed class Sink : IFrameSink
    {
        public List<float[]> Frames = [];
        public int Resets;
        public void Write(ReadOnlySpan<float> frame) => Frames.Add(frame.ToArray());
        public void Reset() { Frames.Clear(); Resets++; }
    }

    [Fact]
    public void SplitStereoIsEquivalentToMono()
    {
        var sink = new Sink();
        using var capture = new CaptureStream(sink);
        var stereo = new float[2880];
        for (int i = 0; i < stereo.Length; i += 2) stereo[i] = 2;
        capture.Push(stereo.AsSpan(0, 62), 2);
        capture.Push(stereo.AsSpan(62), 2);
        Assert.Equal(1440, capture.Clipped);
        Assert.Equal(3, sink.Frames.Count);
        using var reference = new FrameProcessor();
        var expected = new float[480];
        foreach (var frame in sink.Frames)
        {
            reference.Process(Enumerable.Repeat(.5f, 480).ToArray(), expected);
            Assert.Equal(expected, frame);
        }
    }

    [Fact]
    public void DiscontinuityDropsPartialAndDelayedSamples()
    {
        var sink = new Sink();
        using var capture = new CaptureStream(sink);
        capture.Push(Enumerable.Repeat(.3f, 959).ToArray(), 1);
        capture.Push(new float[481], 1, true);
        Assert.Equal(1, capture.Discontinuities);
        Assert.Equal(new float[480], Assert.Single(sink.Frames));
        capture.Dispose();
        Assert.Empty(sink.Frames);
        Assert.Throws<ObjectDisposedException>(() => capture.Push(new float[480], 1));
    }

    [Fact]
    public void FaultFlushesSinkAndRequiresRestart()
    {
        var sink = new Sink();
        using var capture = new CaptureStream(sink);
        capture.Push(new float[960], 1);
        Assert.Throws<InvalidDataException>(() => capture.Push([float.NaN], 1));
        Assert.Empty(sink.Frames);
        Assert.Throws<ObjectDisposedException>(() => capture.Push([0], 1));
    }
}
