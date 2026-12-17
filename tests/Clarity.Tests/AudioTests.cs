using Clarity.Audio;
using Clarity.Cli;
using NAudio.Wave;

public class AudioTests
{
    [Fact]
    public void MuteClearsHistoryAcrossBypass()
    {
        using var engine = new FrameProcessor();
        float[] signal = Enumerable.Repeat(.25f, 480).ToArray();
        float[] output = new float[480], silence = new float[480];
        engine.Process(signal, output);
        engine.Process(signal, output, bypass: true);
        Assert.Equal(signal, output);
        engine.Process(signal, output, bypass: true, mute: true);
        Assert.Equal(silence, output);
        engine.Process(silence, output);
        Assert.Equal(silence, output);
        engine.Process(silence, output, bypass: true);
        Assert.Equal(silence, output);
    }

    [Fact]
    public void InvalidInputFailsSilent()
    {
        using var engine = new FrameProcessor();
        var input = new float[480];
        input[45] = float.NaN;
        var output = Enumerable.Repeat(.5f, 480).ToArray();
        Assert.Throws<ArgumentException>(() => engine.Process(input, output));
        Assert.Equal(new float[480], output);
        Assert.Throws<ArgumentException>(() => engine.Process(new float[479], output));
    }

    [Fact]
    public void ProcessingLoopDoesNotAllocateManagedMemory()
    {
        using var engine = new FrameProcessor();
        float[] input = new float[480], output = new float[480];
        input[0] = .5f;
        engine.Process(input, output);
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++) engine.Process(input, output);
        Assert.Equal(start, GC.GetAllocatedBytesForCurrentThread());
    }

    [Theory]
    [InlineData("process")]
    [InlineData("bypass")]
    [InlineData("mute")]
    public void FileRoundTrip(string mode)
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            string source = Path.Combine(dir.FullName, "input.wav");
            string dest = Path.Combine(dir.FullName, "out.wav");
            byte[] data = new byte[2 * 96017];
            var random = new Random(42);
            for (int i = 0; i < data.Length; i += 2)
                BitConverter.TryWriteBytes(data.AsSpan(i), (short)random.Next(-3000, 3001));
            using (var writer = new WaveFileWriter(source, new WaveFormat(48000, 16, 1)))
                writer.Write(data, 0, data.Length);
            var result = Benchmark.Run(source, dest, mode);
            Assert.Equal(data.Length / 2, result.Samples);
            using var reader = new WaveFileReader(dest);
            Assert.Equal(data.Length, reader.Length);
            byte[] actual = new byte[data.Length];
            reader.ReadExactly(actual);
            if (mode == "bypass") Assert.Equal(data, actual);
            if (mode == "mute") Assert.Equal(new byte[data.Length], actual);
            if (mode == "process")
            {
                Assert.InRange(result.Output, 0.000001, result.Input * .8);
                Assert.Contains(actual, b => b != 0);
            }
        }
        finally { dir.Delete(true); }
    }
}
