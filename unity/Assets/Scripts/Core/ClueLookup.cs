using System.Linq;

namespace MysteryGame.Core
{
    public enum ClueKind { Key, Minor, False }

    /// <summary>Uniform view over the three clue lists of a Case File (what the Evidence Sidebar shows).</summary>
    public sealed class ClueView
    {
        public string Id, Title, Description, Location;
        public ClueKind Kind;

        /// <summary>Key clues get splash art. Planted (false) clues look like key evidence to the player on purpose.</summary>
        public bool ShowsAsEvidence => Kind == ClueKind.Key || Kind == ClueKind.False;
    }

    public static class ClueLookup
    {
        public static ClueView Find(this CaseFile c, string id)
        {
            var k = c.key_clues.FirstOrDefault(x => x.id == id);
            if (k != null) return new ClueView { Id = id, Kind = ClueKind.Key, Title = k.name, Description = k.description, Location = k.location };
            var f = c.false_clues.FirstOrDefault(x => x.id == id);
            if (f != null) return new ClueView { Id = id, Kind = ClueKind.False, Title = Shorten(f.description), Description = f.description, Location = f.location };
            var m = c.minor_clues.FirstOrDefault(x => x.id == id);
            if (m != null) return new ClueView { Id = id, Kind = ClueKind.Minor, Title = Shorten(m.description), Description = m.description, Location = m.location };
            return null;
        }

        private static string Shorten(string s)
        {
            if (string.IsNullOrEmpty(s)) return "Clue";
            int cut = s.IndexOfAny(new[] { '.', ';', ',' });
            string t = cut > 0 ? s.Substring(0, cut) : s;
            return t.Length > 40 ? t.Substring(0, 40) + "..." : t;
        }
    }
}
