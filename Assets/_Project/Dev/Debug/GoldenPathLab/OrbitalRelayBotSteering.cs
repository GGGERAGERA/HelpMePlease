#if UNITY_EDITOR || DEVELOPMENT_BUILD
using Subject42.Combat.OrbitalStation;
using UnityEngine;

// Follow the real player-contact objective, not the station or weapons.
public static class OrbitalRelayBotSteering
{
    public static Vector2 GetDesiredMovement(OrbitalRelayEvent relay, OrbitalStationRuntime station, Vector2 playerPosition)
    {
        if (relay == null || station == null || !station.IsInitialized || relay.ActiveNode == null ||
            relay.Snapshot.Phase == OrbitalRelayPhase.Transition) return Vector2.zero;
        if (!relay.ActiveNode.TryGetContactCircle(out Vector2 target, out _)) return Vector2.zero;
        return Vector2.ClampMagnitude(target - playerPosition, 1f);
    }
}
#endif
