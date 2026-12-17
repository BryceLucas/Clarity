using System.Diagnostics;
using Clarity.Audio;
using NAudio.Wave;
using static Clarity.Audio.FrameProcessor;

namespace Clarity.Cli;

public static class Benchmark
{
    public static (long Samples, double Input, double Output, double Milliseconds)
        Run(string source, string destination, string mode)
    {
        if (mode is not ("process" or "bypass" or "mute"))
            throw new ArgumentException("Unknown mode.");
        using var reader = new WaveFileReader(source);
        var format = reader.WaveFormat;
        if (format.Encoding != WaveFormatEncoding.Pcm || format.Channels != 1 ||
            format.BitsPerSample != 16 || format.SampleRate != Rate || format.BlockAlign != 2 ||
            reader.Length == 0 || reader.Length % 2 != 0)
            throw new InvalidDataException("Expected nonempty mono 48 kHz PCM16 WAV.");

        using var processor = new FrameProcessor();
        using var stream = File.Open(destination, FileMode.CreateNew, FileAccess.Write);
        using var writer = new WaveFileWriter(stream, format);
        var bytes = new byte[2 * Size];
        var input = new float[Size];
        var output = new float[Size];
        var timer = new Stopwatch();
        double before = 0, after = 0;
        long remaining = reader.Length / 2;
        int pending = 0;
        // Pad the final frame, drain one frame and trim to the exact input length.
        while (remaining > 0 || pending > 0)
        {
            int count = (int)Math.Min(remaining, Size);
            reader.ReadExactly(bytes.AsSpan(0, count * 2));
            Array.Clear(input);
            for (int i = 0; i < count; i++)
            {
                input[i] = BitConverter.ToInt16(bytes, 2 * i) / 32768f;
                before += input[i] * input[i];
            }
            timer.Start();
            processor.Process(input, output, mode == "bypass", mode == "mute");
            timer.Stop();
            for (int i = 0; i < pending; i++)
            {
                short sample = (short)Math.Clamp(MathF.Round(output[i] * 32768), short.MinValue, short.MaxValue);
                BitConverter.TryWriteBytes(bytes.AsSpan(2 * i), sample);
                after += Math.Pow(sample / 32768d, 2);
            }
            writer.Write(bytes, 0, pending * 2);
            pending = count;
            remaining -= count;
        }
        long length = reader.Length / 2;
        return (length, Math.Sqrt(before / length), Math.Sqrt(after / length), timer.Elapsed.TotalMilliseconds);
    }
}
