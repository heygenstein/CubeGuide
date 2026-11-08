namespace CubeGuide.Core;

/// <summary>
/// 54 karenin (facelet) her birinin küp üzerindeki 3B yerini tanımlar ve hamle permütasyonlarını
/// bu geometriden HESAPLAR.
///
/// Tasarım kararı: 18 hamlenin kare permütasyonlarını tablo olarak elle yazmak hataya açıktır
/// (tek bir yanlış indeks fark edilmesi zor bir hata üretir). Bunun yerine her kare için
///   - ait olduğu parçanın konumu (x, y, z ∈ {-1, 0, 1}),
///   - karenin dışa bakan normali
/// tanımlanır. Bir hamle, katmandaki tüm kareleri yüz normali etrafında 90° döndürür;
/// dönen karenin yeni (konum, normal) çifti hangi indekse denk geliyorsa kare oraya taşınır.
/// Aynı geometri 3D çizimde de kullanılır, böylece ekran ile mantık aynı kaynaktan beslenir.
///
/// Kare indeksleri (Kociemba düzeni): yüz * 9 + satır * 3 + sütun.
/// Her yüz, o yüze dışarıdan doğrudan bakılarak satır satır okunur:
///   U: arka kenar yukarıda   R, F, L, B: üst yüz yukarıda   D: ön kenar yukarıda
/// </summary>
public static class FaceletGeometry
{
    public const int FaceletCount = 54;

    private static readonly IntVector3[] positions = new IntVector3[FaceletCount];
    private static readonly IntVector3[] normals = new IntVector3[FaceletCount];
    private static readonly Dictionary<(IntVector3 Position, IntVector3 Normal), int> indexByPlacement = new();

    // [yüz, çeyrek dönüş 1..3] → permütasyon: kare i, hamleden sonra target[i] indeksine gider.
    private static readonly int[,][] movePermutations = new int[6, 4][];

    static FaceletGeometry()
    {
        foreach (Face face in FaceInfo.All)
        {
            for (int row = 0; row < 3; row++)
            {
                for (int col = 0; col < 3; col++)
                {
                    int index = IndexOf(face, row, col);
                    positions[index] = PositionOf(face, row, col);
                    normals[index] = FaceInfo.Normal(face);
                    indexByPlacement[(positions[index], normals[index])] = index;
                }
            }
        }

        foreach (Face face in FaceInfo.All)
        {
            int[] quarter = BuildQuarterTurnPermutation(face);
            movePermutations[(int)face, 1] = quarter;
            movePermutations[(int)face, 2] = Compose(quarter, quarter);
            movePermutations[(int)face, 3] = Compose(movePermutations[(int)face, 2], quarter);
        }
    }

    public static int IndexOf(Face face, int row, int col) => (int)face * 9 + row * 3 + col;

    public static Face FaceOf(int index) => (Face)(index / 9);

    /// <summary>Karenin ait olduğu parçanın merkez konumu (her bileşen -1, 0 veya 1).</summary>
    public static IntVector3 PositionOf(int index) => positions[index];

    /// <summary>Karenin dışa bakan normali.</summary>
    public static IntVector3 NormalOf(int index) => normals[index];

    /// <summary>
    /// target[i] = kare i'nin hamleden sonra bulunduğu indeks.
    /// Dönen dizi paylaşılır; değiştirilmemelidir.
    /// </summary>
    public static IReadOnlyList<int> GetPermutation(Move move) => movePermutations[(int)move.Face, move.QuarterTurns];

    /// <summary>Konum bu yüzün döndürdüğü katmanda mı?</summary>
    public static bool IsInLayer(IntVector3 position, Face face) => position.Dot(FaceInfo.Normal(face)) == 1;

    private static IntVector3 PositionOf(Face face, int row, int col)
    {
        // Satır ve sütunu, o yüze dışarıdan bakan gözlemcinin "sağ" ve "aşağı" yönlerine çeviriyoruz.
        int right = col - 1;  // -1 sol, +1 sağ
        int down = row - 1;   // -1 üst, +1 alt
        return face switch
        {
            Face.U => new IntVector3(right, 1, down),    // yukarıdan bakış, arka kenar üstte
            Face.D => new IntVector3(right, -1, -down),  // alttan bakış, ön kenar üstte
            Face.F => new IntVector3(right, -down, 1),
            Face.B => new IntVector3(-right, -down, -1), // arkadan bakınca sağ taraf = küpün solu
            Face.R => new IntVector3(1, -down, -right),  // sağdan bakınca sağ taraf = küpün arkası
            Face.L => new IntVector3(-1, -down, right),
            _ => throw new ArgumentOutOfRangeException(nameof(face)),
        };
    }

    private static int[] BuildQuarterTurnPermutation(Face face)
    {
        IntVector3 axis = FaceInfo.Normal(face);
        var target = new int[FaceletCount];
        for (int i = 0; i < FaceletCount; i++)
        {
            if (!IsInLayer(positions[i], face))
            {
                target[i] = i; // katman dışındaki kare yerinde kalır
                continue;
            }
            var newPosition = positions[i].RotateClockwise(axis);
            var newNormal = normals[i].RotateClockwise(axis);
            target[i] = indexByPlacement[(newPosition, newNormal)];
        }
        return target;
    }

    /// <summary>Önce <paramref name="first"/>, sonra <paramref name="second"/> uygulanır.</summary>
    private static int[] Compose(int[] first, int[] second)
    {
        var result = new int[FaceletCount];
        for (int i = 0; i < FaceletCount; i++)
            result[i] = second[first[i]];
        return result;
    }
}
