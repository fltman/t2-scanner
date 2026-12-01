using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace T2
{
    // Svaret från bildanalysen. Fältnamnen följer JSON-schemat i Prompts.ScanSchema.
    [Serializable]
    public class Target
    {
        public string label = "";
        public string kind = "object";
        [JsonProperty("box_2d")] public int[] box = { 400, 400, 600, 600 }; // [ymin, xmin, ymax, xmax], 0-1000
        public List<string> visual = new List<string>();
        public string threat = "NONE";
        public float match = 0.9f;
    }

    [Serializable]
    public class ScanResult
    {
        public string scene = "";
        public List<Target> targets = new List<Target>();
        public int primary;
        public string assessment = "";
        public List<string> responses = new List<string>();
        public int pick;
        public string sfx = "lock";
        [JsonProperty("mission_found")] public bool missionFound;
        [JsonProperty("mission_index")] public int missionIndex = -1;
        [JsonProperty("mission_line")] public string missionLine = "";
    }

    // Svaret från röstuppdraget.
    [Serializable]
    public class MissionResult
    {
        public string heard = "";
        public string mission = "";
        public string target = "";
        public string quip = "";
    }
}
