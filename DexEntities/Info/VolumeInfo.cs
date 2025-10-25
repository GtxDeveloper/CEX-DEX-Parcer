using Newtonsoft.Json;

namespace Parcer.DexEntities.Info;

public class VolumeInfo
{
    [JsonProperty("h24")]
    public double H24 { get; set; }
    [JsonProperty("h6")]
    public double H6 { get; set; }
    [JsonProperty("h1")]
    public double H1 { get; set; }
    [JsonProperty("m5")]
    public double M5 { get; set; }
}