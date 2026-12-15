using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace MysteryGame.Core.Llm
{
    /// <summary>
    /// The real Game Master: generates the hidden Case File and answers NPC dialogue through an LLM.
    /// Room searches use the offline rules so every available clue is reliably discovered.
    ///
    /// Safety net, in order:
    ///   1. every case is repaired + validated (CaseValidator); invalid -> one retry with the errors listed
    ///      (same protocol as tools/benchmark_llm.py --retry); still unplayable -> offline MockGameMaster case.
    ///   2. room searches use the case file directly; for dialogue, the ENGINE decides which clues the LLM may reveal.
    ///   3. "who is the killer?" never reaches the LLM; a culprit's confession or an NPC naming the culprit
    ///      is replaced by the offline answer.
    ///   4. a reply that names someone who does not exist (NameGuard) is asked again once, with the real cast;
    ///      a second invented name -> offline answer.
    ///   5. any network / JSON failure -> offline answer, so the game never stalls.
    /// </summary>
    public sealed class LlmGameMaster : ICaseGenerator, IGameMaster
    {
        private readonly LlmClient _client;        // plot agent: case files (null = offline cases)
        private readonly LlmClient _actionClient;  // dialogue agent ("BuLLe"): NPC replies (null = offline replies)
        private readonly IJsonCodec _json;
        private readonly string _casePrompt, _actionPrompt;
        private readonly MockGameMaster _offline;
        private readonly Random _rng;

        /// <summary>LLM calls per case (1 + retries with the validation errors).</summary>
        public int CaseAttempts { get; set; } = 2;

        /// <summary>A player-facing note when the offline fallback was used.</summary>
        public event Action<string> Degraded;

        /// <summary>For logs / KPIs: what happened in the last GenerateCase.</summary>
        public string LastCaseReport { get; private set; } = "";

        public string Label => (_client ?? _actionClient).Label;
        public string CaseLabel => _client?.Label ?? "Offline (scripted)";
        public string DialogueLabel => _actionClient?.Label ?? "Offline (scripted)";

        public LlmGameMaster(LlmClient client, IJsonCodec json, string casePrompt, string actionPrompt,
                             MockGameMaster offline = null, int? seed = null)
            : this(client ?? throw new ArgumentNullException(nameof(client)), client, json, casePrompt, actionPrompt, offline, seed) { }

        /// <summary>
        /// Two agents in one Game Master: <paramref name="caseClient"/> writes the case files (plot agent) and
        /// <paramref name="actionClient"/> voices the NPCs (dialogue agent). Either may be null = offline for that job.
        /// </summary>
        public LlmGameMaster(LlmClient caseClient, LlmClient actionClient, IJsonCodec json, string casePrompt, string actionPrompt,
                             MockGameMaster offline = null, int? seed = null)
        {
            if (caseClient == null && actionClient == null) throw new ArgumentException("needs at least one client");
            _client = caseClient;
            _actionClient = actionClient;
            _json = json ?? throw new ArgumentNullException(nameof(json));
            if (string.IsNullOrWhiteSpace(casePrompt)) throw new ArgumentException("missing case prompt", nameof(casePrompt));
            if (string.IsNullOrWhiteSpace(actionPrompt)) throw new ArgumentException("missing action prompt", nameof(actionPrompt));
            _casePrompt = casePrompt;
            _actionPrompt = actionPrompt;
            _rng = seed.HasValue ? new Random(seed.Value) : new Random();
            _offline = offline ?? new MockGameMaster(seed);
        }

        // ================================================================== case

        public async Task<CaseFile> GenerateCase(GameContext ctx)
        {
            if (_client == null)
            {
                LastCaseReport = "plot agent offline: using the offline case generator";
                return _offline.BuildCase(ctx);
            }
            if (!_client.CanWriteCaseFiles)
            {
                LastCaseReport = $"{_client.Label}: cannot write a whole case file; using the offline case generator";
                return _offline.BuildCase(ctx);
            }
            int seed = _rng.Next(1, int.MaxValue);
            // Same wording as tools/benchmark_llm.py so the measured KPIs apply to the game.
            string user = $"Playthrough seed: {seed}\nGenerate the hidden Case file for this game state:\n{Prompts.CaseState(ctx, _json)}";
            string prompt = user;
            CaseFile best = null;
            int bestScore = int.MaxValue;
            var report = new List<string>();

            for (int attempt = 1; attempt <= CaseAttempts; attempt++)
            {
                string text;
                try { text = await _client.Complete(_casePrompt, prompt, true, seed); }
                catch (LlmException e)
                {
                    report.Add($"attempt {attempt}: {e.Message}");
                    if (!e.Retryable) break;
                    continue;
                }

                List<string> problems;
                try
                {
                    var c = _json.FromJson<CaseFile>(Json.ExtractObject(text));
                    var repairs = CaseValidator.Repair(c, ctx);
                    var issues = CaseValidator.Validate(c, ctx);
                    report.Add($"attempt {attempt}: {issues.Count} issue(s), {repairs.Count} repair(s)" +
                               (issues.Count > 0 ? ": " + string.Join("; ", issues) : ""));
                    if (!CaseValidator.HasFatal(issues))
                    {
                        if (issues.Count == 0) { LastCaseReport = string.Join("\n", report); return c; }
                        if (issues.Count < bestScore) { best = c; bestScore = issues.Count; }
                    }
                    problems = issues.Select(i => i.Message).ToList();
                }
                catch (FormatException e)
                {
                    report.Add($"attempt {attempt}: invalid JSON ({e.Message})");
                    problems = new List<string> { "invalid JSON: " + e.Message };
                }

                string errors = "\n\nIt has these problems:\n- " + string.Join("\n- ", problems);
                prompt = user + "\n\nYour previous answer was:\n" + text + errors + "\nReturn the corrected full JSON object only.";
                if (_casePrompt.Length + prompt.Length > _client.MaxPromptChars) // free tier: no room to quote the answer
                    prompt = user + "\n\nA previous attempt was rejected." + errors +
                             "\nGenerate a new case that avoids them. Keep every description to one short sentence. Return the full JSON object only.";
            }

            if (best != null) { LastCaseReport = string.Join("\n", report) + "\naccepted with quality issues"; return best; }

            LastCaseReport = string.Join("\n", report) + "\nfell back to the offline case generator";
            Degraded?.Invoke("The online Game Master is unavailable. This case was created offline.");
            return _offline.BuildCase(ctx);
        }

        // ================================================================== actions

        private static readonly string[] Expressions = { "neutral", "angry", "sad", "nervous", "surprised" };

        public async Task<ActionResult> ResolveAction(ActionRequest req)
        {
            // Searching is resolved from the case file, so clue discovery never depends on an LLM returning clue ids.
            if (req.TargetNpc == null) return _offline.Resolve(req);

            // Professor's anti-cheat rule: a direct "who is the killer?" is answered locally, never by the LLM.
            if (MockGameMaster.IsCheatQuestion(req.Text) || _actionClient == null) return _offline.Resolve(req);

            var access = ClueAccess.For(req);
            string first = Prompts.Action(req, access, _json), user = first;
            var vocabulary = NameGuard.Vocabulary(req.Context, req.Case, req.Text);
            foreach (var line in req.RecentDialogue ?? new List<string>()) NameGuard.AddWords(vocabulary, line);

            for (int attempt = 1; attempt <= 2; attempt++)
            {
                string text;
                try { text = await _actionClient.Complete(_actionPrompt, user, true); }
                catch (LlmException e)
                {
                    if (!e.Retryable || attempt == 2) { Fallback("action: " + e.Message); return _offline.Resolve(req); }
                    continue;
                }
                try
                {
                    var r = _json.FromJson<ActionResult>(Json.ExtractObject(text));
                    if (r == null || string.IsNullOrWhiteSpace(r.reply)) continue;
                    var res = Sanitize(r, req, access);
                    var invented = NameGuard.Invented(res.reply, vocabulary, req.Context?.characters?.Select(ch => ch.name));
                    bool english = EnglishGuard.IsEnglish(res.reply);
                    if (invented.Count == 0 && english) return res;

                    var fix = new List<string>();
                    if (invented.Count > 0)
                    {
                        LastCaseReport += "\naction: invented " + string.Join(", ", invented);
                        fix.Add("It named people or places that do not exist in this school: " + string.Join(", ", invented) +
                                ". Only the people in `cast` and the places in `rooms` exist; if the NPC does not know, they say so.");
                    }
                    if (!english)
                    {
                        LastCaseReport += "\naction: reply not in English";
                        fix.Add("It was not in English. Write `reply` in English only.");
                    }
                    if (attempt == 2) break;
                    user = first + "\n\nYour previous reply was rejected. " + string.Join(" ", fix) + " Return the corrected JSON object.";
                }
                catch (FormatException) { /* try once more */ }
            }
            Fallback("action: no usable answer");
            return _offline.Resolve(req);
        }

        private void Fallback(string why)
        {
            LastCaseReport += "\n" + why;
            Degraded?.Invoke("The Game Master lost the connection: answering offline.");
        }

        /// <summary>"Ángela: Ángela: I was in the kitchen" -> "I was in the kitchen" (the log prints the speaker already).</summary>
        private static string StripTag(string reply, ActionRequest req)
        {
            string s = TextClean.ForUi(SpeakerPrefix.Strip(reply, req.TargetNpc, req.TargetNpc == null ? null : req.Context?.NameOf(req.TargetNpc)));
            return string.IsNullOrWhiteSpace(s) ? TextClean.ForUi(reply) : s;
        }

        /// <summary>The engine has the last word on everything the LLM returns.</summary>
        public ActionResult Sanitize(ActionResult r, ActionRequest req, ClueAccess access)
        {
            var c = req.Case;
            var res = new ActionResult
            {
                speaker = req.TargetNpc ?? ActionResult.Narrator,
                reply = StripTag(r.reply, req),
                trust_change = req.TargetNpc == null ? 0 : Math.Max(-1, Math.Min(1, r.trust_change)),
                expression = Expressions.Contains((r.expression ?? "").Trim().ToLowerInvariant()) ? r.expression.Trim().ToLowerInvariant() : "neutral",
                revealed_clues = (r.revealed_clues ?? new List<string>())
                    .Select(id => (id ?? "").Trim()).Where(access.Revealable.Contains).Distinct().Take(2).ToList(),
            };
            if (req.TargetNpc == null) res.expression = "neutral";
            if (res.reply.Length > 900) res.reply = res.reply.Substring(0, 900).TrimEnd() + "...";

            if (Leaks(res.reply, req))
            {
                var safe = _offline.Resolve(req);
                res.reply = safe.reply;
                res.expression = req.TargetNpc == null ? "neutral" : "nervous";
                res.revealed_clues = safe.revealed_clues.Where(access.Revealable.Contains).ToList();
            }
            // A skill that opens a locked clue here always pays off: the player spent 3 points and the right skill.
            if (access.SkillOpened.Count > 0)
                res.revealed_clues = access.SkillOpened.Concat(res.revealed_clues).Distinct()
                    .Take(Math.Max(2, access.SkillOpened.Count)).ToList();
            return res;
        }

        private static readonly Regex Confession = new Regex(
            @"\b(I|we) (killed|murdered|did it|attacked|hit|pushed|strangled)\b|\bI('m| am) (the )?(killer|murderer|culprit)\b|\bit was me\b|\bI confess\b|" +
            @"\b(lo|la) mat[eé]\b|\bfui yo\b|\byo (lo|la) mat[eé]\b|\bsoy (el|la) (asesin[oa]|culpable)\b|\bconfieso\b",
            RegexOptions.IgnoreCase);

        /// <summary>True if the reply gives the solution away: a culprit confesses, or someone names the culprit as such.</summary>
        public static bool Leaks(string reply, ActionRequest req)
        {
            var c = req.Case;
            if (string.IsNullOrEmpty(reply) || c == null) return false;
            bool speakerGuilty = req.TargetNpc != null && !c.IsSuicide && (req.TargetNpc == c.killer || req.TargetNpc == c.accomplice);
            if (speakerGuilty && Confession.IsMatch(reply)) return true;

            string culprit = c.IsSuicide ? null : c.killer;
            if (string.IsNullOrEmpty(culprit) || req.Context == null) return false;
            string name = Regex.Escape(req.Context.NameOf(culprit)), id = Regex.Escape(culprit);
            string who = $"(?:{name}|{id})";
            var naming = new Regex(
                $@"\b{who}\b,? (is|was) (definitely |clearly |surely )?(the )?(killer|murderer|culprit)\b|" +
                $@"\b(the )?(killer|murderer|culprit) (is|was) {who}\b|\b{who} (killed|murdered)\b|" +
                $@"\b{who}\b,? (es|fue) (el|la) (asesin[oa]|culpable)\b|\b(el|la) (asesin[oa]|culpable) (es|fue) {who}\b|\b{who} (lo|la) mat[oó]\b",
                RegexOptions.IgnoreCase);
            return naming.IsMatch(reply);
        }
    }

    /// <summary>
    /// Catches names the model made up ("Lucía told me...", "Mr. Tanaka saw it"): a capitalised word in the middle
    /// of a sentence that appears nowhere in what the model was given (cast, rooms, case file, the player's words).
    /// Small local models do this when asked "who did you see?". A word at the start of a sentence is capitalised
    /// anyway, so there it only counts when it is a common given name (<see cref="GivenNames"/>).
    /// </summary>
    public static class NameGuard
    {
        private static readonly Regex Word = new Regex(@"\p{L}+(?:['’]\p{L}+)*");

        /// <summary>Capitalised words that are not people: titles, days, months, languages, the setting.</summary>
        private static readonly HashSet<string> Common = new HashSet<string>(new[]
        {
            "I", "I'm", "I'd", "I'll", "I've", "OK", "Okay", "God", "Dios", "Oh", "Hey", "Detective", "Host", "Director",
            "Directora", "Principal", "Headmaster", "Mr", "Mrs", "Ms", "Miss", "Sr", "Sra", "Srta", "Señor", "Señora",
            "Señorita", "Professor", "Profesor", "Profesora", "Teacher", "Doctor", "Doctora", "Dr", "Class", "Trial",
            "Academy", "School", "Highschool", "High", "Room", "Hall",
            "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday",
            "Lunes", "Martes", "Miércoles", "Jueves", "Viernes", "Sábado", "Domingo",
            "January", "February", "March", "April", "May", "June", "July", "August", "September", "October",
            "November", "December", "Enero", "Febrero", "Marzo", "Abril", "Mayo", "Junio", "Julio", "Agosto",
            "Septiembre", "Octubre", "Noviembre", "Diciembre",
            "English", "Spanish", "Inglés", "Español", "Madrid", "Spain", "España", "Boadilla", "Montegancedo", "UPM",
            "Christmas", "Navidad", "Internet",
        }.Select(Norm));

        /// <summary>
        /// Given names models reach for, checked even at the start of a sentence ("Lucía estaba allí"). Names that are
        /// also ordinary words (Will, May, Grace, Luz, Dolores, Victoria...) are left out on purpose.
        /// </summary>
        private static readonly HashSet<string> GivenNames = new HashSet<string>(new[]
        {
            // Spanish
            "Lucía", "Carmen", "Lucas", "Hugo", "Martín", "Daniel", "Pedro", "Carlos", "Javier", "Sergio", "Miguel",
            "Alejandro", "Álvaro", "Diego", "Adrián", "David", "Manuel", "Antonio", "José", "Francisco", "Juan",
            "Luis", "Raúl", "Rubén", "Iván", "Óscar", "Fernando", "Jorge", "Alberto", "Gonzalo", "Nicolás", "Mateo",
            "Leo", "Enzo", "Bruno", "Marcos", "Paula", "Laura", "Sara", "María", "Marta", "Elena", "Irene", "Claudia",
            "Sofía", "Julia", "Valeria", "Daniela", "Carla", "Nerea", "Noelia", "Cristina", "Raquel", "Beatriz",
            "Silvia", "Patricia", "Natalia", "Lorena", "Rocío", "Nuria", "Inés", "Lola", "Ana", "Isabel", "Teresa",
            "Jimena", "Ainhoa", "Iker", "Unai", "Aitor", "Mikel",
            // English
            "John", "James", "Michael", "Robert", "Thomas", "Charles", "Christopher", "Matthew", "Anthony", "Steven",
            "Andrew", "Kevin", "Brian", "George", "Edward", "Ryan", "Jacob", "Ethan", "Tyler", "Jake", "Emily",
            "Emma", "Olivia", "Sophia", "Isabella", "Charlotte", "Amelia", "Jessica", "Jennifer", "Sarah", "Elizabeth",
            "Mary", "Linda", "Susan", "Karen", "Nancy", "Lisa", "Rachel", "Hannah", "Lily", "Chloe", "Alice", "Lucy",
            // Japanese (anime setting)
            "Tanaka", "Suzuki", "Sato", "Takahashi", "Watanabe", "Yamamoto", "Nakamura", "Kobayashi", "Kato",
            "Yamada", "Hiroshi", "Takeshi", "Kenji", "Haruto", "Yuki", "Sakura", "Hinata", "Aiko", "Yuna", "Rin",
            "Ren", "Sora", "Kaito", "Akira", "Hana", "Mei", "Haruka", "Kenta",
        }.Select(Norm));

        /// <summary>Every word the model was given: names, rooms, skills, the case file and <paramref name="extra"/>.</summary>
        public static HashSet<string> Vocabulary(GameContext ctx, CaseFile c, params string[] extra)
        {
            var words = new HashSet<string>();
            if (ctx != null)
            {
                AddWords(words, ctx.school_name);
                AddWords(words, ctx.dormitory_description);
                foreach (var ch in ctx.characters ?? new List<CharacterInfo>())
                {
                    AddWords(words, ch.name); AddWords(words, ch.id); AddWords(words, ch.skill);
                    AddWords(words, ch.skill_detail); AddWords(words, ch.personality);
                }
                foreach (var l in ctx.locations ?? new List<string>()) AddWords(words, ctx.DisplayLocation(l));
                foreach (var l in ctx.location_info ?? new List<LocationInfo>()) { AddWords(words, l.name); AddWords(words, l.description); }
                AddWords(words, "Bedroom");
            }
            if (c != null)
            {
                foreach (var s in new[] { c.weapon, c.motive, c.truth_summary, c.host_announcement, c.time_of_death }) AddWords(words, s);
                var a = c.autopsy;
                if (a != null)
                    foreach (var s in new[] { a.time_of_death_window, a.cause_of_death, a.body_condition, a.signs_of_struggle, a.notes }) AddWords(words, s);
                foreach (var k in c.key_clues ?? new List<KeyClue>()) { AddWords(words, k.name); AddWords(words, k.description); }
                foreach (var m in c.minor_clues ?? new List<MinorClue>()) AddWords(words, m.description);
                foreach (var f in c.false_clues ?? new List<FalseClue>()) AddWords(words, f.description);
                foreach (var s in c.npc_secrets ?? new List<NpcSecret>()) { AddWords(words, s.alibi); AddWords(words, s.secret); }
            }
            foreach (var s in extra ?? new string[0]) AddWords(words, s);
            return words;
        }

        public static void AddWords(HashSet<string> words, string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            foreach (Match m in Word.Matches(text)) words.Add(Norm(m.Value));
        }

        /// <summary>
        /// Capitalised words of <paramref name="text"/> that the model made up, in order: mid-sentence words in neither
        /// list, and at the start of a sentence a given name or a misspelt cast name ("Marcho" for Marco).
        /// </summary>
        public static List<string> Invented(string text, HashSet<string> vocabulary) => Invented(text, vocabulary, null);

        /// <param name="castNames">Real names; a word one letter longer or shorter than one is a misspelling.</param>
        public static List<string> Invented(string text, HashSet<string> vocabulary, IEnumerable<string> castNames)
        {
            var bad = new List<string>();
            if (string.IsNullOrEmpty(text)) return bad;
            var cast = (castNames ?? Enumerable.Empty<string>()).Where(n => !string.IsNullOrEmpty(n)).Select(Norm).ToList();
            foreach (Match m in Word.Matches(text))
            {
                string w = m.Value;
                if (w.Length < 2 || !char.IsUpper(w[0]) || !w.Skip(1).Any(char.IsLower)) continue; // "ok", "NO", "I"
                string n = Norm(w);
                if (vocabulary.Contains(n) || Common.Contains(n) || bad.Contains(w)) continue;
                if (StartsSentence(text, m.Index) && !GivenNames.Contains(n) && !cast.Any(c => Misspelt(n, c))) continue;
                bad.Add(w);
            }
            return bad;
        }

        private static bool StartsSentence(string s, int i)
        {
            for (int j = i - 1; j >= 0; j--)
            {
                char ch = s[j];
                if (ch == '.' && AfterTitle(s, j)) return false; // "Mr. Tanaka" is mid-sentence
                if (ch == '\n' || ".!?…:;".IndexOf(ch) >= 0) return true;
                if (char.IsWhiteSpace(ch) || "\"'“”‘’«»([¡¿*_—–-".IndexOf(ch) >= 0) continue;
                return false;
            }
            return true;
        }

        /// <summary>One letter added or dropped: "marcho" / "marco". A changed letter is not counted ("hablo" / "pablo").</summary>
        private static bool Misspelt(string w, string name)
        {
            if (name.Length < 4 || Math.Abs(w.Length - name.Length) != 1) return false;
            string longer = w.Length > name.Length ? w : name, shorter = w.Length > name.Length ? name : w;
            for (int i = 0; i < longer.Length; i++)
                if (longer.Remove(i, 1) == shorter) return true;
            return false;
        }

        private static readonly HashSet<string> Titles = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "Mr", "Mrs", "Ms", "Dr", "Sr", "Sra", "Srta", "Prof", "St" };

        /// <summary>True when the full stop at <paramref name="dot"/> ends a title such as "Mr." or "Sra.".</summary>
        private static bool AfterTitle(string s, int dot)
        {
            int start = dot;
            while (start > 0 && char.IsLetter(s[start - 1])) start--;
            return start < dot && Titles.Contains(s.Substring(start, dot - start));
        }

        /// <summary>"Ángela's" -> "angela": no case, no accents, no possessive.</summary>
        private static string Norm(string w)
        {
            w = Regex.Replace(w, @"['’]s$", "", RegexOptions.IgnoreCase);
            var sb = new StringBuilder();
            foreach (char ch in w.Normalize(NormalizationForm.FormD))
                if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) sb.Append(char.ToLowerInvariant(ch));
            return sb.ToString();
        }
    }

    /// <summary>
    /// The game is in English. Small models often answer a Spanish question in Spanish whatever the prompt says, so
    /// the engine counts common function words of each language: a reply with clearly more Spanish ones is rejected.
    /// Names and single borrowed words ("¿Borja?", "patio") do not trip it.
    /// </summary>
    public static class EnglishGuard
    {
        private static readonly HashSet<string> Spanish = new HashSet<string>
        {
            "que", "qué", "el", "los", "las", "por", "con", "una", "pero", "está", "estaba", "estoy", "estás", "para",
            "muy", "también", "cuando", "porque", "nada", "algo", "yo", "mi", "tú", "eso", "esto", "aquí", "del", "se",
            "lo", "le", "es", "fue", "como", "sí", "vi", "sé", "hay", "ya", "su", "sus", "nos", "te", "un", "y", "de",
            "en", "la", "ni", "puedo", "creo", "sabes", "nadie", "noche", "anoche",
        };

        private static readonly HashSet<string> English = new HashSet<string>
        {
            "the", "and", "was", "i", "you", "is", "to", "of", "it", "that", "in", "with", "but", "not", "at", "my",
            "what", "he", "she", "we", "have", "did", "do", "there", "this", "were", "be", "on", "for", "a", "an",
            "saw", "know", "don't", "didn't", "i'm", "your", "her", "his", "they", "just", "night", "nobody",
        };

        public static bool IsEnglish(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return true;
            int es = 0, en = 0;
            foreach (Match m in Regex.Matches(text.ToLowerInvariant(), @"\p{L}+(?:'\p{L}+)?"))
            {
                if (Spanish.Contains(m.Value)) es++;
                if (English.Contains(m.Value)) en++;
            }
            return !(es >= 3 && es > en);
        }
    }

    /// <summary>Which clues one action may reveal, decided by the rules, not by the LLM.</summary>
    public sealed class ClueAccess
    {
        public HashSet<string> Revealable { get; } = new HashSet<string>();
        public List<ClueView> RevealableViews { get; } = new List<ClueView>();
        /// <summary>Key clues here that need a skill nobody used (the LLM may hint at them).</summary>
        public List<KeyClue> LockedHere { get; } = new List<KeyClue>();
        /// <summary>Locked key clues this action's skill opens: always revealed, whatever the LLM answers.</summary>
        public List<string> SkillOpened { get; } = new List<string>();

        public static ClueAccess For(ActionRequest req)
        {
            var a = new ClueAccess();
            var c = req.Case;
            var found = new HashSet<string>(req.FoundClues ?? new List<string>());
            void Add(string id)
            {
                if (string.IsNullOrEmpty(id) || found.Contains(id) || !a.Revealable.Add(id)) return;
                var v = c.Find(id);
                if (v != null) a.RevealableViews.Add(v); else a.Revealable.Remove(id);
            }
            bool SkillOpens(KeyClue k) =>
                (req.UsesOwnSkill && req.DetectiveSkill == k.requires_skill) ||
                (req.AsksNpcSkill && req.TargetNpc != null && req.NpcSkill == k.requires_skill && req.TrustBefore > 0);

            foreach (var k in c.key_clues.Where(k => k.location == req.Location && !found.Contains(k.id)))
            {
                if (string.IsNullOrEmpty(k.requires_skill)) { if (req.TargetNpc == null) Add(k.id); }
                else if (SkillOpens(k)) { Add(k.id); if (a.Revealable.Contains(k.id)) a.SkillOpened.Add(k.id); }
                else if (req.TargetNpc == null) a.LockedHere.Add(k);
            }

            if (req.TargetNpc == null)
            {
                foreach (var f in c.false_clues.Where(f => f.location == req.Location)) Add(f.id);
                foreach (var m in c.minor_clues.Where(m => m.location == req.Location && (m.source == "scene" || string.IsNullOrEmpty(m.source)))) Add(m.id);
                return a;
            }

            // Talking: own testimonies, plus what this NPC knows if they don't distrust the Detective.
            string npc = req.TargetNpc;
            foreach (var m in c.minor_clues.Where(m => m.source == npc)) Add(m.id);
            var secret = c.npc_secrets.FirstOrDefault(s => s.character == npc);
            if (secret != null && req.TrustBefore >= 0)
            {
                bool guilty = !c.IsSuicide && (npc == c.killer || npc == c.accomplice);
                foreach (var id in secret.knows ?? new List<string>())
                {
                    var k = c.key_clues.FirstOrDefault(x => x.id == id);
                    if (k != null && !string.IsNullOrEmpty(k.requires_skill)) continue;           // locked: needs the skill
                    if (k != null && guilty && (k.points_to == c.killer || k.points_to == c.accomplice)) continue; // won't incriminate themselves
                    Add(id);
                }
            }
            return a;
        }
    }
}
