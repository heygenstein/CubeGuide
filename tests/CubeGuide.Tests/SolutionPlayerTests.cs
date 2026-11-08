using CubeGuide.Core;
using CubeGuide.Core.Solving;

namespace CubeGuide.Tests;

/// <summary>
/// "Tekrar göster" ve "Önceki adım"ın adım durumu ile ekrandaki küpü tutarlı tuttuğunu doğrular.
/// DisplayedState = ekranda çizilen küp; ViewModel yalnızca bunu ve AnimationStep'leri çizer.
/// </summary>
public class SolutionPlayerTests
{
    private static (CubeState Start, List<Move> Solution) Sample()
    {
        var scramble = MoveNotation.ParseSequence("R U F' L2 D B'");
        var start = CubeState.CreateSolved();
        start.ApplyMoves(scramble);
        return (start, MoveNotation.Invert(scramble)); // test için bilinen, kesin bir çözüm
    }

    [Fact]
    public void Initially_ShowsStartState_AtStepZero()
    {
        var (start, solution) = Sample();
        var player = new SolutionPlayer(start, solution);
        Assert.Equal(0, player.CurrentStep);
        Assert.Equal(start, player.DisplayedState);
        Assert.Equal(solution[0], player.NextMove);
        Assert.False(player.IsPreviewShown);
    }

    [Fact]
    public void ReplayingMove_ManyTimes_DoesNotAdvanceOrApplyTwice()
    {
        var (start, solution) = Sample();
        var player = new SolutionPlayer(start, solution);

        var first = player.PreviewNextMove();
        for (int i = 0; i < 5; i++)
        {
            var replay = player.PreviewNextMove();
            Assert.Equal(first.From, replay.From); // her tekrar aynı başlangıçtan
            Assert.Equal(first.To, replay.To);     // ve aynı bitişe
            Assert.Equal(first.Move, replay.Move);
        }

        Assert.Equal(0, player.CurrentStep);
        Assert.Equal(start, first.From);
        var expectedAfter = start.Clone();
        expectedAfter.ApplyMove(solution[0]);
        Assert.Equal(expectedAfter, player.DisplayedState); // hamle bir kez uygulanmış görünür, iki kez değil
    }

    [Fact]
    public void Confirm_AfterPreview_AdvancesWithoutSecondAnimation()
    {
        var (start, solution) = Sample();
        var player = new SolutionPlayer(start, solution);
        var preview = player.PreviewNextMove();

        var animation = player.ConfirmMoveDone();

        Assert.Null(animation); // ekran zaten hamle sonrasını gösteriyor
        Assert.Equal(1, player.CurrentStep);
        Assert.Equal(preview.To, player.DisplayedState);
        Assert.Equal(player.StateAt(1), player.DisplayedState);
        Assert.False(player.IsPreviewShown);
    }

    [Fact]
    public void Confirm_WithoutPreview_ReturnsTheMoveAnimation()
    {
        var (start, solution) = Sample();
        var player = new SolutionPlayer(start, solution);

        var animation = player.ConfirmMoveDone();

        Assert.NotNull(animation);
        Assert.Equal(start, animation.From);
        Assert.Equal(solution[0], animation.Move);
        Assert.Equal(player.DisplayedState, animation.To);
    }

    [Fact]
    public void StepBack_AnimatesInverseMove_AndRestoresPreviousState()
    {
        var (start, solution) = Sample();
        var player = new SolutionPlayer(start, solution);
        player.ConfirmMoveDone();
        player.ConfirmMoveDone();
        var stateAt2 = player.DisplayedState;

        var back = player.StepBack();

        Assert.Equal(1, player.CurrentStep);
        Assert.Equal(stateAt2, back.From);
        Assert.Equal(solution[1].Inverse(), back.Move); // kullanıcı gerçek küpte bunu yapmalı
        Assert.Equal(player.StateAt(1), back.To);
        Assert.Equal(back.To, player.DisplayedState);

        var check = back.From.Clone();
        check.ApplyMove(back.Move);
        Assert.Equal(back.To, check); // animasyonun kendisi de tutarlı
    }

    [Fact]
    public void StepBack_WhilePreviewIsShown_StartsFromConfirmedState()
    {
        var (start, solution) = Sample();
        var player = new SolutionPlayer(start, solution);
        player.ConfirmMoveDone();
        player.PreviewNextMove(); // ekran adım 2'yi gösteriyor ama onaylanmadı

        var back = player.StepBack();

        Assert.Equal(player.StateAt(1), back.From); // önizleme değil, onaylanmış durum
        Assert.Equal(0, player.CurrentStep);
        Assert.Equal(start, player.DisplayedState);
    }

    [Fact]
    public void Restart_ReturnsUndoMovesForRealCube_AndShowsStart()
    {
        var (start, solution) = Sample();
        var player = new SolutionPlayer(start, solution);
        for (int i = 0; i < 3; i++) player.ConfirmMoveDone();
        var stateAt3 = player.DisplayedState;

        var undo = player.Restart();

        Assert.Equal(0, player.CurrentStep);
        Assert.Equal(start, player.DisplayedState);
        var check = stateAt3.Clone();
        check.ApplyMoves(undo);
        Assert.Equal(start, check); // dönen hamleler gerçek küpü başa döndürür
    }

    [Fact]
    public void MixedSequence_KeepsDisplayConsistentWithStep()
    {
        var (start, solution) = Sample();
        var player = new SolutionPlayer(start, solution);
        var rng = new Random(3);
        for (int i = 0; i < 300; i++)
        {
            switch (rng.Next(4))
            {
                case 0 when !player.IsComplete: player.PreviewNextMove(); break;
                case 1 when !player.IsComplete: player.ConfirmMoveDone(); break;
                case 2 when player.CurrentStep > 0: player.StepBack(); break;
                case 3: player.CancelPreview(); break;
            }

            int shownStep = player.IsPreviewShown ? player.CurrentStep + 1 : player.CurrentStep;
            Assert.Equal(player.StateAt(shownStep), player.DisplayedState);
        }
    }

    [Fact]
    public void FullRun_EndsSolved_AndRefusesFurtherMoves()
    {
        var (start, solution) = Sample();
        var player = new SolutionPlayer(start, solution);
        while (!player.IsComplete) player.ConfirmMoveDone();

        Assert.True(player.DisplayedState.IsSolved);
        Assert.Null(player.NextMove);
        Assert.Throws<InvalidOperationException>(() => player.ConfirmMoveDone());
        Assert.Throws<InvalidOperationException>(() => player.PreviewNextMove());
    }

    [Fact]
    public void StepBack_AtStart_IsRefused() =>
        Assert.Throws<InvalidOperationException>(() => new SolutionPlayer(Sample().Start, Sample().Solution).StepBack());

    [Fact]
    public void Player_IsNotAffectedByChangesToCallerState()
    {
        var (start, solution) = Sample();
        var player = new SolutionPlayer(start, solution);
        start.ApplyMove(Move.Parse("R")); // çağıranın nesnesi değişse bile
        Assert.NotEqual(start, player.StateAt(0));
    }
}
