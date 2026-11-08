namespace CubeGuide.Core.Scanning;

/// <summary>
/// CIE L*a*b* rengi. L: açıklık (0-100), A: yeşil(-)↔kırmızı(+), B: mavi(-)↔sarı(+).
///
/// Neden RGB değil de Lab? Lab'da iki renk arasındaki geometrik uzaklık, insan gözünün
/// algıladığı farka yakındır. Ayrıca açıklık (L) ayrı bir eksendir: ışık değiştiğinde en çok
/// L değişir, renk tonu (a, b) daha az değişir. Sınıflandırmada L'ye az ağırlık vererek
/// aydınlatma farklılıklarına karşı dayanıklılık kazanıyoruz.
/// </summary>
public readonly record struct LabColor(double L, double A, double B)
{
    /// <summary>Renk doygunluğu (gri eksene uzaklık). Beyaz/gri için küçüktür.</summary>
    public double Chroma => Math.Sqrt(A * A + B * B);

    /// <summary>Renk tonu açısı (derece, 0-360). Kırmızı ~30-40, turuncu ~55-70, sarı ~85-100, yeşil ~140-170, mavi ~260-290.</summary>
    public double HueDegrees
    {
        get
        {
            double h = Math.Atan2(B, A) * 180 / Math.PI;
            return h < 0 ? h + 360 : h;
        }
    }

    /// <summary>Açıklığa düşük ağırlık veren uzaklık (aydınlatma farkına dayanıklı).</summary>
    public double DistanceTo(LabColor other, double lightnessWeight = 0.35)
    {
        double dl = (L - other.L) * lightnessWeight;
        double da = A - other.A;
        double db = B - other.B;
        return Math.Sqrt(dl * dl + da * da + db * db);
    }

    /// <summary>
    /// Parlaklıktan bağımsız renk koordinatları. Işık s katına çıkınca Lab'da (L+16), a ve b
    /// üçü de yaklaşık s^(1/3) ile ölçeklenir; oranları ise değişmez. Böylece aynı çıkartma
    /// gölgede de ışıkta da aynı (U, V) değerini verir.
    /// </summary>
    public (double U, double V) Chromaticity => (100 * A / (L + 16), 100 * B / (L + 16));

    /// <summary>Doygunluğun parlaklığa oranı (beyaz/gri için küçük, ışıktan bağımsız).</summary>
    public double RelativeChroma => 100 * Chroma / (L + 16);

    /// <summary>
    /// Kamera sınıflandırmasında kullanılan uzaklık: parlaklıktan bağımsız renk farkı + çok küçük
    /// ağırlıklı açıklık farkı (yalnızca beyazı gri gölgeden ayırmaya yardım eder).
    /// </summary>
    public double ChromaticDistanceTo(LabColor other)
    {
        var (u1, v1) = Chromaticity;
        var (u2, v2) = other.Chromaticity;
        double dl = (L - other.L) * 0.15;
        return Math.Sqrt((u1 - u2) * (u1 - u2) + (v1 - v2) * (v1 - v2) + dl * dl);
    }

    /// <summary>sRGB (0-255) → Lab (D65). Testlerde ve varsayılan referanslarda kullanılır.</summary>
    public static LabColor FromRgb(byte r, byte g, byte b)
    {
        static double Linear(byte c)
        {
            double v = c / 255.0;
            return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }
        double rl = Linear(r), gl = Linear(g), bl = Linear(b);
        double x = (0.4124 * rl + 0.3576 * gl + 0.1805 * bl) / 0.95047;
        double y = 0.2126 * rl + 0.7152 * gl + 0.0722 * bl;
        double z = (0.0193 * rl + 0.1192 * gl + 0.9505 * bl) / 1.08883;
        static double F(double t) => t > 0.008856 ? Math.Cbrt(t) : 7.787 * t + 16.0 / 116;
        double fx = F(x), fy = F(y), fz = F(z);
        return new LabColor(116 * fy - 16, 500 * (fx - fy), 200 * (fy - fz));
    }
}
