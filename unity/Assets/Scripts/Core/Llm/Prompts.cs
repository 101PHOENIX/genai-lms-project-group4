using System;
using System.Collections.Generic;
using System.Linq;

namespace MysteryGame.Core.Llm
{
    /// <summary>Builds the user messages. Only what each call needs is sent (the action call never sees the whole case).</summary>
    public static class Prompts
    {
        /// <summary>
        /// The game state for the case generator (narrative/game_context.json without notes, visual DNA or room
        /// descriptions: the engine adds those to image prompts itself, and free tiers cap the prompt size).
        /// </summary>
        public static string CaseState(GameContext ctx, IJsonCodec json) => json.ToJson(new CaseStateData
        {
            school_name = ctx.school_name,
            locations = ctx.locations,
            dormitory_prefix = ctx.dormitory_prefix,
            characters = ctx.characters.Select(c => new CharacterBrief
            {
                id = c.id, name = c.name, gender = c.gender, skill = c.skill, skill_detail = c.skill_detail, personality = c.personality,
            }).ToList(),
            detective = ctx.detective,
            alive = ctx.alive,
            case_number = ctx.case_number,
            used_case_types = ctx.used_case_types ?? new List<string>(),
            story_premise = ctx.story_premise ?? "",
            story_thread = ctx.story_thread ?? "",
            previous_cases = ctx.previous_cases ?? new List<string>(),
        });

        public static string Action(ActionRequest req, ClueAccess access, IJsonCodec json)
        {
            var ctx = req.Context;
            var c = req.Case;
            var a = c.AutopsyOrDefault();
            var d = new ActionData
            {
                school = ctx.school_name,
                case_number = c.case_number,
                round = req.Round,
                rounds_total = CaseSession.RoundsPerCase,
                dice_tier = req.Tier,
                public_facts = new PublicFacts
                {
                    victim = ctx.NameOf(c.victim),
                    crime_scene = ctx.DisplayLocation(c.crime_location),
                    time_of_death_window = a.time_of_death_window,
                    cause_of_death = a.cause_of_death,
                    body = a.body_condition,
                    signs_of_struggle = a.signs_of_struggle,
                    autopsy_notes = a.notes,
                },
                detective = new Person { id = req.DetectiveId, name = ctx.NameOf(req.DetectiveId), gender = ctx.Character(req.DetectiveId)?.gender, skill = req.DetectiveSkill, skill_detail = ctx.Character(req.DetectiveId)?.skill_detail },
                uses_own_skill = req.UsesOwnSkill,
                action = "talk",
                location = new Place { id = req.Location, name = ctx.DisplayLocation(req.Location), description = ctx.DescribeLocation(req.Location) },
                cast = Cast(ctx, c, req.DetectiveId),
                rooms = (ctx.locations ?? new List<string>()).Select(ctx.DisplayLocation).ToList(), // + each student's bedroom
                asks_npc_skill = req.AsksNpcSkill,
                revealable = access.RevealableViews.Select(v => new ClueBrief { id = v.Id, kind = v.Kind.ToString().ToLowerInvariant(), title = v.Title, description = v.Description }).ToList(),
                locked_here = access.LockedHere.Select(k => new ClueBrief { id = k.id, kind = "key", title = k.name, description = "Locked: needs the " + k.requires_skill + " skill.", requires_skill = k.requires_skill }).ToList(),
                already_found = (req.FoundClues ?? new List<string>()).Select(id => c.Find(id)).Where(v => v != null).Select(v => v.Title).ToList(),
                recent_dialogue = (req.RecentDialogue ?? new List<string>()).ToList(),
                player_text = req.Text,
            };
            if (req.TargetNpc != null)
            {
                var ch = ctx.Character(req.TargetNpc);
                var s = c.npc_secrets.FirstOrDefault(x => x.character == req.TargetNpc);
                string role = c.IsSuicide ? "innocent" : req.TargetNpc == c.killer ? "killer" : req.TargetNpc == c.accomplice ? "accomplice" : "innocent";
                d.npc = new Npc
                {
                    id = req.TargetNpc,
                    name = ctx.NameOf(req.TargetNpc),
                    gender = ch?.gender,
                    skill = ch?.skill,
                    skill_detail = ch?.skill_detail,
                    personality = ch?.personality,
                    trust = req.TrustBefore,
                    role = role,
                    alibi = s?.alibi ?? "I was in my dorm all night.",
                    is_lying = s != null && s.is_lying,
                    secret = s?.secret ?? "Nothing relevant.",
                };
            }
            return json.ToJson(d);
        }

        /// <summary>
        /// Everyone who exists in this school, with whether they are alive. Without this list a small model asked
        /// "who did you see?" makes up a name, because it does not know who the other students are.
        /// </summary>
        public static List<string> Cast(GameContext ctx, CaseFile c, string detectiveId)
        {
            var alive = new HashSet<string>(ctx.alive ?? new List<string>());
            return (ctx.characters ?? new List<CharacterInfo>()).Select(ch =>
            {
                string status = c != null && ch.id == c.victim ? "victim (dead)"
                    : ch.id == detectiveId ? "Detective"
                    : alive.Contains(ch.id) ? "alive"
                    : "dead (earlier case)";
                return ch.name + ": " + status;
            }).ToList();
        }

        // ------------------------------------------------------------------ payload shapes

        [Serializable]
        public class CaseStateData
        {
            public string school_name;
            public List<string> locations;
            public string dormitory_prefix;
            public List<CharacterBrief> characters;
            public string detective;
            public List<string> alive;
            public int case_number;
            public List<string> used_case_types;
            public string story_premise;          // plot agent: why they are locked in
            public string story_thread;           // plot agent: what this case adds to the story
            public List<string> previous_cases;   // solved cases, one line each
        }

        [Serializable]
        public class ActionData
        {
            public string school;
            public int case_number, round, rounds_total;
            public string dice_tier;
            public PublicFacts public_facts;
            public Person detective;
            public bool uses_own_skill;
            public string action;
            public Place location;
            public List<string> cast;   // the only people who exist: "Name: alive | victim (dead) | Detective | dead (earlier case)"
            public List<string> rooms;  // the only common rooms; each student also has "<Name>'s Bedroom"
            public Npc npc;
            public bool asks_npc_skill;
            public List<ClueBrief> revealable;
            public List<ClueBrief> locked_here;
            public List<string> already_found;
            public List<string> recent_dialogue;
            public string player_text;
        }

        [Serializable] public class CharacterBrief { public string id, name, gender, skill, skill_detail, personality; }
        [Serializable] public class PublicFacts { public string victim, crime_scene, time_of_death_window, cause_of_death, body, signs_of_struggle, autopsy_notes; }
        [Serializable] public class Person { public string id, name, gender, skill, skill_detail; }
        [Serializable] public class Place { public string id, name, description; }
        [Serializable] public class ClueBrief { public string id, kind, title, description, requires_skill; }

        [Serializable]
        public class Npc
        {
            public string id, name, gender, skill, skill_detail, personality;
            public int trust;
            public string role, alibi;
            public bool is_lying;
            public string secret;
        }
    }

    /// <summary>Text for live images (brief Option B): [Visual DNA] + [Location] + [Crime details], filter-safe.</summary>
    public static class ImagePrompts
    {
        public static string CrimeScene(CaseFile c, GameContext ctx)
        {
            // ONE body only: the case text and the victim's look describe the same person, so say so explicitly
            // (two separate descriptions made the model draw two bodies).
            var parts = new List<string> { "exactly ONE unconscious student, a single body, nobody else in the scene" };
            if (!string.IsNullOrWhiteSpace(c.crime_scene_prompt)) parts.Add(c.crime_scene_prompt.Trim().TrimEnd('.'));
            var victim = ctx?.Character(c.victim);
            string dna = victim?.visual_dna;
            if (!string.IsNullOrWhiteSpace(dna)) parts.Add("that same single student is " + WithGender(dna, victim));
            else if (victim != null && (victim.IsMale || victim.IsFemale)) parts.Add("that same single student is " + Body(victim));
            string room = ctx?.DescribeLocation(c.crime_location);
            if (!string.IsNullOrWhiteSpace(room)) parts.Add("setting: " + room.Trim().TrimEnd('.'));
            parts.Add("solo, only one person in the whole picture, no second body, no duplicate figure");
            parts.Add(Anatomy);
            return CaseValidator.ScrubImagePrompt(string.Join(", ", parts));
        }

        /// <summary>
        /// Every generated person: the whole body, anatomically correct. Image models otherwise draw a third leg or
        /// arms and legs fused together, especially on bodies lying on the floor.
        /// </summary>
        public const string Anatomy =
            "full body visible from head to feet, correct human anatomy, exactly two arms, two hands and two legs, " +
            "limbs clearly separated in a natural pose, no extra limbs, no missing limbs, no fused or merged limbs";

        /// <summary>"anime student with ..." -> "an anime high-school boy (young man, masculine build) with ...".</summary>
        public static string WithGender(string dna, CharacterInfo who)
        {
            dna = dna.Trim().TrimEnd('.');
            if (who == null || !(who.IsMale || who.IsFemale)) return "an " + dna;
            string noun = who.IsMale ? "anime high-school boy" : "anime high-school girl";
            int i = dna.IndexOf("anime student", StringComparison.OrdinalIgnoreCase);
            string text = i >= 0 ? dna.Substring(0, i) + noun + dna.Substring(i + "anime student".Length) : noun + ", " + dna;
            string article = "aeiou".IndexOf(char.ToLowerInvariant(text[0])) >= 0 ? "an " : "a ";
            return article + text + ", " + Body(who);
        }

        private static string Body(CharacterInfo who) => who.IsMale
            ? "male, young man with a masculine face and build, flat chest"
            : "female, young woman with a feminine face and build";

        /// <summary>Key clue picture. If the clue shows an initial, the picture draws exactly that letter (VERY IMPORTANT).</summary>
        public static string Clue(KeyClue k)
        {
            string p = CaseValidator.ScrubImagePrompt(string.IsNullOrWhiteSpace(k.image_prompt) ? k.name : k.image_prompt);
            var letter = CaseValidator.InitialIn(k.description) ?? CaseValidator.InitialIn(k.name);
            return letter.HasValue ? CaseValidator.PinInitial(p, letter.Value) : p;
        }

        public static string Clue(string description)
        {
            string p = CaseValidator.ScrubImagePrompt(description ?? "");
            var letter = CaseValidator.InitialIn(description);
            return letter.HasValue ? CaseValidator.PinInitial(p, letter.Value) : p;
        }
    }
}
