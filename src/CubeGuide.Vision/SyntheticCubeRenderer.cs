using CubeGuide.Core;
using OpenCvSharp;

namespace CubeGuide.Vision;

/// <summary>Yapay kamera görüntüsünün zorluk ayarları.</summary>
public sealed record SyntheticScene
{
    public double CenterX { get; init; } = 0.5;            // yüz merkezinin görüntüdeki yeri (0..1)
    public double CenterY { get; init; } = 0.5;
    public double SizeFraction { get; init; } = 0.5;       // yüz kenarı / görüntü yüksekliği
    public double AngleDegrees { get; init; }              // görüntü düzlemindeki eğiklik
    public double Perspective { get; init; }               // köşe kayması (yüz kenarının oranı)
    public double LightGradient { get; init; }             // 0: düz ışık, 0.4: bir taraf %40 karanlık
    public (double R, double G, double B) WhiteBalance { get; init; } = (1, 1, 1);
    public double Exposure { get; init; } = 1;
    public double NoiseSigma { get; init; } = 3;
    public double BlurSigma { get; init; }
    public (double X, double Y, double Radius)? Glare { get; init; } // yüz koordinatında (0..1) parlama lekesi
    public bool Clutter { get; init; } = true;             // arka planda kutu/şerit gibi nesneler
    public bool Stickerless { get; init; }                 // siyah boşluksuz (çıkartmasız) küp
    /// <summary>Çıkartmasız küpte parçalar arası çizgi siyah değil, yalnızca biraz koyu (gerçek plastik gibi).</summary>
    public bool FaintSeams { get; init; }
    /// <summary>Sütlü perde (0..0.6): arkadan ışık / kirli mercek; renkler solar, kontrast düşer.</summary>
    public double Haze { get; init; }
    public int Seed { get; init; } = 1;

    /// <summary>Rastgele ama gerçekçi bir sahne (testler ve demo için).</summary>
    public static SyntheticScene Random(Random rng) => new()
    {
        CenterX = 0.5 + (rng.NextDouble() - 0.5) * 0.3,
        CenterY = 0.5 + (rng.NextDouble() - 0.5) * 0.2,
        SizeFraction = 0.32 + rng.NextDouble() * 0.3,
        AngleDegrees = (rng.NextDouble() - 0.5) * 50,
        Perspective = rng.NextDouble() * 0.07,
        LightGradient = rng.NextDouble() * 0.35,
        WhiteBalance = (0.9 + rng.NextDouble() * 0.2, 0.95 + rng.NextDouble() * 0.1, 0.88 + rng.NextDouble() * 0.24),
        Exposure = 0.8 + rng.NextDouble() * 0.35,
        NoiseSigma = 2 + rng.NextDouble() * 4,
        Seed = rng.Next(),
    };
}

/// <summary>
/// Gerçek kamera olmadan tarama algoritmalarını sınamak için küp yüzü görüntüsü üretir: yüz önce düz bir
/// karede çizilir, sonra eğiklik/perspektifle görüntüye yerleştirilir; üstüne ışık farkı, beyaz dengesi kayması,
/// parlama, gürültü ve bulanıklık eklenir. Gerçek kameranın yerini TUTMAZ ama tipik zorlukları içerir.
/// </summary>
public static class SyntheticCubeRenderer
{
    /// <summary>Kameranın gördüğüne benzer (biraz soluk) çıkartma renkleri, RGB.</summary>
    public static (double R, double G, double B) CameraLikeColor(CubeColor color) => color switch
    {
        CubeColor.White => (205, 208, 212),
        CubeColor.Yellow => (220, 205, 45),
        CubeColor.Green => (30, 155, 90),
        CubeColor.Blue => (25, 70, 175),
        CubeColor.Red => (180, 30, 45),
        CubeColor.Orange => (235, 110, 30),
        _ => (90, 90, 90),
    };

    /// <summary>Görüntüyü üretir; <paramref name="faceCorners"/> yüzün gerçek köşeleri (sol üst, sağ üst, sağ alt, sol alt).</summary>
    public static Mat Render(CubeState cube, Face face, SyntheticScene scene, out Point2f[] faceCorners,
                             int width = 1280, int height = 720)
    {
        var rng = new Random(scene.Seed);

        // 1) Düz yüz görüntüsü (600×600): siyah gövde + yuvarlak köşeli çıkartmalar.
        const int flat = 600;
        Scalar body = scene.FaintSeams ? new Scalar(105, 105, 110) : new Scalar(20, 20, 22);
        using var faceImage = new Mat(flat, flat, MatType.CV_8UC3, body);
        int cell = flat / 3;
        int gap = scene.Stickerless ? (scene.FaintSeams ? 2 : 3) : cell / 9;
        for (int r = 0; r < 3; r++)
        {
            for (int c = 0; c < 3; c++)
            {
                var (red, green, blue) = CameraLikeColor(cube[face, r, c]);
                double tint = 1 + (rng.NextDouble() - 0.5) * 0.06; // çıkartmalar arasında hafif fark
                var color = new Scalar(blue * tint, green * tint, red * tint);
                var rect = new Rect(c * cell + gap, r * cell + gap, cell - 2 * gap, cell - 2 * gap);
                DrawRoundedRect(faceImage, rect, scene.Stickerless ? 4 : cell / 8, color);
            }
        }

        // 2) Arka plan: degrade + (isteğe bağlı) dağınık nesneler.
        // Dikey degrade: tek sütun hesaplanır, sonra genişlik boyunca çoğaltılır.
        using var gradientColumn = new Mat(height, 1, MatType.CV_8UC3);
        for (int y = 0; y < height; y++)
        {
            double t = (double)y / height;
            gradientColumn.Set(y, 0, new Vec3b((byte)(70 - 30 * t), (byte)(62 - 20 * t), (byte)(58 - 15 * t)));
        }
        var frame = new Mat();
        Cv2.Repeat(gradientColumn, 1, width, frame);
        if (scene.Clutter)
        {
            for (int i = 0; i < 9; i++)
            {
                int w = rng.Next(40, 220), h = rng.Next(20, 160);
                var box = new Rect(rng.Next(0, width - w), rng.Next(0, height - h), w, h);
                double g = rng.Next(40, 170);
                Cv2.Rectangle(frame, box, new Scalar(g + rng.Next(-20, 20), g + rng.Next(-20, 20), g + rng.Next(-20, 20)), -1);
            }
            // ten rengi bir "el" lekesi
            Cv2.Ellipse(frame, new Point((int)(scene.CenterX * width) + 160, (int)(scene.CenterY * height) + 200),
                        new Size(140, 90), 30, 0, 360, new Scalar(120, 150, 200), -1);
        }

        // 3) Yüzü eğiklik ve perspektifle yerleştir.
        double side = scene.SizeFraction * height;
        double cx = scene.CenterX * width, cy = scene.CenterY * height;
        double angle = scene.AngleDegrees * Math.PI / 180;
        Point2f Corner(double ux, double uy)
        {
            double jx = (rng.NextDouble() - 0.5) * 2 * scene.Perspective * side;
            double jy = (rng.NextDouble() - 0.5) * 2 * scene.Perspective * side;
            double x = ux * side / 2, y = uy * side / 2;
            return new Point2f((float)(cx + x * Math.Cos(angle) - y * Math.Sin(angle) + jx),
                               (float)(cy + x * Math.Sin(angle) + y * Math.Cos(angle) + jy));
        }
        faceCorners = [Corner(-1, -1), Corner(1, -1), Corner(1, 1), Corner(-1, 1)];
        Point2f[] source = [new(0, 0), new(flat, 0), new(flat, flat), new(0, flat)];
        using var transform = Cv2.GetPerspectiveTransform(source, faceCorners);
        using var warped = new Mat();
        Cv2.WarpPerspective(faceImage, warped, transform, frame.Size());
        using var mask = new Mat(frame.Size(), MatType.CV_8UC1, Scalar.All(0));
        Cv2.FillConvexPoly(mask, faceCorners.Select(p => new Point((int)p.X, (int)p.Y)).ToArray(), Scalar.All(255));
        warped.CopyTo(frame, mask);

        // 4) Parlama lekesi (yüz koordinatında verilir).
        if (scene.Glare is { } glare)
        {
            var center = new[] { new Point2f((float)(glare.X * flat), (float)(glare.Y * flat)) };
            Point2f[] projected = Cv2.PerspectiveTransform(center, transform);
            Cv2.Circle(frame, new Point((int)projected[0].X, (int)projected[0].Y), (int)(glare.Radius * side), Scalar.All(255), -1);
        }

        // 5) Işık: soldan sağa degrade × pozlama × beyaz dengesi.
        // Piksel piksel döngü yerine: tek satırlık ışık profili → tüm görüntüye çoğaltılır → her kanal
        // (mavi, yeşil, kırmızı) kendi beyaz dengesi katsayısıyla çarpılır.
        using var lightRow = new Mat(1, width, MatType.CV_32FC1);
        for (int x = 0; x < width; x++)
            lightRow.Set(0, x, (float)(scene.Exposure * (1 - scene.LightGradient * x / width)));
        using var lightMap = new Mat();
        Cv2.Repeat(lightRow, height, 1, lightMap);

        using var asFloat = new Mat();
        frame.ConvertTo(asFloat, MatType.CV_32FC3);
        Mat[] channels = Cv2.Split(asFloat);
        double[] gains = [scene.WhiteBalance.B, scene.WhiteBalance.G, scene.WhiteBalance.R];
        for (int c = 0; c < 3; c++)
            Cv2.Multiply(channels[c], lightMap, channels[c], gains[c]);
        Cv2.Merge(channels, asFloat);
        foreach (var channel in channels) channel.Dispose();
        asFloat.ConvertTo(frame, MatType.CV_8UC3); // 255'te doyar (gerçek kamera gibi)

        // Sütlü perde: her piksel açık griye doğru karıştırılır (renk doygunluğu ve kontrast düşer).
        if (scene.Haze > 0)
        {
            using var veil = new Mat(frame.Size(), frame.Type(), Scalar.All(215));
            Cv2.AddWeighted(frame, 1 - scene.Haze, veil, scene.Haze, 0, frame);
        }

        // 6) Bulanıklık ve gürültü.
        if (scene.BlurSigma > 0) Cv2.GaussianBlur(frame, frame, new Size(0, 0), scene.BlurSigma);
        if (scene.NoiseSigma > 0)
        {
            using var noise = new Mat(frame.Size(), MatType.CV_16SC3);
            Cv2.Randn(noise, Scalar.All(0), Scalar.All(scene.NoiseSigma));
            using var wide = new Mat();
            frame.ConvertTo(wide, MatType.CV_16SC3);
            Cv2.Add(wide, noise, wide);
            wide.ConvertTo(frame, MatType.CV_8UC3);
        }
        return frame;
    }

    private static void DrawRoundedRect(Mat image, Rect rect, int radius, Scalar color)
    {
        Cv2.Rectangle(image, new Rect(rect.X + radius, rect.Y, rect.Width - 2 * radius, rect.Height), color, -1);
        Cv2.Rectangle(image, new Rect(rect.X, rect.Y + radius, rect.Width, rect.Height - 2 * radius), color, -1);
        foreach (var (x, y) in new[] { (rect.Left + radius, rect.Top + radius), (rect.Right - radius, rect.Top + radius),
                                        (rect.Right - radius, rect.Bottom - radius), (rect.Left + radius, rect.Bottom - radius) })
            Cv2.Circle(image, new Point(x, y), radius, color, -1);
    }
}
