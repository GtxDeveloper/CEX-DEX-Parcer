namespace Parcer.Models;

/// <summary>
/// Хранит информацию о цене с одной конкретной CEX.
/// </summary>
public record CexPriceInfo(string Exchange, decimal Price, string FullSymbol, double? QuoteVolume);