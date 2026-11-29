using System.Globalization;

namespace SubmarinesDashboard;

/// <summary>
/// Converts a submarine exploration destination into the short sector code the ingest
/// contract accepts.
/// </summary>
/// <remarks>
/// The game presents destinations as e.g. "Unidentified Derelict (J)" or
/// "The Wreckage of Discovery I (O)". The parenthesised suffix is the stable, short
/// identifier players already see in the voyage list, so that is what gets reported.
/// Names have no suffix on unusual rows, so the sheet row id is used as a fallback.
/// </remarks>
public static class SectorCode
{
    private const int MaxLength = 16;

    public static string FromDestination(string? destination, byte rowId)
    {
        if (!string.IsNullOrWhiteSpace(destination))
        {
            var text = destination.Trim();
            var open = text.LastIndexOf('(');
            var close = text.LastIndexOf(')');

            if (open >= 0 && close > open + 1)
            {
                var candidate = text[(open + 1)..close].Trim();
                if (IsValid(candidate))
                {
                    return candidate;
                }
            }
        }

        return rowId.ToString(CultureInfo.InvariantCulture);
    }

    public static bool IsValid(string? candidate)
    {
        if (string.IsNullOrEmpty(candidate) || candidate.Length > MaxLength)
        {
            return false;
        }

        foreach (var character in candidate)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character != '-')
            {
                return false;
            }
        }

        return true;
    }
}
