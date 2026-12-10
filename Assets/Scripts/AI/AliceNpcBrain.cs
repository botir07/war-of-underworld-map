using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Networking;
using Random = UnityEngine.Random;

namespace ProjectAlice
{
    [RequireComponent(typeof(NavMeshAgent))]
    public class AliceNpcBrain : MonoBehaviour
    {
        public const string ResourceTag = "Resource";

        [Header("ALICE Server")]
        [Tooltip("Full URL of the ALICE decision endpoint on the laptop (LAN IP).")]
        public string serverUrl = "http://192.168.1.100:8000/decide";
        public string npcId = "npc_01";
        [Tooltip("Scout / Collector / Guard ...")]
        public string personalityRole = "Scout";
        [Min(0.5f)] public float decisionInterval = 2.0f;
        [Range(1, 10)] public int requestTimeoutSeconds = 2;
        [Tooltip("While offline, how often (seconds) to try the server again.")]
        [Min(1f)] public float offlineRetryInterval = 10f;

        [Header("Gameplay")]
        public float collectRadius = 2.5f;
        public int rewardPerResource = 10;
        public float resourceRespawnDelay = 15f;
        public float localWanderRadius = 15f;
        public Transform[] patrolPoints;

        [Header("Navigation")]
        [Tooltip("Baked by Project ALICE -> Generate Training Arena.")]
        public NavMeshData arenaNavMesh;

        [Header("Debug")]
        public TextMesh thoughtLabel;
        public bool logThoughtsToConsole = true;

        [Header("Runtime (read only)")]
        [SerializeField] private int score;
        [SerializeField] private bool serverOnline;
        [SerializeField] private string currentAction = AliceActions.Idle;
        [SerializeField] private string lastActionResult = AliceActionResults.None;
        [SerializeField] private string currentThought = "";

        private const float StuckSpeedSqr = 0.01f;
        private const float StuckTime = 1.5f;

        private static readonly List<AliceNpcBrain> s_brains = new List<AliceNpcBrain>();
        private static GameObject[] s_resources;
        private static NavMeshDataInstance s_navMeshInstance;
        private static int s_navMeshUsers;
        private static bool s_offlineWarningShown;
        private static bool s_onlineMessageShown;

        private NavMeshAgent _agent;
        private bool _usesSharedNavMesh;
        private bool _moving;
        private float _stuckTimer;
        private GameObject _collectTarget;
        private int _patrolIndex = -1;
        private float _nextServerRetryTime;
        private string _lastLoggedThought;

        public int Score => score;
        public bool ServerOnline => serverOnline;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            s_brains.Clear();
            s_resources = null;
            s_navMeshInstance = default;
            s_navMeshUsers = 0;
            s_offlineWarningShown = false;
            s_onlineMessageShown = false;
        }

        private void Awake()
        {
            _agent = GetComponent<NavMeshAgent>();
            RegisterNavMesh();

            if (!_agent.enabled)
                _agent.enabled = true;

            if (!_agent.isOnNavMesh && NavMesh.SamplePosition(transform.position, out var hit, 5f, NavMesh.AllAreas))
                _agent.Warp(hit.position);
        }

        private void OnEnable()
        {
            if (!s_brains.Contains(this))
                s_brains.Add(this);
        }

        private void OnDisable()
        {
            s_brains.Remove(this);
        }

        private void OnDestroy()
        {
            if (!_usesSharedNavMesh)
                return;
            s_navMeshUsers--;
            if (s_navMeshUsers <= 0 && s_navMeshInstance.valid)
            {
                s_navMeshInstance.Remove();
                s_navMeshInstance = default;
            }
        }

        private void Start()
        {
            CacheResources();
            SetThought($"Online as {personalityRole}.");
            StartCoroutine(DecisionLoop());
        }

        private void RegisterNavMesh()
        {
            if (arenaNavMesh == null)
                return;
            if (!s_navMeshInstance.valid)
                s_navMeshInstance = NavMesh.AddNavMeshData(arenaNavMesh);
            _usesSharedNavMesh = true;
            s_navMeshUsers++;
        }

        private static void CacheResources()
        {
            if (s_resources != null)
                return;
            try
            {
                s_resources = GameObject.FindGameObjectsWithTag(ResourceTag);
            }
            catch (UnityException)
            {
                s_resources = Array.Empty<GameObject>();
                Debug.LogWarning($"[ALICE] Tag '{ResourceTag}' is not defined. Run Project ALICE -> Generate Training Arena.");
            }
        }

        // ---------------------------------------------------------------- Loop

        private IEnumerator DecisionLoop()
        {
            yield return new WaitForSeconds(Random.Range(0f, decisionInterval));
            var wait = new WaitForSeconds(decisionInterval);

            while (true)
            {
                if (!serverOnline && Time.time < _nextServerRetryTime)
                    RunLocalFallback();
                else
                    yield return RequestDecision();

                yield return wait;
            }
        }

        private IEnumerator RequestDecision()
        {
            if (!Uri.TryCreate(serverUrl, UriKind.Absolute, out _))
            {
                HandleServerFailure($"Invalid serverUrl '{serverUrl}'");
                yield break;
            }

            string body = JsonUtility.ToJson(BuildState());

            using var request = new UnityWebRequest(serverUrl, UnityWebRequest.kHttpVerbPOST);
            request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body));
            request.downloadHandler = new DownloadHandlerBuffer();
            request.SetRequestHeader("Content-Type", "application/json");
            request.timeout = requestTimeoutSeconds;

            UnityWebRequestAsyncOperation operation = null;
            string sendError = null;
            try
            {
                operation = request.SendWebRequest();
            }
            catch (Exception e)
            {
                // e.g. InvalidOperationException when "Allow downloads over HTTP" is disabled.
                sendError = e.Message;
            }

            if (sendError != null)
            {
                HandleServerFailure(sendError);
                yield break;
            }

            yield return operation;

            if (this == null)
                yield break;

            if (request.result != UnityWebRequest.Result.Success)
            {
                HandleServerFailure($"{request.result}: {request.error}");
                yield break;
            }

            AliceDecision decision = null;
            string parseError = null;
            try
            {
                decision = JsonUtility.FromJson<AliceDecision>(request.downloadHandler.text);
            }
            catch (Exception e)
            {
                parseError = e.Message;
            }

            if (decision == null || string.IsNullOrWhiteSpace(decision.action))
            {
                HandleServerFailure($"Invalid response JSON ({parseError ?? "missing 'action'"})");
                yield break;
            }

            if (!serverOnline && !s_onlineMessageShown)
            {
                s_onlineMessageShown = true;
                Debug.Log($"[ALICE] Connected to ALICE server at {serverUrl}.");
            }
            serverOnline = true;
            ExecuteDecision(decision);
        }

        private void HandleServerFailure(string reason)
        {
            serverOnline = false;
            _nextServerRetryTime = Time.time + offlineRetryInterval;

            if (!s_offlineWarningShown)
            {
                s_offlineWarningShown = true;
                s_onlineMessageShown = false;
                Debug.LogWarning($"[ALICE] Server unreachable ({reason}). NPCs switched to local offline mode and will keep retrying every {offlineRetryInterval:0}s.");
            }

            RunLocalFallback();
        }

        private void RunLocalFallback()
        {
            currentAction = AliceActions.MoveTo;
            if (TryGetRandomNavMeshPoint(transform.position, localWanderRadius, out var point))
                MoveTo(point);
            SetThought("Offline: exploring locally.");
        }

        // ---------------------------------------------------------- Perception

        private AliceNpcState BuildState()
        {
            Vector3 position = transform.position;
            var state = new AliceNpcState
            {
                npc_id = npcId,
                role = personalityRole,
                position = new AliceVector3(position),
                forward = new AliceVector3(transform.forward),
                last_action = currentAction,
                last_action_result = lastActionResult,
                score = score,
                game_time = Time.time
            };

            GameObject nearest = FindNearestResource(position, out float nearestDistance, out int available);
            state.available_resource_count = available;
            state.has_nearest_resource = nearest != null;
            if (nearest != null)
            {
                state.nearest_resource_name = nearest.name;
                state.nearest_resource_position = new AliceVector3(nearest.transform.position);
                state.nearest_resource_distance = nearestDistance;
            }

            foreach (var other in s_brains)
            {
                if (other == null || other == this)
                    continue;
                Vector3 otherPos = other.transform.position;
                state.other_npcs.Add(new AliceOtherNpc
                {
                    npc_id = other.npcId,
                    role = other.personalityRole,
                    position = new AliceVector3(otherPos),
                    distance = Vector3.Distance(position, otherPos)
                });
            }

            return state;
        }

        private static GameObject FindNearestResource(Vector3 from, out float distance, out int available)
        {
            GameObject best = null;
            distance = float.MaxValue;
            available = 0;
            if (s_resources == null)
                return null;

            foreach (var res in s_resources)
            {
                if (res == null || !res.activeInHierarchy)
                    continue;
                available++;
                float d = Vector3.Distance(from, res.transform.position);
                if (d < distance)
                {
                    distance = d;
                    best = res;
                }
            }

            if (best == null)
                distance = -1f;
            return best;
        }

        // ------------------------------------------------------------- Actions

        private void ExecuteDecision(AliceDecision decision)
        {
            string action = decision.action.Trim().ToLowerInvariant();
            bool continuePatrol = action == AliceActions.Patrol && currentAction == AliceActions.Patrol && _moving;
            currentAction = action;
            _collectTarget = null;

            switch (action)
            {
                case AliceActions.MoveTo:
                    if (decision.target == null)
                        lastActionResult = AliceActionResults.InvalidTarget;
                    else
                        MoveTo(decision.target.ToVector3());
                    break;
                case AliceActions.Collect:
                    Collect();
                    break;
                case AliceActions.Patrol:
                    if (!continuePatrol)
                        Patrol();
                    break;
                case AliceActions.Idle:
                    StopMoving();
                    lastActionResult = AliceActionResults.Success;
                    break;
                default:
                    StopMoving();
                    lastActionResult = AliceActionResults.UnknownAction;
                    break;
            }

            string thought = string.IsNullOrWhiteSpace(decision.thought) ? action : decision.thought;
            if (!string.IsNullOrWhiteSpace(decision.say))
                thought += $"\n\"{decision.say}\"";
            SetThought(thought);
        }

        private void MoveTo(Vector3 target)
        {
            if (!_agent.isOnNavMesh || !NavMesh.SamplePosition(target, out var hit, 3f, NavMesh.AllAreas))
            {
                StopMoving();
                lastActionResult = AliceActionResults.InvalidTarget;
                return;
            }

            if (_agent.SetDestination(hit.position))
            {
                _moving = true;
                _stuckTimer = 0f;
                lastActionResult = AliceActionResults.InProgress;
            }
            else
            {
                StopMoving();
                lastActionResult = AliceActionResults.InvalidTarget;
            }
        }

        private void StopMoving()
        {
            _moving = false;
            if (_agent.isOnNavMesh)
                _agent.ResetPath();
        }

        private void Collect()
        {
            GameObject nearest = FindNearestResource(transform.position, out float distance, out _);
            if (nearest == null)
            {
                StopMoving();
                lastActionResult = AliceActionResults.NoResourceInRange;
                return;
            }

            if (distance <= collectRadius)
            {
                CollectResource(nearest);
                return;
            }

            _collectTarget = nearest;
            MoveTo(nearest.transform.position);
        }

        private void CollectResource(GameObject resource)
        {
            StopMoving();
            _collectTarget = null;
            score += rewardPerResource;
            lastActionResult = AliceActionResults.Collected;
            resource.SetActive(false);
            StartCoroutine(RespawnResource(resource));
            if (logThoughtsToConsole)
                Debug.Log($"[ALICE] {npcId} collected {resource.name} (+{rewardPerResource}, score {score}).");
        }

        private IEnumerator RespawnResource(GameObject resource)
        {
            yield return new WaitForSeconds(resourceRespawnDelay);
            if (resource != null)
                resource.SetActive(true);
        }

        private void Patrol()
        {
            if (patrolPoints != null && patrolPoints.Length > 0)
            {
                for (int i = 0; i < patrolPoints.Length; i++)
                {
                    _patrolIndex = (_patrolIndex + 1) % patrolPoints.Length;
                    if (patrolPoints[_patrolIndex] != null)
                    {
                        MoveTo(patrolPoints[_patrolIndex].position);
                        return;
                    }
                }
            }

            if (TryGetRandomNavMeshPoint(transform.position, localWanderRadius, out var point))
                MoveTo(point);
            else
                lastActionResult = AliceActionResults.InvalidTarget;
        }

        private static bool TryGetRandomNavMeshPoint(Vector3 center, float radius, out Vector3 point)
        {
            for (int i = 0; i < 10; i++)
            {
                Vector2 offset = Random.insideUnitCircle * radius;
                Vector3 candidate = center + new Vector3(offset.x, 0f, offset.y);
                if (NavMesh.SamplePosition(candidate, out var hit, 2f, NavMesh.AllAreas))
                {
                    point = hit.position;
                    return true;
                }
            }
            point = center;
            return false;
        }

        // -------------------------------------------------------------- Update

        private void Update()
        {
            if (!_agent.isOnNavMesh)
                return;

            if (_collectTarget != null)
            {
                if (!_collectTarget.activeInHierarchy)
                {
                    StopMoving();
                    _collectTarget = null;
                    lastActionResult = AliceActionResults.NoResourceInRange;
                    return;
                }
                else if (Vector3.Distance(transform.position, _collectTarget.transform.position) <= collectRadius)
                {
                    CollectResource(_collectTarget);
                    return;
                }
            }

            if (!_moving || _agent.pathPending)
                return;

            if (_agent.pathStatus != NavMeshPathStatus.PathComplete)
            {
                _moving = false;
                lastActionResult = AliceActionResults.Blocked;
                return;
            }

            if (_agent.remainingDistance <= _agent.stoppingDistance + 0.1f)
            {
                _moving = false;
                if (_collectTarget == null)
                    lastActionResult = AliceActionResults.Success;
                return;
            }

            if (_agent.velocity.sqrMagnitude < StuckSpeedSqr)
            {
                _stuckTimer += Time.deltaTime;
                if (_stuckTimer >= StuckTime)
                {
                    StopMoving();
                    lastActionResult = AliceActionResults.Blocked;
                }
            }
            else
            {
                _stuckTimer = 0f;
            }
        }

        private void LateUpdate()
        {
            if (thoughtLabel == null)
                return;
            Camera cam = Camera.main;
            if (cam != null)
                thoughtLabel.transform.rotation = Quaternion.LookRotation(thoughtLabel.transform.position - cam.transform.position);
        }

        private void SetThought(string thought)
        {
            currentThought = thought;
            if (thoughtLabel != null)
                thoughtLabel.text = $"{npcId} [{personalityRole}] {score}pt\n{currentAction}: {thought}";

            if (logThoughtsToConsole && thought != _lastLoggedThought)
            {
                _lastLoggedThought = thought;
                Debug.Log($"[ALICE] {npcId} ({personalityRole}) {currentAction}: {thought.Replace('\n', ' ')}");
            }
        }

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = Color.yellow;
            Gizmos.DrawWireSphere(transform.position, collectRadius);
        }
    }
}
