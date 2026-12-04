using NAudio.Wave;
using VoiceChange;

const int sampleRate = 48000;
const double tone = 260;
var source = new ToneSource(sampleRate, tone);
var bright = VoicePreset.BuiltIn.Single(preset => preset.Title == "귀여운 여자");
var low = VoicePreset.BuiltIn.Single(preset => preset.Title == "낮은 남성");
var robot = VoicePreset.BuiltIn.Single(preset => preset.Title == "귀여운 로봇");
var demon = VoicePreset.BuiltIn.Single(preset => preset.Title == "군주 악마");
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

effect.SetVolume(0.3f);
effect.SetPreset(demon);
ReadEffect();
var demonFrequency = DominantFrequency(buffer.AsSpan(5000));
Require(demonFrequency < tone * 0.83, $"Demon preset frequency: {demonFrequency} Hz");
Require(Enum.GetValues<VoiceCategory>().All(category => VoicePreset.BuiltIn.Count(preset => preset.Category == category) >= 2),
    "Each category should offer at least two voices.");
Require(VoicePreset.BuiltIn.Select(preset => (preset.PortraitAsset, preset.PortraitTile)).Distinct().Count() == VoicePreset.BuiltIn.Length,
    "Each voice must have its own portrait.");
foreach (var preset in VoicePreset.BuiltIn)
{
    effect.SetPreset(preset);
    ReadEffect();
    Require(buffer.Skip(5000).Any(sample => Math.Abs(sample) > 0.001f), $"{preset.Title} should generate audible output.");
}

Console.WriteLine($"Local audio presets passed. Bright {brightFrequency} Hz, low {lowFrequency} Hz, demon {demonFrequency} Hz, robot modulation, all portraits, and mute verified.");

var speakers = new LocalAudioDevice(0, "Speakers (Realtek)");
var headphones = new LocalAudioDevice(1, "Headphones (USB)");
var cable = new LocalAudioDevice(2, "CABLE Input (VB-Audio Virtual C");
var cableA = new LocalAudioDevice(3, "CABLE-A Input (VB-Audio Cable A");
var longCableName = new LocalAudioDevice(4, "VB-Audio Virtual Cable Input");
var outputs = new[] { new LocalAudioDevice(-1, "Windows default"), speakers, headphones, cable, cableA, longCableName };
var previewDestinations = AudioRouting.GetDestinations(outputs, cableMode: false);
var cableDestinations = AudioRouting.GetDestinations(outputs, cableMode: true);
Require(previewDestinations.SequenceEqual(new[] { speakers, headphones }), "Preview should exclude VB-CABLE and the system mapper.");
Require(cableDestinations.SequenceEqual(new[] { cable, cableA, longCableName }), "Game mode should only list recognized cable endpoints.");
Require(AudioRouting.GetDestinations([speakers, headphones], cableMode: true).Length == 0, "Game mode must not fall back to speakers.");
Require(AudioRouting.PickDestination(previewDestinations, null, cableMode: false) == headphones, "Prefer an available headset.");
Require(AudioRouting.PickDestination(cableDestinations, cableA.Label, cableMode: true) == cableA, "Preserve the selected cable.");
Require(AudioRouting.GetCableReceiver(cable.Label) == "CABLE Output" && AudioRouting.GetCableReceiver(cableA.Label) == "CABLE-A Output"
    && AudioRouting.GetCableReceiver(longCableName.Label) == "CABLE Output", "Show the paired recording endpoint, including when WinMM truncates the label.");
var microphone = new LocalAudioDevice(1, "Microphone (USB)");
Require(AudioRouting.GetMicrophones([microphone, new(2, "CABLE-A Output (VB-Audio Cable A")]).SequenceEqual([microphone]),
    "Do not select the cable return as the source microphone.");
Console.WriteLine("Audio routing passed. Headphone selection, VB-CABLE detection, and paired input names verified.");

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
