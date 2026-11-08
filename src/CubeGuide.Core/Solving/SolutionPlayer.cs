namespace CubeGuide.Core.Solving;

/// <summary>
/// Ekranda oynatılacak tek bir animasyon: <see cref="From"/> durumundan başlayıp <see cref="Move"/>
/// hamlesiyle <see cref="To"/> durumuna varılır. Görüntü katmanı yalnızca bunu çizer.
/// </summary>
public sealed record AnimationStep(CubeState From, Move Move, CubeState To);

/// <summary>
/// Adım adım çözüm takibinin tüm mantığı. İki ayrı kavramı birbirinden ayırır:
///
///  * <see cref="CurrentStep"/>: Kullanıcının GERÇEK küpünde yaptığını onayladığı hamle sayısı.
///    Yalnızca "Hamleyi yaptım" ile artar, "Önceki adım" ile azalır.
///  * <see cref="DisplayedState"/>: Ekranda o an görünen küp. Hamle önizlemesi bunu değiştirir
///    ama <see cref="CurrentStep"/>'i DEĞİŞTİRMEZ.
///
/// Böylece "Tekrar göster" ne kadar basılırsa basılsın mantıksal ilerleme değişmez; her tekrar
/// aynı adımın başlangıcından (StateAt(CurrentStep)) başlar ve bitişinde (StateAt(CurrentStep+1)) biter.
/// Tüm durumlar başlangıçtan yeniden hesaplanır; hiçbir şey iki kez uygulanamaz.
/// </summary>
public sealed class SolutionPlayer
{
    private readonly CubeState startState;
    private readonly List<Move> moves;

    public SolutionPlayer(CubeState startState, IEnumerable<Move> solution, int currentStep = 0)
    {
        this.startState = startState.Clone();
        moves = solution.ToList();
        if (currentStep < 0 || currentStep > moves.Count)
            throw new ArgumentOutOfRangeException(nameof(currentStep), $"Adım 0 ile {moves.Count} arasında olmalı.");
        CurrentStep = currentStep;
        DisplayedState = StateAt(CurrentStep);
    }

    public CubeState StartState => startState.Clone();
    public IReadOnlyList<Move> Moves => moves;
    public int TotalSteps => moves.Count;

    /// <summary>Kullanıcının gerçek küpünde yaptığını onayladığı hamle sayısı.</summary>
    public int CurrentStep { get; private set; }

    /// <summary>Ekranda gösterilmesi gereken küp durumu.</summary>
    public CubeState DisplayedState { get; private set; }

    /// <summary>Sıradaki hamlenin animasyonu gösterildi mi (ekran hamle sonrasını mı gösteriyor)?</summary>
    public bool IsPreviewShown { get; private set; }

    public bool IsComplete => CurrentStep == moves.Count;
    public Move? NextMove => IsComplete ? null : moves[CurrentStep];

    /// <summary>Başlangıçtan itibaren ilk <paramref name="step"/> hamle uygulanmış durum.</summary>
    public CubeState StateAt(int step)
    {
        var state = startState.Clone();
        for (int i = 0; i < step; i++) state.ApplyMove(moves[i]);
        return state;
    }

    /// <summary>
    /// "Hamleyi göster" / "Tekrar göster": sıradaki hamleyi, adımın BAŞINDAN canlandırır.
    /// CurrentStep değişmez; kaç kez çağrılırsa çağrılsın sonuç aynıdır.
    /// </summary>
    public AnimationStep PreviewNextMove()
    {
        Move move = NextMove ?? throw new InvalidOperationException("Çözüm tamamlandı; gösterilecek hamle yok.");
        var animation = new AnimationStep(StateAt(CurrentStep), move, StateAt(CurrentStep + 1));
        DisplayedState = animation.To;
        IsPreviewShown = true;
        return animation;
    }

    /// <summary>
    /// "Hamleyi yaptım": kullanıcı gerçek küpte hamleyi yaptığını onaylar ve sonraki adıma geçilir.
    /// Önizleme daha gösterilmediyse animasyon döndürülür; gösterildiyse ekran zaten doğru, null döner.
    /// Sonraki hamle KENDİLİĞİNDEN gösterilmez; kullanıcı ayrıca istemelidir.
    /// </summary>
    public AnimationStep? ConfirmMoveDone()
    {
        Move move = NextMove ?? throw new InvalidOperationException("Çözüm zaten tamamlandı.");
        AnimationStep? animation = IsPreviewShown ? null : new AnimationStep(StateAt(CurrentStep), move, StateAt(CurrentStep + 1));
        CurrentStep++;
        DisplayedState = StateAt(CurrentStep);
        IsPreviewShown = false;
        return animation;
    }

    /// <summary>
    /// "Önceki adım": son onaylanan hamle geri alınır. Dönen animasyondaki hamle, kullanıcının
    /// GERÇEK küpünde de yapması gereken ters hamledir.
    /// </summary>
    public AnimationStep StepBack()
    {
        if (CurrentStep == 0) throw new InvalidOperationException("Zaten ilk adımdasınız.");
        // Önizleme açıksa ekran bir sonraki durumu gösteriyor; geri alma animasyonu
        // her zaman onaylanmış durumdan başlamalı.
        var from = StateAt(CurrentStep);
        Move undo = moves[CurrentStep - 1].Inverse();
        CurrentStep--;
        DisplayedState = StateAt(CurrentStep);
        IsPreviewShown = false;
        return new AnimationStep(from, undo, DisplayedState);
    }

    /// <summary>"Başa dön": geri alınması gereken hamleler (gerçek küp için) döndürülür.</summary>
    public IReadOnlyList<Move> Restart()
    {
        var undo = MoveNotation.Invert(moves.Take(CurrentStep));
        CurrentStep = 0;
        DisplayedState = StateAt(0);
        IsPreviewShown = false;
        return undo;
    }

    /// <summary>Önizlemeyi kapatıp ekranı onaylanmış duruma döndürür.</summary>
    public void CancelPreview()
    {
        DisplayedState = StateAt(CurrentStep);
        IsPreviewShown = false;
    }
}
