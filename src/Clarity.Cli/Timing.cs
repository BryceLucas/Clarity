using System.Diagnostics;
using Clarity.Audio;
using NAudio.Wave;

namespace Clarity.Cli;

internal static class Timing
{
    // Local fixtures only. Exclude decoding, startup, warmup and output I/O.
    public static void Measure(string path)
    {
        using var reader = new WaveFileReader(path);
        if (reader.WaveFormat.SampleRate != 48000 || reader.WaveFormat.Channels != 1 ||
            reader.Length > 12_000_000 || reader.SampleCount < 480)
            throw new InvalidDataException("Expected a short 48 kHz mono test WAV.");
        var samples = new float[reader.SampleCount];
        var provider = reader.ToSampleProvider();
        if (provider.Read(samples, 0, samples.Length) != samples.Length)
            throw new InvalidDataException("Short fixture.");
        using var process = Process.GetCurrentProcess();
        foreach (bool bypass in new[] { true, false })
        {
            using var engine = new FrameProcessor();
            int frames = samples.Length / 480;
            var ticks = new long[frames * 5];
            var output = new float[480];
            for (int i = 0; i < 100; i++)
                engine.Process(samples.AsSpan(i % frames * 480, 480), output, bypass);
            var start = process.TotalProcessorTime;
            for (int i = 0; i < ticks.Length; i++)
            {
                long t = Stopwatch.GetTimestamp();
                engine.Process(samples.AsSpan(i % frames * 480, 480), output, bypass);
                ticks[i] = Stopwatch.GetTimestamp() - t;
            }
            double cpu = (process.TotalProcessorTime-start).TotalSeconds;
            Array.Sort(ticks);
            double Ms(int percentile) => 1000d * ticks[ticks.Length * percentile / 100] / Stopwatch.Frequency;
            Console.WriteLine($"Bypass={bypass} frames={ticks.Length} p50={Ms(50):F3} ms p95={Ms(95):F3} ms CPU/core={cpu * 10000 / ticks.Length:F2}%");
        }
    }
}
