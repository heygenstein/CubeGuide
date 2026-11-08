using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CubeGuide.Core;
using CubeGuide.Desktop.Rendering;

namespace CubeGuide.Desktop.ViewModels;

/// <summary>Renk paletindeki bir seçenek.</summary>
public partial class PaletteColorViewModel(CubeColor color) : ObservableObject
{
    public CubeColor Color { get; } = color;
    public string Name { get; } = CubeColorInfo.TurkishName(color);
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
