using System.Windows.Media;
using System.Windows.Media.Media3D;
using CubeGuide.Core;

namespace CubeGuide.Desktop.Rendering;

/// <summary>Mantıksal renkleri (CubeColor) ekrandaki WPF renklerine çevirir. 2D ve 3D aynı tabloyu kullanır.</summary>
public static class CubeColorPalette
{
    private static readonly Dictionary<CubeColor, SolidColorBrush> brushes = new();
    private static readonly Dictionary<CubeColor, Material> materials = new();
    private static readonly Dictionary<CubeColor, Material> previewMaterials = new();

    public static Color ToColor(CubeColor color) => color switch
    {
        CubeColor.White => Color.FromRgb(0xF4, 0xF4, 0xF4),
        CubeColor.Yellow => Color.FromRgb(0xFF, 0xD5, 0x00),
        CubeColor.Green => Color.FromRgb(0x00, 0x9E, 0x60),
        CubeColor.Blue => Color.FromRgb(0x00, 0x51, 0xBA),
        CubeColor.Red => Color.FromRgb(0xC4, 0x1E, 0x3A),
        CubeColor.Orange => Color.FromRgb(0xFF, 0x6A, 0x00),
        // Boş kare: yarı saydam açık renk. Siyah gövdenin üzerinde "renksiz cam" gibi görünür.
        _ => Color.FromArgb(0x55, 0xE6, 0xEC, 0xF2),
    };

    public static SolidColorBrush GetBrush(CubeColor color)
    {
        if (!brushes.TryGetValue(color, out var brush))
        {
            brush = new SolidColorBrush(ToColor(color));
            brush.Freeze(); // dondurulmuş fırçalar paylaşılabilir ve daha hızlıdır
            brushes[color] = brush;
        }
        return brush;
    }

    /// <summary>
    /// 3D çıkartma malzemesi. Boş kare için "cam": yarı saydam yüzey + güçlü parlak yansıma; renk yokken
    /// küp, içi boş camdan çıkartmalı bir küp gibi görünür.
    /// </summary>
    public static Material GetMaterial(CubeColor color)
    {
        if (!materials.TryGetValue(color, out var material))
        {
            var group = new MaterialGroup();
            group.Children.Add(new DiffuseMaterial(GetBrush(color)));
            byte shine = color == CubeColor.None ? (byte)170 : (byte)60; // cam daha parlak yansıtır
            group.Children.Add(new SpecularMaterial(new SolidColorBrush(Color.FromArgb(shine, 255, 255, 255)), color == CubeColor.None ? 70 : 40));
            group.Freeze();
            material = group;
            materials[color] = material;
        }
        return material;
    }

    /// <summary>
    /// Canlı önizleme malzemesi: kamerada okunan ama henüz kaydedilmemiş renk. Yarı saydamdır;
    /// kullanıcı "Bu yüzü al" deyince tam renkli (<see cref="GetMaterial"/>) hale gelir.
    /// </summary>
    public static Material GetPreviewMaterial(CubeColor color)
    {
        if (color == CubeColor.None) return GetMaterial(color);
        if (!previewMaterials.TryGetValue(color, out var material))
        {
            Color c = ToColor(color);
            var group = new MaterialGroup();
            group.Children.Add(new DiffuseMaterial(new SolidColorBrush(Color.FromArgb(205, c.R, c.G, c.B))));
            group.Children.Add(new SpecularMaterial(new SolidColorBrush(Color.FromArgb(140, 255, 255, 255)), 60));
            group.Freeze();
            material = group;
            previewMaterials[color] = material;
        }
        return material;
    }
}
