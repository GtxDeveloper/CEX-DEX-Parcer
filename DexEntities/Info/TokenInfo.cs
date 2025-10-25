using Newtonsoft.Json;

namespace Parcer.DexEntities.Info;

public class TokenInfo
{
    [JsonProperty("symbol")]
    public string Symbol { get; set; }
}