using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Newtonsoft.Json;

namespace LovePotion;

public enum PhraseSource
{
    Both,
    GameOnly,
    UserOnly
}

public sealed class PhraseEngine
{
    private const int MaxLength = 120;
    private readonly PhraseSource source;
    private readonly Func<int, int> next;
    private readonly List<string> templates = new();

    public string? LoadDiagnostic { get; }

    public PhraseEngine(string configDirectory, PhraseSource source = PhraseSource.Both,
        Func<int, int>? next = null, Func<string, string>? readFile = null)
    {
        this.source = source;
        this.next = next ?? new Random().Next;
        if (source == PhraseSource.GameOnly)
            return;

        var path = Path.Combine(configDirectory, "LovePotion", "phrases.json");
        try
        {
            var json = readFile?.Invoke(path) ?? new UTF8Encoding(false, true).GetString(File.ReadAllBytes(path));
            templates = ReadTemplates(json);
            if (templates.Count == 0)
                LoadDiagnostic = "LovePotion/phrases.json contains no usable phrases.";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or DecoderFallbackException or JsonException)
        {
            LoadDiagnostic = "Could not load LovePotion/phrases.json. Check the file and its UTF-8 JSON syntax.";
        }
    }

    // Null delegates to the game. An empty string requests the game's silent retry.
    public string? Select(string? playerName, string? holderName)
    {
        if (templates.Count == 0)
            return source == PhraseSource.UserOnly ? string.Empty : null;
        var eligible = new List<string>();
        foreach (var template in templates)
        {
            var line = Expand(template, playerName, holderName);
            if (line != null)
                eligible.Add(line);
        }

        if (eligible.Count == 0)
            return source == PhraseSource.UserOnly ? string.Empty : null;
        if (source == PhraseSource.Both && next(2) == 0)
            return null;
        return eligible[next(eligible.Count)];
    }

    private static List<string> ReadTemplates(string json)
    {
        if (json.StartsWith("\uFEFF", StringComparison.Ordinal))
            json = json[1..];
        json = json.TrimEnd();
        using var reader = new JsonTextReader(new StringReader(json))
        {
            DateParseHandling = DateParseHandling.None
        };
        if (!reader.Read() || reader.TokenType != JsonToken.StartArray)
            throw new JsonReaderException("Expected an array.");

        var result = new List<string>();
        while (reader.Read() && reader.TokenType != JsonToken.EndArray)
        {
            if (reader.TokenType is JsonToken.Comment or JsonToken.Undefined or JsonToken.StartConstructor ||
                reader.TokenType == JsonToken.String && reader.QuoteChar != '"')
                throw new JsonReaderException("Expected JSON values.");
            if (reader.TokenType == JsonToken.String && reader.Value is string text &&
                Expand(text, "A", "B") != null)
                result.Add(text);
            reader.Skip();
        }

        if (reader.TokenType != JsonToken.EndArray || reader.Read() ||
            json[..^1].TrimEnd().EndsWith(",", StringComparison.Ordinal))
            throw new JsonReaderException("Expected exactly one complete array.");
        return result;
    }

    private static string? Expand(string template, string? playerName, string? holderName)
    {
        var line = new StringBuilder();
        for (int index = 0; index < template.Length; index++)
        {
            char current = template[index];
            if (current != '{' && current != '}')
            {
                line.Append(current);
            }
            else if (index + 1 < template.Length && template[index + 1] == current)
            {
                line.Append(current);
                index++;
            }
            else
            {
                if (current == '}')
                    return null;
                int end = template.IndexOf('}', index + 1);
                if (end < 0)
                    return null;
                var value = template.Substring(index + 1, end - index - 1) switch
                {
                    "playerName" => playerName,
                    "holderName" => holderName,
                    _ => null
                };
                if (string.IsNullOrWhiteSpace(value))
                    return null;
                line.Append(value);
                index = end;
            }

            if (line.Length > MaxLength)
                return null;
        }

        var expanded = line.ToString();
        if (string.IsNullOrWhiteSpace(expanded) || expanded.TrimStart().StartsWith("/", StringComparison.Ordinal))
            return null;
        foreach (char character in expanded)
        {
            if (char.IsControl(character) || character == '<' || character == '>')
                return null;
        }
        return expanded;
    }
}
