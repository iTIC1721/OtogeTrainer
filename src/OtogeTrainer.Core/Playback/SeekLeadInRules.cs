namespace OtogeTrainer.Core.Playback;

/// <summary>
/// 정확 시크를 목표보다 얼마나 앞에서 시작할지. (FR-306)
/// <para>
/// MPEG-TS(.ts · .m2ts)에는 키프레임 목차가 없어, 목표 시각으로 바로 가면 그 <b>다음</b> 키프레임부터 디코딩된다.
/// 북마크 · 이어보기 · 프레임 뒤로가 최대 키프레임 간격만큼 뒤로 밀린다. 그 간격보다 앞에서 시작하면
/// 목표 앞의 키프레임을 만나 정확해진다.
/// </para>
/// <para>길게 잡을수록 이동과 프레임 뒤로가 느려지므로 필요한 만큼만 준다. 다른 형식은 목차가 있어 0 이다.</para>
/// </summary>
public static class SeekLeadInRules
{
    /// <summary>x264 와 녹화 프로그램들의 기본 최대 키프레임 간격(프레임).</summary>
    private const double MaxKeyframeInterval = 250;

    private const double MarginSeconds = 1;
    private const double MinSeconds = 5;
    private const double MaxSeconds = 15;

    /// <summary>fps 를 모를 때. 30fps 의 기본 간격(8.3초)을 덮는다.</summary>
    private const double UnknownFpsSeconds = 10;

    public static double For(string? fileFormat, double? fps)
    {
        if (fileFormat != "mpegts") return 0;
        return fps is > 0 and var f
            ? Math.Clamp(MaxKeyframeInterval / f + MarginSeconds, MinSeconds, MaxSeconds)
            : UnknownFpsSeconds;
    }
}
