using System.Text.RegularExpressions;

namespace MobileCRM.Services.Meta;

/// <summary>
/// Best-effort, regex-only extraction of lead fields from free-text Messenger
/// messages (Skills/meta.md decision #8 — no AI). Handles the common
/// "Name: Juan / Number: 0917... / Company: ABC" lead-form style as well as a
/// bare email or PH-style phone number anywhere in the text.
/// </summary>
public static class MetaLeadParser
{
    public sealed class ParsedLead
    {
        public string? FirstName { get; init; }
        public string? LastName { get; init; }
        public string? Phone { get; init; }
        public string? CompanyName { get; init; }
        public string? Email { get; init; }
        public string? Project { get; init; }

        public bool HasAny =>
            !string.IsNullOrWhiteSpace(FirstName) ||
            !string.IsNullOrWhiteSpace(Phone) ||
            !string.IsNullOrWhiteSpace(CompanyName) ||
            !string.IsNullOrWhiteSpace(Email) ||
            !string.IsNullOrWhiteSpace(Project);

        /// <summary>
        /// True when the customer has filled the lead form enough to create a
        /// Contact + Deal: a <see cref="Project"/> name AND at least one contact
        /// method (phone or email). The display name comes from Facebook, so it
        /// is not required here. Until this is true the chat is mirrored only —
        /// no Person/Opportunity is created. See META_HANDOFF.md "lead-form gate".
        /// </summary>
        public bool IsQualifiedLead =>
            !string.IsNullOrWhiteSpace(Project) &&
            (!string.IsNullOrWhiteSpace(Phone) || !string.IsNullOrWhiteSpace(Email));
    }

    private static readonly RegexOptions Opts =
        RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant;

    private static readonly Regex EmailRx =
        new(@"[A-Z0-9._%+\-]+@[A-Z0-9.\-]+\.[A-Z]{2,}", Opts);

    // Labeled value: "label : value" up to end of line. Lenient on extra words
    // in the label so the real Luftcrete form ("Complete Name/ Company Name:")
    // still matches, not just a bare "Name:".
    private static readonly Regex NameRx =
        new(@"^\s*(?:complete\s+)?name\b[^:\n]*[:\-]\s*(?<v>.+)$", Opts);
    private static readonly Regex CompanyRx =
        new(@"^\s*(?:company(?:\s*name)?|business|organization|org)\s*[:\-]\s*(?<v>.+)$", Opts);
    private static readonly Regex PhoneLabeledRx =
        new(@"(?:number|phone|mobile|contact|tel|cell|cp)\s*(?:no\.?|number|#)?\s*[:\-]?\s*(?<v>[+()\d][\d\-\s()]{6,})", Opts);
    // Fallback: a PH-style number anywhere (09xxxxxxxxx or +639xxxxxxxxx).
    private static readonly Regex PhoneBareRx =
        new(@"(?<v>(?:\+?63|0)9\d{2}[\-\s]?\d{3}[\-\s]?\d{4})", Opts);
    // Project / inquiry the customer is asking about — the deal subject. Lenient
    // on the label so Luftcrete's "Project Type & Location:" matches, not just
    // a bare "Project:".
    private static readonly Regex ProjectRx =
        new(@"^\s*(?:project|proyekto)\b[^:\n]*[:\-]\s*(?<v>.+)$", Opts);

    public static ParsedLead Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return new ParsedLead();

        string? email = EmailRx.Match(text) is { Success: true } em ? em.Value.Trim() : null;
        string? company = FirstGroup(CompanyRx, text);
        string? project = FirstGroup(ProjectRx, text);
        string? phone = NormalizePhone(FirstGroup(PhoneLabeledRx, text) ?? FirstGroup(PhoneBareRx, text));

        string? first = null, last = null;
        var rawName = FirstGroup(NameRx, text);
        if (!string.IsNullOrWhiteSpace(rawName))
            (first, last) = SplitName(rawName);

        return new ParsedLead
        {
            FirstName = first,
            LastName = last,
            Phone = phone,
            CompanyName = company,
            Email = email,
            Project = project
        };
    }

    /// <summary>Split a full name into first / last on the first whitespace.</summary>
    public static (string? First, string? Last) SplitName(string? fullName)
    {
        if (string.IsNullOrWhiteSpace(fullName)) return (null, null);
        var trimmed = fullName.Trim();
        var sp = trimmed.IndexOf(' ');
        if (sp < 0) return (trimmed, null);
        return (trimmed[..sp].Trim(), trimmed[(sp + 1)..].Trim());
    }

    private static string? FirstGroup(Regex rx, string text)
    {
        var m = rx.Match(text);
        if (!m.Success) return null;
        var v = m.Groups["v"].Value.Trim();
        return string.IsNullOrWhiteSpace(v) ? null : v;
    }

    private static string? NormalizePhone(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var keepPlus = raw.TrimStart().StartsWith("+");
        var digits = new string(raw.Where(char.IsDigit).ToArray());
        if (digits.Length < 7) return null;
        var result = (keepPlus ? "+" : "") + digits;
        return result.Length > 30 ? result[..30] : result;
    }
}
