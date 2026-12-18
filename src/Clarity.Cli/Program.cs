using Clarity.Cli;

if (args is ["devices"] or ["capture", _] or ["route", _, _] or ["probe", _, _, _])
{
    if (!OperatingSystem.IsWindows())
    {
        Console.Error.WriteLine("WASAPI requires Windows.");
        return 2;
    }
    try { return Microphone.Run(args); }
    catch (Exception ex)
    {
        Console.Error.WriteLine(ex.HResult switch
        {
            unchecked((int)0x80070005) => "Microphone permission denied. Check Windows privacy settings.",
            unchecked((int)0x88890004) => "Headset disconnected. Reconnect and reselect it.",
            unchecked((int)0x8889000A) => "Microphone busy. Close exclusive audio clients.",
            unchecked((int)0x88890008) => "Unsupported microphone format.",
            _ => $"Capture stopped. {ex.Message}"
        });
        return 1;
    }
}
Console.WriteLine("Local test mode. Dialer microphone unavailable.");
if (args.Length is < 2 or > 3 || args.Length == 3 && args[2] is not ("bypass" or "mute" or "process"))
{
    Console.Error.WriteLine("Usage: Clarity.Cli input.wav new-output.wav [process|bypass|mute]");
    return 2;
}
try
{
    if (args is ["timing", var path]) { Timing.Measure(path); return 0; }
    var result = Benchmark.Run(args[0], args[1], args.ElementAtOrDefault(2) ?? "process");
    Console.WriteLine($"{result.Samples} samples, RMS {result.Input:F6} -> {result.Output:F6}, processing {result.Milliseconds:F2} ms");
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}
