using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace MysteryGame.Core.Llm
{
    /// <summary>
    /// Small models copy the "HOST: ..." lines they see in recent_dialogue, so a reply comes back as
    /// "HOST: HOST: HOST: Welcome back". The log already prints the speaker, so every leading speaker tag goes.
    /// </summary>
    public static class SpeakerPrefix
    {
        private static readonly string[] Always = { "host", "the host", "narrator", "game master", "gm", "anfitrion", "anfitrión" };

        public static string Strip(string text, params string[] names) => Strip(text, (IEnumerable<string>)names);

        public static string Strip(string text, IEnumerable<string> names)
        {
            if (string.IsNullOrWhiteSpace(text)) return text ?? "";
            var all = Always.Concat((names ?? Enumerable.Empty<string>()).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()))
                            .Distinct().OrderByDescending(n => n.Length).Select(Regex.Escape);
            // "HOST:", "**Host**:", "[Host]", "Ángela (you):", "Host -" ... repeated any number of times.
            var tag = new Regex(@"^\s*[\*_\[\(]*\s*(?:" + string.Join("|", all) + @")\s*(?:\([^)]{0,20}\))?\s*[\*_\]\)]*\s*[:：\-–—]\s*",
                                RegexOptions.IgnoreCase);
            string s = text.Trim();
            for (int i = 0; i < 10; i++)
            {
                string next = tag.Replace(s, "", 1);
                if (next == s) break;
                s = next;
            }
            // A line wrapped in quotes after the tag: "\"Welcome back.\"" -> Welcome back.
            if (s.Length > 1 && (s[0] == '"' || s[0] == '“') && (s[s.Length - 1] == '"' || s[s.Length - 1] == '”'))
                s = s.Substring(1, s.Length - 2).Trim();
            return s;
        }
    }
}
