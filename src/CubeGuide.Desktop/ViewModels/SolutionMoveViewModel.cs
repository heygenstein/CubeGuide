using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CubeGuide.Desktop.ViewModels;

public enum SolutionMoveStatus { Pending, Current, Done }

/// <summary>Çözüm listesindeki tek hamle (ör. "5. R'"); döndürülen yüzün renginde küçük bir çıkartma gibi gösterilir.</summary>
public partial class SolutionMoveViewModel(int number, string notation, Brush fill, Brush foreground) : ObservableObject
{
    public int Number { get; } = number;
    public string Notation { get; } = notation;
    public Brush Fill { get; } = fill;
    public Brush Foreground { get; } = foreground;

    [ObservableProperty]
    public partial SolutionMoveStatus Status { get; set; }
}
