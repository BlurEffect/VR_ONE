using UnityEngine;

[CreateAssetMenu(fileName = "ShipSteeringProfile", menuName = "Scriptable Objects/ShipSteeringProfile")]
public class ShipSteeringProfile : ScriptableObject
{
    [Header("Avoidance")]
    public float     avoidDistance = 15f;
    public float     shipRadius    =  0.5f;
    [Tooltip("Should only contain the AvoidanceVolume layer (smooth envelopes around capital ships).")]
    public LayerMask obstacleMask;
    public float     avoidLookAheadTime = 2f;    // look-ahead = max(avoidDistance, speed * this)
    [Range(0f, 1f)]
    public float     avoidBrakeFactor   = 0.4f;  // speed reduction at full urgency — tightens the turn

    [Header("Separation")]
    public float separationDistance = 10f;

    [Header("Steering")]
    public float maxSteeringAngle = 90f;

    [Header("Wander")]
    public float wanderJitter          = 0.5f;
    public float wanderRadius          = 1.5f;
    public float wanderProjectDistance = 2f;

    [Header("Patrol")]
    public float waypointReachRadius = 3f;

    [Header("Arrive")]
    public float slowRadius   = 30f;
    public float arriveRadius =  5f;
}
