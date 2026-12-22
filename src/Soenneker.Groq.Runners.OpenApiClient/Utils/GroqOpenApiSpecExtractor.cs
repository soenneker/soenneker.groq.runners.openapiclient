using System;
using System.Buffers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Soenneker.Utils.PooledStringBuilders;

namespace Soenneker.Groq.Runners.OpenApiClient.Utils;

/// <summary>Extracts the OpenAPI document embedded in Groq's API reference.</summary>
public static class GroqOpenApiSpecExtractor
{
    /// <summary>Reads the streamed documentation payload and returns its OpenAPI JSON.</summary>
    /// <param name="html">The downloaded API reference HTML.</param>
    /// <returns>The embedded OpenAPI document.</returns>
    /// <exception cref="InvalidOperationException">The page does not contain a valid OpenAPI document.</exception>
    public static string Extract(string html)
    {
        using var payload = new PooledStringBuilder(stackalloc char[512]);
        const string prefix = "self.__next_f.push(";
        const string suffixTag = ")</script>";
        foreach (ValueMatch match in Regex.EnumerateMatches(html, @"self\.__next_f\.push\(\[.*?\]\)</script>", RegexOptions.Singleline))
        {
            using JsonDocument chunk = JsonDocument.Parse(html.AsMemory(match.Index + prefix.Length, match.Length - prefix.Length - suffixTag.Length));
            JsonElement array = chunk.RootElement;
            if (array.GetArrayLength() == 2 && array[0].ValueKind == JsonValueKind.Number &&
                array[0].GetInt32() == 1 && array[1].ValueKind == JsonValueKind.String)
                payload.Append(array[1].GetString());
        }

        ReadOnlySpan<char> text = payload.AsSpan();
        const string marker = "\"openapiSpec\":";
        int start = text.IndexOf(marker, StringComparison.Ordinal);
        if (start >= 0)
        {
            ReadOnlySpan<char> suffix = text[(start + marker.Length)..];
            byte[] buffer = ArrayPool<byte>.Shared.Rent(Encoding.UTF8.GetByteCount(suffix));
            try
            {
                int length = Encoding.UTF8.GetBytes(suffix, buffer);
                var reader = new Utf8JsonReader(buffer.AsSpan(0, length));
                using JsonDocument document = JsonDocument.ParseValue(ref reader);
                JsonElement root = document.RootElement;
                if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("openapi", out JsonElement version) &&
                    version.ValueKind == JsonValueKind.String && root.TryGetProperty("paths", out JsonElement paths) &&
                    paths.ValueKind == JsonValueKind.Object && paths.EnumerateObject().MoveNext())
                    return root.GetRawText();
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }

        throw new InvalidOperationException("Groq API reference did not contain a valid embedded OpenAPI document.");
    }
}
