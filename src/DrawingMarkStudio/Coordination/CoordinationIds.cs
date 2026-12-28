using System.Text.RegularExpressions;

namespace DrawingMarkStudio.Coordination;

public static class CoordinationIds
{
    public static List<long> Parse(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return new();
        var plain = Regex.IsMatch(raw, @"^[\s\d,;，；、]+$");
        var text = plain ? raw : System.Net.WebUtility.HtmlDecode(Regex.Replace(raw, "<[^>]*>", " "));
        var pattern = plain ? @"\d+" : @"(?:\b(?:element\s*|revit\s*)?id\b|构件\s*ID|元素\s*ID)\s*[:：=#-]?\s*(\d+)\b";
        return Regex.Matches(text, pattern, RegexOptions.IgnoreCase).Cast<Match>()
            .Select(m => long.TryParse(m.Groups[plain ? 0 : 1].Value, out var id) ? id : 0)
            .Where(id => id > 0).Distinct().ToList();
    }
}
