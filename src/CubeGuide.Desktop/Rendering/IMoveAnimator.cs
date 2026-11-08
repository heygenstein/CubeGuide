using CubeGuide.Core;

namespace CubeGuide.Desktop.Rendering;

/// <summary>
/// ViewModel'in 3D görüntüyle konuştuğu tek kapı.
/// ViewModel WPF 3D türlerini bilmez; yalnızca "şu durumu göster" ve "şu hamleyi canlandır" der.
/// </summary>
public interface IMoveAnimator
{
    /// <summary>Tüm dönüşleri sıfırlar ve kareleri verilen durumun renkleriyle boyar.</summary>
    void ShowState(CubeState state);

    /// <summary>
    /// Hamlenin katmanını görsel olarak döndürür. Mantıksal durumu DEĞİŞTİRMEZ;
    /// animasyon bitince çağıran taraf durumu günceller ve <see cref="ShowState"/> çağırır.
    /// </summary>
    Task AnimateMoveAsync(Move move, TimeSpan duration);

    /// <summary>
    /// Dönecek yüzü çerçeveyle vurgular ve dönüş yönünü okla gösterir. null = ipucu yok.
    /// <paramref name="isUndo"/> true ise geri alma hamlesidir (farklı renk).
    /// </summary>
    void ShowMoveHint(Move? move, bool isUndo);
}
