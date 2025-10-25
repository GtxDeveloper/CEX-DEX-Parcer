using Newtonsoft.Json;

namespace Parcer.DexEntities;

public class DexScreenerResponce
{
    [JsonProperty("pairs")]
    public List<DexPair> Pairs { get; set; }
}