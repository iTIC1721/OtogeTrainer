using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace OtogeTrainer.App;

/// <summary>
/// 영상 썸네일에서 뽑은 화면 색. 화면에서 색을 쓰는 곳은 이 강조색 하나뿐이다. (D-12)
/// </summary>
/// <param name="Accent">진행 막대 · 지금 위치. 어두운 글자를 올려도 읽히도록 밝기를 고정한다.</param>
/// <param name="Tint">메인 화면 큰 이미지 뒤의 어두운 바탕.</param>
public sealed record ArtPalette(Color Accent, Color Tint)
{
    private const int HueBins = 24;

    /// <summary>썸네일이 없거나 색이 거의 없는 영상.</summary>
    public static readonly ArtPalette Default = new(Color.FromRgb(0x62, 0xB2, 0xFF), Color.FromRgb(0x12, 0x1A, 0x26));

    public static ArtPalette FromFile(string path)
    {
        if (!File.Exists(path)) return Default;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.UriSource = new Uri(path);
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            image.DecodePixelWidth = 64;
            image.EndInit();

            var bitmap = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
            var pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
            bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
            return FromPixels(pixels);
        }
        catch (Exception)
        {
            return Default;   // 깨진 썸네일은 없는 셈 친다
        }
    }

    /// <param name="bgra">B, G, R, A 순서의 픽셀.</param>
    public static ArtPalette FromPixels(ReadOnlySpan<byte> bgra)
    {
        // 색상(hue)별로 선명한 만큼 표를 준다. 리듬게임 화면은 대부분 검으므로 넓이로 세면 늘 무채색이 이긴다
        Span<double> votes = stackalloc double[HueBins];
        double total = 0;
        for (var i = 0; i + 3 < bgra.Length; i += 4)
        {
            var (hue, chroma) = HueOf(bgra[i + 2], bgra[i + 1], bgra[i]);
            if (chroma < 0.18) continue;
            votes[(int)(hue / 360 * HueBins) % HueBins] += chroma * chroma;
            total += chroma * chroma;
        }

        if (total < bgra.Length / 4 * 0.002) return Default;

        var best = 0;
        for (var i = 1; i < HueBins; i++)
            if (votes[i] > votes[best]) best = i;

        var peak = (best + 0.5) * 360 / HueBins;
        return new ArtPalette(FromHsl(peak, 1.0, 0.69), FromHsl(peak, 0.55, 0.12));
    }

    /// <summary>색상(0~360)과 선명도(0~1, 최대 − 최소 성분).</summary>
    private static (double Hue, double Chroma) HueOf(byte r8, byte g8, byte b8)
    {
        double r = r8 / 255.0, g = g8 / 255.0, b = b8 / 255.0;
        var max = Math.Max(r, Math.Max(g, b));
        var chroma = max - Math.Min(r, Math.Min(g, b));
        if (chroma <= 0) return (0, 0);

        var hue = max == r ? (g - b) / chroma : max == g ? (b - r) / chroma + 2 : (r - g) / chroma + 4;
        return ((hue * 60 + 360) % 360, chroma);
    }

    private static Color FromHsl(double hue, double saturation, double lightness)
    {
        var a = saturation * Math.Min(lightness, 1 - lightness);
        byte Channel(double n)
        {
            var k = (n + hue / 30) % 12;
            return (byte)Math.Round(255 * (lightness - a * Math.Max(-1, Math.Min(Math.Min(k - 3, 9 - k), 1))));
        }
        return Color.FromRgb(Channel(0), Channel(8), Channel(4));
    }
}
