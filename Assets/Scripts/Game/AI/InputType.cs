namespace Breakpoint.Game
{
    /// <summary>
    /// Consideration kriterlerinin botun durumundan okuyabileceği girdi türlerini tanımlar.
    /// ScriptableObject varlıkları enum'u sayısal değeriyle sakladığı için numaralar açıkça sabitlenmiştir.
    /// </summary>
    // Explicit values because ScriptableObject assets store the underlying int.
    public enum InputType
    {
        /// <summary>Botun kalan canının maksimum cana oranı (0 ölü, 1 tam can).</summary>
        Health = 0,
        /// <summary>Görünür hedefe olan mesafenin silah menziline oranı (0 çok yakın, 1 menzil sınırı veya hedef yok).</summary>
        TargetDistance = 1,
        /// <summary>Rakip son görüldüğünden beri geçen sürenin hafıza süresine oranı (0 az önce görüldü, 1 hafızadan silinmek üzere).</summary>
        TimeSinceSeen = 2
    }
}
