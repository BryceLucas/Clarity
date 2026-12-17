using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Clarity.Audio;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Clarity.Cli;

[SupportedOSPlatform("windows")]
internal static class Microphone
{
    private sealed class Meter : IFrameSink
    {
        public long Frames;
        public float Peak;
        public void Write(ReadOnlySpan<float> frame)
        {
            Frames++;
            foreach (float value in frame) Peak = Math.Max(Peak, Math.Abs(value));
        }
        public void Reset() => Peak = 0;
    }

    private static bool IsRoute(string name) =>
        new[] { "loopback", "stereo mix", "what u hear", "virtual", "cable", "voicemeeter", "clarity microphone" }
            .Any(word => name.Contains(word, StringComparison.OrdinalIgnoreCase));

    public static int Run(string? id)
    {
        using var devices = new MMDeviceEnumerator();
        var active = devices.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active);
        for (int i = 0; i < active.Count; i++)
        {
            using var mic = active[i];
            if (id == null)
            {
                Console.WriteLine($"{mic.FriendlyName}  {(IsRoute(mic.FriendlyName) ? "[blocked route]" : mic.ID)}");
                continue;
            }
            if (mic.ID != id) continue;
            if (IsRoute(mic.FriendlyName)) throw new InvalidOperationException("Select a physical headset.");
            Capture(mic);
            return 0;
        }
        if (id != null) throw new InvalidOperationException("Selected microphone unavailable. No fallback.");
        Console.WriteLine("Verify the physical headset before selection. Names cannot rule out virtual inputs.");
        return 0;
    }

    private static void Capture(MMDevice device)
    {
        using var ready = new AutoResetEvent(false);
        using var client = device.AudioClient;
        var mix = client.MixFormat;
        if (mix.Channels is not (1 or 2)) throw new NotSupportedException("Use mono or stereo.");
        // Shared-mode Windows SRC handles device rates including 44.1 kHz.
        var format = WaveFormat.CreateIeeeFloatWaveFormat(FrameProcessor.Rate, mix.Channels);
        client.Initialize(AudioClientShareMode.Shared, AudioClientStreamFlags.EventCallback |
            AudioClientStreamFlags.AutoConvertPcm | AudioClientStreamFlags.SrcDefaultQuality,
            0, 0, format, Guid.Empty);
        client.SetEventHandle(ready.SafeWaitHandle.DangerousGetHandle());
        var capture = client.AudioCaptureClient;
        float[] packet = new float[checked(client.BufferSize * mix.Channels)];
        var meter = new Meter();
        using var stream = new CaptureStream(meter);
        using var stop = new ManualResetEvent(false);
        WaitHandle[] events = [stop, ready];
        void Cancel(object? sender, ConsoleCancelEventArgs e) { e.Cancel = true; stop.Set(); }
        Console.WriteLine($"{mix.SampleRate} Hz / {mix.Channels} channels -> 48000 Hz mono. Ctrl+C to stop. Meter only.");
        Console.CancelKeyPress += Cancel;
        try
        {
            client.Start();
            long last = Stopwatch.GetTimestamp();
            while (WaitHandle.WaitAny(events, 1000) != 0)
            {
                if (Stopwatch.GetElapsedTime(last).TotalSeconds >= 1)
                    throw new IOException("Microphone stalled. Check connection and reselect.");
                while (!stop.WaitOne(0) && capture.GetNextPacketSize() > 0)
                {
                    var ptr = capture.GetBuffer(out int frames, out AudioClientBufferFlags flags);
                    int count = checked(frames * mix.Channels);
                    try
                    {
                        if ((flags & AudioClientBufferFlags.Silent) != 0) Array.Clear(packet, 0, count);
                        else Marshal.Copy(ptr, packet, 0, count);
                    }
                    finally { capture.ReleaseBuffer(frames); }
                    stream.Push(packet.AsSpan(0, count), mix.Channels,
                        (flags & AudioClientBufferFlags.DataDiscontinuity) != 0);
                    last = Stopwatch.GetTimestamp();
                }
            }
            client.Stop();
            Console.WriteLine($"Frames {meter.Frames}, peak {meter.Peak:F4}, clipped samples {stream.Clipped}, gaps {stream.Discontinuities}");
        }
        finally
        {
            Console.CancelKeyPress -= Cancel;
            Array.Clear(packet);
        }
    }
}
