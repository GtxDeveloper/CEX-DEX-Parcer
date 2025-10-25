using Newtonsoft.Json;
using Parcer.DexEntities;

namespace Parcer.Services;

public class DexScreenerService
{
    private static readonly HttpClient httpClient = new HttpClient();

    public async Task<List<DexPair>> GetDexPairsAsync(string baseSymbol)
    {
        // Ищем только по базовому символу для получения всех пар (с USDT, USDC и т.д.)
        string requestUrl = $"https://api.dexscreener.com/latest/dex/search?q={baseSymbol}";

        try
        {
            var response = await httpClient.GetAsync(requestUrl);
            if (response.IsSuccessStatusCode)
            {
                string jsonContent = await response.Content.ReadAsStringAsync();
                var dexData = JsonConvert.DeserializeObject<DexScreenerResponce>(jsonContent);
                return dexData?.Pairs ?? new List<DexPair>();
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Error] DexScreener request for {baseSymbol} failed: {ex.Message}");
        }
        return new List<DexPair>();
    }
}

