using UnityEngine;

// Rules for the cap snatch (Weapon.Snatch): an enemy within reach in front of you is grabbed at. From
// behind you take their cap, which kills them (and scores directly in Cap Grab); from anywhere else
// it's a shove that does a little damage and pushes them away. Kept apart so it can be tested.
public static class SnatchRules
{
    // How far a grab reaches, from the attacker's body to the target's (metres, flat)
    public const float Reach = 2.2f;
    // How far off the attacker's view a target can be and still be grabbed (degrees either side)
    public const float ViewHalfAngle = 50f;
    // The cone behind the target that counts as "from behind" (degrees either side of their back: 120° in all)
    public const float RearHalfAngle = 60f;
    // Time between grabs, whatever happened (40 Hz: 48 ticks)
    public const float Cooldown = 1.2f;
    public const int ShoveDamage = 200;
    // The shoved body's push away from the attacker, and up off the ground so it carries (m/s)
    public const float ShoveSpeed = 16f;
    public const float ShoveLift = 5.5f;

    // The target's body is within reach and in the view of an attacker looking attackerYaw degrees
    public static bool InReach(Vector3 attackerPosition, float attackerYaw, Vector3 targetPosition)
    {
        Vector3 flat = targetPosition - attackerPosition;
        if (Mathf.Abs(flat.y) > Reach) return false;
        flat.y = 0f;
        if (flat.magnitude > Reach) return false;
        if (flat.sqrMagnitude < 0.0001f) return true;
        float bearing = Mathf.Atan2(flat.x, flat.z) * Mathf.Rad2Deg;
        return Mathf.Abs(Mathf.DeltaAngle(attackerYaw, bearing)) <= ViewHalfAngle;
    }

    // The attacker stands in the cone behind a target facing targetYaw degrees
    public static bool FromBehind(Vector3 attackerPosition, Vector3 targetPosition, float targetYaw)
    {
        Vector3 flat = attackerPosition - targetPosition;
        flat.y = 0f;
        if (flat.sqrMagnitude < 0.0001f) return false;
        float bearing = Mathf.Atan2(flat.x, flat.z) * Mathf.Rad2Deg;
        return Mathf.Abs(Mathf.DeltaAngle(targetYaw + 180f, bearing)) <= RearHalfAngle;
    }

    // The velocity a shove adds to the target: away from the attacker, and a little up
    public static Vector3 ShoveVelocity(Vector3 attackerPosition, Vector3 targetPosition)
    {
        Vector3 away = targetPosition - attackerPosition;
        away.y = 0f;
        away = away.sqrMagnitude > 0.0001f ? away.normalized : Vector3.forward;
        return away * ShoveSpeed + Vector3.up * ShoveLift;
    }
}
