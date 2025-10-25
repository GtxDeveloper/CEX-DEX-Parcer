using System.Text;
using Parcer.DexEntities;
using Parcer.Models;
using Telegram.Bot;
using Telegram.Bot.Types.Enums;

namespace Parcer.Services;

public class TelegramNotificationService
    {
        private readonly ITelegramBotClient _botClient;
        private readonly string _channelId;

        /// <summary>
        /// Инициализирует сервис с токеном бота и ID канала.
        /// </summary>
        /// <param name="botToken">API токен вашего бота.</param>
        /// <param name="channelId">ID вашего канала (например, "-100123456789").</param>
        public TelegramNotificationService(string botToken, string channelId)
        {
            if (string.IsNullOrWhiteSpace(botToken) || string.IsNullOrWhiteSpace(channelId))
            {
                throw new ArgumentException("Bot Token and Channel ID must be provided.");
            }
            _botClient = new TelegramBotClient(botToken);
            _channelId = channelId;
        }

        /// <summary>
        /// Форматирует и отправляет сообщение об арбитражной возможности в Telegram.
        /// </summary>
        public async Task SendArbitrageAlertAsync(DexPair dexInfo, decimal dexPrice, List<ArbitrageResult> spotResults, List<ArbitrageResult> futuresResults, bool isBridge = false)
        {
            var messageBuilder = new StringBuilder();
            
            var allResults = spotResults.Concat(futuresResults).ToList();
            if (!allResults.Any()) return;

            var topResult = allResults.OrderByDescending(r => Math.Abs(r.Difference)).First();
            var direction = topResult.Difference > 0 ? "DEX ➞ CEX" : "CEX ➞ DEX";
            var pairType = isBridge ? $" (через {EscapeMarkdown(dexInfo.QuoteToken.Symbol)})" : "";
            
            // --- Собираем заголовок ---
            messageBuilder.AppendLine($"*FIND SPREAD*");
            messageBuilder.AppendLine($"*{EscapeMarkdown(dexInfo.BaseToken.Symbol)}{pairType} | Spread: {topResult.Difference:P2} ({topResult.Profit:C0})*");
            messageBuilder.AppendLine(); // Пустая строка для отступа
            messageBuilder.AppendLine($"*DEX Info:* {EscapeMarkdown(dexInfo.DexId)} на {EscapeMarkdown(dexInfo.ChainId)}");
            messageBuilder.AppendLine($"*Price:* {dexPrice,-12} USD, *Liquidity:* ${dexInfo.Liquidity.Usd:N0}");
            messageBuilder.AppendLine($"*Direction:* {EscapeMarkdown(direction)}");
            messageBuilder.AppendLine($"[Link to DEX]({dexInfo.Url})");
            messageBuilder.AppendLine();

            // --- Функция для создания таблиц ---
            // Используем моноширинный шрифт (```) для сохранения форматирования.
            Action<string, List<ArbitrageResult>> appendTable = (title, results) =>
            {
                var filteredResults = results
                    .Where(r => Math.Abs(r.Difference) > ArbitrageFinderService.DIFFERENCE_THRESHOLD) // Константа из вашего основного класса
                    .OrderByDescending(r => Math.Abs(r.Difference))
                    .ToList();

                if (!filteredResults.Any()) return;

                messageBuilder.AppendLine($"*{title.ToUpper()}*");
                messageBuilder.AppendLine("```"); // Начало блока моноширинного текста
                messageBuilder.AppendLine($"{"Exchange",-9} {"Spread",-8} {"Profit",-8} {"Price",-12} {"Volume(24h)",-15}");
                messageBuilder.AppendLine("--------- -------- -------- ------------ ---------------"); // Разделитель
                foreach (var res in filteredResults)
                {
                    messageBuilder.AppendLine($"{EscapeMarkdown(res.Exchange),-9} {res.Difference,-8:P1} {res.Profit,-8:C0} {res.Price,-12:G} ${res.Volume,-15:N0}");
                }
                messageBuilder.AppendLine("```"); // Конец блока
                messageBuilder.AppendLine();
            };

            // --- Добавляем таблицы в сообщение ---
            appendTable("SPOT", spotResults);
            appendTable("FUTURES", futuresResults);

            // --- Отправляем сообщение ---
            try
            {
                await _botClient.SendMessage(
                    chatId: _channelId,
                    text: messageBuilder.ToString(),
                    parseMode: ParseMode.Markdown // Указываем, что используем Markdown
                );
                Console.WriteLine(" Сообщение успешно отправлено в Telegram.");
            }
            catch (Exception ex)
            {
                Console.ForegroundColor = ConsoleColor.Red;
                Console.WriteLine($" Ошибка отправки сообщения в Telegram: {ex.Message}");
                Console.ResetColor();
            }
        }

        /// <summary>
        /// Экранирует специальные символы для Telegram Markdown.
        /// Важно для символов, которые могут содержать '_', '*', '`', '['.
        /// </summary>
        private string EscapeMarkdown(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            // Telegram использует Markdown V1 (ParseMode.Markdown), где нужно экранировать меньше символов.
            return text.Replace("_", "\\_").Replace("*", "\\*").Replace("`", "\\`").Replace("[", "\\[");
        }
    }