using Newtonsoft.Json;
using Parcer.DexEntities.Info;

namespace Parcer.DexEntities;

public class DexPair
{
    [JsonProperty("chainId")]
    public string ChainId { get; set; }

    [JsonProperty("dexId")]
    public string DexId { get; set; }

    [JsonProperty("url")]
    public string Url { get; set; }

    [JsonProperty("priceUsd")]
    public string PriceUsd { get; set; }
    
    [JsonProperty("priceNative")]
    public string PriceNative { get; set; }

    [JsonProperty("liquidity")]
    public LiquidityInfo Liquidity { get; set; }
    
    [JsonProperty("baseToken")]
    public TokenInfo BaseToken { get; set; }
    
    [JsonProperty("quoteToken")]
    public TokenInfo QuoteToken { get; set; }
    
    [JsonProperty("volume")]
    public VolumeInfo Volume { get; set; }
    
    [JsonProperty("txns")]
    public TxnsInfo Txns { get; set; }
    
    [JsonProperty("pairCreatedAt")]
    public long PairCreatedAt { get; set; }
    
}