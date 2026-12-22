namespace SpeedwagonSts.Client.Core.Local;

/// <summary>
/// Puts the user's own Korean names and terms back into a transcript when the recognizer wrote a near miss:
/// "캐처즈 리서치" / "캐처오즈 리서치" → "캐츠워즈리서치", "권남현" → "고남현". Cohere Transcribe ignores prompts, so this is
/// how the "한국어 인식 힌트" list reaches it. Similarity is counted in jamo (letters), not syllables, and a match
/// must start at a word boundary, so ordinary words are left alone.
/// </summary>
public static class KoreanTermFixer
{
    /// <summary>Fraction of the term's jamo that may differ (insert / delete / substitute).</summary>
    const double MaxDistanceRatio = 0.25;
    /// <summary>Terms shorter than this (in syllables) are never fuzzy-matched: too many real words lie within reach.</summary>
    const int MinSyllables = 3;

    public sealed record Fix(string From, string To);

    /// <summary>Hangul terms from the comma-separated hint list (Latin terms are left to the recognizer).</summary>
    public static IReadOnlyList<string> Terms(string? hint) =>
        (hint ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(t => t.TrimEnd('.'))
            .Where(t => Syllables(t).Count >= MinSyllables && t.All(c => IsHangul(c) || c == ' '))
            .Distinct()
            .ToList();

    public static string Apply(string text, IReadOnlyList<string> terms, List<Fix>? fixes = null)
    {
        foreach (var term in terms.OrderByDescending(t => t.Length))
            text = ApplyTerm(text, term, fixes);
        return text;
    }

    static string ApplyTerm(string text, string term, List<Fix>? fixes)
    {
        var termSyl = Syllables(term);
        var termJamo = Jamo(termSyl);
        int maxDist = Math.Max(1, (int)Math.Round(termJamo.Count * MaxDistanceRatio));
        int pos = 0;
        while (pos < text.Length)
        {
            // A candidate starts at a Hangul syllable at a word start.
            if (!IsHangul(text[pos]) || (pos > 0 && char.IsLetterOrDigit(text[pos - 1]))) { pos++; continue; }
            // Gather syllable positions from here, allowing single spaces between them (the term may be written split or joined).
            var idx = new List<int>();
            for (int i = pos; i < text.Length && idx.Count < termSyl.Count + 1; i++)
            {
                if (IsHangul(text[i])) idx.Add(i);
                else if (text[i] == ' ' && idx.Count > 0 && i + 1 < text.Length && IsHangul(text[i + 1])) continue;
                else break;
            }
            (int dist, int len) best = (int.MaxValue, 0);
            for (int len = Math.Max(1, termSyl.Count - 1); len <= Math.Min(idx.Count, termSyl.Count + 1); len++)
            {
                var cand = idx.Take(len).Select(i => text[i]).ToList();
                int d = Distance(Jamo(cand), termJamo);
                // Ties go to the term's own length; the first jamo (initial consonant) must be close, which keeps
                // "고마워요" from becoming "고남현" and similar.
                if (d < best.dist || (d == best.dist && len == termSyl.Count)) best = (d, len);
            }
            if (best.len > 0 && best.dist <= maxDist && SameInitial(text[idx[0]], termSyl[0]))
            {
                int end = idx[best.len - 1] + 1;
                var from = text[pos..end];
                if (from != term) // a near miss, or the right syllables spaced differently ("고남 현")
                {
                    fixes?.Add(new Fix(from, term));
                    text = text[..pos] + term + text[end..];
                    pos += term.Length;
                    continue;
                }
            }
            // Skip to the next word.
            while (pos < text.Length && !char.IsWhiteSpace(text[pos])) pos++;
            pos++;
        }
        return text;
    }

    static bool IsHangul(char c) => c is >= '\uAC00' and <= '\uD7A3';

    static List<char> Syllables(string s) => s.Where(IsHangul).ToList();

    /// <summary>Same initial consonant, counting plain / aspirated / tense pairs as the same (ㄱ ㅋ ㄲ, ㄷ ㅌ ㄸ, …).</summary>
    static bool SameInitial(char a, char b) => Group((a - 0xAC00) / 588) == Group((b - 0xAC00) / 588);

    static int Group(int cho) => cho switch
    {
        0 or 1 or 15 => 0,  // ㄱ ㄲ ㅋ
        3 or 4 or 16 => 3,  // ㄷ ㄸ ㅌ
        7 or 8 or 17 => 7,  // ㅂ ㅃ ㅍ
        9 or 10 => 9,       // ㅅ ㅆ
        12 or 13 or 14 => 12, // ㅈ ㅉ ㅊ
        _ => cho,
    };

    /// <summary>Syllables split into initial / vowel / final jamo codes (finals offset so they never equal an initial).</summary>
    static List<int> Jamo(IEnumerable<char> syllables)
    {
        var list = new List<int>();
        foreach (var c in syllables)
        {
            int code = c - 0xAC00;
            list.Add(code / 588);
            list.Add(100 + code % 588 / 28);
            if (code % 28 != 0) list.Add(200 + code % 28);
        }
        return list;
    }

    static int Distance(List<int> a, List<int> b)
    {
        var prev = new int[b.Count + 1];
        var cur = new int[b.Count + 1];
        for (int j = 0; j <= b.Count; j++) prev[j] = j;
        for (int i = 1; i <= a.Count; i++)
        {
            cur[0] = i;
            for (int j = 1; j <= b.Count; j++)
                cur[j] = Math.Min(Math.Min(prev[j] + 1, cur[j - 1] + 1), prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            (prev, cur) = (cur, prev);
        }
        return prev[b.Count];
    }
}
