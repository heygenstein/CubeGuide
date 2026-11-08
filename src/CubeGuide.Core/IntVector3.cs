namespace CubeGuide.Core;

/// <summary>
/// Tamsayı bileşenli 3B vektör. Parça konumları her zaman -1, 0 veya 1 olduğu için
/// mantıksal modelde kayan nokta (double) hiç kullanılmaz; böylece ardışık dönüşlerde
/// yuvarlama hatası birikmesi imkânsız hale gelir.
/// </summary>
public readonly record struct IntVector3(int X, int Y, int Z)
{
    public int Dot(IntVector3 other) => X * other.X + Y * other.Y + Z * other.Z;

    public IntVector3 Cross(IntVector3 o) =>
        new(Y * o.Z - Z * o.Y, Z * o.X - X * o.Z, X * o.Y - Y * o.X);

    public static IntVector3 operator +(IntVector3 a, IntVector3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static IntVector3 operator -(IntVector3 a, IntVector3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static IntVector3 operator *(int k, IntVector3 v) => new(k * v.X, k * v.Y, k * v.Z);

    /// <summary>
    /// Vektörü, <paramref name="axis"/> ekseni etrafında, eksenin ucundan bakıldığında
    /// SAAT YÖNÜNDE 90° döndürür.
    /// Sağ el kuralında pozitif açı saat yönünün tersidir; saat yönü = -90°.
    /// Rodrigues formülü θ = -90° için sadeleşir: v' = a(a·v) - a×v
    /// </summary>
    public IntVector3 RotateClockwise(IntVector3 axis) => axis.Dot(this) * axis - axis.Cross(this);
}
