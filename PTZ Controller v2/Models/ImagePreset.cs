using SQLite;
using System.Text.Json.Serialization;

namespace PTZ_Controller_v2.Models;

public class ImagePreset
{
    [PrimaryKey]
    public string Name { get; set; } = string.Empty;

    public string SettingsJson { get; set; } = string.Empty;
}

[JsonSerializable(typeof(CameraSettings))]
internal partial class ImagePresetJsonContext : JsonSerializerContext
{
}
