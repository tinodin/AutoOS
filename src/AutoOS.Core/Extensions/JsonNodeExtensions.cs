using System.Globalization;
using System.Text.Json.Nodes;

namespace AutoOS.Core.Extensions;

internal static class JsonNodeExtensions
{
	internal static long? ReadLong(this JsonNode? node)
	{
		if (node is not JsonValue value)
		{
			return null;
		}

		if (value.TryGetValue(out long number))
		{
			return number;
		}

		if (value.TryGetValue(out double floatingPoint))
		{
			return (long)floatingPoint;
		}

		return value.TryGetValue(out string? text) && long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsed)
			? parsed
			: null;
	}

	internal static int? ReadInt(this JsonNode? node)
	{
		long? value = node.ReadLong();

		return value.HasValue ? (int)value.Value : null;
	}

	internal static bool? ReadBool(this JsonNode? node)
	{
		if (node is not JsonValue value)
		{
			return null;
		}

		if (value.TryGetValue(out bool result))
		{
			return result;
		}

		return value.TryGetValue(out string? text) && bool.TryParse(text, out bool parsed) ? parsed : null;
	}

	internal static string? ReadString(this JsonNode? node)
	{
		if (node is not JsonValue value)
		{
			return null;
		}

		return value.TryGetValue(out string? text) ? text : null;
	}
}
