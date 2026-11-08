using CubeGuide.Core;
using CubeGuide.Core.Solving;
// Üçüncü taraf kütüphanenin türleri bizimkilerle aynı adı taşıyor (Move, Face, Solver);
// karışmasın diye takma adla kullanıyoruz.
using ThirdPartyMove = RubiksCube.Move;
using ThirdPartySolver = RubiksCube.Solver;

namespace CubeGuide.Solver;

/// <summary>
/// Kociemba iki aşamalı algoritmasını (ThirdParty/RubiksCube, MIT) <see cref="ICubeSolver"/> arayüzüne bağlayan adaptör.
///
/// Dönüşüm iki yönlüdür ve tamamen açıktır:
///   küp  → Kociemba facelet dizisi : <see cref="KociembaFaceletConverter"/> (Core)
///   hamle ← Kociemba hamlesi       : <see cref="ToCubeGuideMove"/> (yüz HARFİ üzerinden eşlenir,
///                                    enum sayısal değerlerine güvenilmez)
/// Her iki tarafta da "saat yönü" yüze doğrudan bakışa göredir; testler bunu doğrular.
/// </summary>
public sealed class KociembaSolver : ICubeSolver
{
    /// <summary>Önce bu uzunlukla aranır: hızlı ve kısa (~20-21 hamle) çözümler.</summary>
    private const int PreferredMaxLength = 21;

    /// <summary>Nadiren 21 hamlelik çözüm zaman sınırında bulunamazsa daha uzun çözüme izin verilir.</summary>
    private const int FallbackMaxLength = 26;

    public string Name => "Kociemba iki aşamalı algoritma";

    /// <summary>Arama tablolarını önceden hazırlar (~1 sn, yalnızca ilk seferde). Arka planda çağrılmalı.</summary>
    public static void Warmup() => ThirdPartySolver.Warmup();

    public IReadOnlyList<Move> FindSolution(CubeState cube)
    {
        string facelets = KociembaFaceletConverter.ToFaceletString(cube);

        RubiksCube.Solution solution;
        try
        {
            solution = ThirdPartySolver.Solve(facelets, PreferredMaxLength, timeout: TimeSpan.FromSeconds(5));
        }
        catch (TimeoutException)
        {
            solution = ThirdPartySolver.Solve(facelets, FallbackMaxLength, timeout: TimeSpan.FromSeconds(20));
        }

        return solution.Moves.Select(ToCubeGuideMove).ToList();
    }

    public static Move ToCubeGuideMove(ThirdPartyMove move)
    {
        // Yüzü harfi ile eşle: "R" → Face.R. Böylece iki enum'un sırası farklı olsa bile hata olmaz.
        Face face = move.Face.ToString() switch
        {
            "U" => Face.U,
            "R" => Face.R,
            "F" => Face.F,
            "D" => Face.D,
            "L" => Face.L,
            "B" => Face.B,
            var other => throw new InvalidOperationException($"Bilinmeyen yüz: {other}"),
        };
        // Turns: saat yönünde çeyrek dönüş sayısı (1, 2, 3) — bizim QuarterTurns ile aynı anlam.
        return new Move(face, move.Turns);
    }
}
