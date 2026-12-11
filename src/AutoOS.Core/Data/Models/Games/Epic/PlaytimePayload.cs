using System.Text.Json.Serialization;

namespace AutoOS.Core.Data.Models.Games.Epic;

public sealed record PlaytimePayload(
	[property: JsonPropertyName("machineId")] string MachineId,
	[property: JsonPropertyName("artifactId")] string ArtifactId,
	[property: JsonPropertyName("startTime")] string StartTime,
	[property: JsonPropertyName("endTime")] string EndTime,
	[property: JsonPropertyName("startSegment")] bool StartSegment,
	[property: JsonPropertyName("endSegment")] bool EndSegment);

[JsonSerializable(typeof(PlaytimePayload))]
public sealed partial class PlaytimeJsonContext : JsonSerializerContext;
