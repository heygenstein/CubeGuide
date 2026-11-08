# Üçüncü taraf kod: RubiksCube (Kociemba iki aşamalı çözücü)

- Kaynak: https://github.com/androalvarado/rubiks-cube-solver
- Alınan sürüm (commit): `a0155f5392e970f0eb37c9cbe70918034e74547b`
- Lisans: MIT, © 2026 Andro Alvarado (bkz. `LICENSE`)
- Kopyalanan dosyalar: `src/RubiksCube/*.cs` — **hiç değiştirilmeden**.

## Neden bu kütüphane? (2026-11-08 değerlendirmesi)

| Aday | Sonuç |
|---|---|
| Megalomatt/Kociemba | Lisans dosyası yok → kullanılamaz. |
| tremwil/TwoPhaseSolver (MIT) | .NET Framework 4.5.2, 2019'dan beri bakımsız; üretici kodu verilmemiş ~7,8 MB ikili tablo içeriyor → doğrulanamaz. |
| **androalvarado/rubiks-cube-solver (MIT)** | net8.0, okunabilir kod, tablolar çalışma anında üretiliyor, test + CI var. **Ancak yeni (2026-09) ve topluluk tarafından denetlenmemiş.** |

## Bu kod neden körü körüne güvenilmiyor?

- Kaynak kod okunarak denetlendi: dosya/ağ/süreç erişimi yok, yalnızca hesaplama.
- CubeGuide, bu çözücüyü yalnızca `ICubeSolver` arayüzü üzerinden kullanır; değiştirmek kolaydır.
- Üretilen her çözüm, CubeGuide'ın kendi bağımsız küp motorunda (`CubeGuide.Core.CubeState`) başlangıç
  durumunun bir kopyasına uygulanır; küp gerçekten çözülmüyorsa çözüm reddedilir (`SolutionFinder`).
- `CubeGuide.Tests` içindeki testler yüzlerce rastgele durumu ve süper-çevirme (superflip) durumunu bu şekilde doğrular.
- Çözümler kısa (tipik ~20-21 hamle) ama **en kısa olduğu garanti edilmez**.
