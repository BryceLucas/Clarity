using System.Diagnostics;
using System.Runtime.Versioning;
using Clarity.Audio;
using NAudio.CoreAudioApi;

namespace Clarity.Cli;

// Launched in another process. Neither the processor nor the route is referenced.
[SupportedOSPlatform("windows")]
internal static class Probe
{
    public static int Run(string mic, string cable, string mode)
    {
        if (mode is not ("mute" or "bypass" or "process"))
            throw new ArgumentException("Specify the expected mute, bypass or process state.");
        using var reference = new Endpoint(mic, "mic");
        using var observed = new Endpoint(cable, "probe");
        Console.WriteLine($"Reference {reference.Name} {mic} 48000 Hz float x{reference.Channels}");
        Console.WriteLine($"Observed {observed.Name} {cable} 48000 Hz float x{observed.Channels}");
        Console.WriteLine($"Testing {mode}. Speak with irregular pauses for 10 seconds.");
        WaitHandle[] handles = [reference.Ready, observed.Ready];
        Endpoint[] sources = [reference, observed];
        var start = Stopwatch.GetTimestamp();
        long origin = (long)(start * (10000000d / Stopwatch.Frequency)) + 5000000;
        SignalTrace[] trace = [new(origin), new(origin)];
        while (Stopwatch.GetElapsedTime(start).TotalSeconds < 10.6)
        {
            int index = WaitHandle.WaitAny(handles, 1000);
            if (index == WaitHandle.WaitTimeout) throw new IOException("No capture events.");
            var source = sources[index];
            var data = source.Read();
            if (data.IsEmpty) continue;
            if ((source.Flags & AudioClientBufferFlags.TimestampError) != 0 ||
                (source.Timestamp >= origin && (source.Flags & AudioClientBufferFlags.DataDiscontinuity) != 0))
                throw new IOException("Discontinuous capture or timestamp error. Repeat the test.");
            trace[index].Add(source.Timestamp, data, source.Channels);
        }
        var input = trace[0];
        var output = trace[1];
        Console.WriteLine($"Samples {input.Samples}/{output.Samples}, RMS {input.Rms:F6}/{output.Rms:F6}, output peak {output.Peak:F6}");
        if (input.Samples < 475200 || output.Samples < 475200 || input.Rms < .001)
            throw new IOException("Insufficient packets or reference activity. Test inconclusive.");
        if (mode == "mute")
        {
            bool quiet = output.Peak <= .00005f;
            Console.WriteLine(quiet ? "Silence observed. Confirm signal returns on unmute." : "FAIL: signal while muted.");
            return quiet ? 0 : 1;
        }

        var delays = new List<int>();
        for (int i = 0; i < 9; i++)
        {
            var match = input.Compare(output, i * 500, 500);
            if (match.Correlation >= .6 && match.DelayMs < 500) delays.Add(match.DelayMs);
        }
        if (delays.Count < 5 || output.Rms < .0001)
            throw new IOException("No reliable routed signal. Check the cable and repeat with distinct speech bursts.");
        delays.Sort();
        Console.WriteLine($"Matched {delays.Count}/9 windows. Delay median {delays[delays.Count/2]} ms, p95 {delays[^1]} ms. " +
            $"Relative level {20*Math.Log10(output.Rms/input.Rms):F2} dB. Compare the paired runs to verify processing changes.");
        return 0;
    }
}
