namespace VoiceChange;

internal sealed record VoicePreset(string Title, string Description, float Pitch, float Brightness, bool Robot)
{
    public static readonly VoicePreset[] BuiltIn =
    [
        new("밝은 여성풍", "가볍고 높은 음색", 1.29f, 0.26f, false),
        new("낮은 남성풍", "차분하고 깊은 음색", 0.78f, -0.53f, false),
        new("로봇", "금속성 울림", 1f, 0.15f, true)
    ];
}
