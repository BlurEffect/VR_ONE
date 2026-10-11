using System.Collections.Generic;
using UnityEngine;

// Per-faction strategic coordinator. Distributes targets across ships and issues
// faction-wide orders. Ships that have no assigned target fall back to self-scanning.
public class FactionManager : MonoBehaviour
{
    [SerializeField] private List<ShipAI> ships = new();

    [Header("Patrol")]
    [SerializeField] private Transform patrolRouteRoot;

    [Header("Capital Ship Strikes")]
    [Tooltip("Share of this faction's fighters sent against enemy capital ships instead of dogfighting.")]
    [Range(0f, 1f)]
    [SerializeField] private float fighterStrikeShare = 0.3f;

    [Header("Initial Enemies (for testing without a GameManager)")]
    [SerializeField] private List<EnemyEntry> initialEnemies = new();

    private Transform[]      _patrolWaypoints = System.Array.Empty<Transform>();
    private List<EnemyEntry> _enemyTargets    = new();
    private List<Transform>  _enemyFighters   = new();
    private List<Transform>  _capitalCores    = new();
    private List<Transform>  _liveTurrets     = new();

    void Start()
    {
        foreach (EnemyEntry entry in initialEnemies)
            if (entry.target != null) RegisterEnemy(entry.target, entry.shipClass);

        if (patrolRouteRoot != null)
        {
            _patrolWaypoints = new Transform[patrolRouteRoot.childCount];
            for (int i = 0; i < patrolRouteRoot.childCount; i++)
                _patrolWaypoints[i] = patrolRouteRoot.GetChild(i);
        }

        if (_enemyTargets.Count > 0)
            DistributeTargets();
    }

    public void RegisterShip(ShipAI ship)
    {
        if (!ships.Contains(ship))
            ships.Add(ship);
    }

    public void RegisterEnemy(Transform enemy, ShipClass shipClass)
    {
        if (_enemyTargets.Exists(e => e.target == enemy)) return;

        _enemyTargets.Add(new EnemyEntry { target = enemy, shipClass = shipClass });

        // Losing a turret changes the strike pool — re-assign so its attackers move on
        if (shipClass == ShipClass.CapitalShip && enemy.TryGetComponent(out ShipAI capitalAi))
            capitalAi.OnTurretDestroyed += DistributeTargets;
    }

    public void UnregisterEnemy(Transform enemy)
    {
        if (enemy != null && enemy.TryGetComponent(out ShipAI capitalAi))
            capitalAi.OnTurretDestroyed -= DistributeTargets;

        _enemyTargets.RemoveAll(e => e.target == enemy);
    }

    // Capital ships: round-robin over enemy capital ships, else ClearTarget().
    // Fighters: the first fighterStrikeShare of them (by list order, so roles stay stable) are
    // strikers and go for live enemy turrets. The rest prioritize enemy small craft. Either way the
    // fallback chain is small craft -> live turrets -> capital ship core, so the core is only
    // targeted once no enemy fighters and no turrets remain.
    public void DistributeTargets()
    {
        _enemyTargets.RemoveAll(e => e.target == null);
        ships.RemoveAll(s => s == null);

        if (_enemyTargets.Count == 0) { OrderClearTargets(); return; }

        _enemyFighters.Clear();
        _capitalCores.Clear();
        foreach (EnemyEntry e in _enemyTargets)
        {
            if      (e.shipClass == ShipClass.Fighter)     _enemyFighters.Add(e.target);
            else if (e.shipClass == ShipClass.CapitalShip) _capitalCores.Add(e.target);
        }
        CollectLiveTurrets();

        int fighterCount = ships.FindAll(s => s.shipClass == ShipClass.Fighter).Count;
        int strikeCount  = _liveTurrets.Count > 0 ? Mathf.RoundToInt(fighterCount * fighterStrikeShare) : 0;
        int strikeIdx    = 0;

        for (int i = 0; i < ships.Count; i++)
        {
            List<Transform> pool;
            if (ships[i].shipClass == ShipClass.Fighter)
            {
                if (strikeIdx < strikeCount)
                {
                    ships[i].AssignTarget(_liveTurrets[strikeIdx % _liveTurrets.Count]);
                    strikeIdx++;
                    continue;
                }
                pool = _enemyFighters.Count > 0 ? _enemyFighters
                     : _liveTurrets.Count   > 0 ? _liveTurrets
                     : _capitalCores;
            }
            else
            {
                pool = _capitalCores;
            }

            if (pool.Count == 0) { ships[i].ClearTarget(); continue; }
            ships[i].AssignTarget(pool[i % pool.Count]);
        }
    }

    // Live turret positions (on the hull surface) of every enemy capital ship.
    private void CollectLiveTurrets()
    {
        _liveTurrets.Clear();
        foreach (Transform core in _capitalCores)
            if (core.TryGetComponent(out ShipAI capitalAi))
                capitalAi.GetStrikePoints(_liveTurrets);
    }

    // Focus every ship on a single priority target.
    public void OrderAttack(Transform priority)
    {
        foreach (ShipAI ship in ships)
            ship?.AssignTarget(priority);
    }

    // Release all assignments; ships resume autonomous self-scanning.
    public void OrderClearTargets()
    {
        foreach (ShipAI ship in ships)
            ship?.ClearTarget();
    }

    // Order all ships to fly to a position and hold; turret assignments are unaffected.
    public void OrderMoveTo(Transform destination)
    {
        foreach (ShipAI ship in ships)
            ship?.AssignMovementTarget(destination);
    }

    // Release movement order; ships resume patrol or combat steering.
    public void OrderClearMovement()
    {
        foreach (ShipAI ship in ships)
            ship?.ClearMovementTarget();
    }

    void LateUpdate()
    {
        ships.RemoveAll(s => s == null);
        int count = ships.Count;
        if (count == 0) return;

        Vector3 center = Vector3.zero;
        Vector3 dir    = Vector3.zero;
        foreach (ShipAI ship in ships)
        {
            center += ship.transform.position;
            dir    += ship.transform.forward;
        }
        center /= count;
        dir     = (dir / count).normalized;

        foreach (ShipAI ship in ships)
        {
            SteeringAgent agent = ship.SteeringAgent;
            if (agent == null) continue;

            agent.groupCenter    = center;
            agent.groupDirection = dir;

            Vector3 nearestPos = ship.transform.position;
            float   nearestSq  = float.MaxValue;
            foreach (ShipAI other in ships)
            {
                if (other == ship) continue;
                float sq = (other.transform.position - ship.transform.position).sqrMagnitude;
                if (sq < nearestSq) { nearestSq = sq; nearestPos = other.transform.position; }
            }
            agent.neighborPosition = nearestPos;
            agent.patrolWaypoints  = _patrolWaypoints;
        }
    }
}

[System.Serializable]
public struct EnemyEntry
{
    public Transform target;
    public ShipClass shipClass;
}
