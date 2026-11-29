using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Media3D;
using CubeGuide.Core;
using HelixToolkit.Wpf;

namespace CubeGuide.Desktop.Rendering;

/// <summary>
/// Küpün 3D modeli: 26 görünür parça (her biri siyah gövde + renkli çıkartmalar).
///
/// Kayan nokta hatası nasıl önleniyor?
/// Parçalar hiçbir zaman kalıcı olarak döndürülmez. Bir hamle sırasında yalnızca geçici bir
/// döndürme dönüşümü (RotateTransform3D) uygulanır. Animasyon bitince mantıksal durum (tamsayı
/// tabanlı CubeState) güncellenir; ardından <see cref="ShowState"/> tüm dönüşümleri birim
/// dönüşüme sıfırlar ve çıkartmaları yeni renklerle boyar. Böylece her hamleden sonra parçalar
/// tam olarak başlangıç koordinatlarındadır; yüzlerce dönüşte bile hata birikmez.
/// </summary>
public sealed class CubeRenderer3D : IMoveAnimator
{
    private const double CubieHalfSize = 0.48;     // parçalar arası 1 birim, 0.04 boşluk
    private const double StickerHalfSize = 0.41;
    private const double StickerOffset = 0.487;    // çıkartma, gövde yüzeyinin hemen üstünde

    private readonly Dictionary<IntVector3, Model3DGroup> cubies = new();
    private readonly GeometryModel3D[] stickers = new GeometryModel3D[FaceletGeometry.FaceletCount];
    private bool isAnimating;

    public ModelVisual3D Visual { get; }

    /// <summary>
    /// Her parçanın İKİ katmanı vardır: opak kısımlar (<see cref="cubies"/>: renkli çıkartmalar, siyah gövde) ve
    /// saydam kısımlar (<see cref="glassParts"/>: cam gövde, boş çıkartmalar, canlı önizleme). Sahnede önce TÜM opak
    /// katmanlar, sonra TÜM saydam katmanlar çizilir. Neden? WPF saydam yüzeyleri derinliğe göre sıralamaz; önce
    /// çizilen saydam bir yüzey, arkasında sonradan çizilecek her şeyi gizler (arka yüzdeki çıkartmalar kaybolurdu).
    /// Bir parçanın iki katmanı hamle animasyonunda aynı dönüşümü alır.
    /// </summary>
    private readonly Dictionary<IntVector3, Model3DGroup> glassParts = new();
    private readonly Dictionary<IntVector3, GeometryModel3D> bodies = new();
    private readonly Material solidBody;
    private readonly Material glassBody;

    public CubeRenderer3D()
    {
        var bodyMaterial = new MaterialGroup();
        bodyMaterial.Children.Add(new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(0x0E, 0x10, 0x16))));
        bodyMaterial.Children.Add(new SpecularMaterial(new SolidColorBrush(Color.FromArgb(70, 160, 170, 255)), 25));
        bodyMaterial.Freeze();
        solidBody = bodyMaterial;

        // Cam gövde: çok hafif soğuk bir renk + parlak yansıma. Arkasındaki zemin ve parçalar görünür.
        var glass = new MaterialGroup();
        glass.Children.Add(new DiffuseMaterial(new SolidColorBrush(Color.FromArgb(34, 0xB8, 0xC6, 0xD6))));
        glass.Children.Add(new SpecularMaterial(new SolidColorBrush(Color.FromArgb(110, 255, 255, 255)), 50));
        glass.Freeze();
        glassBody = glass;

        MeshGeometry3D bodyMesh = CreateBoxMesh(CubieHalfSize);

        var opaqueLayer = new Model3DGroup();
        var glassLayer = new Model3DGroup();
        for (int x = -1; x <= 1; x++)
        for (int y = -1; y <= 1; y++)
        for (int z = -1; z <= 1; z++)
        {
            if (x == 0 && y == 0 && z == 0) continue; // iç parça görünmez
            var position = new IntVector3(x, y, z);
            // Başlangıçta küp boştur (tüm kareler renksiz): cam gövde, saydam katmanda.
            var body = new GeometryModel3D(bodyMesh, glassBody)
            {
                Transform = new TranslateTransform3D(x, y, z),
            };
            bodies[position] = body;
            cubies[position] = new Model3DGroup();
            glassParts[position] = new Model3DGroup();
            glassParts[position].Children.Add(body);
            opaqueLayer.Children.Add(cubies[position]);
            glassLayer.Children.Add(glassParts[position]);
        }
        var root = new Model3DGroup();
        root.Children.Add(opaqueLayer); // önce opak
        root.Children.Add(glassLayer);  // sonra saydam

        // Her kare, Core'daki geometriye göre kendi parçasının dış yüzüne yerleştirilir.
        for (int i = 0; i < FaceletGeometry.FaceletCount; i++)
        {
            IntVector3 position = FaceletGeometry.PositionOf(i);
            IntVector3 normal = FaceletGeometry.NormalOf(i);
            var center = new Point3D(
                position.X + normal.X * StickerOffset,
                position.Y + normal.Y * StickerOffset,
                position.Z + normal.Z * StickerOffset);
            var sticker = new GeometryModel3D(CreateRoundedStickerMesh(center, ToVector(normal), StickerHalfSize, cornerRadius: 0.11),
                                              CubeColorPalette.GetMaterial(CubeColor.None));
            stickers[i] = sticker;
            glassParts[position].Children.Add(sticker); // boş çıkartma yarı saydamdır
        }

        // Sahne dönüşümü (yalnızca açılış animasyonu için). Küpün mantıksal yönünü ETKİLEMEZ:
        // animasyon bitince birim dönüşüme döner.
        introRotation = new AxisAngleRotation3D(new Vector3D(0, 1, 0), 0);
        introScale = new ScaleTransform3D(1, 1, 1);
        var sceneTransform = new Transform3DGroup();
        sceneTransform.Children.Add(introScale);
        sceneTransform.Children.Add(new RotateTransform3D(introRotation));

        Visual = new ModelVisual3D { Content = root, Transform = sceneTransform };
        Visual.Children.Add(hintVisual);
    }

    private readonly AxisAngleRotation3D introRotation;
    private readonly ScaleTransform3D introScale;

    /// <summary>Açılış: küp küçükten büyüyerek ve dönerek yerine oturur (yalnızca görsel).</summary>
    public void PlayIntro()
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var spin = new DoubleAnimation(-220, 0, TimeSpan.FromSeconds(1.6)) { EasingFunction = new ElasticEase { Oscillations = 1, Springiness = 6, EasingMode = EasingMode.EaseOut } };
        var grow = new DoubleAnimation(0.2, 1, TimeSpan.FromSeconds(1.1)) { EasingFunction = ease };
        spin.Completed += (_, _) =>
        {
            introRotation.BeginAnimation(AxisAngleRotation3D.AngleProperty, null);
            introRotation.Angle = 0; // tam sıfıra oturt
        };
        introRotation.BeginAnimation(AxisAngleRotation3D.AngleProperty, spin);
        introScale.BeginAnimation(ScaleTransform3D.ScaleXProperty, grow);
        introScale.BeginAnimation(ScaleTransform3D.ScaleYProperty, grow);
        introScale.BeginAnimation(ScaleTransform3D.ScaleZProperty, grow);
    }

    /// <summary>
    /// Küpün altındaki yumuşak gölge: küp masada duruyormuş gibi görünür. Yarı saydam olduğu için
    /// (WPF'te saydam modeller en son çizilmelidir) sahneye küpten SONRA eklenir.
    /// </summary>
    public static ModelVisual3D CreateFloorShadow()
    {
        var brush = new RadialGradientBrush();
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(90, 0, 0, 0), 0.0));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(45, 0, 0, 0), 0.35));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 0.7));
        brush.Freeze();
        // DiffuseMaterial: yarı saydam siyah, arkasındaki zemini KOYULAŞTIRIR. (EmissiveMaterial kullanılmadı:
        // WPF onu ekleyerek çizer, yani zemini aydınlatır; gölge yerine açık renkli bir kare görünürdü.)
        var material = new DiffuseMaterial(brush);
        material.Freeze();

        var mesh = new MeshGeometry3D
        {
            Positions = [new(-3.4, -2.05, -3.4), new(3.4, -2.05, -3.4), new(3.4, -2.05, 3.4), new(-3.4, -2.05, 3.4)],
            TextureCoordinates = [new(0, 0), new(1, 0), new(1, 1), new(0, 1)],
            TriangleIndices = [0, 2, 1, 0, 3, 2], // yukarı bakan yüz
        };
        mesh.Freeze();
        return new ModelVisual3D { Content = new GeometryModel3D(mesh, material) { BackMaterial = material } };
    }

    // ------------------------------------------------------------------ Hamle ipucu (çerçeve + ok)

    private const double HintPlaneOffset = 1.53;   // çıkartmaların (1.485) hemen üstünde, dönerken çakışmaz
    private readonly ModelVisual3D hintVisual = new();

    public void ShowMoveHint(Move? move, bool isUndo)
    {
        if (move is not { } m)
        {
            hintVisual.Content = null;
            return;
        }

        // Ok: koyu "mürekkep" (geri almada küp turuncusu) gövde + beyaz kenar. Beyaz kenar sayesinde ok,
        // her çıkartma renginin ve siyah gövdenin üzerinde görünür (aynı renkli çıkartmada bile).
        Color core = isUndo ? Color.FromRgb(0xF9, 0x73, 0x16) : Color.FromRgb(0x1F, 0x1A, 0x17);
        Vector3D normal = ToVector(FaceInfo.Normal(m.Face));
        var (u, v) = PlaneAxes(normal); // birim vektörler, u × v = normal
        double sweep = m.IsHalfTurn ? 200 : 100;
        bool clockwise = !m.IsCounterClockwise;

        var outlineMesh = new MeshGeometry3D();
        AddArcArrow(outlineMesh, new Point3D() + normal * HintPlaneOffset, normal, u, v, radius: 0.95, halfWidth: 0.115,
                    sweepDegrees: sweep, clockwise: clockwise, headScale: 1.25);
        outlineMesh.Freeze();

        var coreMesh = new MeshGeometry3D();
        Point3D corePlane = new Point3D() + normal * (HintPlaneOffset + 0.01); // kenarın hemen üstünde
        AddArcArrow(coreMesh, corePlane, normal, u, v, radius: 0.95, halfWidth: 0.065,
                    sweepDegrees: sweep, clockwise: clockwise, headScale: 1.0);
        AddFrame(coreMesh, corePlane, normal, u, v, inner: 1.55, outer: 1.63);
        coreMesh.Freeze();

        var group = new Model3DGroup();
        group.Children.Add(Unlit(outlineMesh, new SolidColorBrush(Colors.White)));

        // Gövde "nefes alır": opaklığı yavaşça azalıp artar; göz hemen fark eder ama rahatsız etmez.
        var coreBrush = new SolidColorBrush(core);
        coreBrush.BeginAnimation(Brush.OpacityProperty, new DoubleAnimation(1.0, 0.55, TimeSpan.FromSeconds(0.9))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
        });
        group.Children.Add(Unlit(coreMesh, coreBrush));
        hintVisual.Content = group;
    }

    /// <summary>Işıktan etkilenmeyen (hep aynı parlaklıkta), iki yüzü de görünen model.</summary>
    private static GeometryModel3D Unlit(MeshGeometry3D mesh, Brush brush)
    {
        var material = new MaterialGroup();
        material.Children.Add(new DiffuseMaterial(new SolidColorBrush(Colors.Black)));
        material.Children.Add(new EmissiveMaterial(brush));
        return new GeometryModel3D(mesh, material) { BackMaterial = material };
    }

    /// <summary>Yalnızca çerçeve (ok yok): tarama ekranında "bu yüz kameraya" demek için.</summary>
    public void HighlightFace(Face? face)
    {
        if (face is not { } f)
        {
            hintVisual.Content = null;
            return;
        }
        var brush = new SolidColorBrush(Color.FromRgb(0x1F, 0x1A, 0x17));
        brush.BeginAnimation(Brush.OpacityProperty, new DoubleAnimation(1.0, 0.45, TimeSpan.FromSeconds(0.8))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
        });

        Vector3D normal = ToVector(FaceInfo.Normal(f));
        var (u, v) = PlaneAxes(normal);
        var mesh = new MeshGeometry3D();
        AddFrame(mesh, new Point3D() + normal * HintPlaneOffset, normal, u, v, inner: 1.57, outer: 1.70);
        mesh.Freeze();
        hintVisual.Content = Unlit(mesh, brush);
    }

    /// <summary>Yüzün çevresinde kare çerçeve (dört ince şerit).</summary>
    private static void AddFrame(MeshGeometry3D mesh, Point3D c, Vector3D n, Vector3D u, Vector3D v, double inner, double outer)
    {
        double mid = (inner + outer) / 2, half = (outer - inner) / 2;
        AddQuad(mesh, c + v * mid, n, u * outer, v * half);  // üst
        AddQuad(mesh, c - v * mid, n, u * outer, v * half);  // alt
        AddQuad(mesh, c + u * mid, n, u * half, v * inner);  // sağ
        AddQuad(mesh, c - u * mid, n, u * half, v * inner);  // sol
    }

    /// <summary>
    /// Yüz düzleminde yay şeklinde ok. u × v = normal olduğundan açı arttıkça dışarıdan bakışta
    /// saat yönünün TERSİNE gidilir; saat yönü için açı azaltılır.
    /// </summary>
    private static void AddArcArrow(MeshGeometry3D mesh, Point3D c, Vector3D n, Vector3D u, Vector3D v,
                                    double radius, double halfWidth, double sweepDegrees, bool clockwise, double headScale = 1.0)
    {
        double direction = clockwise ? -1 : 1;
        double sweep = sweepDegrees * Math.PI / 180;
        double start = Math.PI / 2 - direction * sweep / 2; // ok, yüzün üst tarafında ortalanır
        Point3D At(double angle, double r) => c + u * (r * Math.Cos(angle)) + v * (r * Math.Sin(angle));

        const int segments = 32;
        int first = mesh.Positions.Count;
        for (int k = 0; k <= segments; k++)
        {
            double angle = start + direction * sweep * k / segments;
            mesh.Positions.Add(At(angle, radius - halfWidth));
            mesh.Positions.Add(At(angle, radius + halfWidth));
        }
        for (int k = 0; k < segments; k++)
        {
            int i = first + 2 * k;
            foreach (int index in new[] { i, i + 1, i + 3, i, i + 3, i + 2 })
                mesh.TriangleIndices.Add(index);
        }

        // Ok ucu: yayın bittiği yerde, dönüş yönünü gösteren üçgen.
        double end = start + direction * sweep;
        int head = mesh.Positions.Count;
        // Ok ucunun boyu gövde kalınlığından bağımsız (0.17); kenar çizgisi için headScale ile biraz büyütülür.
        mesh.Positions.Add(At(end - direction * 0.03 * (headScale - 1), radius - 0.17 * headScale));
        mesh.Positions.Add(At(end - direction * 0.03 * (headScale - 1), radius + 0.17 * headScale));
        mesh.Positions.Add(At(end + direction * 0.30 * headScale, radius));
        mesh.TriangleIndices.Add(head);
        mesh.TriangleIndices.Add(head + 1);
        mesh.TriangleIndices.Add(head + 2);
    }

    private static (Vector3D U, Vector3D V) PlaneAxes(Vector3D normal)
    {
        Vector3D helper = Math.Abs(normal.Y) < 0.9 ? new Vector3D(0, 1, 0) : new Vector3D(0, 0, -1);
        Vector3D u = Vector3D.CrossProduct(helper, normal);
        u.Normalize();
        Vector3D v = Vector3D.CrossProduct(normal, u);
        return (u, v);
    }

    public void ShowState(CubeState state) => ShowState(state, previewFacelets: null);

    /// <summary>
    /// Durumu çizer. <paramref name="previewFacelets"/> içindeki kareler "canlı önizleme" olarak yarı saydam
    /// çizilir (kamera tarama ekranında: okunan ama henüz kaydedilmemiş renkler).
    /// </summary>
    public void ShowState(CubeState state, IReadOnlySet<int>? previewFacelets) => ShowState(state, previewFacelets, measured: null);

    /// <param name="measured">Verilen kareler renk ADI yerine kamerada ölçülen renkle çizilir (tarama ekranı).</param>
    public void ShowState(CubeState state, IReadOnlySet<int>? previewFacelets, IReadOnlyDictionary<int, Color>? measured)
    {
        foreach (var position in cubies.Keys)
        {
            cubies[position].Transform = Transform3D.Identity;
            glassParts[position].Transform = Transform3D.Identity;
        }

        bool complete = true;
        for (int i = 0; i < stickers.Length; i++)
        {
            bool preview = previewFacelets is not null && previewFacelets.Contains(i);
            bool hasMeasured = measured is not null && measured.TryGetValue(i, out _);
            bool empty = !hasMeasured && state[i] == CubeColor.None;
            if (empty) complete = false;
            Material material = hasMeasured
                ? CubeColorPalette.GetMeasuredMaterial(measured![i], preview)
                : preview ? CubeColorPalette.GetPreviewMaterial(state[i]) : CubeColorPalette.GetMaterial(state[i]);
            if (!ReferenceEquals(stickers[i].Material, material)) stickers[i].Material = material; // değişmeyeni yeniden atama
            // Boş ve önizleme çıkartmaları yarı saydamdır → saydam katman; renkli çıkartmalar → opak katman.
            Place(stickers[i], FaceletGeometry.PositionOf(i), transparent: empty || preview);
        }

        // Küp TAMAMLANANA kadar (bir kare bile boşsa) gövdeler camdır: boş küp saydam görünür, girilen/taranan
        // renkler cam küpün üzerinde durur. Tamamlanınca gerçek bir küp gibi siyah gövdeye geçer.
        foreach (var (position, body) in bodies)
        {
            Material material = complete ? solidBody : glassBody;
            if (!ReferenceEquals(body.Material, material)) body.Material = material;
            Place(body, position, transparent: !complete);
        }
    }

    /// <summary>Modeli parçanın opak ya da saydam katmanına taşır (zaten oradaysa bir şey yapmaz).</summary>
    private void Place(GeometryModel3D model, IntVector3 position, bool transparent)
    {
        Model3DGroup target = transparent ? glassParts[position] : cubies[position];
        Model3DGroup other = transparent ? cubies[position] : glassParts[position];
        if (target.Children.Contains(model)) return;
        other.Children.Remove(model);
        target.Children.Add(model);
    }

    public Task AnimateMoveAsync(Move move, TimeSpan duration)
    {
        // ViewModel hamleleri sıraya koyar; burası ikinci bir güvenlik kilidi.
        if (isAnimating) throw new InvalidOperationException("Önceki animasyon bitmeden yeni hamle başlatılamaz.");
        isAnimating = true;

        // Saat yönü (yüze bakışa göre) = yüz normali etrafında negatif açı (sağ el kuralı).
        double targetAngle = move.QuarterTurns switch { 1 => -90, 2 => -180, _ => 90 };
        var rotation = new AxisAngleRotation3D(ToVector(FaceInfo.Normal(move.Face)), 0);
        var layerTransform = new RotateTransform3D(rotation);

        foreach (var (position, group) in cubies)
            if (FaceletGeometry.IsInLayer(position, move.Face))
            {
                group.Transform = layerTransform;
                glassParts[position].Transform = layerTransform; // saydam katman da birlikte döner
            }

        var completion = new TaskCompletionSource();
        // Yumuşak hızlanıp yavaşlama. Bilerek "geri tepme" (BackEase) kullanılmadı: başlangıçta katmanı bir an
        // ters yöne kıpırdatır ve hamle yönünü öğrenen kullanıcının kafasını karıştırır.
        var animation = new DoubleAnimation(0, targetAngle, new Duration(duration))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut },
        };
        animation.Completed += (_, _) =>
        {
            isAnimating = false;
            completion.TrySetResult();
        };
        rotation.BeginAnimation(AxisAngleRotation3D.AngleProperty, animation);
        return completion.Task;
    }

    /// <summary>
    /// Her yüzün merkezinin biraz dışında, kameraya hep dönük duran etiketler ("F · Ön").
    /// Kamera nasıl döndürülürse döndürülsün hangi yüzün hangisi olduğu belli olur.
    /// </summary>
    public static IEnumerable<Visual3D> CreateFaceLabels()
    {
        foreach (Face face in FaceInfo.All)
        {
            IntVector3 n = FaceInfo.Normal(face);
            bool isReference = face is Face.F or Face.U;
            // Referans yüzler (F, U) koyu "mürekkep" etiketle öne çıkar; diğerleri beyaz etiket.
            var ink = Color.FromRgb(0x1F, 0x1A, 0x17);
            yield return new BillboardTextVisual3D
            {
                Text = $" {face} · {FaceInfo.TurkishName(face)} ",
                Position = new Point3D(n.X * 1.95, n.Y * 1.95, n.Z * 1.95),
                FontSize = 12,
                FontWeight = FontWeights.Bold,
                FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI"),
                Foreground = isReference ? Brushes.White : new SolidColorBrush(ink),
                Background = isReference ? new SolidColorBrush(Color.FromArgb(235, ink.R, ink.G, ink.B)) : new SolidColorBrush(Color.FromArgb(235, 255, 255, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(60, 0, 0, 0)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(6, 2, 6, 3),
            };
        }
    }

    private static Vector3D ToVector(IntVector3 v) => new(v.X, v.Y, v.Z);

    /// <summary>
    /// Kare yüzey: merkez, normal ve yarım kenar uzunluğu. Üçgenler normal tarafından bakınca
    /// saat yönünün tersine dizilir (WPF bu yüzü "ön yüz" kabul eder ve aydınlatır).
    /// </summary>
    /// <summary>
    /// Köşeleri yuvarlatılmış kare çıkartma. Kenar çizgisi dört çeyrek daireden oluşur;
    /// merkezden bu çizgiye "yelpaze" üçgenler çizilir. u × v = normal olduğu için sıra
    /// dışarıdan bakışta saat yönünün tersidir (WPF'in ön yüz kabulü).
    /// </summary>
    private static MeshGeometry3D CreateRoundedStickerMesh(Point3D center, Vector3D normal, double half, double cornerRadius)
    {
        var (u, v) = PlaneAxes(normal);
        const int segmentsPerCorner = 6;
        double inner = half - cornerRadius;
        (int X, int Y, double StartAngle)[] corners = [(1, 1, 0), (-1, 1, 90), (-1, -1, 180), (1, -1, 270)];

        var mesh = new MeshGeometry3D();
        mesh.Positions.Add(center);
        mesh.Normals.Add(normal);
        foreach (var (x, y, start) in corners)
        {
            Point3D cornerCenter = center + u * (x * inner) + v * (y * inner);
            for (int k = 0; k <= segmentsPerCorner; k++)
            {
                double angle = (start + 90.0 * k / segmentsPerCorner) * Math.PI / 180;
                mesh.Positions.Add(cornerCenter + u * (cornerRadius * Math.Cos(angle)) + v * (cornerRadius * Math.Sin(angle)));
                mesh.Normals.Add(normal);
            }
        }
        int rim = mesh.Positions.Count - 1;
        for (int i = 1; i <= rim; i++)
        {
            mesh.TriangleIndices.Add(0);
            mesh.TriangleIndices.Add(i);
            mesh.TriangleIndices.Add(i == rim ? 1 : i + 1);
        }
        mesh.Freeze();
        return mesh;
    }

    private static MeshGeometry3D CreateBoxMesh(double half)
    {
        var mesh = new MeshGeometry3D();
        foreach (Face face in FaceInfo.All)
        {
            Vector3D normal = ToVector(FaceInfo.Normal(face));
            Vector3D helper = Math.Abs(normal.Y) < 0.9 ? new Vector3D(0, 1, 0) : new Vector3D(1, 0, 0);
            Vector3D u = Vector3D.CrossProduct(helper, normal); u.Normalize(); u *= half;
            Vector3D v = Vector3D.CrossProduct(normal, u);
            AddQuad(mesh, new Point3D() + normal * half, normal, u, v);
        }
        mesh.Freeze();
        return mesh;
    }

    private static void AddQuad(MeshGeometry3D mesh, Point3D c, Vector3D normal, Vector3D u, Vector3D v)
    {
        int start = mesh.Positions.Count;
        mesh.Positions.Add(c - u - v);
        mesh.Positions.Add(c + u - v);
        mesh.Positions.Add(c + u + v);
        mesh.Positions.Add(c - u + v);
        for (int k = 0; k < 4; k++) mesh.Normals.Add(normal);
        foreach (int index in new[] { 0, 1, 2, 0, 2, 3 })
            mesh.TriangleIndices.Add(start + index);
    }
}
