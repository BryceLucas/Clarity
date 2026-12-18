using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Clarity.Audio;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Clarity.Cli;

[SupportedOSPlatform("windows")]
internal sealed class Endpoint : IDisposable
{
    private readonly MMDevice device;
    private readonly AudioClient client;
    private readonly float[] packet;
    private readonly AudioCaptureClient? capture;
    private readonly AudioRenderClient? render;
    public readonly AutoResetEvent Ready = new(false);
    public readonly int Channels;
    public long Timestamp { get; private set; }
    public AudioClientBufferFlags Flags { get; private set; }
    public string Name => device.FriendlyName;
    private long generation;

    public static string Kind(MMDevice device)
    {
        string name = device.FriendlyName;
        string adapter = device.Properties[PropertyKeys.PKEY_DeviceInterface_FriendlyName]?.Value as string ?? "";
        if (adapter.Equals("VB-Audio Virtual Cable", StringComparison.OrdinalIgnoreCase))
        {
            if (device.DataFlow == DataFlow.Render && name.StartsWith("CABLE Input (", StringComparison.OrdinalIgnoreCase))
                return "render";
            if (device.DataFlow == DataFlow.Capture && name.StartsWith("CABLE Output (", StringComparison.OrdinalIgnoreCase))
                return "probe";
        }
        if (device.DataFlow != DataFlow.Capture) return "blocked";
        string description = (name + " " + adapter).ToLowerInvariant();
        foreach (string token in new[] { "loopback", "stereo mix", "what u hear", "virtual", "cable", "voicemeeter", "clarity microphone", "vb-audio" })
            if (description.Contains(token)) return "blocked";
        // KS endpoint form factors 4 = microphone and 5 = headset.
        return device.Properties[PropertyKeys.PKEY_AudioEndpoint_FormFactor]?.Value is int or uint &&
            Convert.ToInt32(device.Properties[PropertyKeys.PKEY_AudioEndpoint_FormFactor].Value) is 4 or 5
            ? "mic" : "blocked";
    }

    public Endpoint(string id, string kind)
    {
        using var devices = new MMDeviceEnumerator();
        device = devices.GetDevice(id);
        try
        {
            if (device.State != DeviceState.Active || Kind(device) != kind)
                throw new InvalidOperationException($"Unavailable or invalid {kind} endpoint.");
            client = device.AudioClient;
            Channels = client.MixFormat.Channels;
            if (Channels is not (1 or 2)) throw new NotSupportedException("Use a mono or stereo endpoint.");
            client.Initialize(AudioClientShareMode.Shared, AudioClientStreamFlags.EventCallback |
                AudioClientStreamFlags.AutoConvertPcm | AudioClientStreamFlags.SrcDefaultQuality,
                0, 0, WaveFormat.CreateIeeeFloatWaveFormat(48000, Channels), Guid.Empty);
            client.SetEventHandle(Ready.SafeWaitHandle.DangerousGetHandle());
            packet = new float[checked(client.BufferSize * Channels)];
            if (kind == "render") render = client.AudioRenderClient;
            else capture = client.AudioCaptureClient;
            client.Start();
        }
        catch
        {
            client?.Dispose();
            device.Dispose();
            Ready.Dispose();
            throw;
        }
    }

    public ReadOnlySpan<float> Read()
    {
        if (capture!.GetNextPacketSize() == 0) return [];
        var ptr = capture.GetBuffer(out int frames, out var flags, out _, out long time);
        try
        {
            Timestamp = time; // QPC expressed in 100 ns units by WASAPI
            Flags = flags;
            int count = checked(frames * Channels);
            if ((flags & AudioClientBufferFlags.Silent) != 0) Array.Clear(packet, 0, count);
            else Marshal.Copy(ptr, packet, 0, count);
            return packet.AsSpan(0, count);
        }
        finally { capture.ReleaseBuffer(frames); }
    }

    public void FlushIfChanged(RouteBuffer queue)
    {
        if (generation == queue.Generation) return;
        Restart();
        generation = queue.Generation;
    }

    public void Restart()
    {
        client.Stop();
        client.Reset();
        Array.Clear(packet);
        client.Start();
    }

    public void Render(RouteBuffer queue, bool mute)
    {
        int frames = client.BufferSize - client.CurrentPadding;
        if (frames <= 0) return;
        int count = checked(frames * Channels);
        queue.Read(packet.AsSpan(0, count), Channels, mute);
        generation = queue.Generation;
        var ptr = render!.GetBuffer(frames);
        try { if (!mute) Marshal.Copy(packet, 0, ptr, count); }
        finally { render.ReleaseBuffer(frames, mute ? AudioClientBufferFlags.Silent : AudioClientBufferFlags.None); }
    }

    public void Dispose()
    {
        try { client.Stop(); client.Reset(); }
        finally
        {
            Array.Clear(packet);
            client.Dispose();
            device.Dispose();
            Ready.Dispose();
        }
    }
}
