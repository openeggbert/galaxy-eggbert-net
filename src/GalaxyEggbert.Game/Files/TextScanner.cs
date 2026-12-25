using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace GalaxyEggbert.Game;

/// <summary>Reads a text by words, as the C++ stream's >> does: every reader skips the space before it and says whether the
/// value was there.</summary>
public sealed class TextScanner(string text)
{
    private int at_;

    public int Position => at_;
    public bool AtEnd => at_ >= text.Length;

    private static bool IsSpace(char c) => c is ' ' or '\t' or '\n' or '\r' or '\v' or '\f';

    public void SkipSpace()
    {
        while (at_ < text.Length && IsSpace(text[at_])) ++at_;
    }

    /// <summary>The next character that is no space, without reading it; 0 at the end.</summary>
    public char Peek()
    {
        SkipSpace();
        return AtEnd ? '\0' : text[at_];
    }

    public bool Word(out string word)
    {
        SkipSpace();
        int start = at_;
        while (at_ < text.Length && !IsSpace(text[at_])) ++at_;
        word = text[start..at_];
        return word.Length != 0;
    }

    /// <summary>std::quoted: a text in quotes with \" and \\, or a word.</summary>
    public bool Quoted(out string value)
    {
        SkipSpace();
        if (AtEnd || text[at_] != '"') return Word(out value);
        var result = new StringBuilder();
        for (++at_; at_ < text.Length; ++at_)
        {
            char c = text[at_];
            if (c == '"')
            {
                ++at_;
                value = result.ToString();
                return true;
            }
            if (c == '\\' && ++at_ < text.Length) c = text[at_];
            result.Append(c);
        }
        value = "";
        return false;
    }

    private ReadOnlySpan<char> Digits(bool sign)
    {
        SkipSpace();
        int start = at_;
        if (sign && at_ < text.Length && text[at_] is '-' or '+') ++at_;
        while (at_ < text.Length && char.IsAsciiDigit(text[at_])) ++at_;
        return text.AsSpan(start, at_ - start);
    }

    public bool Int(out int value) => int.TryParse(Digits(true), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);
    public bool UInt(out uint value) => uint.TryParse(Digits(false), NumberStyles.None, CultureInfo.InvariantCulture, out value);
    public bool ULong(out ulong value) => ulong.TryParse(Digits(false), NumberStyles.None, CultureInfo.InvariantCulture, out value);

    public bool Bool(out bool value)
    {
        bool ok = Int(out int number) && number is 0 or 1;
        value = number == 1;
        return ok;
    }

    public bool Float(out float value)
    {
        SkipSpace();
        int start = at_;
        if (at_ < text.Length && text[at_] is '-' or '+') ++at_;
        while (at_ < text.Length && (char.IsAsciiDigit(text[at_]) || text[at_] == '.')) ++at_;
        if (at_ > start && at_ < text.Length && text[at_] is 'e' or 'E')
        {
            ++at_;
            if (at_ < text.Length && text[at_] is '-' or '+') ++at_;
            while (at_ < text.Length && char.IsAsciiDigit(text[at_])) ++at_;
        }
        return float.TryParse(text.AsSpan(start, at_ - start), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    public string Rest()
    {
        SkipSpace();
        string rest = text[at_..];
        at_ = text.Length;
        return rest;
    }
}

/// <summary>The files' texts are bytes in the original: here a char is one byte (Latin-1), so that lengths, hashes and what
/// cannot be read as text stay the same.</summary>
public static class ByteText
{
    public static string FromUtf8(string text) => Encoding.Latin1.GetString(Encoding.UTF8.GetBytes(text));
    public static string ToUtf8(string bytes) => Encoding.UTF8.GetString(Encoding.Latin1.GetBytes(bytes));

    /// <summary>std::quoted for writing.</summary>
    public static string Quote(string text) => "\"" + text.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

    public static string? Read(string path)
    {
        try
        {
            return File.Exists(path) ? Encoding.Latin1.GetString(File.ReadAllBytes(path)) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Whole or not at all: written beside and renamed.</summary>
    public static bool Write(string path, string bytes)
    {
        string temporary = path + ".tmp";
        try
        {
            if (Path.GetDirectoryName(path) is { Length: > 0 } folder) Directory.CreateDirectory(folder);
            File.WriteAllBytes(temporary, Encoding.Latin1.GetBytes(bytes));
            File.Move(temporary, path, true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Remove(temporary);
            return false;
        }
    }

    public static bool Remove(string path)
    {
        try
        {
            if (!File.Exists(path)) return false;
            File.Delete(path);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
