namespace CubeGuide.Core.Solving;

/// <summary>
/// Bir küp durumu için çözüm hamleleri üreten herhangi bir algoritma.
/// Core, hangi çözücünün kullanıldığını bilmez; somut çözücü (Kociemba) ayrı projededir.
/// Uygulamalar sonucun doğruluğunu garanti etmek zorunda değildir: <see cref="SolutionFinder"/>
/// her sonucu bağımsız olarak doğrular.
/// </summary>
public interface ICubeSolver
{
    /// <summary>Kullanıcıya gösterilecek ad, ör. "Kociemba iki aşamalı".</summary>
    string Name { get; }

    /// <summary>
    /// Geçerli olduğu önceden kontrol edilmiş bir küp için hamle listesi döndürür.
    /// Uzun sürebilir; arayüz iş parçacığında çağrılmamalıdır.
    /// </summary>
    IReadOnlyList<Move> FindSolution(CubeState cube);
}
