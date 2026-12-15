using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace MysteryGame.Core
{
    /// <summary>
    /// Fatal = the case can't be played or solved fairly (retry, then offline fallback).
    /// Quality = playable, but breaks a design rule of the Master System Prompt (retry once, then accept).
    /// </summary>
    public enum IssueSeverity { Fatal, Quality }

    public sealed class CaseIssue
    {
        public IssueSeverity Severity;
        public string Message;
        public override string ToString() => (Severity == IssueSeverity.Fatal ? "FATAL: " : "") + Message;
    }

    /// <summary>
    /// C# port of tools/validate_case.py (same rules), plus <see cref="Repair"/>, which fixes the small
    /// mistakes LLMs make (names instead of ids, "Ángela's dorm", banned words in image prompts...) so a
    /// nearly-right case is not thrown away. Pure logic: used by LlmGameMaster and the tests.
    /// </summary>
    public static class CaseValidator
    {
        public static readonly string[] CaseTypes = { "standard", "accomplice", "suicide" };

        // Same list as validate_case.py. Matched at word start ("kill" also catches "killed", "killer").
        public static readonly string[] BannedImageWords =
        {
            "blood", "bloody", "gore", "corpse", "dead body", "wound", "stab", "gun",
            "knife", "kill", "murder", "suicide", "hanging", "hanged", "poison", "decapitat",
        };

        private static readonly (string pattern, string safe)[] ImageSubstitutes =
        {
            (@"\bbloody\b", "dark red stained"), (@"\bblood\w*", "dark red liquid"), (@"\bgore\w*", "mess"),
            (@"\bcorpse\w*", "unconscious anime character"), (@"\bdead body\b", "unconscious anime character"),
            (@"\bwound\w*", "mark"), (@"\bstab\w*", "sharp object"), (@"\bgun\w*", "metal object"),
            (@"\bknife\b|\bknives\b", "kitchen utensil"), (@"\bkill\w*", "attack"), (@"\bmurder\w*", "incident"),
            (@"\bsuicide\w*", "incident"), (@"\bhang(ing|ed)\b", "lying"), (@"\bpoison\w*", "strange vial"),
            (@"\bdecapitat\w*", "fallen"),
        };

        // ------------------------------------------------------------------ validation

        public static List<CaseIssue> Validate(CaseFile c, GameContext ctx)
        {
            var issues = new List<CaseIssue>();
            void Fatal(string m) => issues.Add(new CaseIssue { Severity = IssueSeverity.Fatal, Message = m });
            void Quality(string m) => issues.Add(new CaseIssue { Severity = IssueSeverity.Quality, Message = m });

            if (c == null) { Fatal("no case file"); return issues; }
            var alive = new HashSet<string>(ctx.alive);
            var places = new HashSet<string>(ctx.AllLocations(ctx.alive));
            string det = ctx.detective;

            if (!CaseTypes.Contains(c.case_type)) { Fatal($"case_type '{c.case_type}' must be one of standard, accomplice, suicide"); return issues; }
            bool suicide = c.case_type == "suicide";
            string killer = Empty(c.killer) ? null : c.killer;
            string acc = Empty(c.accomplice) ? null : c.accomplice;

            if (!alive.Contains(c.victim ?? "")) Fatal($"victim '{c.victim}' is not an alive character id");
            if (det == c.victim || det == killer || det == acc) Fatal("the detective is the victim, killer or accomplice");
            if (suicide)
            {
                if (killer != null || acc != null) Fatal("a suicide case must have killer = null and accomplice = null");
            }
            else
            {
                if (!alive.Contains(killer ?? "")) Fatal($"killer '{c.killer}' is not an alive character id");
                if (killer != null && killer == c.victim) Fatal("killer == victim in a non-suicide case");
                if (c.case_type == "accomplice")
                {
                    if (acc == null || !alive.Contains(acc) || acc == killer || acc == c.victim)
                        Fatal($"accomplice '{c.accomplice}' must be an alive id different from killer and victim");
                }
                else if (acc != null) Fatal("a standard case must have accomplice = null");
            }
            if (c.case_type != "standard" && ctx.used_case_types != null && ctx.used_case_types.Contains(c.case_type))
                Quality($"case_type '{c.case_type}' was already used in this game (each special type at most once)");

            if (!places.Contains(c.crime_location ?? "")) Fatal($"crime_location '{c.crime_location}' is not a known location");

            string culprit = suicide ? c.victim : killer;
            var kc = c.key_clues ?? new List<KeyClue>();
            if (kc.Count < 3) Fatal($"{kc.Count} key clues (need 4-5)");
            else if (kc.Count > 5 || kc.Count < 4) Quality($"{kc.Count} key clues (need 4-5)");
            int toCulprit = kc.Count(k => k.points_to == culprit);
            if (toCulprit < 2) Fatal($"only {toCulprit} key clue(s) point to the culprit (need >= 2)");
            foreach (var k in kc)
                if (!places.Contains(k.location ?? "")) Fatal($"key clue {k.id} location '{k.location}' unknown");
            if (!kc.Any(k => k.location == c.crime_location && k.points_to == culprit && string.IsNullOrEmpty(k.requires_skill)))
                Fatal("no immediately accessible culprit-pointing key clue at the crime scene");

            int minors = c.minor_clues?.Count ?? 0;
            if (minors < 3 || minors > 6) Quality($"{minors} minor clues (need 3-6)");
            int falses = c.false_clues?.Count ?? 0;
            if (falses < 2 || falses > 3) Quality($"{falses} false clues (need 2-3)");
            if ((c.false_clues ?? new List<FalseClue>()).Any(f => f.points_to == culprit))
                Fatal("a false clue points to the real culprit");

            var secrets = c.npc_secrets ?? new List<NpcSecret>();
            int liars = secrets.Count(s => s.is_lying && s.character != killer && s.character != acc);
            if (liars < 2) Quality($"only {liars} innocent NPC(s) lie or hide secrets (need >= 2)");
            if (string.IsNullOrWhiteSpace(c.truth_summary)) Quality("truth_summary is empty");
            if (string.IsNullOrWhiteSpace(c.weapon)) Quality("weapon is empty");
            if (string.IsNullOrWhiteSpace(c.motive)) Quality("motive is empty");
            if (c.autopsy == null || string.IsNullOrEmpty(c.autopsy.cause_of_death)) Quality("autopsy is missing");
            return issues;
        }

        public static bool HasFatal(IEnumerable<CaseIssue> issues) => issues.Any(i => i.Severity == IssueSeverity.Fatal);

        // ------------------------------------------------------------------ repair

        /// <summary>
        /// Fixes, in place, everything that can be fixed without changing who did it. Returns what was changed
        /// (for logs). Call before <see cref="Validate"/>.
        /// </summary>
        public static List<string> Repair(CaseFile c, GameContext ctx)
        {
            var log = new List<string>();
            if (c == null) return log;
            c.key_clues = c.key_clues ?? new List<KeyClue>();
            c.minor_clues = c.minor_clues ?? new List<MinorClue>();
            c.false_clues = c.false_clues ?? new List<FalseClue>();
            c.npc_secrets = c.npc_secrets ?? new List<NpcSecret>();
            c.key_clues.RemoveAll(k => k == null);
            c.minor_clues.RemoveAll(m => m == null);
            c.false_clues.RemoveAll(f => f == null);
            c.npc_secrets.RemoveAll(s => s == null);
            c.case_number = ctx.case_number;
            c.case_type = (c.case_type ?? "").Trim().ToLowerInvariant();

            // --- ids: names / accents / "null" strings -> canonical ids
            c.victim = Id(c.victim, ctx);
            c.killer = Id(c.killer, ctx);
            c.accomplice = Id(c.accomplice, ctx);
            if (c.case_type == "suicide" && (c.killer != null || c.accomplice != null))
            {
                if (c.killer == c.victim || c.killer == null) { c.killer = null; c.accomplice = null; log.Add("suicide: cleared killer/accomplice"); }
            }
            string culprit = c.case_type == "suicide" ? c.victim : c.killer;

            c.crime_location = Location(c.crime_location, ctx);
            string Loc(string raw, string what)
            {
                string l = Location(raw, ctx);
                if (IsPlace(l, ctx)) return l;
                log.Add($"{what}: unknown location '{raw}' -> crime scene");
                return c.crime_location;
            }

            // --- clue ids: present and unique
            var used = new HashSet<string>();
            string UniqueId(string id, string prefix)
            {
                id = string.IsNullOrWhiteSpace(id) ? null : id.Trim();
                if (id == null || !used.Add(id))
                {
                    int n = 1;
                    while (!used.Add(prefix + n)) n++;
                    string fresh = prefix + n;
                    log.Add($"clue id '{id}' -> '{fresh}'");
                    return fresh;
                }
                return id;
            }

            // --- key clues
            // The killer / accomplice never own the skill that opens a key clue: they would be unlocking the evidence against themselves.
            var skillOwners = ctx.characters.Where(ch => ctx.alive.Contains(ch.id) && ch.id != c.victim && ch.HasSkill
                                                        && ch.id != c.killer && ch.id != c.accomplice).ToList();
            int locked = 0;
            var ownerRoom = new Dictionary<string, string>(); // skill owner -> room of the clue they open
            foreach (var k in c.key_clues)
            {
                k.id = UniqueId(k.id, "k");
                k.points_to = Id(k.points_to, ctx);
                k.location = Loc(k.location, "key clue " + k.id);
                if (string.IsNullOrWhiteSpace(k.description)) k.description = k.name ?? "An important detail.";
                if (string.IsNullOrWhiteSpace(k.name)) k.name = Shorten(k.description);
                if (string.IsNullOrWhiteSpace(k.image_prompt)) k.image_prompt = k.name;
                k.image_prompt = ScrubImagePrompt(k.image_prompt);
                if (!Empty(k.requires_skill))
                {
                    var owner = skillOwners.FirstOrDefault(ch => Fold(ch.skill) == Fold(k.requires_skill));
                    // The owner waits in the room of their locked clue for the whole case, so they cannot open a
                    // second one somewhere else.
                    bool elsewhere = owner != null && ownerRoom.TryGetValue(owner.id, out var room) && room != k.location;
                    if (owner == null || locked >= 2 || elsewhere)
                    {
                        string why = owner == null ? "nobody alive has it" : elsewhere ? "its owner already opens a clue in another room" : "max 2 per case";
                        log.Add($"key clue {k.id}: requires_skill '{k.requires_skill}' removed ({why})");
                        k.requires_skill = null;
                    }
                    else { k.requires_skill = owner.skill; ownerRoom[owner.id] = k.location; locked++; }
                }
                else k.requires_skill = null;
            }

            // --- minor clues
            foreach (var m in c.minor_clues)
            {
                m.id = UniqueId(m.id, "m");
                m.location = Loc(m.location, "minor clue " + m.id);
                string src = Id(m.source, ctx);
                m.source = src != null && ctx.alive.Contains(src) ? src : "scene";
                if (string.IsNullOrWhiteSpace(m.description)) m.description = "A small detail.";
            }

            // --- false clues: a "false" clue that points to the real culprit is not false -> drop it
            foreach (var f in c.false_clues)
            {
                f.id = UniqueId(f.id, "f");
                f.location = Loc(f.location, "false clue " + f.id);
                f.planted_by = Id(f.planted_by, ctx);
                f.points_to = Id(f.points_to, ctx);
                if (string.IsNullOrWhiteSpace(f.description)) f.description = "A suspicious object.";
            }
            int before = c.false_clues.Count;
            c.false_clues.RemoveAll(f => culprit != null && f.points_to == culprit);
            if (c.false_clues.Count != before) log.Add("dropped false clue(s) pointing to the real culprit");

            // --- npc secrets: exactly one per alive NPC (not detective, not victim)
            var npcs = ctx.alive.Where(id => id != ctx.detective && id != c.victim).ToList();
            foreach (var s in c.npc_secrets) s.character = Id(s.character, ctx);
            c.npc_secrets = c.npc_secrets
                .Where(s => s.character != null && npcs.Contains(s.character))
                .GroupBy(s => s.character).Select(g => g.First()).ToList();
            foreach (var id in npcs.Where(id => c.npc_secrets.All(s => s.character != id)))
            {
                c.npc_secrets.Add(new NpcSecret { character = id, alibi = "I was in my dorm all night.", is_lying = false, secret = "Nothing relevant." });
                log.Add($"added missing npc_secret for {id}");
            }
            var allIds = new HashSet<string>(c.key_clues.Select(k => k.id).Concat(c.minor_clues.Select(m => m.id)).Concat(c.false_clues.Select(f => f.id)));
            foreach (var s in c.npc_secrets)
            {
                if ((s.character == c.killer || s.character == c.accomplice) && !s.is_lying) { s.is_lying = true; log.Add($"{s.character} (culprit) marked as lying"); }
                s.knows = (s.knows ?? new List<string>()).Where(allIds.Contains).Distinct().ToList();
                if (string.IsNullOrWhiteSpace(s.alibi)) s.alibi = "I was in my dorm all night.";
                if (string.IsNullOrWhiteSpace(s.secret)) s.secret = "Nothing relevant.";
            }
            var killerSecret = c.npc_secrets.FirstOrDefault(s => s.character == c.killer);
            string canonicalKillerSecret = c.CanonicalKillerSecret(ctx);
            if (killerSecret != null && !string.IsNullOrWhiteSpace(canonicalKillerSecret) && killerSecret.secret != canonicalKillerSecret)
            {
                killerSecret.secret = canonicalKillerSecret;
                log.Add("killer secret rebuilt from canonical motive");
            }

            // --- autopsy: window contains the time of death, found_by is innocent, no spoilers
            var a = c.autopsy;
            if (a != null && !string.IsNullOrEmpty(a.cause_of_death))
            {
                if (!WindowContains(a.time_of_death_window, c.time_of_death) && Minutes(c.time_of_death) >= 0)
                {
                    a.time_of_death_window = Autopsy.WindowAround(c.time_of_death, 15, 15);
                    log.Add("autopsy window rebuilt around time_of_death");
                }
                string finder = Id(a.found_by, ctx);
                a.found_by = finder == null || finder == c.killer || finder == c.accomplice || !ctx.alive.Contains(finder) ? "scene" : finder;
                foreach (var who in new[] { c.killer, c.accomplice }.Where(x => x != null))
                {
                    string name = ctx.NameOf(who);
                    a.cause_of_death = Unname(a.cause_of_death, who, name);
                    a.body_condition = Unname(a.body_condition, who, name);
                    a.signs_of_struggle = Unname(a.signs_of_struggle, who, name);
                    a.notes = Unname(a.notes, who, name);
                }
                if (string.IsNullOrWhiteSpace(a.found_at)) a.found_at = "07:00";
                if (string.IsNullOrWhiteSpace(a.body_condition)) a.body_condition = "Found at the scene.";
                if (string.IsNullOrWhiteSpace(a.signs_of_struggle)) a.signs_of_struggle = "None.";
            }

            c.crime_scene_prompt = ScrubImagePrompt(string.IsNullOrWhiteSpace(c.crime_scene_prompt)
                ? $"unconscious anime student lying on the floor of the {ctx.DisplayLocation(c.crime_location)}, toppled chair, dramatic shadows"
                : c.crime_scene_prompt);
            if (string.IsNullOrWhiteSpace(c.host_announcement))
                c.host_announcement = $"Ding-dong! A body has been discovered in the {ctx.DisplayLocation(c.crime_location)}! The investigation begins... now!";
            log.AddRange(FixInitials(c, ctx));
            CleanTexts(c);
            string canonicalSummary = c.CanonicalTruthSummary(ctx);
            if (c.truth_summary != canonicalSummary)
            {
                c.truth_summary = canonicalSummary;
                log.Add("truth_summary rebuilt from canonical case facts");
            }
            return log;
        }

        // ------------------------------------------------------------------ initials (VERY IMPORTANT rule)

        // A letter written as an initial: 'M', "M.", “J”, "initial M", "initials M.S.", "signed M.".
        private static readonly Regex QuotedLetter = new Regex(@"['""“”‘’]([A-ZÁÉÍÓÚÑ])\.?(?:[A-ZÁÉÍÓÚÑ]\.?)*['""“”‘’]");
        private static readonly Regex NamedInitial = new Regex(@"\b(?:initials?|letter|signed(?: with)?)\s+(?:the\s+)?(?:initials?\s+|letter\s+)?([A-ZÁÉÍÓÚÑ])(?:\.|\b)");

        /// <summary>The initial a clue text shows (folded: 'Á' -> 'A'), or null if it shows none.</summary>
        public static char? InitialIn(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            var m = NamedInitial.Match(text);
            if (!m.Success) m = QuotedLetter.Match(text); // a lone quoted capital: "a faint impression of a 'J'"
            if (!m.Success) return null;
            string f = Fold(m.Groups[1].Value);
            return f.Length > 0 ? char.ToUpperInvariant(f[0]) : (char?)null;
        }

        /// <summary>The initial of a character's name, as written on paper ("Ángela" -> 'A').</summary>
        public static char? InitialOf(string characterId, GameContext ctx)
        {
            string name = ctx?.Character(characterId)?.name;
            string f = Fold(name ?? "");
            return f.Length > 0 ? char.ToUpperInvariant(f[0]) : (char?)null;
        }

        /// <summary>
        /// VERY IMPORTANT: a clue that shows an initial (torn note, signature, monogram...) must show the initial of
        /// the person it points to, and its picture must draw exactly that letter. Fixes the text when the LLM wrote
        /// another letter, and pins the letter in the image prompt.
        /// </summary>
        public static List<string> FixInitials(CaseFile c, GameContext ctx)
        {
            var log = new List<string>();
            foreach (var k in c.key_clues ?? new List<KeyClue>())
            {
                var shown = InitialIn(k.description) ?? InitialIn(k.name);
                if (shown == null) continue;
                var want = InitialOf(k.points_to, ctx) ?? shown.Value;
                if (want != shown.Value)
                {
                    k.description = ReplaceInitial(k.description, shown.Value, want);
                    k.name = ReplaceInitial(k.name, shown.Value, want);
                    log.Add($"key clue {k.id}: initial '{shown}' changed to '{want}' ({ctx.NameOf(k.points_to)})");
                }
                k.image_prompt = PinInitial(string.IsNullOrWhiteSpace(k.image_prompt) ? k.name : k.image_prompt, want);
            }
            foreach (var f in c.false_clues ?? new List<FalseClue>())
            {
                var shown = InitialIn(f.description);
                if (shown == null) continue;
                var want = InitialOf(f.points_to, ctx) ?? shown.Value;
                if (want == shown.Value) continue;
                f.description = ReplaceInitial(f.description, shown.Value, want);
                log.Add($"false clue {f.id}: initial '{shown}' changed to '{want}' ({ctx.NameOf(f.points_to)})");
            }
            return log;
        }

        /// <summary>Swap the letter where it is written as an initial ('J', "initial J", "signed J.") - never the article "A".</summary>
        private static string ReplaceInitial(string text, char from, char to)
        {
            if (string.IsNullOrEmpty(text)) return text;
            string Swap(Match m)
            {
                var g = m.Groups[1];
                if (Fold(g.Value).ToUpperInvariant() != from.ToString()) return m.Value;
                return m.Value.Substring(0, g.Index - m.Index) + to + m.Value.Substring(g.Index - m.Index + g.Length);
            }
            text = NamedInitial.Replace(text, Swap);
            return QuotedLetter.Replace(text, Swap);
        }

        /// <summary>Image prompt that draws exactly one handwritten letter (any other quoted letter is replaced).</summary>
        public static string PinInitial(string prompt, char letter)
        {
            prompt = (prompt ?? "").Trim().TrimEnd('.');
            prompt = QuotedLetter.Replace(prompt, $"\"{letter}\"");
            if (prompt.Contains(LetterMarker)) return prompt;
            return prompt + $", {LetterMarker}\"{letter}\" (VERY IMPORTANT: the letter {letter}, nothing else written)";
        }

        /// <summary>Marks an image prompt that must draw text (LiveImageQueue then drops its "no text" suffix).</summary>
        public const string LetterMarker = "the only writing visible is one large clear handwritten capital letter ";

        /// <summary>Text the player reads: no glyphs the UI font lacks, no stray rich-text tags.</summary>
        public static void CleanTexts(CaseFile c)
        {
            string C(string s) => TextClean.ForUi(s);
            c.weapon = C(c.weapon); c.motive = C(c.motive); c.truth_summary = C(c.truth_summary);
            c.host_announcement = C(c.host_announcement);
            if (c.autopsy != null)
            {
                var a = c.autopsy;
                a.time_of_death_window = C(a.time_of_death_window); a.cause_of_death = C(a.cause_of_death);
                a.body_condition = C(a.body_condition); a.signs_of_struggle = C(a.signs_of_struggle);
                a.found_at = C(a.found_at); a.notes = C(a.notes);
            }
            foreach (var k in c.key_clues) { k.name = C(k.name); k.description = C(k.description); }
            foreach (var m in c.minor_clues) m.description = C(m.description);
            foreach (var f in c.false_clues) f.description = C(f.description);
            foreach (var n in c.npc_secrets) { n.alibi = C(n.alibi); n.secret = C(n.secret); }
        }

        // ------------------------------------------------------------------ helpers

        /// <summary>Replace words that trip image content filters with non-graphic visual-novel phrasing.</summary>
        public static string ScrubImagePrompt(string prompt)
        {
            if (string.IsNullOrEmpty(prompt)) return prompt;
            foreach (var (pattern, safe) in ImageSubstitutes)
                prompt = Regex.Replace(prompt, pattern, safe, RegexOptions.IgnoreCase);
            return prompt;
        }

        public static List<string> BannedWordsIn(string prompt)
        {
            var low = (prompt ?? "").ToLowerInvariant();
            return BannedImageWords.Where(w => Regex.IsMatch(low, @"\b" + Regex.Escape(w))).ToList();
        }

        /// <summary>"Ángela", "angela", " ANGELA " -> "angela". "null"/"none"/"" -> null. Unknown -> trimmed input.</summary>
        public static string Id(string raw, GameContext ctx)
        {
            if (Empty(raw)) return null;
            string t = raw.Trim();
            if (ctx.characters.Any(ch => ch.id == t)) return t;
            string f = Fold(t);
            var hit = ctx.characters.FirstOrDefault(ch => Fold(ch.id) == f || Fold(ch.name) == f);
            return hit != null ? hit.id : t;
        }

        /// <summary>Location ids, display names ("Swimming Pool") and dorm spellings ("Ángela's dorm", "dorm_Ángela") -> canonical id.</summary>
        public static string Location(string raw, GameContext ctx)
        {
            if (Empty(raw)) return raw;
            string t = raw.Trim();
            if (ctx.locations.Contains(t)) return t;
            string f = Fold(t);
            foreach (var l in ctx.locations)
                if (Fold(l) == f || Fold(ctx.DisplayLocation(l)) == f) return l;

            // dorms: "dorm_x", "x's dorm", "dormitory of x", "x dormitory", "x's bed", "x's bedroom"
            bool dormish = f.Contains("dorm") || Regex.IsMatch(f, @"\bbed(room)?\b") || t.StartsWith(ctx.dormitory_prefix, StringComparison.OrdinalIgnoreCase);
            if (dormish)
            {
                string rest = t.StartsWith(ctx.dormitory_prefix, StringComparison.OrdinalIgnoreCase) ? t.Substring(ctx.dormitory_prefix.Length) : t;
                string id = Id(rest, ctx);
                if (ctx.characters.Any(ch => ch.id == id)) return ctx.DormOf(id);
                foreach (var ch in ctx.characters)
                    if (Regex.IsMatch(Fold(t), @"\b(" + Regex.Escape(Fold(ch.id)) + "|" + Regex.Escape(Fold(ch.name)) + @")\b"))
                        return ctx.DormOf(ch.id);
            }
            return t;
        }

        private static bool IsPlace(string l, GameContext ctx) => l != null && ctx.AllLocations(ctx.alive).Contains(l);

        public static bool Empty(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return true;
            string t = s.Trim().ToLowerInvariant();
            return t == "null" || t == "none" || t == "n/a" || t == "-";
        }

        /// <summary>Lowercase, no accents, words separated by single spaces ("Ángela's  Dorm" -> "angela s dorm").</summary>
        public static string Fold(string s)
        {
            if (s == null) return "";
            var d = s.Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder(d.Length);
            foreach (char ch in d)
            {
                var cat = CharUnicodeInfo.GetUnicodeCategory(ch);
                if (cat == UnicodeCategory.NonSpacingMark) continue;
                sb.Append(char.IsLetterOrDigit(ch) ? char.ToLowerInvariant(ch) : ' ');
            }
            return Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
        }

        private static string Unname(string text, string id, string name)
        {
            if (string.IsNullOrEmpty(text)) return text;
            foreach (var n in new[] { name, id }.Where(n => !string.IsNullOrEmpty(n)).Distinct())
                text = Regex.Replace(text, @"\b" + Regex.Escape(n) + @"\b", "someone", RegexOptions.IgnoreCase);
            return text;
        }

        public static int Minutes(string hhmm)
        {
            var m = Regex.Match(hhmm ?? "", @"^\s*(\d{1,2}):(\d{2})\s*$");
            if (!m.Success) return -1;
            int h = int.Parse(m.Groups[1].Value), mm = int.Parse(m.Groups[2].Value);
            return h < 24 && mm < 60 ? h * 60 + mm : -1;
        }

        /// <summary>Same rule as validate_case.py, including windows that cross midnight.</summary>
        public static bool WindowContains(string window, string hhmm)
        {
            var m = Regex.Match(window ?? "", @"^\s*(\d{1,2}:\d{2})\s*-\s*(\d{1,2}:\d{2})\s*$");
            int t = Minutes(hhmm);
            if (!m.Success || t < 0) return false;
            int lo = Minutes(m.Groups[1].Value), hi = Minutes(m.Groups[2].Value);
            if (lo < 0 || hi < 0) return false;
            return lo <= hi ? lo <= t && t <= hi : t >= lo || t <= hi;
        }

        private static string Shorten(string s)
        {
            if (string.IsNullOrEmpty(s)) return "Evidence";
            int cut = s.IndexOfAny(new[] { '.', ',', ';' });
            string t = cut > 0 ? s.Substring(0, cut) : s;
            return t.Length > 40 ? t.Substring(0, 40) + "..." : t;
        }
    }
}
