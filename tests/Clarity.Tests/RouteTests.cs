using Clarity.Audio;

public sealed class RouteTests
{
    [Fact]
    public void OldFramesDropAndShortReadsEndInSilence()
    {
        var route = new RouteBuffer();
        for (int i = 1; i <= 5; i++)
            route.Write(Enumerable.Repeat(i / 10f, 480).ToArray());
        Assert.Equal(1, route.Dropped);
        float[] stereo = new float[3842];
        route.Read(stereo, 2, false);
        Assert.Equal(.2f, stereo[0]);
        Assert.Equal(.5f, stereo[^3]);
        Assert.Equal(0, stereo[^2]);
        Assert.Equal(0, stereo[^1]);
        Assert.Equal(1, route.Underruns);
    }

    [Fact]
    public void MuteDropsQueueAndBypassHistory()
    {
        var queue = new RouteBuffer();
        using var stream = new CaptureStream(queue);
        float[] voice = Enumerable.Repeat(.5f, 960).ToArray();
        float[] read = new float[960];
        stream.SetMode(false, true);
        stream.Push(voice, 1);
        Assert.Equal(.5f, stream.OutputPeak);
        stream.SetMode(true, true);
        Assert.Equal(0, queue.Count);
        stream.Push(voice, 1);
        Assert.Equal(.5f, stream.InputPeak);
        Assert.Equal(0, stream.OutputPeak);
        queue.Read(read, 1, true);
        Assert.Equal(new float[960], read);
        stream.SetMode(false, true);
        stream.Push(new float[960], 1);
        queue.Read(read, 1, false);
        Assert.Equal(new float[960], read);
        queue.Write(voice.AsSpan(0,480));
        queue.Read(read, 1, true);
        Assert.Equal(0, queue.Count);
        Assert.Equal(new float[960], read);
    }

    [Fact]
    public void EstimateKnownDelayFromIndependentPacketBoundaries()
    {
        var mic = new SignalTrace(0);
        var observed = new SignalTrace(0);
        Random random = new(1);
        float[] signal = new float[60000];
        for (int i = 0; i < signal.Length; i += 96)
            signal.AsSpan(i, Math.Min(96, signal.Length-i)).Fill(random.NextSingle());
        mic.Add(0, signal, 1);
        for (int i = 0; i < signal.Length; i += 240)
            observed.Add(360000 + i * 10000000L / 48000, signal.AsSpan(i,240), 1);
        var match = mic.Compare(observed, 0, 500);
        Assert.Equal(36, match.DelayMs);
        Assert.True(match.Correlation > .99);
        Assert.Equal(-1, mic.Compare(new SignalTrace(0), 0, 500).DelayMs);
    }
}
