using System.Net.Http.Headers;
using System.Text.RegularExpressions;

namespace Steadyprint;

/// <summary>A PDF, and for <c>ua-1</c> and <c>ua-2</c> what the HTML lacks for it.</summary>
/// <param name="Pdf">The file.</param>
/// <param name="Accessibility">What the HTML lacks; nothing for another kind of PDF.</param>
public sealed record RenderResult(byte[] Pdf, Accessibility? Accessibility);

/// <summary>One thing the HTML lacks for an accessible PDF.</summary>
/// <param name="Check"><c>language</c>, <c>title</c>, <c>alt</c>, <c>headings</c>, <c>tables</c> or <c>links</c>.</param>
/// <param name="Count">How many were found.</param>
/// <param name="Places">Which ones, counted from 1 among their kind; at most 20. Empty when it is about the whole document.</param>
public sealed record Finding(string Check, int Count, IReadOnlyList<int> Places);

/// <summary>What the HTML lacks for an accessible PDF.</summary>
/// <param name="Verdict"><c>failed</c>: PDF/UA requires it. <c>check</c>: valid, but a reader misses something. <c>passed</c>: nothing was found.</param>
/// <param name="Findings">What was found.</param>
public sealed partial record Accessibility(string Verdict, IReadOnlyList<Finding> Findings)
{
    /// <summary>Reads the two headers, as in <c>alt=3 (2, 5, 9); tables=1 (4)</c>.</summary>
    internal static Accessibility? FromHeaders(HttpResponseHeaders headers)
    {
        if (!headers.TryGetValues("X-Accessibility", out var verdict))
        {
            return null;
        }
        var text = headers.TryGetValues("X-Accessibility-Findings", out var found) ? string.Join(", ", found) : "";
        var findings = FindingPattern().Matches(text).Select(match => new Finding(
            match.Groups[1].Value,
            int.Parse(match.Groups[2].Value),
            NumberPattern().Matches(match.Groups[3].Value).Select(place => int.Parse(place.Value)).ToArray()));
        return new Accessibility(verdict.First(), findings.ToArray());
    }

    [GeneratedRegex(@"([a-z]+)=([0-9]+)(?: \(([^)]*)\))?")]
    private static partial Regex FindingPattern();

    [GeneratedRegex("[0-9]+")]
    private static partial Regex NumberPattern();
}

/// <summary>An answer of the API that is not a PDF.</summary>
public sealed class SteadyprintException : Exception
{
    /// <summary>An answer with a status, what the API said, and what the HTML lacks.</summary>
    public SteadyprintException(int status, string message, Accessibility? accessibility = null) : base($"{status}: {message}")
    {
        Status = status;
        Accessibility = accessibility;
    }

    /// <summary>The HTTP status.</summary>
    public int Status { get; }

    /// <summary>What the HTML lacks, for a strict render that was refused.</summary>
    public Accessibility? Accessibility { get; }
}
