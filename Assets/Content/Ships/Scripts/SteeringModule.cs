using UnityEngine;

// All functions return velocity vectors (direction * speed) so they can be blended directly.
public static class SteeringModule
{
    // ---------------------------------------------
    // Seek — fly directly towards a target
    // ---------------------------------------------
    public static Vector3 Seek(Vector3 position, Vector3 targetPos, float maxSpeed)
    {
        return (targetPos - position).normalized * maxSpeed;
    }

    // ---------------------------------------------
    // Flee — fly directly away from a target
    // ---------------------------------------------
    public static Vector3 Flee(Vector3 position, Vector3 targetPos, float maxSpeed)
    {
        return (position - targetPos).normalized * maxSpeed;
    }

    // ---------------------------------------------
    // Arrive — seek but decelerate to a stop at target
    // ---------------------------------------------
    public static Vector3 Arrive(Vector3 position, Vector3 targetPos, float maxSpeed, float slowRadius, float arriveRadius)
    {
        Vector3 toTarget = targetPos - position;
        float distance = toTarget.magnitude;

        if (distance < arriveRadius)
            return Vector3.zero;

        return toTarget.normalized * maxSpeed * Mathf.Clamp01(distance / slowRadius);
    }

    // ---------------------------------------------
    // Wander — smooth random wandering in agent-local space
    // ---------------------------------------------
    // wanderTarget is an offset on a unit sphere kept in local space; pass transform.up as the up vector.
    public static Vector3 Wander(Vector3 forward, Vector3 up, ref Vector3 wanderTarget,
                                  float jitter, float radius, float projectDistance, float maxSpeed)
    {
        wanderTarget += new Vector3(
            Random.Range(-1f, 1f) * jitter,
            Random.Range(-1f, 1f) * jitter,
            Random.Range(-1f, 1f) * jitter
        );
        wanderTarget = wanderTarget.normalized * radius;

        // Project sphere ahead in agent-local space, then rotate into world space.
        // Using LookRotation so the sphere always sits in front of wherever the ship is facing.
        Quaternion agentRot = Quaternion.LookRotation(forward, up);
        Vector3 localTarget = Vector3.forward * projectDistance + wanderTarget;
        return (agentRot * localTarget).normalized * maxSpeed;
    }

    // ---------------------------------------------
    // AvoidObstacles — 3D cross of 5 feeler SphereCasts
    // ---------------------------------------------
    // Returns a unit dodge direction (or zero) and the urgency (0..1) of the closest threat.
    // The mask should only contain the AvoidanceVolume layer: smooth, convex/primitive envelopes
    // around capital ships, separate from the detailed hull colliders projectiles hit, so ships
    // don't steer into the crannies between hull parts.
    private static readonly float[]    s_feelerWeights = { 1f, 0.75f, 0.75f, 0.75f, 0.75f };
    private static readonly Collider[] s_overlapBuffer = new Collider[8];
    private const float FeelerAngle = 25f;

    public static Vector3 AvoidObstacles(Transform self, Collider selfCollider, float lookAhead, LayerMask mask,
                                          float shipRadius, out float urgency, bool debugDraw = false)
    {
        Vector3 forward = self.forward;
        Vector3 steer   = Vector3.zero;
        urgency = 0f;

        // Already inside a volume — SphereCasts can't see colliders they start in, so push straight out
        if (TryEscapeVolume(self, selfCollider, mask, shipRadius, out Vector3 escapeDir))
        {
            urgency = 1f;
            return escapeDir;
        }

        // Track the clearest side feeler as a fallback dodge for flat head-on hits
        Vector3 clearestDir  = self.up;
        float   clearestDist = -1f;

        for (int i = 0; i < s_feelerWeights.Length; i++)
        {
            Vector3 dir = i switch
            {
                1 => Quaternion.AngleAxis( FeelerAngle, self.up)    * forward,
                2 => Quaternion.AngleAxis(-FeelerAngle, self.up)    * forward,
                3 => Quaternion.AngleAxis(-FeelerAngle, self.right) * forward, // pitch up
                4 => Quaternion.AngleAxis( FeelerAngle, self.right) * forward, // pitch down
                _ => forward
            };
            float dist = lookAhead * (i == 0 ? 1f : 0.7f);

            bool hitObstacle = Physics.SphereCast(self.position, shipRadius, dir, out RaycastHit hit, dist, mask,
                                                   QueryTriggerInteraction.Ignore);

            float freeDist = hitObstacle ? hit.distance : dist;
            if (i > 0 && freeDist / dist > clearestDist)
            {
                clearestDist = freeDist / dist;
                clearestDir  = dir;
            }

            if (debugDraw)
                Debug.DrawRay(self.position, dir * freeDist, hitObstacle ? Color.red : Color.green);

            if (!hitObstacle)
                continue;

            float u = s_feelerWeights[i] * (1f - hit.distance / dist);
            urgency = Mathf.Max(urgency, u);

            // Push sideways off the surface — never back into it
            Vector3 lateral = Vector3.ProjectOnPlane(hit.normal, forward);
            if (lateral.sqrMagnitude > 0.01f)
                steer += lateral.normalized * u;
        }

        if (urgency <= 0f)
            return Vector3.zero;

        // Head-on hit against a flat face gives no lateral component — turn toward the clearest feeler
        if (steer.sqrMagnitude < 0.0001f)
            steer = Vector3.ProjectOnPlane(clearestDir, forward);

        if (steer.sqrMagnitude < 0.0001f)
            steer = self.up;

        return steer.normalized;
    }

    // Requires primitive or convex colliders on the volume (ComputePenetration / containment overlap).
    private static bool TryEscapeVolume(Transform self, Collider selfCollider, LayerMask mask,
                                         float shipRadius, out Vector3 escapeDir)
    {
        escapeDir = Vector3.zero;
        int count = Physics.OverlapSphereNonAlloc(self.position, shipRadius, s_overlapBuffer, mask,
                                                  QueryTriggerInteraction.Ignore);
        if (count == 0)
            return false;

        bool inside = false;
        for (int i = 0; i < count; i++)
        {
            Collider volume = s_overlapBuffer[i];
            if (selfCollider == null)
            {
                escapeDir += self.position - volume.bounds.center;
                inside = true;
            }
            else if (Physics.ComputePenetration(selfCollider, selfCollider.transform.position, selfCollider.transform.rotation,
                                                volume, volume.transform.position, volume.transform.rotation,
                                                out Vector3 dir, out float dist))
            {
                escapeDir += dir * Mathf.Max(dist, 0.01f);
                inside = true;
            }
        }

        // Only grazing the shell — let the feelers handle it
        if (!inside)
            return false;

        if (escapeDir.sqrMagnitude < 0.0001f)
            escapeDir = self.up;

        escapeDir.Normalize();
        return true;
    }

    // ---------------------------------------------
    // Cohesion — steer toward the center of a group
    // ---------------------------------------------
    public static Vector3 Cohesion(Vector3 position, Vector3 groupCenter, float maxSpeed)
    {
        return (groupCenter - position).normalized * maxSpeed;
    }

    // ---------------------------------------------
    // Separation — steer away from a single neighbor
    // ---------------------------------------------
    public static Vector3 Separation(Vector3 position, Vector3 neighborPos, float desiredSeparation, float maxSpeed)
    {
        Vector3 diff = position - neighborPos;
        float dist = diff.magnitude;

        if (dist >= desiredSeparation || dist <= 0f)
            return Vector3.zero;

        return diff.normalized * (1f - dist / desiredSeparation) * maxSpeed;
    }

    // ---------------------------------------------
    // Alignment — match a group's heading
    // ---------------------------------------------
    public static Vector3 Alignment(Vector3 groupDir, float maxSpeed)
    {
        return groupDir.normalized * maxSpeed;
    }

    // ---------------------------------------------
    // Orbit — circle around a target at a set radius
    // ---------------------------------------------
    public static Vector3 Orbit(Vector3 position, Vector3 targetPos, float orbitRadius, float maxSpeed)
    {
        Vector3 toAgent   = position - targetPos;
        Vector3 tangent   = Vector3.Cross(Vector3.up, toAgent).normalized;
        float   dist      = toAgent.magnitude;
        float   speedScale = dist < orbitRadius ? dist / orbitRadius : orbitRadius / dist;
        return tangent * maxSpeed * speedScale;
    }

    // ---------------------------------------------
    // Pursue — intercept a moving target
    // ---------------------------------------------
    public static Vector3 Pursue(Vector3 position, Vector3 targetPos, Vector3 targetVelocity, float maxSpeed)
    {
        Vector3 toTarget = targetPos - position;
        float prediction = toTarget.magnitude / maxSpeed;
        return Seek(position, targetPos + targetVelocity * prediction, maxSpeed);
    }

    // ---------------------------------------------
    // Evade — escape from a moving pursuer
    // ---------------------------------------------
    public static Vector3 Evade(Vector3 position, Vector3 targetPos, Vector3 targetVelocity, float maxSpeed)
    {
        Vector3 toTarget = targetPos - position;
        float prediction = toTarget.magnitude / maxSpeed;
        Vector3 futurePos = targetPos + targetVelocity * prediction;
        return (position - futurePos).normalized * maxSpeed;
    }

    // ---------------------------------------------
    // Containment — keep agent inside a spherical region
    // ---------------------------------------------
    // Returns zero when safely inside; steers back toward center when the predicted
    // position breaches the region boundary.
    public static Vector3 Containment(Vector3 position, Vector3 velocity,
                                       Vector3 regionCenter, float regionRadius,
                                       float lookAheadTime, float maxSpeed)
    {
        Vector3 predicted = position + velocity * lookAheadTime;
        float distFromCenter = Vector3.Distance(predicted, regionCenter);

        if (distFromCenter < regionRadius)
            return Vector3.zero;

        // Urgency scales with how far outside the predicted point lands
        float urgency = Mathf.Clamp01((distFromCenter - regionRadius) / regionRadius + 0.5f);
        return (regionCenter - position).normalized * maxSpeed * urgency;
    }

    // ---------------------------------------------
    // Formation — hold an assigned slot relative to a leader
    // ---------------------------------------------
    public static Vector3 Formation(Vector3 position, Transform leader, Vector3 localOffset,
                                     float maxSpeed, float slowRadius, float arriveRadius)
    {
        return Arrive(position, leader.TransformPoint(localOffset), maxSpeed, slowRadius, arriveRadius);
    }

    // ---------------------------------------------
    // Patrol — loop through a set of waypoints
    // ---------------------------------------------
    public static Vector3 Patrol(Vector3 position, Transform[] waypoints,
                                  ref int waypointIndex, float waypointRadius, float maxSpeed)
    {
        if (waypoints == null || waypoints.Length == 0)
            return Vector3.zero;

        if (Vector3.Distance(position, waypoints[waypointIndex].position) < waypointRadius)
            waypointIndex = (waypointIndex + 1) % waypoints.Length;

        return Seek(position, waypoints[waypointIndex].position, maxSpeed);
    }

    // ---------------------------------------------
    // AttackRun — approach, fly through, then break off
    // ---------------------------------------------
    // Phase 1 (outside attackRange): Pursue.
    // Phase 2 (inside range, target ahead, not too close): hold heading — fly through.
    // Phase 3 (past target or inside breakOffRange): break off perpendicular + rearward.
    public static Vector3 AttackRun(Vector3 position, Vector3 forward,
                                     Vector3 targetPos, Vector3 targetVelocity,
                                     float maxSpeed, float attackRange, float breakOffRange)
    {
        Vector3 toTarget = targetPos - position;
        float distance   = toTarget.magnitude;

        if (distance > attackRange)
            return Pursue(position, targetPos, targetVelocity, maxSpeed);

        float dot = Vector3.Dot(forward, toTarget.normalized);

        if (dot > 0.2f && distance > breakOffRange)
            return forward * maxSpeed; // fly through

        // Break off perpendicular to target vector, biased away.
        // Use ship forward to pick the break side — ships arriving from different angles break off differently.
        Vector3 breakRef = Mathf.Abs(Vector3.Dot(toTarget.normalized, forward)) < 0.95f
            ? forward : Vector3.up;
        Vector3 perp = Vector3.Cross(toTarget.normalized, breakRef).normalized;
        return (perp - toTarget.normalized * 0.5f).normalized * maxSpeed;
    }

    // ---------------------------------------------
    // ClampDirection — limit per-frame direction change
    // ---------------------------------------------
    public static Vector3 ClampDirection(Vector3 currentDir, Vector3 desiredDir, float maxAngleDeg)
    {
        if (Vector3.Angle(currentDir, desiredDir) <= maxAngleDeg)
            return desiredDir;

        return Vector3.RotateTowards(currentDir, desiredDir, Mathf.Deg2Rad * maxAngleDeg, 0f);
    }
}
