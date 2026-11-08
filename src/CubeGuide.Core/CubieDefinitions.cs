namespace CubeGuide.Core;

/// <summary>
/// 8 köşe ve 12 kenar parçasının hangi karelerden oluştuğu.
/// Sıralar ve kare sıraları Kociemba'nın referans uygulamasıyla aynıdır
/// (ör. URF köşesi: U9, R1, F3). Her köşede ilk kare U veya D yüzündedir ve
/// kareler saat yönünde sıralanır; yönelim (twist) hesabı buna dayanır.
/// Bu tabloların geometriyle tutarlı olduğu testlerle doğrulanır.
/// </summary>
public static class CubieDefinitions
{
    // Kociemba gösteriminde U1..U9 = 0..8, R1..R9 = 9..17, F = 18.., D = 27.., L = 36.., B = 45..
    private const int U = 0, R = 9, F = 18, D = 27, L = 36, B = 45;

    public static readonly string[] CornerNames = ["URF", "UFL", "ULB", "UBR", "DFR", "DLF", "DBL", "DRB"];

    public static readonly int[][] CornerFacelets =
    [
        [U + 8, R + 0, F + 2], // URF
        [U + 6, F + 0, L + 2], // UFL
        [U + 0, L + 0, B + 2], // ULB
        [U + 2, B + 0, R + 2], // UBR
        [D + 2, F + 8, R + 6], // DFR
        [D + 0, L + 8, F + 6], // DLF
        [D + 6, B + 8, L + 6], // DBL
        [D + 8, R + 8, B + 6], // DRB
    ];

    /// <summary>Çözülmüş küpte her köşenin yüzleri (CornerFacelets ile aynı sırada).</summary>
    public static readonly Face[][] CornerFaces =
    [
        [Face.U, Face.R, Face.F],
        [Face.U, Face.F, Face.L],
        [Face.U, Face.L, Face.B],
        [Face.U, Face.B, Face.R],
        [Face.D, Face.F, Face.R],
        [Face.D, Face.L, Face.F],
        [Face.D, Face.B, Face.L],
        [Face.D, Face.R, Face.B],
    ];

    public static readonly string[] EdgeNames = ["UR", "UF", "UL", "UB", "DR", "DF", "DL", "DB", "FR", "FL", "BL", "BR"];

    public static readonly int[][] EdgeFacelets =
    [
        [U + 5, R + 1], // UR
        [U + 7, F + 1], // UF
        [U + 3, L + 1], // UL
        [U + 1, B + 1], // UB
        [D + 5, R + 7], // DR
        [D + 1, F + 7], // DF
        [D + 3, L + 7], // DL
        [D + 7, B + 7], // DB
        [F + 5, R + 3], // FR
        [F + 3, L + 5], // FL
        [B + 5, L + 3], // BL
        [B + 3, R + 5], // BR
    ];

    public static readonly Face[][] EdgeFaces =
    [
        [Face.U, Face.R], [Face.U, Face.F], [Face.U, Face.L], [Face.U, Face.B],
        [Face.D, Face.R], [Face.D, Face.F], [Face.D, Face.L], [Face.D, Face.B],
        [Face.F, Face.R], [Face.F, Face.L], [Face.B, Face.L], [Face.B, Face.R],
    ];

    /// <summary>"URF" → "Üst-Sağ-Ön"</summary>
    public static string TurkishPositionName(string pieceName) =>
        string.Join("-", pieceName.Select(c => FaceInfo.TurkishName(Enum.Parse<Face>(c.ToString()))));
}
