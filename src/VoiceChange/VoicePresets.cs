namespace VoiceChange;

internal enum VoiceCategory { Male, Female, Robot, Demon }

internal sealed record VoicePreset(VoiceCategory Category, string Title, string Description, string PortraitAsset,
    int? PortraitTile, float Pitch, float Brightness, float ModulationHz = 0f, float ModulationMix = 0f, float Saturation = 0f)
{
    private const string Atlas = "portraits.jpg";

    public static readonly VoicePreset[] BuiltIn =
    [
        new(VoiceCategory.Male, "귀여운 남자", "산뜻하고 가벼운 톤", Atlas, 0, 1.12f, 0.17f),
        new(VoiceCategory.Male, "어린 소년", "높고 경쾌한 톤", Atlas, 1, 1.43f, 0.32f),
        new(VoiceCategory.Male, "낮은 남성", "차분하고 깊은 음색", "low-male.jpg", null, 0.78f, -0.53f),
        new(VoiceCategory.Female, "귀여운 여자", "밝고 또렷한 톤", Atlas, 2, 1.29f, 0.26f),
        new(VoiceCategory.Female, "매혹적인 여성", "부드럽고 차분한 톤", Atlas, 3, 1.08f, -0.22f),
        new(VoiceCategory.Robot, "귀여운 로봇", "가벼운 금속성 울림", Atlas, 4, 1f, 0.15f, 47f, 0.57f),
        new(VoiceCategory.Robot, "중장갑 로봇", "낮고 강한 기계음", Atlas, 5, 0.86f, 0.05f, 91f, 0.72f, 0.25f),
        new(VoiceCategory.Demon, "장난꾸러기 악마", "가볍고 까슬한 울림", Atlas, 6, 1.05f, 0.32f, 31f, 0.30f, 0.30f),
        new(VoiceCategory.Demon, "군주 악마", "묵직하고 거친 저음", Atlas, 7, 0.66f, -0.40f, 23f, 0.44f, 0.72f)
    ];
}
