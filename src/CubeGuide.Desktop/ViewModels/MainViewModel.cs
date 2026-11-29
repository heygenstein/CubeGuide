using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CubeGuide.Core;
using CubeGuide.Core.Persistence;
using CubeGuide.Core.Solving;
using CubeGuide.Desktop.Rendering;
using CubeGuide.Solver;

namespace CubeGuide.Desktop.ViewModels;

/// <summary>
/// Ana ekranın ViewModel'i. İki modu vardır:
///
///  * Düzenleme modu: <see cref="cube"/> serbestçe değiştirilir (hamle düğmeleri, renk boyama, karıştırma).
///  * Çözüm modu: <see cref="player"/> (Core'daki SolutionPlayer) adım adım ilerler. Renk düzenleme
///    ve serbest hamleler kapalıdır; aksi halde ekrandaki küp gerçek küpten kopardı.
///
/// Her iki modda da ekran tek bir durumdan yeniden boyanır (<see cref="DisplayedState"/>),
/// bu yüzden 2D açılım ile 3D küp hiçbir zaman birbirinden ayrışamaz.
/// </summary>
public partial class MainViewModel : ObservableObject
{
    /// <summary>
    /// Uygulama BOŞ küple açılır (tüm kareler renksiz/şeffaf): renkleri kullanıcının kendi küpünden
    /// (kamera veya elle) gelir. Çözülmüş bir küple açılmak "bu benim küpüm mü?" karışıklığı yaratıyordu.
    /// </summary>
    private readonly CubeState cube = new();
    private readonly Queue<Move> pendingMoves = new();
    private readonly Random random = new();
    private readonly SolutionFinder solutionFinder = new(new KociembaSolver());
    private SolutionPlayer? player;
    private IMoveAnimator? animator;

    public MainViewModel()
    {
        for (int i = 0; i < FaceletGeometry.FaceletCount; i++)
            Stickers.Add(new StickerViewModel(i));

        foreach (CubeColor color in CubeColorInfo.All.Append(CubeColor.None))
            Palette.Add(new PaletteColorViewModel(color));
        SelectPaletteColor(Palette[0]);

        // Düğmeler yüz yüz: U U' U2, D D' D2, ...
        foreach (Face face in new[] { Face.U, Face.D, Face.R, Face.L, Face.F, Face.B })
            foreach (int quarterTurns in new[] { 1, 3, 2 })
                MoveButtons.Add(new MoveButtonViewModel(new Move(face, quarterTurns)));

        StatusMessage = "Küp henüz boş. Kamerayla tarayın veya renkleri elle girin; renkler küpe yerleşecek.";
        Refresh();

        // Çözücü tablolarını (~1 sn) arka planda önceden hazırla. Başarısız olursa burada sessiz kalınır;
        // aynı hata "Çözüm oluştur" sırasında tekrar oluşur ve kullanıcıya orada gösterilir.
        _ = Task.Run(() =>
        {
            try { KociembaSolver.Warmup(); }
            catch (Exception) { /* bkz. yukarıdaki açıklama */ }
        });
    }

    /// <summary>3D görüntü, pencere tarafından bağlanır. Bağlandığı anda mevcut durumu gösterir.</summary>
    public IMoveAnimator? Animator
    {
        get => animator;
        set
        {
            animator = value;
            Refresh();
        }
    }

    /// <summary>Evet/Hayır sorusu soran fonksiyon (pencere MessageBox ile sağlar). Testte veya null ise "evet" sayılır.</summary>
    public Func<string, bool>? AskConfirmation { get; set; }

    /// <summary>Hata mesajı gösteren fonksiyon (pencere MessageBox ile sağlar).</summary>
    public Action<string>? ShowError { get; set; }

    public ObservableCollection<StickerViewModel> Stickers { get; } = [];
    public ObservableCollection<PaletteColorViewModel> Palette { get; } = [];
    public ObservableCollection<MoveButtonViewModel> MoveButtons { get; } = [];
    public ObservableCollection<SolutionMoveViewModel> SolutionMoves { get; } = [];
    public ObservableCollection<string> ValidationErrors { get; } = [];
    public ObservableCollection<string> ValidationWarnings { get; } = [];

    [ObservableProperty] public partial PaletteColorViewModel? SelectedPaletteColor { get; set; }
    [ObservableProperty] public partial string StatusMessage { get; set; } = "";
    [ObservableProperty] public partial string MoveInput { get; set; } = "R U R' U'";
    [ObservableProperty] public partial string CurrentMoveNotation { get; set; } = "—";
    [ObservableProperty] public partial string CurrentMoveDescription { get; set; } = MoveDescriber.HoldingInstruction;
    [ObservableProperty] public partial int QueuedMoveCount { get; set; }
    [ObservableProperty] public partial double AnimationDurationMs { get; set; } = 400;
    [ObservableProperty] public partial bool IsCubeValid { get; set; }
    [ObservableProperty] public partial bool IsCubeSolved { get; set; }
    [ObservableProperty] public partial string ValidationSummary { get; set; } = "";
    [ObservableProperty] public partial string ReferenceText { get; set; } = "";
    [ObservableProperty] public partial string StepText { get; set; } = "";
    [ObservableProperty] public partial string SolutionInfo { get; set; } = "";

    /// <summary>Çözüm ilerlemesi (0..1), ilerleme çubuğu için.</summary>
    [ObservableProperty] public partial double SolveProgress { get; set; }

    /// <summary>Geri alma uyarısı (gerçek küpte de ters hamle yapılmalı). Boşsa gösterilmez.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRealCubeWarning))]
    public partial string RealCubeWarning { get; set; } = "";

    public bool HasRealCubeWarning => RealCubeWarning.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasScramble))]
    public partial string LastScramble { get; set; } = "";

    public bool HasScramble => LastScramble.Length > 0;

    /// <summary>Şu an vurgulanan yüz ("Bu yüze bak" düğmesi için).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasHintFace))]
    public partial Face? HintFace { get; set; }

    public bool HasHintFace => HintFace is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit), nameof(CanUseFiles))]
    public partial bool IsAnimating { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit), nameof(CanUseFiles))]
    public partial bool IsSolving { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditMode), nameof(CanEdit), nameof(IsInputStage), nameof(IsReviewStage), nameof(IsSolveStage))]
    public partial bool IsSolveMode { get; set; }

    public bool IsEditMode => !IsSolveMode;

    // ================================================================== Aşamalar
    //
    // Arayüz üç aşamalı bir akıştır: 1) Küpü gir  2) Kontrol et  3) Çöz.
    // Her aşamada yalnızca o aşamanın araçları görünür; bu sayede çözerken ekranda palet veya
    // serbest hamle düğmeleri gibi dikkat dağıtan şeyler olmaz.

    /// <summary>Kontrol/düzenleme ekranı açık mı? (Giriş aşamasında kapalıdır.)</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInputStage), nameof(IsReviewStage))]
    public partial bool IsEditorOpen { get; set; }

    public bool IsInputStage => !IsSolveMode && !IsEditorOpen;
    public bool IsReviewStage => !IsSolveMode && IsEditorOpen;
    public bool IsSolveStage => IsSolveMode;

    /// <summary>Kontrol aşamasında "serbest hamleler" bölümü açık mı?</summary>
    [ObservableProperty] public partial bool ShowFreeMoves { get; set; }

    /// <summary>"Renkleri elle gir": merkezler kalır, diğer kareler boşaltılır ve kontrol ekranı açılır.</summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void StartManualEntry()
    {
        // Standart merkezlerle başla (yeşil ön, beyaz üst...); diğer kareler boş. Merkezler de istenirse boyanabilir.
        cube.CopyFrom(CubeState.CreateSolved());
        ClearStickers();
        IsEditorOpen = true;
        StatusMessage = "Paletten bir renk seçip açılımdaki karelere tıklayarak küpünüzün renklerini girin.";
    }

    /// <summary>"Deneme küpü": rastgele karıştırılmış bir küple kontrol aşamasına geçer.</summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void StartWithScramble()
    {
        cube.CopyFrom(CubeState.CreateSolved()); // boş küp karıştırılamaz; çözülmüş küpten başla
        Scramble();
        IsEditorOpen = true;
    }

    /// <summary>Aşama göstergesinde "1 · Küpü gir"e dönüş.</summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void BackToInput()
    {
        IsEditorOpen = false;
        HintFace = null;
        StatusMessage = "Küpünüzü nasıl girmek istediğinizi seçin.";
    }

    /// <summary>Aşama göstergesinde "2 · Kontrol et": girişten ileri ya da çözümden geri.</summary>
    [RelayCommand]
    private void GoToReview()
    {
        if (IsSolveMode)
        {
            if (LeaveSolveModeCommand.CanExecute(null)) LeaveSolveModeCommand.Execute(null);
            return;
        }
        if (!IsAnimating) IsEditorOpen = true;
    }

    /// <summary>Hamle rozetinin rengi: dönecek yüzün merkez rengi (R hamlesi → kırmızı çıkartma gibi).</summary>
    [ObservableProperty] public partial Brush CurrentMoveFill { get; set; } = Brushes.White;
    [ObservableProperty] public partial Brush CurrentMoveForeground { get; set; } = Brushes.Black;

    private void SetMoveBadge(Move? move, CubeState colorsFrom)
    {
        if (move is not { } m)
        {
            CurrentMoveFill = CubeColorPalette.GetBrush(CubeColor.White);
            CurrentMoveForeground = Brushes.Black;
            return;
        }
        CubeColor color = colorsFrom.CenterColor(m.Face);
        CurrentMoveFill = CubeColorPalette.GetBrush(color);
        CurrentMoveForeground = color is CubeColor.White or CubeColor.Yellow or CubeColor.None ? Brushes.Black : Brushes.White;
    }

    /// <summary>Renk düzenleme ve toplu değişiklikler yalnızca düzenleme modunda ve animasyon yokken açıktır.</summary>
    public bool CanEdit => IsEditMode && !IsAnimating && !IsSolving;

    public bool CanUseFiles => !IsAnimating && !IsSolving;

    /// <summary>Düzenleyicideki küpün kopyası (geliştirici aracı ve testler için).</summary>
    internal CubeState EditorCubeSnapshot => cube.Clone();

    /// <summary>Ekranda (2D ve 3D) gösterilen durum.</summary>
    private CubeState DisplayedState => player?.DisplayedState ?? cube;

    // ================================================================== Düzenleme modu: hamleler

    [RelayCommand(CanExecute = nameof(IsEditMode))]
    private void QueueMove(string notation) => Enqueue([Move.Parse(notation)]);

    [RelayCommand(CanExecute = nameof(IsEditMode))]
    private void ApplyMoveInput()
    {
        try
        {
            var moves = MoveNotation.ParseSequence(MoveInput);
            if (moves.Count == 0)
            {
                StatusMessage = "Uygulanacak hamle yok.";
                return;
            }
            Enqueue(moves);
        }
        catch (FormatException ex)
        {
            StatusMessage = ex.Message;
        }
    }

    [RelayCommand]
    private void ClearQueue()
    {
        int dropped = pendingMoves.Count;
        pendingMoves.Clear();
        QueuedMoveCount = 0;
        StatusMessage = dropped > 0 ? $"Sıradaki {dropped} hamle iptal edildi." : "Sırada bekleyen hamle yok.";
    }

    /// <summary>
    /// Hamleler bir kuyruğa eklenir ve tek tek canlandırılır. Animasyon sürerken basılan
    /// düğmeler kaybolmaz ve çakışmaz; sıralarını bekler.
    /// </summary>
    private void Enqueue(IEnumerable<Move> moves)
    {
        foreach (var move in moves) pendingMoves.Enqueue(move);
        QueuedMoveCount = pendingMoves.Count;
        if (!IsAnimating) _ = ProcessQueueAsync();
    }

    private async Task ProcessQueueAsync()
    {
        SetAnimating(true);
        try
        {
            while (pendingMoves.Count > 0)
            {
                Move move = pendingMoves.Dequeue();
                QueuedMoveCount = pendingMoves.Count;
                CurrentMoveNotation = move.ToString();
                SetMoveBadge(move, cube);
                CurrentMoveDescription = MoveDescriber.Describe(move);
                StatusMessage = $"Hamle gösteriliyor: {move}";

                if (animator is not null)
                    await animator.AnimateMoveAsync(move, AnimationDuration);

                // Önce görsel animasyon, sonra mantıksal güncelleme ve tam koordinatlara oturtma.
                cube.ApplyMove(move);
                Refresh();
            }
            StatusMessage = IsCubeSolved ? "Küp çözülmüş durumda." : "Hamleler uygulandı.";
        }
        finally
        {
            SetAnimating(false);
        }
    }

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void Scramble()
    {
        var moves = Scrambler.Generate(20, random);
        ClearScanReview();
        cube.ApplyMoves(moves); // karıştırma anında uygulanır (animasyonsuz)
        LastScramble = MoveNotation.Format(moves);
        ResetInstruction();
        StatusMessage = "Küp 20 rastgele hamleyle karıştırıldı.";
        Refresh();
    }

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void ResetToSolved()
    {
        ClearScanReview();
        cube.CopyFrom(CubeState.CreateSolved());
        LastScramble = "";
        ResetInstruction();
        StatusMessage = "Küp çözülmüş duruma getirildi.";
        Refresh();
    }

    // ================================================================== Düzenleme modu: renkler

    [RelayCommand]
    private void SelectPaletteColor(PaletteColorViewModel color)
    {
        foreach (var p in Palette) p.IsSelected = p == color;
        SelectedPaletteColor = color;
    }

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void PaintSticker(StickerViewModel sticker)
    {
        if (SelectedPaletteColor is null) return;
        cube[sticker.Index] = SelectedPaletteColor.Color;
        sticker.IsUncertain = false; // kullanıcı bu kareye baktı ve karar verdi
        UncertainCount = Stickers.Count(s => s.IsUncertain);
        StatusMessage = $"{sticker.ToolTip} → {SelectedPaletteColor.Name}";
        Refresh();
    }

    // ================================================================== Kamera taraması

    /// <summary>
    /// Kamerayla taranan küp düzenleyiciye aktarılır. Kullanıcı renkleri kontrol edip
    /// "Kontrol ettim"e basana kadar çözüm oluşturulamaz.
    /// </summary>
    public void ImportScan(Core.Scanning.ScanResult result)
    {
        if (player is not null) ExitSolveMode();
        pendingMoves.Clear();
        QueuedMoveCount = 0;
        LastScramble = "";
        // Küp, kullanıcının küpünün GERÇEK tonlarıyla çizilsin (kamerada ölçülen; ör. pastel pembe, şeftali).
        if (result.Shades.Count == 6)
            Rendering.CubeColorPalette.SetShades(result.Shades.ToDictionary(s => s.Key, s => Rendering.CubeColorPalette.MeasuredColor(s.Value)));
        cube.CopyFrom(result.Cube);
        IsEditorOpen = true;
        for (int i = 0; i < Stickers.Count; i++)
            Stickers[i].IsUncertain = result.IsUncertain[i];
        UncertainCount = result.UncertainCount;
        IsScanReviewPending = true;
        ResetInstruction();
        string notes = result.Notes.Count > 0 ? " " + string.Join(" ", result.Notes) : "";
        StatusMessage = (result.UncertainCount > 0
            ? $"Tarama aktarıldı. {result.UncertainCount} kare belirsiz (sarı çerçeveli): gerçek küpünüzle karşılaştırıp gerekirse düzeltin."
            : "Tarama aktarıldı. Tüm kareleri gerçek küpünüzle karşılaştırın.") + notes;
        ScanNotes = string.Join("\n", result.Notes);
        Refresh();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    public partial bool IsScanReviewPending { get; set; }

    [ObservableProperty] public partial int UncertainCount { get; set; }

    /// <summary>Taramadan gelen açıklamalar (ör. otomatik yön düzeltmesi); kontrol bandında gösterilir.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasScanNotes))]
    public partial string ScanNotes { get; set; } = "";

    public bool HasScanNotes => ScanNotes.Length > 0;

    private void ClearScanReview()
    {
        IsScanReviewPending = false;
        ScanNotes = "";
        foreach (var s in Stickers) s.IsUncertain = false;
        UncertainCount = 0;
    }

    [RelayCommand]
    private void ConfirmScanReview()
    {
        IsScanReviewPending = false;
        foreach (var s in Stickers) s.IsUncertain = false;
        UncertainCount = 0;
        StatusMessage = IsCubeValid
            ? "Renkler onaylandı. Şimdi “Çözüm oluştur”a basabilirsiniz."
            : "Renkler onaylandı ama küp geçersiz; doğrulama panelindeki hataları düzeltin.";
        Refresh();
    }

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void ClearStickers()
    {
        ClearScanReview();
        cube.ClearAllButCenters();
        LastScramble = "";
        StatusMessage = "Merkezler dışındaki tüm kareler boşaltıldı. Şimdi küpünüzün renklerini girin.";
        Refresh();
    }

    // ================================================================== Çözüm

    private bool CanCreateSolution() => CanEdit && IsCubeValid && !IsCubeSolved && !IsScanReviewPending;

    /// <summary>
    /// Çözücü arka plan iş parçacığında çalışır (Task.Run), böylece arayüz donmaz.
    /// Sonuç, SolutionFinder tarafından başlangıç durumunun bir kopyası üzerinde doğrulanır.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanCreateSolution))]
    private async Task CreateSolutionAsync()
    {
        IsSolving = true;
        UpdateCommandStates();
        StatusMessage = "Çözüm hesaplanıyor… (ilk seferde arama tabloları hazırlanır, birkaç saniye sürebilir)";
        var snapshot = cube.Clone();
        try
        {
            IReadOnlyList<Move> moves = await Task.Run(() => solutionFinder.Solve(snapshot));
            EnterSolveMode(new SolutionPlayer(snapshot, moves));
            StatusMessage = $"{moves.Count} hamlelik çözüm bulundu ve doğrulandı. " +
                            "Kısa bir çözümdür ama en kısa olduğu garanti edilmez.";
        }
        catch (SolveFailedException ex)
        {
            StatusMessage = "Çözüm oluşturulamadı.";
            ShowError?.Invoke(ex.Message);
        }
        finally
        {
            IsSolving = false;
            UpdateCommandStates();
        }
    }

    private bool CanShowMove() => IsSolveMode && !IsAnimating && player is { IsComplete: false, IsPreviewShown: false };
    private bool CanReplayMove() => IsSolveMode && !IsAnimating && player is { IsComplete: false, IsPreviewShown: true };
    private bool CanConfirmMove() => IsSolveMode && !IsAnimating && player is { IsComplete: false };
    private bool CanStepBack() => IsSolveMode && !IsAnimating && player is { CurrentStep: > 0 };
    private bool CanLeaveSolveMode() => IsSolveMode && !IsAnimating;

    /// <summary>"Hamleyi göster": sıradaki hamleyi adımın başından canlandırır. Adım ilerlemez.</summary>
    [RelayCommand(CanExecute = nameof(CanShowMove))]
    private async Task ShowMoveAsync() => await PlayAsync(player!.PreviewNextMove());

    /// <summary>"Tekrar göster": aynı hamleyi yine adımın BAŞINDAN canlandırır; durum ikinci kez değişmez.</summary>
    [RelayCommand(CanExecute = nameof(CanReplayMove))]
    private async Task ReplayMoveAsync() => await PlayAsync(player!.PreviewNextMove());

    /// <summary>"Hamleyi yaptım": kullanıcı gerçek küpte yaptığını onaylar. Sonraki hamle kendiliğinden gösterilmez.</summary>
    [RelayCommand(CanExecute = nameof(CanConfirmMove))]
    private async Task ConfirmMoveAsync()
    {
        RealCubeWarning = "";
        var animation = player!.ConfirmMoveDone();
        if (animation is not null) await PlayAsync(animation);
        else RefreshSolveView();

        StatusMessage = player.IsComplete
            ? "Tebrikler! Tüm hamleler tamamlandı; küpünüz çözülmüş olmalı."
            : $"Adım {player.CurrentStep}/{player.TotalSteps} onaylandı. Sıradaki hamle için “Hamleyi göster”e basın.";
    }

    /// <summary>"Önceki adım": son hamle ekranda geri alınır; kullanıcı gerçek küpte de ters hamleyi yapmalı.</summary>
    [RelayCommand(CanExecute = nameof(CanStepBack))]
    private async Task StepBackAsync()
    {
        var animation = player!.StepBack();
        RealCubeWarning =
            $"Geri alındı. Gerçek küpünüzde de şimdi {animation.Move} yapın: {MoveDescriber.Describe(animation.Move)}";
        await PlayAsync(animation, isUndo: true);
        StatusMessage = $"Adım {player.CurrentStep}/{player.TotalSteps}. Gerçek küpünüzde {animation.Move} yapmayı unutmayın.";
    }

    /// <summary>"Başa dön": ekran başlangıca döner; gerçek küp için gerekli geri alma hamleleri gösterilir.</summary>
    [RelayCommand(CanExecute = nameof(CanStepBack))]
    private void Restart()
    {
        var undoPreview = MoveNotation.Invert(player!.Moves.Take(player.CurrentStep));
        string undoText = MoveNotation.Format(undoPreview);
        bool confirmed = AskConfirmation?.Invoke(
            $"Başa dönülsün mü?\n\nEkrandaki küp başlangıç durumuna döner. Gerçek küpünüzü de başa döndürmek için " +
            $"şu {undoPreview.Count} hamleyi sırayla yapmanız gerekir:\n\n{undoText}") ?? true;
        if (!confirmed) return;

        player.Restart();
        RealCubeWarning = $"Gerçek küpünüzü başa döndürmek için sırayla şu hamleleri yapın: {undoText}";
        RefreshSolveView();
        StatusMessage = "Başa dönüldü (adım 0).";
    }

    /// <summary>Çözüm modundan çıkar; düzenleyiciye gerçek küpün şu anki (onaylanmış) durumu yüklenir.</summary>
    [RelayCommand(CanExecute = nameof(CanLeaveSolveMode))]
    private void LeaveSolveMode()
    {
        cube.CopyFrom(player!.StateAt(player.CurrentStep));
        ExitSolveMode();
        StatusMessage = "Düzenleme moduna dönüldü. Küp, onaylanan son adımdaki durumda.";
    }

    private void EnterSolveMode(SolutionPlayer newPlayer)
    {
        player = newPlayer;
        pendingMoves.Clear();
        QueuedMoveCount = 0;
        SolutionMoves.Clear();
        for (int i = 0; i < newPlayer.Moves.Count; i++)
        {
            // Hamle çipleri, döndürülen yüzün merkez renginde (küçük çıkartmalar gibi).
            CubeColor faceColor = newPlayer.StartState.CenterColor(newPlayer.Moves[i].Face);
            SolutionMoves.Add(new SolutionMoveViewModel(i + 1, newPlayer.Moves[i].ToString(),
                CubeColorPalette.GetBrush(faceColor),
                faceColor is CubeColor.White or CubeColor.Yellow ? Brushes.Black : Brushes.White));
        }
        SolutionInfo = $"{newPlayer.TotalSteps} hamle · {solutionFinder.SolverName} · sonuç bağımsız olarak doğrulandı";
        RealCubeWarning = "";
        IsSolveMode = true;
        RefreshSolveView();
    }

    private void ExitSolveMode()
    {
        player = null;
        SolutionMoves.Clear();
        RealCubeWarning = "";
        IsSolveMode = false;
        IsEditorOpen = true; // çözümden çıkınca kontrol aşamasına dönülür
        HintFace = null;
        animator?.ShowMoveHint(null, false);
        ResetInstruction();
        Refresh();
    }

    /// <summary>Bir animasyon adımını oynatır: önce başlangıç durumu çizilir, sonra katman döner, sonra hedef çizilir.</summary>
    private async Task PlayAsync(AnimationStep step, bool isUndo = false)
    {
        SetAnimating(true);
        try
        {
            ShowHint(step.Move, isUndo);
            DrawState(step.From);
            if (animator is not null)
                await animator.AnimateMoveAsync(step.Move, AnimationDuration);
        }
        finally
        {
            SetAnimating(false);
            RefreshSolveView(keepUndoHint: isUndo);
        }
    }

    /// <summary>Çözüm modundaki tüm metinleri, listeyi, ipucunu ve görüntüyü player'dan yeniden üretir.</summary>
    private void RefreshSolveView(bool keepUndoHint = false)
    {
        if (player is null) return;

        for (int i = 0; i < SolutionMoves.Count; i++)
            SolutionMoves[i].Status = i < player.CurrentStep ? SolutionMoveStatus.Done
                                    : i == player.CurrentStep ? SolutionMoveStatus.Current
                                    : SolutionMoveStatus.Pending;

        StepText = $"Adım {player.CurrentStep} / {player.TotalSteps} tamamlandı";
        SolveProgress = player.TotalSteps == 0 ? 1 : (double)player.CurrentStep / player.TotalSteps;

        if (player.NextMove is not { } next)
        {
            CurrentMoveNotation = "✓";
            CurrentMoveFill = CubeColorPalette.GetBrush(CubeColor.Green);
            CurrentMoveForeground = Brushes.White;
            CurrentMoveDescription = $"Küp çözüldü! Toplam {player.TotalSteps} hamle yapıldı.";
            ShowHint(null, false);
        }
        else
        {
            CurrentMoveNotation = next.ToString();
            SetMoveBadge(next, player.StartState);
            string action = player.IsPreviewShown
                ? "Gerçek küpünüzde yaptıktan sonra “Hamleyi yaptım”a basın."
                : "Animasyonu izlemek için “Hamleyi göster”e basın.";
            CurrentMoveDescription = $"Adım {player.CurrentStep + 1}/{player.TotalSteps}: {MoveDescriber.Describe(next)} {action}";
            if (!keepUndoHint) ShowHint(next, false);
        }

        Refresh();
    }

    // ================================================================== Dosya

    /// <summary>Düzenleme modunda yalnızca küp, çözüm modunda başlangıç + çözüm + adım kaydedilir.</summary>
    public void SaveTo(string path)
    {
        var session = player is null
            ? new CubeSession(cube.Clone(), null, 0)
            : new CubeSession(player.StartState, player.Moves, player.CurrentStep);
        try
        {
            SessionFile.Save(path, session);
            StatusMessage = $"Kaydedildi: {path}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowError?.Invoke($"Dosya kaydedilemedi: {ex.Message}");
        }
    }

    public void LoadFrom(string path)
    {
        CubeSession session;
        try
        {
            session = SessionFile.Load(path);
        }
        catch (SessionFileException ex)
        {
            ShowError?.Invoke($"Dosya yüklenemedi:\n\n{ex.Message}");
            return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowError?.Invoke($"Dosya okunamadı: {ex.Message}");
            return;
        }

        pendingMoves.Clear();
        QueuedMoveCount = 0;
        LastScramble = "";
        if (player is not null) ExitSolveMode();
        ClearScanReview();
        cube.CopyFrom(session.StartState);
        IsEditorOpen = true;

        if (session.Solution is null)
        {
            Refresh();
            StatusMessage = $"Küp durumu yüklendi: {path}";
            return;
        }

        EnterSolveMode(new SolutionPlayer(session.StartState, session.Solution, session.CurrentStep));
        StatusMessage = session.CurrentStep == 0
            ? $"Çözüm yüklendi ({session.Solution.Count} hamle)."
            : $"Çözüm yüklendi; adım {session.CurrentStep}/{session.Solution.Count}. " +
              "Gerçek küpünüzün ekrandaki durumla aynı olduğundan emin olun.";
    }

    // ================================================================== Yardımcılar

    private TimeSpan AnimationDuration => TimeSpan.FromMilliseconds(AnimationDurationMs);

    private void SetAnimating(bool value)
    {
        IsAnimating = value;
        UpdateCommandStates();
    }

    private void ShowHint(Move? move, bool isUndo)
    {
        HintFace = move?.Face;
        animator?.ShowMoveHint(move, isUndo);
    }

    private void ResetInstruction()
    {
        CurrentMoveNotation = "—";
        SetMoveBadge(null, cube);
        CurrentMoveDescription = MoveDescriber.HoldingInstruction;
    }

    /// <summary>Komutların etkin/pasif durumunu yeniden hesaplatır (mod veya animasyon değiştiğinde).</summary>
    private void UpdateCommandStates()
    {
        foreach (var command in new IRelayCommand[]
                 {
                     QueueMoveCommand, ApplyMoveInputCommand, ScrambleCommand, ResetToSolvedCommand,
                     StartManualEntryCommand, StartWithScrambleCommand, BackToInputCommand,
                     PaintStickerCommand, ClearStickersCommand, CreateSolutionCommand, ShowMoveCommand,
                     ReplayMoveCommand, ConfirmMoveCommand, StepBackCommand, RestartCommand, LeaveSolveModeCommand,
                 })
            command.NotifyCanExecuteChanged();
    }

    /// <summary>Verilen durumu 2D ve 3D'ye çizer (doğrulamaya dokunmaz).</summary>
    private void DrawState(CubeState state)
    {
        for (int i = 0; i < Stickers.Count; i++)
            Stickers[i].Color = state[i];
        animator?.ShowState(state);
    }

    /// <summary>Gösterilen durumu çizer ve düzenlenen küpün doğrulamasını günceller.</summary>
    private void Refresh()
    {
        DrawState(DisplayedState);

        // Merkezler henüz girilmediyse (boş küp) standart düzene göre yazılır.
        string CenterName(Face face) => CubeColorInfo.TurkishName(
            cube.CenterColor(face) is var c && c != CubeColor.None ? c : CubeState.StandardCenterColor(face));
        ReferenceText =
            $"Ön (F): {CenterName(Face.F)} merkez kendine dönük  ·  Üst (U): {CenterName(Face.U)} merkez yukarıda";

        var result = CubeValidator.Validate(cube);
        ValidationErrors.Clear();
        foreach (var e in result.Errors) ValidationErrors.Add(e);
        ValidationWarnings.Clear();
        foreach (var w in result.Warnings) ValidationWarnings.Add(w);
        IsCubeValid = result.IsValid;
        IsCubeSolved = cube.IsSolved;
        ValidationSummary = !result.IsValid
            ? "Geçersiz durum — bu renk dizilimi gerçek bir küpe ait olamaz veya eksik."
            : IsCubeSolved ? "Geçerli ve çözülmüş." : "Geçerli: bu durum gerçek bir küpte oluşabilir ve çözülebilir.";

        UpdateCommandStates();
    }
}
