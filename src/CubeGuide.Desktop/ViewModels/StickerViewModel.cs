using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CubeGuide.Core;
using CubeGuide.Desktop.Rendering;

namespace CubeGuide.Desktop.ViewModels;

/// <summary>2D açılımdaki tek bir kare.</summary>
public partial class StickerViewModel : ObservableObject
{
    public const double Size = 27;          // karenin piksel boyutu
    public const double Gap = 3;            // kareler arası boşluk
    public const double FaceGap = 8;        // yüzler arası ek boşluk
    public const double FaceSpan = 3 * (Size + Gap) + FaceGap;

    // Açılımda yüzlerin (sütun, satır) yeri:     U
    //                                          L F R B
    //                                            D
    private static readonly Dictionary<Face, (int Col, int Row)> NetPosition = new()
    {
        [Face.U] = (1, 0), [Face.L] = (0, 1), [Face.F] = (1, 1),
        [Face.R] = (2, 1), [Face.B] = (3, 1), [Face.D] = (1, 2),
    };

    public StickerViewModel(int index)
    {
        CubeColorPalette.Changed += () => OnPropertyChanged(nameof(Fill)); // küpün tonları değişince yeniden çiz
        Index = index;
        Face = FaceletGeometry.FaceOf(index);
        Row = index % 9 / 3;
        Col = index % 3;
        var (netCol, netRow) = NetPosition[Face];
        X = netCol * FaceSpan + Col * (Size + Gap);
        Y = netRow * FaceSpan + Row * (Size + Gap);
        ToolTip = $"{FaceInfo.TurkishName(Face)} yüz ({Face}), satır {Row + 1}, sütun {Col + 1}";
    }

    public int Index { get; }
    public Face Face { get; }
    public int Row { get; }
    public int Col { get; }
    public double X { get; }
    public double Y { get; }
    public bool IsCenter => Row == 1 && Col == 1;
    public string Label => IsCenter ? Face.ToString() : "";
    public string ToolTip { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Fill))]
    public partial CubeColor Color { get; set; }

    public Brush Fill => CubeColorPalette.GetBrush(Color);

    /// <summary>Kamera taramasında emin olunamayan kare: kullanıcı kontrol etmeli.</summary>
    [ObservableProperty]
    public partial bool IsUncertain { get; set; }
}
