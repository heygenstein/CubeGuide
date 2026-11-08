namespace CubeGuide.Core;

/// <summary>
/// Küpün mantıksal durumu: 54 karenin rengi. 3D çizimden tamamen bağımsızdır;
/// ekrandaki küp yalnızca bu durumun bir görüntüsüdür.
///
/// Neden "parça" (cubie) değil de "kare" (facelet) temsili? Kullanıcı renkleri kare kare girer;
/// eksik veya hatalı girişler de temsil edilebilmelidir. Parça temsili ancak durum geçerliyse
/// kurulabilir; bunu <see cref="CubeValidator"/> yapar.
/// </summary>
public sealed class CubeState : IEquatable<CubeState>
{
    private readonly CubeColor[] facelets = new CubeColor[FaceletGeometry.FaceletCount];

    /// <summary>
    /// Standart (Batı) düzende çözülmüş küp: Üst beyaz, ön yeşil, sağ kırmızı,
    /// alt sarı, sol turuncu, arka mavi.
    /// </summary>
    public static CubeState CreateSolved()
    {
        var cube = new CubeState();
        foreach (Face face in FaceInfo.All)
            for (int i = 0; i < 9; i++)
                cube.facelets[(int)face * 9 + i] = StandardCenterColor(face);
        return cube;
    }

    public static CubeColor StandardCenterColor(Face face) => face switch
    {
        Face.U => CubeColor.White,
        Face.R => CubeColor.Red,
        Face.F => CubeColor.Green,
        Face.D => CubeColor.Yellow,
        Face.L => CubeColor.Orange,
        Face.B => CubeColor.Blue,
        _ => throw new ArgumentOutOfRangeException(nameof(face)),
    };

    public CubeColor this[int index]
    {
        get => facelets[index];
        set => facelets[index] = value;
    }

    public CubeColor this[Face face, int row, int col]
    {
        get => facelets[FaceletGeometry.IndexOf(face, row, col)];
        set => facelets[FaceletGeometry.IndexOf(face, row, col)] = value;
    }

    public IReadOnlyList<CubeColor> Facelets => facelets;

    public CubeColor CenterColor(Face face) => this[face, 1, 1];

    public void ApplyMove(Move move)
    {
        IReadOnlyList<int> target = FaceletGeometry.GetPermutation(move);
        var before = (CubeColor[])facelets.Clone();
        for (int i = 0; i < before.Length; i++)
            facelets[target[i]] = before[i];
    }

    public void ApplyMoves(IEnumerable<Move> moves)
    {
        foreach (var move in moves) ApplyMove(move);
    }

    /// <summary>Her yüzdeki dokuz kare aynı renkte ve boş değilse true.</summary>
    public bool IsSolved
    {
        get
        {
            foreach (Face face in FaceInfo.All)
            {
                CubeColor center = CenterColor(face);
                if (center == CubeColor.None) return false;
                for (int i = 0; i < 9; i++)
                    if (facelets[(int)face * 9 + i] != center) return false;
            }
            return true;
        }
    }

    /// <summary>Merkezler hariç tüm kareleri boşaltır (elle giriş için başlangıç).</summary>
    public void ClearAllButCenters()
    {
        for (int i = 0; i < facelets.Length; i++)
            if (i % 9 != 4) facelets[i] = CubeColor.None;
    }

    public void CopyFrom(CubeState other) => Array.Copy(other.facelets, facelets, facelets.Length);

    public CubeState Clone()
    {
        var copy = new CubeState();
        copy.CopyFrom(this);
        return copy;
    }

    public bool Equals(CubeState? other) => other is not null && facelets.AsSpan().SequenceEqual(other.facelets);
    public override bool Equals(object? obj) => Equals(obj as CubeState);
    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var c in facelets) hash.Add(c);
        return hash.ToHashCode();
    }
}
