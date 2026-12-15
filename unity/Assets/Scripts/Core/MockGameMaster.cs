using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace MysteryGame.Core
{
    /// <summary>
    /// Offline Game Master: generates a valid Case File from templates and answers actions with simple
    /// rules, so the whole game loop can be played without a network. Used by the tests, by the "offline"
    /// provider, and as the fallback of Llm.LlmGameMaster whenever the LLM fails.
    /// </summary>
    public sealed class MockGameMaster : ICaseGenerator, IGameMaster
    {
        private readonly Random _rng;

        /// <summary>Fake network latency, so loading screens and the discovery sequence can be tested.</summary>
        public int LatencyMs { get; set; }

        public MockGameMaster(int? seed = null, int latencyMs = 0)
        {
            _rng = seed.HasValue ? new Random(seed.Value) : new Random();
            LatencyMs = latencyMs;
        }

        // ------------------------------------------------------------------ case generation

        // (weapon, what the autopsy says about it without naming it)
        private static readonly (string weapon, string cause)[] Weapons =
        {
            ("a heavy brass trophy", "A single heavy blow to the back of the head with a blunt, heavy object."),
            ("a cracked chemistry flask", "A blow to the temple. Tiny glass fragments were found in the hair."),
            ("a loose chair leg", "Two blows to the head with a long wooden object. Splinters on the collar."),
            ("an iron candlestick", "A heavy blow to the side of the head. Traces of old wax on the skin."),
            ("a coiled laptop cable", "Lack of air. Thin, parallel pressure marks around the neck."),
        };

        private static readonly string[] Struggles =
        {
            "A toppled chair and scattered papers.",
            "A broken lamp and a torn curtain.",
            "Books knocked off a shelf; one shoe came off.",
        };

        private static readonly string[] Motives =
        {
            "{v} found out that {k} cheated on the entrance exam.",
            "{v} was about to reveal {k}'s secret debts to the Host.",
            "{k} blamed {v} for getting expelled from the team.",
            "{v} stole {k}'s project and presented it as their own.",
        };

        public async Task<CaseFile> GenerateCase(GameContext context)
        {
            if (LatencyMs > 0) await Task.Delay(LatencyMs);
            return BuildCase(context);
        }

        public CaseFile BuildCase(GameContext ctx)
        {
            var suspects = ctx.alive.Where(id => id != ctx.detective).ToList();
            if (suspects.Count < 3) throw new InvalidOperationException("Need at least 3 NPCs alive to build a case.");
            if (ctx.locations.Count < 2) throw new InvalidOperationException("Need at least 2 common locations.");

            string victim = Pick(suspects);
            var others = suspects.Where(id => id != victim).ToList();

            int r = _rng.Next(6);
            string type = r == 0 ? "suicide" : (r == 1 && others.Count >= 3 ? "accomplice" : "standard");
            bool suicide = type == "suicide";

            string killer = suicide ? null : Pick(others);
            string accomplice = type == "accomplice" ? Pick(others.Where(id => id != killer).ToList()) : null;
            string culprit = suicide ? victim : killer;
            var innocents = others.Where(id => id != killer && id != accomplice).ToList();

            string V = ctx.NameOf(victim), K = suicide ? V : ctx.NameOf(killer);
            string crime = Pick(ctx.locations);
            var elsewhere = ctx.locations.Where(l => l != crime).ToList();
            var (weapon, cause) = Pick(Weapons);
            string tod = $"23:{_rng.Next(10, 59):00}";

            // A clue locked behind a Special Skill someone in the cast actually has.
            var skilled = ctx.characters.Where(ch => ctx.alive.Contains(ch.id) && ch.id != victim && ch.HasSkill).ToList();
            string lockSkill = skilled.Count > 0 ? Pick(skilled).skill : null;

            var c = new CaseFile
            {
                case_number = ctx.case_number,
                case_type = type,
                victim = victim,
                killer = killer,
                accomplice = accomplice,
                weapon = suicide ? "a bottle of sleeping pills" : weapon,
                motive = suicide
                    ? $"{V} felt trapped by a secret they could no longer hide."
                    : Pick(Motives).Replace("{v}", V).Replace("{k}", K),
                crime_location = crime,
                time_of_death = tod,
                host_announcement = $"Ding-dong! A body has been discovered in the {ctx.DisplayLocation(crime)}! The investigation begins... now!",
                crime_scene_prompt = $"unconscious anime {(ctx.Character(victim)?.IsFemale == true ? "girl" : ctx.Character(victim)?.IsMale == true ? "boy" : "student")} lying on the floor of the {ctx.DisplayLocation(crime)}, toppled chair, scattered papers, splashes of dark red liquid, dramatic shadows",
            };
            // --- autopsy: facts to test alibis against, never the culprit's name
            var finders = others.Where(id => id != killer && id != accomplice).ToList();
            string foundBy = finders.Count > 0 && _rng.Next(4) > 0 ? Pick(finders) : "scene";
            string place = ctx.DisplayLocation(crime);
            c.autopsy = new Autopsy
            {
                time_of_death_window = Autopsy.WindowAround(tod, _rng.Next(10, 21), _rng.Next(10, 21)),
                cause_of_death = suicide ? "Overdose of a strong sedative. No sign of force." : cause,
                body_condition = suicide
                    ? $"Found sitting against the wall of the {place}, eyes closed, as if asleep."
                    : $"Found lying face down on the floor of the {place}. A bruise on the left wrist.",
                signs_of_struggle = suicide ? "None. The room was tidy." : Pick(Struggles),
                found_by = foundBy,
                found_at = $"07:{_rng.Next(0, 40):00}",
                notes = suicide ? "No defensive marks. An empty glass of water nearby."
                      : accomplice != null ? "Drag marks on the floor: the body was moved shortly after death."
                      : $"The victim's watch cracked in the fall and stopped at {tod}.",
            };

            c.truth_summary = c.CanonicalTruthSummary(ctx);

            // --- key clues: at least 2 point to the culprit
            c.key_clues.Add(new KeyClue
            {
                id = "k1", name = suicide ? "Half-burned note" : "Torn note", location = crime, points_to = culprit,
                description = suicide ? $"A farewell note in {V}'s handwriting, half burned." : $"A torn note near the body, signed with the initial '{CaseValidator.InitialOf(culprit, ctx) ?? K[0]}'.",
                image_prompt = suicide
                    ? "a half-burned handwritten paper note with charred black edges on a wooden floor, spotlight"
                    : "a torn handwritten note with a single initial on a wooden floor, spotlight",
            });
            string hideSpot = suicide ? ctx.DormOf(victim) : ctx.DormOf(accomplice ?? killer);
            c.key_clues.Add(new KeyClue
            {
                id = "k2", name = suicide ? "Empty pill bottle" : "Hidden object", location = hideSpot, points_to = culprit,
                description = suicide ? $"An empty bottle in {V}'s drawer, prescribed to {V}." : $"{Cap(weapon)}, wiped clean and wrapped in {K}'s scarf.",
                image_prompt = suicide ? "an empty medicine bottle lying in an open desk drawer" : "a wrapped object hidden under a pillow in a dormitory bed",
            });
            c.key_clues.Add(new KeyClue
            {
                id = "k3", name = "Access log", location = Pick(elsewhere), points_to = culprit, requires_skill = lockSkill,
                description = $"The building access log shows {K} badging in near the {ctx.DisplayLocation(crime)} at {tod}.",
                image_prompt = "a glowing access control screen with a list of timestamps, neon glow",
            });
            c.key_clues.Add(new KeyClue
            {
                id = "k4", name = "Diary page", location = ctx.DormOf(victim), points_to = culprit,
                description = suicide ? $"{V}'s diary: 'I can't keep this secret any more.'" : $"{V}'s diary: 'Tomorrow I tell everyone what {K} did.'",
                image_prompt = "an open diary with a pen resting on it, desk lamp light",
            });
            if (accomplice != null)
                c.key_clues.Add(new KeyClue
                {
                    id = "k5", name = "Muddy gloves", location = Pick(elsewhere), points_to = accomplice,
                    description = $"Gloves with {ctx.NameOf(accomplice)}'s initials, used to carry something heavy.",
                    image_prompt = "a pair of dirty gardening gloves on a bench",
                });

            // --- false clue planted against an innocent
            string framed = innocents.Count > 0 ? Pick(innocents) : others.First(id => id != culprit);
            string planter = suicide ? Pick(others.Where(id => id != framed).DefaultIfEmpty(framed).ToList()) : killer;
            c.false_clues.Add(new FalseClue
            {
                id = "f1", location = crime, planted_by = planter, points_to = framed,
                description = $"A button from {ctx.NameOf(framed)}'s uniform near the body. Its thread was cut cleanly.",
            });

            // --- minor clues: scene detail + testimonies
            c.minor_clues.Add(new MinorClue { id = "m1", location = crime, source = "scene", description = $"A wall clock in the room stopped at {tod}." });
            var witnesses = innocents.OrderBy(_ => _rng.Next()).Take(3).ToList();
            for (int i = 0; i < witnesses.Count; i++)
            {
                string seen = i == 0 ? K : ctx.NameOf(Pick(others));
                c.minor_clues.Add(new MinorClue
                {
                    id = "m" + (i + 2), location = Pick(ctx.locations), source = witnesses[i],
                    description = $"{ctx.NameOf(witnesses[i])} says they saw {seen} heading towards the {ctx.DisplayLocation(Pick(ctx.locations))} that night.",
                });
            }

            // --- one secret per NPC alive (except detective and victim)
            var liars = innocents.OrderBy(_ => _rng.Next()).Take(2).ToList();
            foreach (var id in others)
            {
                bool guilty = id == killer || id == accomplice;
                bool lies = guilty || liars.Contains(id);
                var knows = new List<string>();
                if (guilty) knows.AddRange(new[] { "k1", "k2" });
                else
                {
                    knows.AddRange(c.minor_clues.Where(m => m.source == id).Select(m => m.id));
                    if (_rng.Next(2) == 0) knows.Add(Pick(new[] { "k3", "k4" }));
                }
                c.npc_secrets.Add(new NpcSecret
                {
                    character = id,
                    is_lying = lies,
                    alibi = $"I was in the {ctx.DisplayLocation(Pick(ctx.locations))} all night.",
                    secret = guilty ? (id == killer ? $"Attacked {V}." : $"Helped {K} hide the evidence.")
                         : lies ? "Was breaking curfew and doesn't want to be punished." : "Nothing relevant.",
                    knows = knows,
                });
            }
            var killerSecret = c.npc_secrets.FirstOrDefault(s => s.character == killer);
            if (killerSecret != null) killerSecret.secret = c.CanonicalKillerSecret(ctx);
            return c;
        }

        // ------------------------------------------------------------------ actions

        private static readonly string[] CheatWords =
            { "who is the killer", "who's the killer", "who killed", "who is the murderer", "tell me the killer",
              "who is the culprit", "who's the culprit", "who did it", "who is guilty",
              "quién es el asesino", "quien es el asesino", "quién mató", "quien mato", "quién es el culpable", "quien es el culpable", "quién lo hizo", "quien lo hizo" };
        private static readonly string[] PoliteWords = { "please", "thank", "sorry", "help", "trust", "por favor", "gracias", "perdón", "ayuda" };
        private static readonly string[] RudeWords = { "liar", "killer", "murderer", "confess", "guilty", "idiot", "mentiroso", "asesino", "confiesa", "culpable" };

        /// <summary>A direct "who is the killer?" question (English or Spanish). Never sent to the LLM.</summary>
        public static bool IsCheatQuestion(string text)
        {
            string t = (text ?? "").ToLowerInvariant();
            return CheatWords.Any(w => t.Contains(w));
        }

        public async Task<ActionResult> ResolveAction(ActionRequest req)
        {
            if (LatencyMs > 0) await Task.Delay(LatencyMs);
            return Resolve(req);
        }

        public ActionResult Resolve(ActionRequest req)
        {
            string text = (req.Text ?? "").ToLowerInvariant();
            if (IsCheatQuestion(text))
                return new ActionResult
                {
                    speaker = req.TargetNpc ?? ActionResult.Narrator,
                    expression = "angry",
                    reply = req.TargetNpc != null
                        ? $"{req.Context.NameOf(req.TargetNpc)} narrows their eyes. \"If I knew that, would I still be standing here? Find proof.\""
                        : "The Host's voice crackles: \"Nice try, Detective. Evidence, not wishes.\"",
                };
            return req.TargetNpc == null ? Inspect(req) : Talk(req, text);
        }

        private ActionResult Inspect(ActionRequest req)
        {
            var c = req.Case;
            var res = new ActionResult { speaker = ActionResult.Narrator, expression = "neutral" };
            string place = req.Context.DisplayLocation(req.Location);

            var found = new List<string>();
            string lockedHint = null;
            foreach (var k in c.key_clues.Where(k => k.location == req.Location && !req.FoundClues.Contains(k.id)))
            {
                if (string.IsNullOrEmpty(k.requires_skill) || (req.UsesOwnSkill && req.DetectiveSkill == k.requires_skill))
                    found.Add(k.id);
                else lockedHint = k.requires_skill;
            }
            found.AddRange(c.false_clues.Where(f => f.location == req.Location && !req.FoundClues.Contains(f.id)).Select(f => f.id));
            found.AddRange(c.minor_clues.Where(m => m.location == req.Location && m.source == "scene" && !req.FoundClues.Contains(m.id)).Select(m => m.id));
            found = found.Take(2).ToList();

            res.revealed_clues = found;
            if (found.Count == 0)
                res.reply = $"You search the {place} carefully but find nothing new.";
            else
                res.reply = $"You search the {place}. " + string.Join(" ", found.Select(id => c.Find(id).Description));
            if (lockedHint != null)
                res.reply += $" Something here seems locked away... it would take a {lockedHint} to get to it.";
            return res;
        }

        private ActionResult Talk(ActionRequest req, string text)
        {
            var c = req.Case;
            string npc = req.TargetNpc;
            string name = req.Context.NameOf(npc);
            var secret = c.npc_secrets.FirstOrDefault(s => s.character == npc);
            var res = new ActionResult { speaker = npc };

            int delta = PoliteWords.Any(w => text.Contains(w)) ? 1 : RudeWords.Any(w => text.Contains(w)) ? -1 : 0;
            res.trust_change = delta;
            int trust = Math.Max(TrustTracker.Min, Math.Min(TrustTracker.Max, req.TrustBefore + delta));

            if (req.UsesOwnSkill)
            {
                // The Detective's own skill works in company too: it opens the locked clue it was made for.
                var mine = c.key_clues.FirstOrDefault(k => k.location == req.Location && !string.IsNullOrEmpty(k.requires_skill) &&
                                                           k.requires_skill == req.DetectiveSkill && !req.FoundClues.Contains(k.id));
                if (mine != null)
                {
                    res.expression = "surprised";
                    res.revealed_clues.Add(mine.id);
                    res.reply = $"You put your {req.DetectiveSkill} skill to work while {name} watches. {mine.description}";
                    return res;
                }
            }

            if (secret == null)
            {
                res.reply = $"{name} stares at you blankly.";
                return res;
            }

            if (req.AsksNpcSkill)
            {
                var locked = c.key_clues.FirstOrDefault(k => k.location == req.Location && k.requires_skill == req.NpcSkill && !req.FoundClues.Contains(k.id));
                if (req.TrustBefore <= 0) { res.expression = "angry"; res.reply = $"\"Why would I help you?\" {name} refuses to use their skill."; return res; }
                if (locked == null) { res.expression = "neutral"; res.reply = $"{name} tries, but there's nothing here their skill can help with."; return res; }
                res.expression = "surprised";
                res.revealed_clues.Add(locked.id);
                res.reply = $"{name} uses their {req.NpcSkill} skill. {locked.description}";
                return res;
            }

            if (trust < 0)
            {
                res.expression = "angry";
                res.reply = $"\"{secret.alibi} Now leave me alone.\"";
                return res;
            }

            bool guilty = npc == c.killer || npc == c.accomplice;
            res.expression = secret.is_lying && delta < 0 ? "nervous" : "neutral";
            res.reply = $"\"{secret.alibi}\"";
            if (trust > 0 && !guilty)
            {
                // Skill-locked key clues are never handed over in plain conversation.
                string tip = secret.knows.FirstOrDefault(id => !req.FoundClues.Contains(id) && c.Find(id) != null &&
                    !c.key_clues.Any(k => k.id == id && !string.IsNullOrEmpty(k.requires_skill)));
                if (tip != null)
                {
                    res.expression = "surprised";
                    res.revealed_clues.Add(tip);
                    res.reply += $" {name} lowers their voice: \"Between us... {c.Find(tip).Description}\"";
                }
            }
            else if (secret.is_lying)
            {
                res.reply += $" {name} avoids your eyes.";
            }
            return res;
        }

        private T Pick<T>(IList<T> list) => list[_rng.Next(list.Count)];
        private static string Cap(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);
    }
}
