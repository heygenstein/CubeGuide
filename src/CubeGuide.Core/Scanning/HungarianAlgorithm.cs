namespace CubeGuide.Core.Scanning;

/// <summary>
/// Atama problemi için Macar (Hungarian) algoritması: n işçi ile n iş arasında toplam maliyeti
/// EN AZ yapan birebir eşleştirmeyi bulur (O(n³)).
///
/// Küp taramasında kullanımı: 54 kare ve 54 "yer" (her renkten 9 yer). Böylece sonuçta her
/// renkten tam 9 kare olur ve bu kısıt altında en olası renk ataması seçilir. Örneğin ışık yüzünden
/// bir turuncu kare kırmızıya biraz daha yakın görünse bile, kırmızı zaten 9 kareyle dolduysa
/// algoritma onu en uygun ikinci renge (turuncu) verir.
/// </summary>
public static class HungarianAlgorithm
{
    /// <summary>
    /// <paramref name="cost"/>[i, j]: i. satırı j. sütuna atamanın maliyeti (kare matris).
    /// Dönüş: assignment[i] = i. satıra atanan sütun.
    /// </summary>
    public static int[] Solve(double[,] cost)
    {
        int n = cost.GetLength(0);
        if (cost.GetLength(1) != n) throw new ArgumentException("Maliyet matrisi kare olmalı.", nameof(cost));

        // Klasik potansiyel (u, v) tabanlı uygulama; indeksler 1'den başlar, 0 "sanal" sütundur.
        var u = new double[n + 1];
        var v = new double[n + 1];
        var matchOfColumn = new int[n + 1]; // matchOfColumn[j] = j sütununa atanmış satır
        var way = new int[n + 1];

        for (int row = 1; row <= n; row++)
        {
            matchOfColumn[0] = row;
            int column0 = 0;
            var minValue = new double[n + 1];
            var used = new bool[n + 1];
            Array.Fill(minValue, double.PositiveInfinity);

            do
            {
                used[column0] = true;
                int row0 = matchOfColumn[column0], column1 = 0;
                double delta = double.PositiveInfinity;
                for (int j = 1; j <= n; j++)
                {
                    if (used[j]) continue;
                    double current = cost[row0 - 1, j - 1] - u[row0] - v[j];
                    if (current < minValue[j]) { minValue[j] = current; way[j] = column0; }
                    if (minValue[j] < delta) { delta = minValue[j]; column1 = j; }
                }
                for (int j = 0; j <= n; j++)
                {
                    if (used[j]) { u[matchOfColumn[j]] += delta; v[j] -= delta; }
                    else minValue[j] -= delta;
                }
                column0 = column1;
            } while (matchOfColumn[column0] != 0);

            do
            {
                int column1 = way[column0];
                matchOfColumn[column0] = matchOfColumn[column1];
                column0 = column1;
            } while (column0 != 0);
        }

        var assignment = new int[n];
        for (int j = 1; j <= n; j++)
            assignment[matchOfColumn[j] - 1] = j - 1;
        return assignment;
    }
}
