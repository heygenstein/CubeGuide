namespace CubeGuide.Core;

/// <summary>
/// Küpün altı yüzü.
/// Sıra bilerek U, R, F, D, L, B seçildi: Kociemba çözücülerinin kullandığı
/// "facelet string" sırası budur. Aşama 2'de çözücüye geçerken dönüşüm kolaylaşır.
/// </summary>
public enum Face
{
    U = 0, // Üst  (Up)
    R = 1, // Sağ  (Right)
    F = 2, // Ön   (Front)
    D = 3, // Alt  (Down)
    L = 4, // Sol  (Left)
    B = 5, // Arka (Back)
}

public static class FaceInfo
{
    public static readonly Face[] All = [Face.U, Face.R, Face.F, Face.D, Face.L, Face.B];

    public static string TurkishName(Face face) => face switch
    {
        Face.U => "Üst",
        Face.R => "Sağ",
        Face.F => "Ön",
        Face.D => "Alt",
        Face.L => "Sol",
        Face.B => "Arka",
        _ => throw new ArgumentOutOfRangeException(nameof(face)),
    };

    /// <summary>
    /// Yüzün dışa bakan normali. Koordinat sistemi: X sağa (R), Y yukarı (U), Z öne (F).
    /// WPF 3D de sağ el koordinat sistemi kullandığı için bu eksenler ekrana doğrudan aktarılır.
    /// </summary>
    public static IntVector3 Normal(Face face) => face switch
    {
        Face.U => new IntVector3(0, 1, 0),
        Face.D => new IntVector3(0, -1, 0),
        Face.R => new IntVector3(1, 0, 0),
        Face.L => new IntVector3(-1, 0, 0),
        Face.F => new IntVector3(0, 0, 1),
        Face.B => new IntVector3(0, 0, -1),
        _ => throw new ArgumentOutOfRangeException(nameof(face)),
    };
}
