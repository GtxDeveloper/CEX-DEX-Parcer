namespace Parcer.Models;

/// <summary>
/// Контейнер для хранения агрегированных данных, разделенных по типам рынков.
/// </summary>
public record AggregatedCexData(
    Dictionary<string, List<CexPriceInfo>> Spot,
    Dictionary<string, List<CexPriceInfo>> Futures
);