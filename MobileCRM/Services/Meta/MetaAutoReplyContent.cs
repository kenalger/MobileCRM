namespace MobileCRM.Services.Meta;

/// <summary>
/// Luftcrete Messenger auto-reply copy: the lead-capture prompt, the
/// confirmation, and the Level-1 FAQ map. Seeded from
/// "Luftcrete Philippines — FB Messenger FAQ v1.pdf". Edit here to change wording.
///
/// Items still marked [NEEDS INPUT] in that doc (exact SRP/prices, delivery
/// rates, Viber #) intentionally have NO FAQ entry — those questions fall
/// through to the lead-capture prompt instead of guessing.
/// </summary>
public static class MetaAutoReplyContent
{
    /// <summary>The numbered business-details the customer is asked to send.</summary>
    private const string DetailsList =
        "1. Complete Name / Company Name\n" +
        "2. Contact Number / Email\n" +
        "3. Project Type & Location";

    /// <summary>The business-details ask every reply funnels into.</summary>
    public const string Cta =
        "To connect you with a Luftcrete engineer, kindly send your business details:\n" + DetailsList;

    /// <summary>Short offer appended to FAQ/prompt replies so the customer can
    /// ask for a human. A "yes"-style reply (or an explicit request — see
    /// <see cref="WantsHuman"/>) routes the thread to a person via <see cref="Handoff"/>.</summary>
    public const string TalkToPersonOffer =
        "Would you like to talk to one of our Luftcrete engineers? Just reply YES and we'll connect you. 🙂";

    /// <summary>First-touch / generic prompt. {name} is blank-safe.</summary>
    public static string Prompt(string? name) =>
        $"Hi{Space(name)}! 👋 Welcome to Luftcrete Philippines — the Philippines' first and original " +
        "Autoclaved Lightweight Concrete (ALC) wall panels with built-in double mesh rebar.\n\n" +
        $"{Cta}\n\n{TalkToPersonOffer}\n\nThanks! Looking forward to working with you. 🙂";

    /// <summary>Sent once the lead form is filled (deal opened).</summary>
    public static string Confirmation(string? name) =>
        $"Hi{Space(name)}! Thank you for the details. ✅ Your inquiry has now been forwarded to our " +
        "in-house Luftcrete Engineer — kindly standby for a call or message on the number you provided. 🙏";

    /// <summary>Sent when the customer asks to talk to a person. Acknowledges the
    /// hand-off and collects details so the engineer can pick up right away. After
    /// this the bot stays silent (the thread is handed to a human).</summary>
    public static string Handoff(string? name) =>
        $"Sure{Space(name)}! 🙏 I'll connect you with one of our Luftcrete engineers. " +
        "So they can assist you right away, kindly send:\n" + DetailsList;

    /// <summary>Level-1 FAQ: first entry whose keyword appears in the message wins.</summary>
    private static readonly (string[] Keywords, string Answer)[] Faq =
    {
        (new[] { "what is aac", "what is alc", "is this legit", "autoclaved", "lightweight concrete", "ano ang aac", "ano to" },
            "Luftcrete Philippines is the country's first & original lightweight concrete wall panel with built-in double mesh rebar. AAC/ALC (Autoclaved Lightweight Concrete) is a globally trusted, eco-friendly building technology for interior and exterior walls — fully certified for fire, sound, and seismic resistance."),
        (new[] { "product", "panel", "sizes", "mega", "flexi", "what panels", "thickness" },
            "We have 2 series designed to fit your needs:\n\n" +
            "MEGA ALC Panels (3m × 0.6m):\n" +
            "• Mega 3 — 75mm\n• Mega 4 — 100mm\n• Mega 5 — 125mm\n• Mega 6 — 150mm\n\n" +
            "FLEXI ALC Panels (2.44m × 0.6m):\n" +
            "• Flexi 3 — 75mm\n• Flexi 4 — 100mm\n• Flexi 5 — 125mm\n• Flexi 6 — 150mm"),
        (new[] { "location", "office", "showroom", "address", "warehouse", "saan kayo", "branch" },
            "Manila Office/Warehouse: Unit 2A 9003A, Brgy. Batia, Bocaue, Bulacan 1113.\nCebu: FLC Center, Hernan Cortez St., Mandaue City. Warehouse: Zone 7 Birds of Paradise, Canduman, Mandaue City, Cebu 6014.\nOur Manila warehouse serves Luzon; Cebu serves Visayas & Mindanao."),
        (new[] { "payment", "terms", "down payment", "downpayment", "installment", "bank transfer", "cash" },
            "We require a 30% down payment upon ordering, and full payment before delivery."),
        (new[] { "lead time", "how long", "delivery time", "kailan", "when can", "stock" },
            "Standard delivery takes about 1 week if stocks are available. If items are out of stock, lead time is at least 60 days."),
        (new[] { "install", "installer", "installation", "kabit" },
            "We offer certified installation via our accredited installers, plus complimentary on-site training for your existing workers."),
        (new[] { "moq", "minimum order", "minimum", "bulk", "how many" },
            "There's no minimum order — but bulk orders get a discount. If you're unsure of quantity, just send your wall area and we'll compute it for you."),
        (new[] { "deliver to", "ship to", "serve", "available in", "provinces", "area" },
            "We have partner logistics for Luzon, Visayas & Mindanao (and we can work with your preferred logistics too). We already serve provinces like Samar, Iloilo, Batangas, and South Cotabato."),
        (new[] { "spec", "technical", "fire rating", "load", "wind", "data sheet", "catalog", "brochure" },
            "We'd be happy to send you our complete technical data sheet and product catalog (fire rating, load, wind resistance, weight per panel)! " +
            "Kindly share your email address (or Viber number) so our team can send the PDF directly to you."),
    };

    /// <summary>Returns the FAQ answer for the first matching keyword, else null.</summary>
    public static string? MatchFaq(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var t = text.ToLowerInvariant();
        foreach (var (keywords, answer) in Faq)
            if (keywords.Any(k => t.Contains(k)))
                return answer;
        return null;
    }

    /// <summary>An explicit request to reach a human, in EN or TL.</summary>
    private static readonly string[] HumanKeywords =
    {
        "talk to a person", "talk to person", "talk to someone", "talk to a human", "talk to human",
        "speak to someone", "speak to a person", "speak with someone", "speak to a human",
        "real person", "live agent", "human", "agent", "representative", "customer service",
        "call me", "please call", "tawagan", "kausapin", "makausap", "may tao", "may tao ba", "kausap",
    };

    /// <summary>Short affirmatives — only treated as "wants a human" when the bot
    /// has already offered (so a bare "yes" is read as a reply to that offer).</summary>
    private static readonly string[] Affirmatives =
    {
        "yes", "yes please", "yes po", "yep", "yeah", "sure", "ok", "okay", "oo", "opo", "sige", "go",
    };

    /// <summary>
    /// True when the customer wants to talk to a person: an explicit request
    /// (matched anywhere) always counts; a bare affirmative like "yes"/"oo" counts
    /// only when <paramref name="botHasOffered"/> — i.e. it's answering our
    /// "reply YES to talk to a person" offer, not a stray "yes" with no context.
    /// </summary>
    public static bool WantsHuman(string? text, bool botHasOffered)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        var t = text.Trim().ToLowerInvariant().Trim('.', '!', '?', ' ');
        if (HumanKeywords.Any(k => t.Contains(k))) return true;
        if (!botHasOffered) return false;
        return Affirmatives.Any(a => t == a || t.StartsWith(a + " "));
    }

    /// <summary>First word of a full name (for greeting), blank-safe.</summary>
    public static string? FirstName(string? fullName) =>
        string.IsNullOrWhiteSpace(fullName) ? null : fullName.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];

    private static string Space(string? name) => string.IsNullOrWhiteSpace(name) ? "" : " " + name.Trim();
}
