using System;
using System.Collections.Generic;

namespace MysteryGame.Core
{
    // Mirrors narrative/master_system_prompt.md "Output". Public fields + [Serializable]
    // so it works with both UnityEngine.JsonUtility and Newtonsoft.Json.
    // NOTE: JsonUtility turns JSON null strings into "" - use IsNullOrEmpty checks.

    [Serializable]
    public class CaseFile
    {
        public int case_number;
        public string case_type;      // "standard" | "accomplice" | "suicide"
        public string victim;
        public string killer;         // null/"" for suicide
        public string accomplice;     // null/"" unless accomplice
        public string weapon;
        public string motive;
        public string crime_location;
        public string time_of_death;
        public string truth_summary;
        public string crime_scene_prompt;
        public string host_announcement;
        public Autopsy autopsy;           // shown to the player at discovery; never names the culprit
        public List<KeyClue> key_clues = new List<KeyClue>();
        public List<MinorClue> minor_clues = new List<MinorClue>();
        public List<FalseClue> false_clues = new List<FalseClue>();
        public List<NpcSecret> npc_secrets = new List<NpcSecret>();

        public bool IsSuicide => case_type == "suicide";

        /// <summary>The id the Detective must vote for. Suicide -> the special "suicide" vote.</summary>
        public string CorrectVote => IsSuicide ? SuicideVote : killer;

        public const string SuicideVote = "__suicide__";

        /// <summary>Builds the reveal from the canonical case fields instead of model-authored prose.</summary>
        public string CanonicalTruthSummary(GameContext ctx)
        {
            if (ctx == null || string.IsNullOrWhiteSpace(victim) || string.IsNullOrWhiteSpace(crime_location) ||
                string.IsNullOrWhiteSpace(time_of_death) || string.IsNullOrWhiteSpace(weapon) ||
                string.IsNullOrWhiteSpace(motive))
                return "";

            string victimName = ctx.NameOf(victim);
            string location = ctx.DisplayLocation(crime_location);
            if (IsSuicide)
                return $"{victimName} died by suicide at {location} at {time_of_death}. Method: {weapon}. Motive: {motive}";

            if (string.IsNullOrWhiteSpace(killer)) return "";
            string summary = $"{ctx.NameOf(killer)} killed {victimName} at {location} at {time_of_death} using {weapon}. Motive: {motive}";
            if (!string.IsNullOrWhiteSpace(accomplice))
                summary += $" {ctx.NameOf(accomplice)} assisted the killer.";
            return summary;
        }

        /// <summary>Builds the culprit's hidden motive from the same authoritative case fields.</summary>
        public string CanonicalKillerSecret(GameContext ctx)
        {
            if (ctx == null || IsSuicide || string.IsNullOrWhiteSpace(killer) ||
                string.IsNullOrWhiteSpace(victim) || string.IsNullOrWhiteSpace(motive))
                return "";
            return $"I killed {ctx.NameOf(victim)} because {motive.Trim().TrimEnd('.')}.";
        }

        /// <summary>
        /// The autopsy to show. If the LLM left it out (older prompt versions), a minimal one is
        /// derived from the case so the screen is never empty. JsonUtility creates an empty object
        /// instead of null, hence the IsNullOrEmpty check.
        /// </summary>
        public Autopsy AutopsyOrDefault()
        {
            if (autopsy != null && !string.IsNullOrEmpty(autopsy.cause_of_death)) return autopsy;
            return new Autopsy
            {
                time_of_death_window = Autopsy.WindowAround(time_of_death, 15, 15),
                cause_of_death = "Under examination.",
                body_condition = "The body was found at the scene.",
                signs_of_struggle = "Unknown.",
                found_by = "scene",
                found_at = "07:00",
                notes = "",
            };
        }
    }

    /// <summary>
    /// Autopsy report revealed when the body is found. Clinical and non-graphic. It gives the
    /// Detective facts to check alibis against (time window, cause) but never the culprit.
    /// </summary>
    [Serializable]
    public class Autopsy
    {
        public string time_of_death_window;  // "23:30 - 23:50" (contains time_of_death)
        public string cause_of_death;        // "A heavy blow to the back of the head"
        public string body_condition;        // pose, where it lay, non-graphic marks
        public string signs_of_struggle;     // "A toppled chair, scattered books" / "None"
        public string found_by;              // character id, or "scene" if an announcement found it
        public string found_at;              // "07:10"
        public string notes;                 // extra forensic detail useful for the investigation

        /// <summary>"23:40" -> "23:25 - 23:55". Returns "Unknown" if the time can't be parsed.</summary>
        public static string WindowAround(string hhmm, int minutesBefore, int minutesAfter)
        {
            if (string.IsNullOrEmpty(hhmm)) return "Unknown";
            var parts = hhmm.Split(':');
            if (parts.Length != 2 || !int.TryParse(parts[0], out int h) || !int.TryParse(parts[1], out int m)) return "Unknown";
            int t = h * 60 + m;
            return Fmt(t - minutesBefore) + " - " + Fmt(t + minutesAfter);
        }

        private static string Fmt(int minutes)
        {
            minutes = ((minutes % 1440) + 1440) % 1440;
            return $"{minutes / 60:00}:{minutes % 60:00}";
        }
    }

    [Serializable]
    public class KeyClue
    {
        public string id, name, location, description, points_to, requires_skill, image_prompt;
    }

    [Serializable]
    public class MinorClue
    {
        public string id, location, description, source;
    }

    [Serializable]
    public class FalseClue
    {
        public string id, location, description, planted_by, points_to;
    }

    [Serializable]
    public class NpcSecret
    {
        public string character, alibi, secret;
        public bool is_lying;
        public List<string> knows = new List<string>();
    }
}
