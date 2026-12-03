using System.Runtime.InteropServices;
using NAudio;
using NAudio.Wave;

namespace VoiceChange;

internal sealed record LocalAudioDevice(int Number, string Label);

internal sealed class LocalVoiceSession : IDisposable
{
    private static readonly WaveFormat Format = new(48000, 16, 1);
    private readonly BufferedWaveProvider captured = new(Format, TimeSpan.FromMilliseconds(140)) { DiscardOnBufferOverflow = true };
    private readonly WaveIn input;
    private readonly WaveOut output;
    private readonly LocalVoiceEffect effect;
    private float peak;
    private bool disposed;

    public LocalVoiceSession(LocalAudioDevice microphone, LocalAudioDevice destination, VoicePreset preset)
    {
        effect = new LocalVoiceEffect(captured.ToSampleProvider(), preset);
        input = new WaveIn
        {
            DeviceNumber = microphone.Number, WaveFormat = Format, BufferMilliseconds = 20, NumberOfBuffers = 3
        };
        output = new WaveOut { DeviceNumber = destination.Number, BufferMilliseconds = 28, NumberOfBuffers = 2 };
        input.DataAvailable += OnData;
        input.RecordingStopped += OnDeviceStopped;
        output.PlaybackStopped += OnDeviceStopped;
    }

    public float InputPeak => Volatile.Read(ref peak);

    public event EventHandler<StoppedEventArgs>? Stopped;

    public static LocalAudioDevice[] GetInputs() => WaveIn.DeviceCount == 0 ? [] :
        [new(-1, "Windows 기본 마이크"), .. Enumerable.Range(0, WaveIn.DeviceCount)
            .Select(number => new LocalAudioDevice(number, WaveIn.GetCapabilities(number).ProductName))];

    public static LocalAudioDevice[] GetOutputs() => WaveOut.DeviceCount == 0 ? [] :
        [new(-1, "Windows 기본 출력"), .. Enumerable.Range(0, WaveOut.DeviceCount)
            .Select(number => new LocalAudioDevice(number, WaveOut.GetCapabilities(number).ProductName))];

    public void Start()
    {
        output.Init(effect.ToWaveProvider16());
        input.StartRecording();
        output.Play();
    }

    public void SetPreset(VoicePreset preset) => effect.SetPreset(preset);
    public void SetVolume(float volume) => effect.SetVolume(volume);

    private void OnData(object? sender, WaveInEventArgs e)
    {
        var inputSamples = e.Buffer.AsSpan(0, e.BytesRecorded);
        var maximum = 0f;
        foreach (var sample in MemoryMarshal.Cast<byte, short>(inputSamples))
        {
            maximum = Math.Max(maximum, Math.Abs((float)sample));
        }
        Volatile.Write(ref peak, maximum / 32768f);
        captured.AddSamples(inputSamples);
    }

    private void OnDeviceStopped(object? sender, StoppedEventArgs e) => Stopped?.Invoke(this, e);

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }
        disposed = true;
        input.DataAvailable -= OnData;
        input.RecordingStopped -= OnDeviceStopped;
        output.PlaybackStopped -= OnDeviceStopped;
        try
        {
            input.Dispose();
        }
        finally
        {
            output.Dispose();
        }
    }
}
