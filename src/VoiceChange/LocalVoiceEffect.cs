using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace VoiceChange;

internal sealed class LocalVoiceEffect(ISampleProvider capture, VoicePreset initialPreset) : ISampleProvider
{
    private readonly SmbPitchShiftingSampleProvider pitch = new(capture, 2048, 4, initialPreset.Pitch);
    private VoicePreset requested = initialPreset;
    private float volume = 0.30f;
    private float gain;
    private float low;
    private double phase;

    public WaveFormat WaveFormat => pitch.WaveFormat;

    public void SetPreset(VoicePreset preset) => Volatile.Write(ref requested, preset);

    public void SetVolume(float value) => Volatile.Write(ref volume, Math.Clamp(value, 0f, 1f));

    public int Read(Span<float> buffer)
    {
        var preset = Volatile.Read(ref requested);
        var targetGain = Volatile.Read(ref volume);
        pitch.PitchFactor = preset.Pitch;
        var count = pitch.Read(buffer);
        var lowPass = 1f - MathF.Exp(-2f * MathF.PI * 1450f / WaveFormat.SampleRate);
        var phaseStep = 2 * Math.PI * 47 / WaveFormat.SampleRate;

        for (var i = 0; i < count; i++)
        {
            var sample = buffer[i];
            low += (sample - low) * lowPass;
            sample += (sample - low) * preset.Brightness;
            if (preset.Robot)
            {
                sample *= 0.48f + 0.63f * (float)Math.Sin(phase);
                phase += phaseStep;
                if (phase >= 2 * Math.PI)
                {
                    phase -= 2 * Math.PI;
                }
            }
            gain += (targetGain - gain) * 0.005f;
            buffer[i] = Math.Clamp(sample * gain, -0.98f, 0.98f);
        }

        return count;
    }
}
