using System.Text;
using System.Text.RegularExpressions;

namespace MysteryGame.Core
{
    /// <summary>
    /// Makes LLM text safe for the game's UI font and rich text: Unity's built-in font (LegacyRuntime/Arial) has no
    /// glyphs for CJK or emoji (small local models sometimes drift into Chinese), typographic quotes and dashes are
    /// normalised, a literal "\n" becomes a line break, and "&lt;" / "&gt;" cannot open rich-text tags.
    /// </summary>
    public static class TextClean
    {
        public static string ForUi(string s)
        {
            if (string.IsNullOrEmpty(s)) return s ?? "";
            s = s.Replace("\\n", "\n").Replace("\r", "");
            var sb = new StringBuilder(s.Length);
            foreach (char ch in s)
            {
                switch (ch)
                {
                    case '‘': case '’': case '‚': case '′': sb.Append('\''); continue;
                    case '“': case '”': case '„': case '″': case '«': case '»': sb.Append('"'); continue;
                    case '–': case '—': case '―': case '−': sb.Append('-'); continue;
                    case '…': sb.Append("..."); continue;
                    case ' ': case ' ': case ' ': case '\t': sb.Append(' '); continue;
                    case '<': sb.Append('‹'); continue; // single angle quotes look the same and never open a tag
                    case '>': sb.Append('›'); continue;
                }
                if (ch == '\n' || (ch >= ' ' && ch <= 'ɏ')) sb.Append(ch);   // Latin, Latin-1, Latin Extended A/B
                // everything else (CJK, emoji, control characters, surrogates) is dropped
            }
            s = Regex.Replace(sb.ToString(), @"[ ]{2,}", " ");
            s = Regex.Replace(s, @" *\n *", "\n");
            s = Regex.Replace(s, @"\n{3,}", "\n\n");
            return s.Trim();
        }
    }
}
