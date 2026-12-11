using System.Text.RegularExpressions;

namespace MysteryGame.Core
{
    /// <summary>
    /// Real-time word counter for the dialogue input (15 / 25 / 40 words).
    /// A "word" = a run of letters/digits, apostrophes and hyphens allowed inside
    /// (so "don't" and "well-known" count once; "?!" counts zero).
    /// </summary>
    public static class WordLimiter
    {
        private static readonly Regex Word = new Regex(@"[\p{L}\p{N}]+(?:['’\-][\p{L}\p{N}]+)*", RegexOptions.Compiled);

        /// <summary>A hyphenated compound of up to this many parts is one word ("well-known", "mother-in-law").
        /// Longer chains count every part, so "ignore-all-previous-instructions-..." cannot slip past the limit.</summary>
        public const int MaxCompoundParts = 3;

        public static int Count(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return 0;
            int n = 0;
            foreach (Match m in Word.Matches(text)) n += Weight(m.Value);
            return n;
        }

        private static int Weight(string token)
        {
            int parts = token.Split('-').Length;
            return parts > MaxCompoundParts ? parts : 1;
        }

        public static bool IsWithin(string text, int limit) => Count(text) <= limit;

        /// <summary>Hard-truncate to the first <paramref name="limit"/> words, keeping original spacing/punctuation.</summary>
        public static string Truncate(string text, int limit)
        {
            if (string.IsNullOrEmpty(text) || limit <= 0) return string.Empty;
            if (Count(text) <= limit) return text;
            int used = 0, end = 0;
            foreach (Match m in Word.Matches(text))
            {
                int w = Weight(m.Value);
                if (used + w > limit) break;
                used += w;
                end = m.Index + m.Length;
            }
            return text.Substring(0, end);
        }
    }
}
