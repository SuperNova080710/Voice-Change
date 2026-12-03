using NAudio.Wave;
using VoiceChange;

const int sampleRate = 48000;
const double tone = 260;
var source = new ToneSource(sampleRate, tone);
var bright = VoicePreset.BuiltIn[0];
var low = VoicePreset.BuiltIn[1];
var robot = VoicePreset.BuiltIn[2];
var effect = new LocalVoiceEffect(source, bright);
var buffer = new float[sampleRate / 2];

ReadEffect();
var brightFrequency = DominantFrequency(buffer.AsSpan(5000));
Require(brightFrequency > tone * 1.12, $"Bright preset frequency: {brightFrequency} Hz");

effect.SetPreset(low);
ReadEffect();
var lowFrequency = DominantFrequency(buffer.AsSpan(5000));
Require(lowFrequency < tone * 0.92, $"Low preset frequency: {lowFrequency} Hz");

effect.SetPreset(robot);
ReadEffect();
var robotSamples = buffer.AsSpan(5000);
Require(Magnitude(robotSamples, 260 - 47) > Magnitude(robotSamples, 190) * 10, "Robot modulation should add sidebands.");
effect.SetVolume(0);
ReadEffect();
Require(buffer.Skip(5000).All(sample => Math.Abs(sample) < 0.0001), "Output should mute smoothly.");

Console.WriteLine($"Local audio presets passed. Bright {brightFrequency} Hz, low {lowFrequency} Hz, robot modulation and mute verified.");

void ReadEffect()
{
    Require(effect.Read(buffer) == buffer.Length, "Unexpected number of samples.");
    Require(buffer.All(sample => float.IsFinite(sample) && Math.Abs(sample) <= 0.98f), "Output must stay within its level limit.");
}

static double DominantFrequency(ReadOnlySpan<float> samples)
{
    var strongest = 0d;
    var result = 0d;
    for (var frequency = 165; frequency <= 425; frequency += 2)
    {
        var magnitude = Magnitude(samples, frequency);
        if (magnitude > strongest)
        {
            strongest = magnitude;
            result = frequency;
        }
    }
    return result;
}

static double Magnitude(ReadOnlySpan<float> samples, double frequency)
{
    var real = 0d;
    var imaginary = 0d;
    var spacing = Math.Tau * frequency / sampleRate;
    for (var i = 0; i < samples.Length; i += 3)
    {
        real += samples[i] * Math.Cos(i * spacing);
        imaginary += samples[i] * Math.Sin(i * spacing);
    }
    return real * real + imaginary * imaginary;
}

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

sealed class ToneSource(int rate, double frequency) : ISampleProvider
{
    private double phase;
    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(rate, 1);

    public int Read(Span<float> buffer)
    {
        var step = Math.Tau * frequency / rate;
        for (var i = 0; i < buffer.Length; i++)
        {
            buffer[i] = 0.18f * (float)Math.Sin(phase);
            phase += step;
            if (phase >= Math.Tau) phase -= Math.Tau;
        }
        return buffer.Length;
    }
}
