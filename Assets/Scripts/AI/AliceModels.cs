using System;
using System.Collections.Generic;
using UnityEngine;

namespace ProjectAlice
{
    [Serializable]
    public class AliceVector3
    {
        public float x;
        public float y;
        public float z;

        public AliceVector3() { }

        public AliceVector3(Vector3 v)
        {
            x = v.x;
            y = v.y;
            z = v.z;
        }

        public Vector3 ToVector3() => new Vector3(x, y, z);
    }

    [Serializable]
    public class AliceOtherNpc
    {
        public string npc_id;
        public string role;
        public AliceVector3 position;
        public float distance;
    }

    /// <summary>NPC -> server (POST body).</summary>
    [Serializable]
    public class AliceNpcState
    {
        public string npc_id;
        public string role;
        public AliceVector3 position;
        public AliceVector3 forward;

        public bool has_nearest_resource;
        public string nearest_resource_name;
        public AliceVector3 nearest_resource_position;
        public float nearest_resource_distance = -1f;
        public int available_resource_count;

        public List<AliceOtherNpc> other_npcs = new List<AliceOtherNpc>();

        public string last_action;
        public string last_action_result;
        public int score;
        public float game_time;
    }

    /// <summary>Server -> NPC (response body).</summary>
    [Serializable]
    public class AliceDecision
    {
        public string action;
        public AliceVector3 target;
        public string thought;
        public string say;
    }

    public static class AliceActions
    {
        public const string MoveTo = "move_to";
        public const string Collect = "collect";
        public const string Patrol = "patrol";
        public const string Idle = "idle";
    }

    public static class AliceActionResults
    {
        public const string None = "none";
        public const string InProgress = "in_progress";
        public const string Success = "success";
        public const string Blocked = "blocked";
        public const string InvalidTarget = "invalid_target";
        public const string Collected = "collected";
        public const string NoResourceInRange = "no_resource_in_range";
        public const string UnknownAction = "unknown_action";
    }
}
