namespace CubeGuide.Core.Solving;

/// <summary>Çözüm üretilemediğinde fırlatılır; mesaj kullanıcıya gösterilebilecek Türkçe metindir.</summary>
public sealed class SolveFailedException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Çözücüyü güvenli biçimde çağırır:
///  1. Küpü önce kendi doğrulayıcımızla kontrol eder (geçersiz küp çözücüye hiç gitmez).
///  2. Çözücüye bir KOPYA verir (çözücü durumu değiştiremez).
///  3. Dönen hamleleri başlangıç durumunun başka bir kopyasına uygular; küp gerçekten
///     çözülmüyorsa sonucu reddeder. Böylece çözücüdeki olası bir hata kullanıcıya ulaşmaz.
/// </summary>
public sealed class SolutionFinder(ICubeSolver solver)
{
    public string SolverName => solver.Name;

    public IReadOnlyList<Move> Solve(CubeState cube)
    {
        var validation = CubeValidator.Validate(cube);
        if (!validation.IsValid)
            throw new SolveFailedException("Küp durumu geçersiz, çözüm oluşturulamaz:\n• " +
                                           string.Join("\n• ", validation.Errors));

        if (cube.IsSolved) return [];

        IReadOnlyList<Move> moves;
        try
        {
            moves = solver.FindSolution(cube.Clone());
        }
        catch (Exception ex) when (ex is not SolveFailedException)
        {
            throw new SolveFailedException($"Çözücü ({solver.Name}) bir hata verdi: {ex.Message}", ex);
        }

        var check = cube.Clone();
        check.ApplyMoves(moves);
        if (!check.IsSolved)
            throw new SolveFailedException(
                $"Çözücünün ({solver.Name}) ürettiği {moves.Count} hamle küpü çözmedi; sonuç reddedildi. " +
                "Bu bir yazılım hatasıdır, lütfen bildirin.");

        return moves;
    }
}
