using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MysteryGame.Core
{
    // Mirrors narrative/game_context.json (the world state sent with every case request).
    [Serializable]
    public class GameContext
    {
        public string school_name;
        public List<string> locations = new List<string>();
        public string dormitory_prefix = "dorm_";
        public string dormitory_description;
        public List<LocationInfo> location_info = new List<LocationInfo>();
        public List<CharacterInfo> characters = new List<CharacterInfo>();
        public string detective;
        public List<string> alive = new List<string>();
        public int case_number = 1;
        public List<string> used_case_types = new List<string>();   // case types of earlier cases this run

        // Filled by the plot agent's story arc (GameRun.ContextForCurrentCase); empty in game_context.json.
        public string story_premise = "";                            // why the students are locked in
        public string story_thread = "";                             // what this case must add to the overarching story
        public List<string> previous_cases = new List<string>();    // one-line summaries of the solved cases

        public CharacterInfo Character(string id) => characters.FirstOrDefault(c => c.id == id);

        public LocationInfo Location(string id) => location_info?.FirstOrDefault(l => l.id == id);

        /// <summary>Visual description of a room (or the shared dorm template) for image prompts.</summary>
        public string DescribeLocation(string location)
        {
            if (IsDorm(location)) return dormitory_description;
            return Location(location)?.description;
        }

        public string NameOf(string id)
        {
            if (string.IsNullOrEmpty(id)) return "?";
            return Character(id)?.name ?? id;
        }

        public string SkillOf(string id) => Character(id)?.skill;

        public string DormOf(string id) => dormitory_prefix + id;

        public bool IsDorm(string location) => location != null && location.StartsWith(dormitory_prefix, StringComparison.Ordinal);

        /// <summary>Owner id of a dorm location, or null for a common room.</summary>
        public string DormOwner(string location) => IsDorm(location) ? location.Substring(dormitory_prefix.Length) : null;

        /// <summary>Common rooms + the dorm of every character in <paramref name="aliveIds"/>.</summary>
        public List<string> AllLocations(IEnumerable<string> aliveIds) =>
            locations.Concat(aliveIds.Select(DormOf)).ToList();

        /// <summary>"computer_lab" -> "Computer Lab", "dorm_alba" -> "Alba's Bedroom" (each student's room is themed on their talent: Resources/Backgrounds/dorm_<id>.jpg).</summary>
        public string DisplayLocation(string location)
        {
            if (string.IsNullOrEmpty(location)) return "?";
            var owner = DormOwner(location);
            if (owner != null) return NameOf(owner) + "'s Bedroom";
            var info = Location(location);
            if (info != null && !string.IsNullOrEmpty(info.name)) return info.name;
            return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(location.Replace('_', ' '));
        }

        /// <summary>Copy with a new alive list / detective / case number (what goes to the LLM each case).</summary>
        public GameContext Snapshot(IEnumerable<string> aliveIds, string detectiveId, int caseNumber,
                                    IEnumerable<string> usedCaseTypes = null) => new GameContext
        {
            school_name = school_name,
            locations = new List<string>(locations),
            dormitory_prefix = dormitory_prefix,
            dormitory_description = dormitory_description,
            location_info = new List<LocationInfo>(location_info ?? new List<LocationInfo>()),
            characters = new List<CharacterInfo>(characters),
            detective = detectiveId,
            alive = aliveIds.ToList(),
            case_number = caseNumber,
            used_case_types = (usedCaseTypes ?? Enumerable.Empty<string>()).ToList(),
        };
    }

    [Serializable]
    public class CharacterInfo
    {
        public string id, name, skill;
        public string gender;         // "female" | "male": pronouns for the LLM and the body in live images
        public string skill_detail;   // what the skill can uncover (sent to the LLM)
        public string personality;
        public string visual_dna;     // fixed appearance text for live image prompts (brief Option B)

        public bool HasSkill => !string.IsNullOrEmpty(skill) && skill != "TBD";

        public bool IsFemale => string.Equals(gender, "female", System.StringComparison.OrdinalIgnoreCase);
        public bool IsMale => string.Equals(gender, "male", System.StringComparison.OrdinalIgnoreCase);
    }

    [Serializable]
    public class LocationInfo
    {
        public string id, name, description;
    }
}
