using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CubeGuide.Core;
using CubeGuide.Desktop.Rendering;

namespace CubeGuide.Desktop.ViewModels;

/// <summary>Renk paletindeki bir seçenek.</summary>
public partial class PaletteColorViewModel : ObservableObject
{
    public PaletteColorViewModel(CubeColor color)
    {
        Color = color;
        CubeColorPalette.Changed += () => OnPropertyChanged(nameof(Fill)); // palet de küpün tonlarını gösterir
    }

    public CubeColor Color { get; }
    public string Name => CubeColorInfo.TurkishName(Color);
    public Brush Fill => CubeColorPalette.GetBrush(Color);

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}

/// <summary>Hamle düğmesi: gösterim ve açıklayıcı ipucu.</summary>
public sealed class MoveButtonViewModel(Move move)
{
    public string Notation { get; } = move.ToString();
    public string ToolTip { get; } = MoveDescriber.Describe(move);
}
