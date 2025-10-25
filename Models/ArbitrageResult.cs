namespace Parcer.Models;

/// <summary>
/// Хранит результат расчета для одной биржи для финального отчета.
/// </summary>
public record ArbitrageResult(string Exchange, decimal Price, decimal Difference, decimal Profit, double? Volume);