namespace VoiceChange;

internal sealed record LocalAudioDevice(int Number, string Label);

internal static class AudioRouting
{
    public static LocalAudioDevice[] GetMicrophones(IEnumerable<LocalAudioDevice> devices) => devices
        .Where(device => device.Number >= 0 && !IsCableReceiver(device.Label)).ToArray();

    public static LocalAudioDevice[] GetDestinations(IEnumerable<LocalAudioDevice> devices, bool cableMode) => devices
        .Where(device => device.Number >= 0 && (GetCableReceiver(device.Label) is not null) == cableMode).ToArray();

    public static LocalAudioDevice? PickDestination(LocalAudioDevice[] devices, string? preferred, bool cableMode)
    {
        var remembered = devices.FirstOrDefault(device => device.Label == preferred);
        if (remembered is not null) return remembered;

        return (!cableMode ? devices.FirstOrDefault(device => IsHeadset(device.Label)) : null) ?? devices.FirstOrDefault();
    }

    public static string? GetCableReceiver(string label)
    {
        if (HasDeviceName(label, "CABLE Input") || HasDeviceName(label, "VB-Audio Virtual Cable Input"))
        {
            return "CABLE Output";
        }
        foreach (var cable in "ABCD")
        {
            if (HasDeviceName(label, $"CABLE-{cable} Input"))
            {
                return $"CABLE-{cable} Output";
            }
        }
        return null;
    }

    internal static bool IsCableReceiver(string label) => HasDeviceName(label, "CABLE Output")
        || HasDeviceName(label, "VB-Audio Virtual Cable Output")
        || "ABCD".Any(cable => HasDeviceName(label, $"CABLE-{cable} Output"));

    private static bool IsHeadset(string label) => label.Contains("헤드폰") || label.Contains("헤드셋") || label.Contains("이어폰")
        || label.Contains("Headphone", StringComparison.OrdinalIgnoreCase) || label.Contains("Headset", StringComparison.OrdinalIgnoreCase);

    private static bool HasDeviceName(string label, string name) => label.StartsWith(name, StringComparison.OrdinalIgnoreCase)
        && (label.Length == name.Length || char.IsWhiteSpace(label[name.Length]) || label[name.Length] == '(');
}
