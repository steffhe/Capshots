// Shared authoritative combat contract for player bodies and dedicated PvE enemies.
using Fusion;
using UnityEngine;

public interface IDamageTarget
{
    bool IsDead { get; }
    bool IsProtected { get; }
    int CombatMaxHealth { get; }
    Transform CombatTransform { get; }
    bool TakeDamage(int damage, PlayerRef attacker, string weaponName, bool headshot,
        Vector3 bulletDirection = default, Vector3 hitOffset = default, Vector3? damageSource = null);
}
