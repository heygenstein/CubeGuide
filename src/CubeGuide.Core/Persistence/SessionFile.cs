using System.Text.Json;
using System.Text.Json.Serialization;

namespace CubeGuide.Core.Persistence;

/// <summary>Kaydedilen/yüklenen oturum. <see cref="Solution"/> null ise yalnızca küp durumu kaydedilmiştir.</summary>
public sealed record CubeSession(CubeState StartState, IReadOnlyList<Move>? Solution, int CurrentStep);

/// <summary>Dosya okunamadığında veya içeriği geçersiz olduğunda fırlatılır; mesajlar Türkçedir.</summary>
public sealed class SessionFileException(string message) : Exception(message);

/// <summary>
/// Oturumu okunabilir JSON olarak kaydeder ve yükler. Örnek:
/// <code>
/// {
///   "format": "CubeGuide.Session",
///   "version": 1,
///   "orientation": { "front": "Green", "up": "White" },
///   "startState": { "U": "WWWWWWWWW", "R": "RRRRRRRRR", ... },
///   "solution": "R U R' U'",
///   "currentStep": 2
/// }
/// </code>
/// Renk harfleri: W beyaz, Y sarı, G yeşil, B mavi, R kırmızı, O turuncu, . boş.
/// Her yüz, uygulamadaki gibi o yüze doğrudan bakılarak satır satır yazılır.
///
/// Yükleme sırasında dosyaya güvenilmez: biçim, sürüm, renkler, yön referansı, küpün geçerliliği,
/// çözümün küpü gerçekten çözdüğü ve adım numarası tek tek kontrol edilir.
/// </summary>
public static class SessionFile
{
    public const string FormatName = "CubeGuide.Session";
    public const int CurrentVersion = 1;
    private const int MaxFileBytes = 64 * 1024; // gerçek bir oturum ~1 KB; çok büyük dosyayı okumayız

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    // ------------------------------------------------------------------ Yazma

    public static string Serialize(CubeSession session)
    {
        var dto = new SessionDto
        {
            Format = FormatName,
            Version = CurrentVersion,
            SavedAt = DateTimeOffset.Now,
            Orientation = new OrientationDto
            {
                Front = session.StartState.CenterColor(Face.F).ToString(),
                Up = session.StartState.CenterColor(Face.U).ToString(),
            },
            StartState = FaceInfo.All.ToDictionary(
                f => f.ToString(),
                f => new string(Enumerable.Range(0, 9).Select(i => ColorToLetter(session.StartState[(int)f * 9 + i])).ToArray())),
            Solution = session.Solution is null ? null : MoveNotation.Format(session.Solution),
            CurrentStep = session.CurrentStep,
        };
        return JsonSerializer.Serialize(dto, JsonOptions);
    }

    public static void Save(string path, CubeSession session) => File.WriteAllText(path, Serialize(session));

    // ------------------------------------------------------------------ Okuma

    public static CubeSession Load(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists) throw new SessionFileException("Dosya bulunamadı.");
        if (info.Length > MaxFileBytes)
            throw new SessionFileException("Dosya bir CubeGuide oturumu için fazla büyük; yüklenmedi.");
        return Deserialize(File.ReadAllText(path));
    }

    public static CubeSession Deserialize(string json)
    {
        SessionDto? dto;
        try
        {
            dto = JsonSerializer.Deserialize<SessionDto>(json, JsonOptions);
        }
        catch (JsonException ex)
        {
            throw new SessionFileException($"Dosya geçerli bir JSON değil (satır {ex.LineNumber + 1}).");
        }
        if (dto is null) throw new SessionFileException("Dosya boş.");

        if (dto.Format != FormatName)
            throw new SessionFileException("Bu dosya bir CubeGuide oturum dosyası değil.");
        if (dto.Version != CurrentVersion)
            throw new SessionFileException($"Desteklenmeyen dosya sürümü: {dto.Version}. Bu uygulama sürüm {CurrentVersion} okuyabilir.");

        CubeState state = ReadState(dto.StartState);
        CheckOrientation(dto.Orientation, state);

        if (string.IsNullOrWhiteSpace(dto.Solution))
        {
            if (dto.CurrentStep != 0)
                throw new SessionFileException("Çözüm kaydedilmemiş ama adım numarası 0 değil.");
            return new CubeSession(state, null, 0); // yarım kalmış renk girişi de kaydedilebilir
        }

        var validation = CubeValidator.Validate(state);
        if (!validation.IsValid)
            throw new SessionFileException("Kayıtlı küp durumu geçersiz:\n• " + string.Join("\n• ", validation.Errors));

        List<Move> solution;
        try
        {
            solution = MoveNotation.ParseSequence(dto.Solution);
        }
        catch (FormatException ex)
        {
            throw new SessionFileException("Kayıtlı çözüm okunamadı: " + ex.Message);
        }

        var check = state.Clone();
        check.ApplyMoves(solution);
        if (!check.IsSolved)
            throw new SessionFileException("Kayıtlı çözüm, kayıtlı küpü çözmüyor. Dosya bozulmuş veya değiştirilmiş olabilir.");

        if (dto.CurrentStep < 0 || dto.CurrentStep > solution.Count)
            throw new SessionFileException($"Adım numarası ({dto.CurrentStep}) 0 ile {solution.Count} arasında olmalı.");

        return new CubeSession(state, solution, dto.CurrentStep);
    }

    private static CubeState ReadState(Dictionary<string, string>? faces)
    {
        if (faces is null) throw new SessionFileException("Dosyada küp durumu (startState) yok.");
        var state = new CubeState();
        foreach (Face face in FaceInfo.All)
        {
            if (!faces.TryGetValue(face.ToString(), out string? text) || text is null)
                throw new SessionFileException($"{FaceInfo.TurkishName(face)} yüz ({face}) dosyada yok.");
            if (text.Length != 9)
                throw new SessionFileException($"{FaceInfo.TurkishName(face)} yüz ({face}) 9 kare olmalı, {text.Length} verildi.");
            for (int i = 0; i < 9; i++)
            {
                if (!TryLetterToColor(text[i], out CubeColor color))
                    throw new SessionFileException(
                        $"{FaceInfo.TurkishName(face)} yüzde ({face}) geçersiz renk harfi: '{text[i]}'. Geçerli harfler: W Y G B R O .");
                state[(int)face * 9 + i] = color;
            }
        }
        if (faces.Count != 6)
            throw new SessionFileException("startState tam olarak altı yüz (U R F D L B) içermeli.");
        return state;
    }

    private static void CheckOrientation(OrientationDto? orientation, CubeState state)
    {
        if (orientation is null) throw new SessionFileException("Dosyada yön referansı (orientation) yok.");
        if (!Enum.TryParse(orientation.Front, out CubeColor front) || !Enum.TryParse(orientation.Up, out CubeColor up)
            || !Enum.IsDefined(front) || !Enum.IsDefined(up) || int.TryParse(orientation.Front, out _) || int.TryParse(orientation.Up, out _))
            throw new SessionFileException("Yön referansındaki renk adları geçersiz.");
        if (state.CenterColor(Face.F) != front || state.CenterColor(Face.U) != up)
            throw new SessionFileException(
                "Yön referansı küp durumuyla uyuşmuyor: kayıtta ön/üst merkez renkleri farklı. Dosya bozulmuş olabilir.");
    }

    private static char ColorToLetter(CubeColor color) => color switch
    {
        CubeColor.White => 'W',
        CubeColor.Yellow => 'Y',
        CubeColor.Green => 'G',
        CubeColor.Blue => 'B',
        CubeColor.Red => 'R',
        CubeColor.Orange => 'O',
        _ => '.',
    };

    private static bool TryLetterToColor(char letter, out CubeColor color)
    {
        color = letter switch
        {
            'W' => CubeColor.White,
            'Y' => CubeColor.Yellow,
            'G' => CubeColor.Green,
            'B' => CubeColor.Blue,
            'R' => CubeColor.Red,
            'O' => CubeColor.Orange,
            '.' => CubeColor.None,
            _ => (CubeColor)(-1),
        };
        return color != (CubeColor)(-1);
    }

    // JSON şeması (yalnızca bu dosyada kullanılır)
    private sealed class SessionDto
    {
        public string? Format { get; set; }
        public int Version { get; set; }
        public DateTimeOffset? SavedAt { get; set; }
        public OrientationDto? Orientation { get; set; }
        public Dictionary<string, string>? StartState { get; set; }
        public string? Solution { get; set; }
        public int CurrentStep { get; set; }
    }

    private sealed class OrientationDto
    {
        public string? Front { get; set; }
        public string? Up { get; set; }
    }
}
