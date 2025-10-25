using Newtonsoft.Json;

namespace Parcer.DexEntities.Info;

public class TxnsInfo
{
    [JsonProperty("m5")]
    public Txns M5{ get; set; }
    [JsonProperty("h1")]
    public Txns H1{ get; set; }
    [JsonProperty("h6")]
    public Txns H6{ get; set; }
    [JsonProperty("h24")]
    public Txns H24{ get; set; }
}

public class Txns
{
    [JsonProperty("buys")]
    public int Buys { get; set; }
    [JsonProperty("sells")]
    public int Sells { get; set; }
}