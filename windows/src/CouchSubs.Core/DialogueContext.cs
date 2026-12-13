// SPDX-License-Identifier: AGPL-3.0-only
using System.Text.RegularExpressions;

namespace CouchSubs.Core;

/// <summary>Bounded, session-local dialogue context; called in capture order.</summary>
public sealed class DialogueContext
{
    private readonly Queue<string> recent = new();
    private long lastTick;
    private string lastResult = "";
    private static readonly Regex Medical = new(@"\b(?:insulin|injection|injections|syringe|diabetes)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Other = new(@"\b(?:gun|guns|bullet|bullets|camera|photo|photograph|whiskey|vodka|tequila|basketball)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Ambiguous = new(@"\b(?:need|needs|needed|give|gave|get|got|take|took)\s+(?:me\s+|him\s+|her\s+)?(?:a|another|one|two|three|the|my|your|his|her)\s+(?<shot>shots?)\s*[.!?]?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public string Observe(string source, long tick)
    {
        if (recent.Count > 0 && (tick < lastTick || tick - lastTick > 12000)) Reset();
        if (string.IsNullOrWhiteSpace(source) || source.Length > 512) return source;
        if (recent.Count > 0 && string.Equals(recent.Last(), source, StringComparison.Ordinal)) return lastResult;
        var result = source;
        if (!Other.IsMatch(source) && recent.Reverse().Take(2).Any(s => Medical.IsMatch(s)) &&
            !recent.Reverse().Take(2).Any(s => Other.IsMatch(s)))
            result = Ambiguous.Replace(source, m => m.Value.Remove(m.Groups["shot"].Index - m.Index, m.Groups["shot"].Length)
                .Insert(m.Groups["shot"].Index - m.Index, m.Groups["shot"].Value.EndsWith("s", StringComparison.OrdinalIgnoreCase) ? "injections" : "injection").Replace(" a injection", " an injection", StringComparison.OrdinalIgnoreCase));
        recent.Enqueue(source);
        if (recent.Count > 5) recent.Dequeue();
        lastTick = tick;
        return lastResult = result;
    }

    public void Reset() { recent.Clear(); lastTick = 0; lastResult = ""; }
}
