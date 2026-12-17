using System.Runtime.InteropServices;

namespace Clarity.Audio;

// One owner per stream. Construct and dispose outside the audio callback.
public sealed unsafe class FrameProcessor : IDisposable
{
    public const int Rate = 48000, Size = 480;
    private const string Library = "clarity_rnnoise_v1";
    [DllImport(Library)] private static extern int rnnoise_get_size();
    [DllImport(Library)] private static extern int rnnoise_init(nint state);
    [DllImport(Library)] private static extern float rnnoise_process_frame(nint state, float* output, float* input);

    private readonly float[] dry = new float[Size];
    private readonly float[] wet = new float[Size];
    private readonly float[] pcm = new float[Size];
    private nint state;
    private bool muted;

    // Initialize upstream's shared FFT tables once, before any concurrent streams.
    static FrameProcessor()
    {
        var scratch = Marshal.AllocHGlobal(rnnoise_get_size());
        try
        {
            rnnoise_init(scratch);
            float* zero = stackalloc float[Size];
            new Span<float>(zero, Size).Clear();
            rnnoise_process_frame(scratch, zero, zero);
        }
        finally { Marshal.FreeHGlobal(scratch); }
    }

    public FrameProcessor()
    {
        state = Marshal.AllocHGlobal(rnnoise_get_size());
        rnnoise_init(state);
    }

    public void Process(ReadOnlySpan<float> input, Span<float> output, bool bypass = false, bool mute = false)
    {
        output.Clear();
        ObjectDisposedException.ThrowIf(state == 0, this);
        if (input.Length != Size || output.Length != Size || input.Overlaps(output))
            throw new ArgumentException("Use two distinct 480-sample buffers.");
        if (mute)
        {
            if (!muted)
            {
                rnnoise_init(state);
                Array.Clear(dry);
                Array.Clear(wet);
                Array.Clear(pcm);
            }
            muted = true;
            return;
        }
        muted = false;
        for (int i = 0; i < Size; i++)
        {
            if (!float.IsFinite(input[i]) || Math.Abs(input[i]) > 1)
                throw new ArgumentException("Expected normalized finite samples.");
            pcm[i] = input[i] * 32768;
        }
        fixed (float* x = pcm, y = wet)
            rnnoise_process_frame(state, y, x);
        for (int i = 0; i < Size; i++)
            if (!float.IsFinite(wet[i]))
                throw new ArithmeticException("RNNoise returned invalid samples.");

        // Match RNNoise's one-frame overlap delay even while bypassed.
        for (int i = 0; i < Size; i++)
            output[i] = bypass ? dry[i] : Math.Clamp(wet[i] / 32768, -1, 1);
        input.CopyTo(dry);
    }

    ~FrameProcessor() => Marshal.FreeHGlobal(state);

    public void Dispose()
    {
        Marshal.FreeHGlobal(state);
        state = 0;
        GC.SuppressFinalize(this);
    }
}
