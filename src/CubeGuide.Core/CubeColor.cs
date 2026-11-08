namespace CubeGuide.Core;

/// <summary>Bir karenin rengi. <see cref="None"/> = henüz girilmemiş.</summary>
public enum CubeColor
{
    None = 0,
    White,
    Yellow,
    Green,
    Blue,
    Red,
    Orange,
}

public static class CubeColorInfo
{
    /// <summary>Gerçek renkler (None hariç).</summary>
    public static readonly CubeColor[] All =
        [CubeColor.White, CubeColor.Yellow, CubeColor.Green, CubeColor.Blue, CubeColor.Red, CubeColor.Orange];

    public static string TurkishName(CubeColor color) => color switch
    {
        CubeColor.None => "Boş",
        CubeColor.White => "Beyaz",
        CubeColor.Yellow => "Sarı",
        CubeColor.Green => "Yeşil",
        CubeColor.Blue => "Mavi",
        CubeColor.Red => "Kırmızı",
        CubeColor.Orange => "Turuncu",
        _ => throw new ArgumentOutOfRangeException(nameof(color)),
    };

    /// <summary>Standart (Batı) renk düzeninde karşılıklı renk.</summary>
    public static CubeColor StandardOpposite(CubeColor color) => color switch
    {
        CubeColor.White => CubeColor.Yellow,
        CubeColor.Yellow => CubeColor.White,
        CubeColor.Green => CubeColor.Blue,
        CubeColor.Blue => CubeColor.Green,
        CubeColor.Red => CubeColor.Orange,
        CubeColor.Orange => CubeColor.Red,
        _ => CubeColor.None,
    };
}
