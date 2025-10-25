using Newtonsoft.Json;

namespace Parcer.DexEntities.Info;

public class LiquidityInfo
{
    [JsonProperty("usd")]
    public decimal? Usd { get; set; }
}