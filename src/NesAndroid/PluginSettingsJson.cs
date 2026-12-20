using System.Text.Json.Serialization;
using NesCore.Systems;

namespace NesAndroid;

/// <summary>The plugin platforms' settings file, serialized without reflection (the app is fully trimmed).</summary>
[JsonSerializable(typeof(PluginSettings))]
sealed partial class PluginSettingsJson : JsonSerializerContext;
