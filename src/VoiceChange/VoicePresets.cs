namespace VoiceChange;

internal enum VoiceCategory { Male, Female, Robot, Fantasy }

internal sealed record VoicePreset(string Id, VoiceCategory Category, string Title, string Description, string PortraitAsset,
    int? PortraitTile, float Pitch, float Brightness, float ModulationHz = 0f, float ModulationMix = 0f, float Saturation = 0f)
{
    private const string Atlas = "portraits.jpg";

    public static readonly VoicePreset[] BuiltIn =
    [
        new("danwoo", VoiceCategory.Male, "단우", "산뜻한 남성 톤", Atlas, 0, 1.12f, 0.17f),
        new("tori", VoiceCategory.Male, "토리", "경쾌한 소년 톤", Atlas, 1, 1.43f, 0.32f),
        new("ian", VoiceCategory.Male, "이안", "차분한 남성 저음", "low-male.jpg", null, 0.78f, -0.53f),
        new("lumi", VoiceCategory.Female, "루미", "밝고 또렷한 여성 톤", Atlas, 2, 1.29f, 0.26f),
        new("haru", VoiceCategory.Female, "하루", "부드럽고 차분한 여성 톤", Atlas, 3, 1.08f, -0.22f),
        new("pixel", VoiceCategory.Robot, "픽셀", "가벼운 로봇 울림", Atlas, 4, 1f, 0.15f, 47f, 0.57f),
        new("volt", VoiceCategory.Robot, "볼트", "낮고 강한 기계음", Atlas, 5, 0.86f, 0.05f, 91f, 0.72f, 0.25f),
        new("nico", VoiceCategory.Fantasy, "니코", "가볍고 까슬한 악마 톤", Atlas, 6, 1.05f, 0.32f, 31f, 0.30f, 0.30f),
        new("bern", VoiceCategory.Fantasy, "베른", "묵직하고 거친 악마 저음", Atlas, 7, 0.66f, -0.40f, 23f, 0.44f, 0.72f)
    ];
}
