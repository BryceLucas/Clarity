using System.Diagnostics;
using System.Runtime.Versioning;
using Clarity.Audio;
using NAudio.CoreAudioApi;

namespace Clarity.Cli;

[SupportedOSPlatform("windows")]
internal sealed class Microphone
{
    private sealed class Discard : IFrameSink
    {
        public void Reset() { }
        public void Write(ReadOnlySpan<float> frame) { }
    }
    private sealed record Selection(string Id, bool Mute, bool Bypass);
    private volatile Selection selection;
    private readonly string? renderId;
    private readonly ManualResetEvent stop = new(false);
    private volatile string status = "Starting muted";
    private volatile CaptureStream? live;
    private volatile RouteBuffer? buffer;

    private Microphone(string id, string? render)
    {
        selection = new(id, true, false);
        renderId = render;
    }

    private static void List()
    {
        using var devices = new MMDeviceEnumerator();
        var active = devices.EnumerateAudioEndPoints(DataFlow.All, DeviceState.Active);
        for (int i = 0; i < active.Count; i++)
        {
            using var device = active[i];
            var kind = Endpoint.Kind(device);
            if (kind != "blocked" || device.DataFlow == DataFlow.Capture)
                Console.WriteLine($"{kind}  {device.FriendlyName}  {device.ID}");
        }
        Console.WriteLine("Verify the physical headset. Labels and form factors cannot exclude every virtual device.");
    }

    public static int Run(string[] args)
    {
        if (args is ["devices"]) { List(); return 0; }
        if (args is ["probe", var mic, var cable, var mode])
            return Probe.Run(mic, cable, mode);
        var session = new Microphone(args[1], args.Length == 3 ? args[2] : null);
        return session.Interact();
    }

    private int Interact()
    {
        Console.WriteLine(renderId == null ? "Dialer microphone unavailable. Local meter only."
            : "Isolated route test. Keep all calling apps closed. Mute affects only this stream.");
        Console.WriteLine("Commands: unmute, mute, bypass, process, switch <mic ID>, devices, quit");
        var worker = new Thread(RunAudio) { IsBackground = true, Name = "Clarity WASAPI" };
        worker.Start();
        using var monitor = new Timer(_ =>
        {
            var stream = live;
            var queue = buffer;
            Console.WriteLine(stream == null ? status :
                $"{status} | in {stream.InputPeak:F3} out {stream.OutputPeak:F3} clips {stream.Clipped} gaps {stream.Discontinuities} queued {queue?.Count} drops {queue?.Dropped} underruns {queue?.Underruns}");
        }, null, 0, 500);
        try
        {
            while (Console.ReadLine() is string line && line != "quit")
            {
                if (line == "devices") { List(); continue; }
                selection = line switch
                {
                    "mute" => selection with { Mute = true },
                    "unmute" => selection with { Mute = false },
                    "process" => selection with { Bypass = false },
                    "bypass" => selection with { Bypass = true },
                    _ when line.StartsWith("switch ") && line.Length > 7 =>
                        new Selection(line[7..].Trim(), true, selection.Bypass),
                    _ => selection
                };
            }
        }
        finally
        {
            stop.Set();
            worker.Join();
            stop.Dispose();
        }
        return 0;
    }

    private void RunAudio()
    {
        while (!stop.WaitOne(0))
        {
            string id = selection.Id;
            try { Stream(id); }
            catch (Exception ex)
            {
                status = ex.HResult switch
                {
                    unchecked((int)0x80070005) => "Permission denied. Check Windows microphone privacy.",
                    unchecked((int)0x8889000A) => "Device busy. Close exclusive audio clients.",
                    unchecked((int)0x88890008) => "Unsupported format. Select mono/stereo.",
                    unchecked((int)0x88890004) => "Endpoint disconnected.",
                    _ => $"Capture or route unavailable ({ex.HResult:X8}). Check selected endpoint IDs."
                } + " Output stopped. Retrying selected IDs only.";
                live = null;
                stop.WaitOne(1000);
            }
            finally { live = null; buffer = null; }
        }
    }

    private void Stream(string id)
    {
        using var input = new Endpoint(id, "mic");
        using var output = renderId == null ? null : new Endpoint(renderId, "render");
        var queue = new RouteBuffer();
        using var stream = new CaptureStream(output == null ? new Discard() : queue);
        WaitHandle[] events = output == null ? [stop, input.Ready] : [stop, input.Ready, output.Ready];
        string route = $"{input.Name} -> {output?.Name ?? "local meter"}";
        Selection? applied = null;
        long received = Stopwatch.GetTimestamp(), sent = received;
        buffer = queue;
        live = stream;
        while (true)
        {
            int index = WaitHandle.WaitAny(events, 100);
            var current = selection;
            if (index == 0 || current.Id != id) return;
            if (current != applied)
            {
                stream.SetMode(current.Mute, current.Bypass);
                output?.FlushIfChanged(queue);
                // Never pass packets captured during mute across unmute.
                if (applied is { Mute: true } && !current.Mute) input.Restart();
                applied = current;
                status = $"{route} | {(current.Mute ? "MUTED" : "live")} {(current.Bypass ? "bypass" : "RNNoise")}";
            }
            if (Stopwatch.GetElapsedTime(received).TotalSeconds >= 1 ||
                (output != null && Stopwatch.GetElapsedTime(sent).TotalSeconds >= 1))
                throw new IOException("Stalled audio endpoint.");
            if (index == 1)
            {
                while (selection == current && !stop.WaitOne(0))
                {
                    var packet = input.Read();
                    if (packet.IsEmpty) break;
                    stream.Push(packet, input.Channels, (input.Flags & AudioClientBufferFlags.DataDiscontinuity) != 0);
                    output?.FlushIfChanged(queue);
                    received = Stopwatch.GetTimestamp();
                }
            }
            if (index == 2 && selection == current)
            {
                output!.Render(queue, current.Mute);
                sent = Stopwatch.GetTimestamp();
            }
        }
    }
}
