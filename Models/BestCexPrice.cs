namespace Parcer.Models;

/// <summary>
/// Хранит информацию о лучшей (самой выгодной) цене CEX после корректировок.
/// </summary>
public record BestCexPrice(string Exchange, decimal Price, string CleanSymbol);