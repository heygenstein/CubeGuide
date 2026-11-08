namespace CubeGuide.Core.Solving;

/// <summary>
/// CubeGuide modeli ile Kociemba çözücülerinin beklediği "facelet string" arasındaki AÇIK dönüştürücü.
///
/// Kociemba biçimi: 54 harf, yüz sırası U R F D L B; her yüz soldan sağa, yukarıdan aşağı okunur;
/// her kare, kendi rengine sahip merkezin yüz harfiyle yazılır. Çözülmüş küp: "UUUUUUUUURRR...BBB".
///
/// Eşleşme neden bu kadar basit? CubeGuide'ın kare indeksleri bilerek Kociemba'nınkiyle aynı seçildi
/// (Face enum'u URFDLB sırasında; her yüzün okuma yönü aynı). Yönler de aynı: iki tarafta da
/// "saat yönü" yüze doğrudan bakışa göre. Bu varsayımlar testlerle (KociembaConverterTests) doğrulanır;
/// biri bozulursa testler başarısız olur.
///
/// Renk → harf eşlemesi merkezlere göre yapılır. Yani kullanıcı küpü hangi renk önde tutarsa,
/// çözümdeki "F" o rengin merkezi olan yüz demektir.
/// </summary>
public static class KociembaFaceletConverter
{
    /// <summary>Face enum'unun sırasıyla aynı: harfin indeksi = (int)Face.</summary>
    public const string FaceLetters = "URFDLB";

    public static string ToFaceletString(CubeState cube)
    {
        var letterOfColor = new Dictionary<CubeColor, char>();
        foreach (Face face in FaceInfo.All)
        {
            CubeColor center = cube.CenterColor(face);
            if (center == CubeColor.None || !letterOfColor.TryAdd(center, face.ToString()[0]))
                throw new ArgumentException("Merkez renkleri boş olmamalı ve birbirinden farklı olmalı.", nameof(cube));
        }

        var letters = new char[FaceletGeometry.FaceletCount];
        for (int i = 0; i < letters.Length; i++)
        {
            if (!letterOfColor.TryGetValue(cube[i], out char letter))
                throw new ArgumentException($"{i}. karenin rengi hiçbir merkeze karşılık gelmiyor.", nameof(cube));
            letters[i] = letter;
        }
        return new string(letters);
    }

    /// <summary>Kociemba harf dizisini, merkezlerde verilen renklerle bir CubeState'e çevirir.</summary>
    public static CubeState FromFaceletString(string facelets, Func<Face, CubeColor> colorOfFace)
    {
        if (facelets.Length != FaceletGeometry.FaceletCount)
            throw new FormatException($"Facelet dizisi 54 karakter olmalı, {facelets.Length} karakter verildi.");
        var cube = new CubeState();
        for (int i = 0; i < facelets.Length; i++)
        {
            // Enum.TryParse kullanılmadı: "1" gibi sayıları da kabul ederdi.
            int faceIndex = FaceLetters.IndexOf(facelets[i]);
            if (faceIndex < 0)
                throw new FormatException($"Geçersiz karakter: '{facelets[i]}'. Yalnızca U, R, F, D, L, B kullanılabilir.");
            cube[i] = colorOfFace((Face)faceIndex);
        }
        return cube;
    }
}
