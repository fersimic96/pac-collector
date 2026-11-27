using System.Text.Json.Serialization;

namespace PacCollector.Domain.Config;

[JsonConverter(typeof(JsonStringEnumConverter<HotFolderFormat>))]
public enum HotFolderFormat
{
    LimsEthernet,
    CsvAll,
    Csv,
}
