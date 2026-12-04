using System.IO;
using System.Text.Json;

namespace VoiceChange;

internal sealed record UserSettings(int Port = 18888, string? EngineLauncher = null,
    string? LocalInput = null, string? LocalOutput = null, double OutputVolume = 0.3, string? LocalCableOutput = null,
    Dictionary<string, CharacterVoiceSettings>? CharacterVoices = null)
{
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VoiceChange", "settings.json");

    public static UserSettings Read()
    {
        try
        {
            return JsonSerializer.Deserialize<UserSettings>(File.ReadAllText(SettingsPath)) ?? new();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new();
        }
    }

    public bool TrySave()
    {
        var tempPath = $"{SettingsPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllText(tempPath, JsonSerializer.Serialize(this));
            File.Move(tempPath, SettingsPath, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        finally
        {
            try { File.Delete(tempPath); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}

internal sealed record CharacterVoiceSettings(string? PreviewPath = null, RvcModelLink? Model = null);

internal sealed record RvcModelLink(int Slot, string File)
{
    public bool Matches(ModelSlot model) => Slot == model.SlotIndex && File == model.ModelFile;
}
