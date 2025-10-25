// ArbitrageFinderService.cs

using System.Globalization;
using System.Text.RegularExpressions;
using ccxt;
using Parcer.DexEntities;
using Parcer.Models;

namespace Parcer.Services
{
    public static class ArbitrageFinderService
    {
        // =================================================================================
        // НАСТРОЙКИ СКРИПТА
        // =================================================================================

        private const decimal TRADE_AMOUNT_USD = 3000m;
        public const decimal DIFFERENCE_THRESHOLD = 0.01m;
        private const decimal MIN_LIQUIDITY_USD = 10000m;
        private const double MIN_CEX_VOLUME_H24_USD = 100000;
        private const double MIN_DEX_VOLUME_H24_USD = 50000;
        private const double MIN_DEX_VOLUME_M5_USD = 500;
        private const int MIN_DEX_BUYS_M5_USD = 10;
        private const int MIN_DEX_SELLS_M5_USD = 10;
        private const int MIN_PAIR_AGE_DAYS = 7;
        private const int API_DELAY_MS = 250;

        private static TelegramNotificationService tgService =
            new TelegramNotificationService("BOT_TOKEN", "CHANNEL_ID");

        private static readonly HashSet<string> Stablecoins = new HashSet<string>
            { "USDT", "USDC", "DAI", "TUSD", "USDP", "FDUSD", "USDe" };

        // --- НОВЫЙ СПИСОК ---
        // Список нативных/обернутых активов для поиска "мостовых" пар.
        private static readonly HashSet<string> NativeBridgeAssets = new HashSet<string>
            { "WETH", "ETH", "WSOL", "SOL", "WBTC", "BTC" };

        private static readonly Dictionary<string, string> SymbolMappings = new Dictionary<string, string>
        {
            { "BTC", "WBTC" }, { "ETH", "WETH" }, { "SOL", "WSOL" }
        };
        
        // =================================================================================
        // ОСНОВНАЯ ЛОГИКА
        // =================================================================================

        public static async Task RunComparison()
        {
            var exchanges = new Dictionary<string, Exchange>
            {
                { "Bybit", new Bybit() }, { "Binance", new Binance() }, { "Okx", new Okx() },
                { "Bitget", new Bitget() }, { "Mexc", new Mexc() }, {"Gate", new Gate()},
                {"Kucoin", new Kucoin()}, {"BingX", new Bingx()}, {"Kraken", new Kraken()},
                {"HTX", new Htx()}, {"Lbank", new Lbank()}, {"Whitebit", new Whitebit()}
            };

            var aggregatedData = await FetchAndAggregateCexData(exchanges);
            if (aggregatedData == null)
            {
                LogWarning("Не удалось загрузить тикеры. Программа завершает работу.");
                return;
            }

            var dexScreener = new DexScreenerService();
            Console.WriteLine("2. Начинаем сравнение с DexScreener...");
            Console.WriteLine("-----------------------------------------------------");

            var allUniqueSymbols = aggregatedData.Spot.Keys.Union(aggregatedData.Futures.Keys).ToList();

            int counter = 0;
            foreach (var symbol in allUniqueSymbols)
            {
                counter++;
                await ProcessSingleTickerGroupAsync(symbol, aggregatedData, dexScreener, counter, allUniqueSymbols.Count);
            }

            Console.WriteLine("\nПроверка завершена.");
        }

        /// <summary>
        /// Обрабатывает один токен, выполняя поиск как по стейблкоинам, так и по нативным парам.
        /// </summary>
        private static async Task ProcessSingleTickerGroupAsync(string rawSymbol, AggregatedCexData aggregatedData, DexScreenerService dexScreener, int counter, int total)
        {
            Console.WriteLine($"\n({counter}/{total})  Обработка: {rawSymbol}");

            string baseSymbol = rawSymbol.Split('/').First();
            var match = Regex.Match(baseSymbol, @"^(\d+)(\w+)$");
            if (match.Success)
            {
                baseSymbol = match.Groups[2].Value;
                LogInfo($" -> Обнаружен префикс. Для поиска на DEX будет использоваться символ '{baseSymbol}'.");
            }

            if (SymbolMappings.ContainsKey(baseSymbol))
            {
                baseSymbol = SymbolMappings[baseSymbol];
            }

            // --- ОПТИМИЗАЦИЯ: ОДИН ЗАПРОС К DEX ДЛЯ ВСЕХ ВИДОВ СРАВНЕНИЯ ---
            var dexPairs = await dexScreener.GetDexPairsAsync(baseSymbol);
            if (!dexPairs.Any())
            {
                LogWarning($" -> На DexScreener не найдено пар для '{baseSymbol}'.");
                await Task.Delay(API_DELAY_MS);
                return;
            }

            // --- НАЧАЛО НОВОЙ ЛОГИКИ ---

            // 1. Поиск и сравнение с парами к СТЕЙБЛКОИНАМ (старая логика)
            var bestStablePair = FindBestStablecoinPair(dexPairs, baseSymbol);
            if (bestStablePair != null)
            {
                aggregatedData.Spot.TryGetValue(rawSymbol, out var spotPrices);
                aggregatedData.Futures.TryGetValue(rawSymbol, out var futuresPrices);
                CompareAndLogStablecoinResult(bestStablePair, spotPrices ?? new(), futuresPrices ?? new());
            }

            // 2. Поиск и сравнение с парами к НАтивным токенам (WETH, WSOL и т.д.)
            var bestNativePair = FindBestNativePair(dexPairs, baseSymbol);
            if (bestNativePair != null)
            {
                // Для расчета синтетической цены нам нужна цена "моста" (например, ETH/USDT) с CEX.
                if (TryGetBridgePrice(bestNativePair.QuoteToken.Symbol, aggregatedData, out var bridgePriceUsd))
                {
                    aggregatedData.Spot.TryGetValue(rawSymbol, out var spotPrices);
                    aggregatedData.Futures.TryGetValue(rawSymbol, out var futuresPrices);
                    CompareAndLogNativeResult(bestNativePair, spotPrices ?? new(), futuresPrices ?? new(), bridgePriceUsd.Value);
                }
                else
                {
                    LogWarning($" -> Найдена пара к '{bestNativePair.QuoteToken.Symbol}', но не удалось найти цену этого моста на CEX.");
                }
            }

            // --- КОНЕЦ НОВОЙ ЛОГИКИ ---

            await Task.Delay(API_DELAY_MS);
        }
        
        // ... (FetchAndAggregateCexData и ProcessAndFilterExchangeTickers остаются без изменений) ...
        #region Data Fetching and Filtering
        
        /// <summary>
        /// Загружает спотовые и фьючерсные тикеры со всех CEX и агрегирует их.
        /// </summary>
        private static async Task<AggregatedCexData> FetchAndAggregateCexData(Dictionary<string, Exchange> exchanges)
        {
            Console.WriteLine("1. Загрузка данных со всех CEX (спот и фьючерсы) параллельно...");
            var spotData = new Dictionary<string, List<CexPriceInfo>>();
            var futuresData = new Dictionary<string, List<CexPriceInfo>>();

            var marketTypes = new[] { "spot", "future" }; // 'fswap' для бессрочных фьючерсов

            var fetchTasks = exchanges.SelectMany(exchangeEntry =>
                marketTypes.Select(async marketType =>
                {
                    try
                    {
                        Dictionary<string, object> parameters = null;
                        if (marketType != "spot")
                        {
                            string futuresType = marketType; 
                            if (exchangeEntry.Key == "Mexc")
                            {
                                futuresType = "swap";
                            }
                            parameters = new Dictionary<string, object> { { "type", futuresType } };
                        }

                        var tickers =
                            (IDictionary<string, Ticker>)(await exchangeEntry.Value.FetchTickers(null, parameters))
                            .tickers;

                        return new
                        {
                            ExchangeName = exchangeEntry.Key, MarketType = marketType, Tickers = tickers,
                            Success = true, Error = (string)null
                        };
                    }
                    catch (Exception ex)
                    {
                        return new
                        {
                            ExchangeName = exchangeEntry.Key, MarketType = marketType,
                            Tickers = (IDictionary<string, Ticker>)null, Success = false, Error = ex.Message
                        };
                    }
                })
            ).ToList();

            var results = await Task.WhenAll(fetchTasks);

            foreach (var result in results)
            {
                if (result.Success && result.Tickers != null)
                {
                    var targetDictionary = result.MarketType == "spot" ? spotData : futuresData;
                    ProcessAndFilterExchangeTickers(result.ExchangeName, result.Tickers, targetDictionary);
                }
                else
                {
                    LogWarning($"   > Ошибка загрузки ({result.MarketType}) с {result.ExchangeName}: {result.Error}");
                }
            }

            Console.WriteLine(
                $"   > Всего уникальных спот тикеров: {spotData.Count}. Всего фьючерсных: {futuresData.Count}.");
            return new AggregatedCexData(Spot: spotData, Futures: futuresData);
        }

        /// <summary>
        /// Обрабатывает и фильтрует тикеры с одной биржи, добавляя их в соответствующий словарь.
        /// </summary>
        private static void ProcessAndFilterExchangeTickers(string exchangeName, IDictionary<string, Ticker> tickers,
            Dictionary<string, List<CexPriceInfo>> aggregatedData)
        {
             foreach (var tickerEntry in tickers)
            {
                var ticker = tickerEntry.Value;
                bool hasPrice = ticker.last.HasValue && ticker.last > 0;
                bool hasSufficientVolume = ticker.quoteVolume.HasValue && ticker.quoteVolume > MIN_CEX_VOLUME_H24_USD;

                if (!hasPrice || !hasSufficientVolume) continue;
                
                var parts = ticker.symbol.Split('/');
                if (parts.Length < 2) continue;

                var quoteCurrency = parts[1].Split(':').First(); // Очищаем от ":USDT" и т.п.
                
                // Фильтруем, оставляя только пары к стейблкоинам
                if (Stablecoins.Contains(quoteCurrency))
                {
                    string cleanSymbol = tickerEntry.Key.Split(':').First();
                    if (!aggregatedData.ContainsKey(cleanSymbol))
                    {
                        aggregatedData[cleanSymbol] = new List<CexPriceInfo>();
                    }

                    aggregatedData[cleanSymbol].Add(new CexPriceInfo(exchangeName, (decimal)ticker.last,
                        tickerEntry.Key, ticker.quoteVolume));
                }
            }
        }
        
        #endregion

        // =================================================================================
        // НОВЫЕ И ОБНОВЛЕННЫЕ ФУНКЦИИ ПОИСКА И СРАВНЕНИЯ
        // =================================================================================
        
        /// <summary>
        /// Находит лучшую пару к СТЕЙБЛКОИНУ из списка пар DEX.
        /// </summary>
        private static DexPair? FindBestStablecoinPair(List<DexPair> dexPairs, string expectedBaseSymbol)
        {
            LogInfo($" -> Поиск лучшей пары к стейблкоинам для '{expectedBaseSymbol}'...");
            return dexPairs
                .Where(p =>
                    p.BaseToken.Symbol.Equals(expectedBaseSymbol, StringComparison.OrdinalIgnoreCase) &&
                    Stablecoins.Contains(p.QuoteToken.Symbol) &&
                    p.Liquidity?.Usd.HasValue == true && p.Liquidity.Usd.Value > MIN_LIQUIDITY_USD &&
                    p.Volume.H24 > MIN_DEX_VOLUME_H24_USD &&
                    p.Volume.M5 > MIN_DEX_VOLUME_M5_USD &&
                    p.Txns.M5.Buys > 10 &&
                    p.Txns.M5.Sells > 10)
                .OrderByDescending(p => p.Liquidity.Usd)
                .FirstOrDefault();
        }

        /// <summary>
        /// Находит лучшую пару к НАтивному АКТИВУ (WETH, WSOL и т.д.) из списка пар DEX.
        /// </summary>
        private static DexPair? FindBestNativePair(List<DexPair> dexPairs, string expectedBaseSymbol)
        {
            var now = DateTimeOffset.UtcNow;
            
            LogInfo($" -> Поиск лучшей мостовой пары (к WETH, WSOL...) для '{expectedBaseSymbol}'...");
            return dexPairs
                .Where(p =>
                    p.BaseToken.Symbol.Equals(expectedBaseSymbol, StringComparison.OrdinalIgnoreCase) &&
                    NativeBridgeAssets.Contains(p.QuoteToken.Symbol) && // Используем новый список
                    p.Liquidity?.Usd.HasValue == true && p.Liquidity.Usd.Value > MIN_LIQUIDITY_USD &&
                    p.Volume.H24 > MIN_DEX_VOLUME_H24_USD &&
                    p.Volume.M5 > MIN_DEX_VOLUME_M5_USD &&
                    p.Txns.M5.Buys > MIN_DEX_BUYS_M5_USD &&
                    p.Txns.M5.Sells > MIN_DEX_BUYS_M5_USD &&
                    (now - DateTimeOffset.FromUnixTimeMilliseconds(p.PairCreatedAt)).TotalDays > MIN_PAIR_AGE_DAYS)
                .OrderByDescending(p => p.Liquidity.Usd)
                .FirstOrDefault();
        }

        /// <summary>
        /// Пытается найти цену "моста" (например, ETH/USDT) в уже загруженных данных с CEX.
        /// </summary>
        private static bool TryGetBridgePrice(string nativeSymbol, AggregatedCexData aggregatedData, out decimal? bridgePriceUsd)
        {
            // Нормализуем символ (WETH -> ETH, WSOL -> SOL)
            string cexSymbol = nativeSymbol.StartsWith("W") ? nativeSymbol.Substring(1) : nativeSymbol;
            string bridgePairSymbol = $"{cexSymbol}/USDT";

            if (aggregatedData.Spot.TryGetValue(bridgePairSymbol, out var prices) && prices.Any())
            {
                // Берем среднюю цену со всех CEX для большей надежности
                bridgePriceUsd = prices.Average(p => p.Price);
                LogInfo($" -> Найдена цена моста '{bridgePairSymbol}': {bridgePriceUsd:G} USD");
                return true;
            }

            bridgePriceUsd = null;
            return false;
        }

        /// <summary>
        /// Сравнивает цены и выводит результат для пар к СТЕЙБЛКОИНАМ.
        /// </summary>
        private static async void  CompareAndLogStablecoinResult(DexPair bestDexPair, List<CexPriceInfo> spotPrices, List<CexPriceInfo> futuresPrices)
        {
            if (!decimal.TryParse(bestDexPair.PriceUsd, NumberStyles.Any, CultureInfo.InvariantCulture, out decimal dexPrice))
            {
                LogWarning($" -> НЕ УДАЛОСЬ распарсить цену DEX '{bestDexPair.PriceUsd}'.");
                return;
            }

            LogInfo($" -> Лучшая пара к стейблкоину: '{bestDexPair.DexId}' ({bestDexPair.QuoteToken.Symbol}). Цена: {dexPrice:G} USD");

            var spotResults = CalculateArbitrageResults(spotPrices, dexPrice);
            var futuresResults = CalculateArbitrageResults(futuresPrices, dexPrice);

            bool opportunityExists = spotResults.Any(r => Math.Abs(r.Difference) > DIFFERENCE_THRESHOLD) ||
                                     futuresResults.Any(r => Math.Abs(r.Difference) > DIFFERENCE_THRESHOLD);

            if (opportunityExists)
            {
                LogSuccessReport(bestDexPair, dexPrice, spotResults, futuresResults);
                await tgService.SendArbitrageAlertAsync(bestDexPair, dexPrice, spotResults, futuresResults);
            }
        }
        
        /// <summary>
        /// Сравнивает цены и выводит результат для пар к НАтивным АКТИВАМ (мостовых пар).
        /// </summary>
        private static async void CompareAndLogNativeResult(DexPair bestNativePair, List<CexPriceInfo> spotPrices, List<CexPriceInfo> futuresPrices, decimal bridgePriceUsd)
        {
            // 'priceNative' в ответе DexScreener - это цена в нативном токене сети (ETH, SOL и т.д.)
            if (!decimal.TryParse(bestNativePair.PriceNative, NumberStyles.Any, CultureInfo.InvariantCulture, out decimal dexPriceInNative))
            {
                LogWarning($" -> НЕ УДАЛОСЬ распарсить нативную цену DEX '{bestNativePair.PriceNative}'.");
                return;
            }

            // Рассчитываем синтетическую цену в USD
            decimal syntheticDexPriceUsd = dexPriceInNative * bridgePriceUsd;

            LogInfo($" -> Лучшая мостовая пара: '{bestNativePair.DexId}' ({bestNativePair.QuoteToken.Symbol}). Синтетическая цена: {syntheticDexPriceUsd:G} USD");

            var spotResults = CalculateArbitrageResults(spotPrices, syntheticDexPriceUsd);
            var futuresResults = CalculateArbitrageResults(futuresPrices, syntheticDexPriceUsd);

            bool opportunityExists = spotResults.Any(r => Math.Abs(r.Difference) > DIFFERENCE_THRESHOLD) ||
                                     futuresResults.Any(r => Math.Abs(r.Difference) > DIFFERENCE_THRESHOLD);

            if (opportunityExists)
            {
                LogSuccessReport(bestNativePair, syntheticDexPriceUsd, spotResults, futuresResults, isBridge: true);
                await tgService.SendArbitrageAlertAsync(bestNativePair, syntheticDexPriceUsd, spotResults, futuresResults);
            }
        }

        /// <summary>
        /// Рассчитывает спред и прибыль для списка цен CEX относительно цены DEX.
        /// </summary>
        private static List<ArbitrageResult> CalculateArbitrageResults(List<CexPriceInfo> cexPrices, decimal dexPrice)
        {
            var results = new List<ArbitrageResult>();
            if (dexPrice <= 0) return results;

            foreach (var priceInfo in cexPrices)
            {
                string baseSymbol = priceInfo.FullSymbol.Split('/').First().Split(':').First();
                decimal adjustedPrice = priceInfo.Price;

                var match = Regex.Match(baseSymbol, @"^(\d+)(\w+)$");
                if (match.Success && decimal.TryParse(match.Groups[1].Value, out var prefixValue) && prefixValue > 0)
                {
                    adjustedPrice /= prefixValue;
                }

                decimal difference = (adjustedPrice - dexPrice) / dexPrice;
                decimal profit = (adjustedPrice - dexPrice) * (TRADE_AMOUNT_USD / (difference > 0 ? adjustedPrice : dexPrice));
                
                results.Add(new ArbitrageResult(priceInfo.Exchange, adjustedPrice, difference, profit, priceInfo.QuoteVolume));
            }
            return results;
        }

        /// <summary>
        /// Генерирует и выводит в консоль финальный отчет.
        /// </summary>
        private static void LogSuccessReport(DexPair dexInfo, decimal dexPrice, List<ArbitrageResult> spotResults, List<ArbitrageResult> futuresResults, bool isBridge = false)
        {
            var allResults = spotResults.Concat(futuresResults);
            if (!allResults.Any()) return;

            var topResult = allResults.OrderByDescending(r => Math.Abs(r.Difference)).First();
            var direction = topResult.Difference > 0 ? "DEX to CEX" : "CEX to DEX";
            var pairType = isBridge ? $" (через {dexInfo.QuoteToken.Symbol})" : "";
            
            Console.ForegroundColor = ConsoleColor.Green;
            Console.WriteLine($" НАЙДЕНА ВОЗМОЖНОСТЬ для {dexInfo.BaseToken.Symbol}{pairType} | Лучший спред: {topResult.Difference:P2} ({topResult.Profit:C0})");
            Console.ResetColor();
            Console.WriteLine($"  - DEX Info: {dexInfo.DexId} на {dexInfo.ChainId}, Цена: {dexPrice,-12} USD, Ликвидность: ${dexInfo.Liquidity.Usd:N0}");
            Console.WriteLine($"  - Направление: {direction}");
            Console.WriteLine($"  - Ссылка на DEX: {dexInfo.Url}");
            Console.WriteLine();

            Action<string, List<ArbitrageResult>> printTable = (title, results) =>
            {
                if (!results.Any()) return;
                Console.WriteLine($"                                     {title}");
                Console.WriteLine($"{"Exchange",-9} {"Spread",-8} {"Profit",-8} {"Price",-12} {"Volume (24h)",-15}");
                foreach (var res in results.OrderByDescending(r => Math.Abs(r.Difference)))
                {
                    if (Math.Abs(res.Difference) > DIFFERENCE_THRESHOLD)
                    {
                        Console.ForegroundColor = ConsoleColor.Cyan;
                        Console.WriteLine($"{res.Exchange,-9} {res.Difference,-8:P2} {res.Profit,-8:C0} {res.Price,-12:G} ${res.Volume,-15:N0}");
                        Console.ResetColor();
                    }
                }
                Console.WriteLine();
            };

            printTable("SPOT", spotResults);
            printTable("FUTURES", futuresResults);
            Console.WriteLine("-----------------------------------------------------------------------------");
        }
        
        // --- Вспомогательные методы логирования ---
        private static void LogInfo(string message) { Console.ResetColor(); Console.WriteLine(message); }
        private static void LogWarning(string message) { Console.ForegroundColor = ConsoleColor.Yellow; Console.WriteLine(message); Console.ResetColor(); }
    }
}