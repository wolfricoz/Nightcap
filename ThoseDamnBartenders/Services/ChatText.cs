using System;
using System.Collections.Generic;
using System.Text;

namespace ThoseDamnBartenders.Services;

/// <summary>
/// The pure text handling behind <see cref="ChatSender"/>: sanitising and splitting.
///
/// Kept free of any Dalamud dependency so the byte-budget arithmetic — which has enough edge
/// cases to be worth pinning down — can be exercised outside the game.
/// </summary>
public static class ChatText
{
    /// <summary>The game rejects chat entries longer than this many UTF-8 bytes.</summary>
    public const int MaxMessageBytes = 500;

    /// <summary>
    /// Strips anything that has no business in a chat line: newlines, tabs and other control
    /// characters, which are what actually cause malformed chat entries.
    /// </summary>
    public static string Sanitise(string text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;

        var sb = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (c is '\r' or '\n' or '\t')
            {
                sb.Append(' ');
                continue;
            }

            if (char.IsControl(c)) continue;

            sb.Append(c);
        }

        return sb.ToString().Trim();
    }

    /// <summary>
    /// Splits a body that would exceed the game's limit into several messages, breaking on word
    /// boundaries and numbering the parts.
    ///
    /// The prefix counts against every part's budget because it is repeated on each one, and the
    /// "(1/9) " marker is reserved up front so that adding it cannot push a part back over.
    /// </summary>
    public static List<string> WrapBody(string prefix, string body)
    {
        var result = new List<string>();

        body = Sanitise(body);
        if (body.Length == 0) return result;

        var prefixBytes = Encoding.UTF8.GetByteCount(prefix.Trim());
        var separator = prefix.Trim().Length > 0 ? 1 : 0;

        // What one unsplit message may occupy.
        var singleBudget = MaxMessageBytes - prefixBytes - separator;

        if (singleBudget <= 0 || Encoding.UTF8.GetByteCount(body) <= singleBudget)
        {
            result.Add(body);
            return result;
        }

        const int markerAllowance = 6; // "(1/9) "
        var budget = singleBudget - markerAllowance;

        if (budget <= 8)
        {
            // No sensible way to split against a budget this small; hand it back whole and let
            // validation refuse it rather than emitting nonsense.
            result.Add(body);
            return result;
        }

        var current = new StringBuilder();

        foreach (var word in body.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = current.Length == 0 ? word : $"{current} {word}";

            if (Encoding.UTF8.GetByteCount(candidate) <= budget)
            {
                current.Clear().Append(candidate);
                continue;
            }

            if (current.Length > 0)
            {
                result.Add(current.ToString());
                current.Clear();
            }

            // A single word longer than the budget has to be cut mid-word.
            if (Encoding.UTF8.GetByteCount(word) > budget)
            {
                var chunks = HardSplit(word, budget);
                for (var i = 0; i < chunks.Count - 1; i++)
                    result.Add(chunks[i]);

                // Carry the tail forward so the next word can join it.
                if (chunks.Count > 0)
                    current.Append(chunks[^1]);
            }
            else
            {
                current.Append(word);
            }
        }

        if (current.Length > 0)
            result.Add(current.ToString());

        if (result.Count <= 1) return result;

        for (var i = 0; i < result.Count; i++)
            result[i] = $"({i + 1}/{result.Count}) {result[i]}";

        return result;
    }

    /// <summary>Cuts an over-long word into budget-sized pieces without splitting a UTF-8 character.</summary>
    private static List<string> HardSplit(string word, int budget)
    {
        var chunks = new List<string>();
        var sb = new StringBuilder();
        var bytes = 0;

        foreach (var c in word)
        {
            var size = Encoding.UTF8.GetByteCount(c.ToString());

            if (bytes + size > budget && sb.Length > 0)
            {
                chunks.Add(sb.ToString());
                sb.Clear();
                bytes = 0;
            }

            sb.Append(c);
            bytes += size;
        }

        if (sb.Length > 0)
            chunks.Add(sb.ToString());

        return chunks;
    }

    /// <summary>True when a composed line fits inside the game's limit.</summary>
    public static bool Fits(string line) => Encoding.UTF8.GetByteCount(line) <= MaxMessageBytes;
}
