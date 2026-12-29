using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace ER2BayonetCharge
{
    // Main-thread queries. Only the travelling tip can select a victim. A ray
    // back to the chest also checks the shaft, including on the first frame.
    internal static class TipSweep
    {
        private const int Capacity = 96;
        private static readonly Il2CppReferenceArray<Collider> overlaps = new(Capacity);
        private static readonly Il2CppStructArray<RaycastHit> hits = new(Capacity);

        internal static Soldier FindFirst(Soldier owner, Vector3 origin, Vector3 previousTip,
            Vector3 currentTip, float radius, out bool obstructed, out Vector3 contact)
        {
            // Physics queries have no ordering guarantee. If the buffer fills,
            // a nearer obstacle may be missing, so fail closed for this charge.
            obstructed = true;
            contact = currentTip;
            if (!owner || !CombatFaction(owner.faction)) return null;
            var root = owner.transform;
            Soldier target = null;
            float nearest = float.PositiveInfinity;
            int count = Physics.OverlapSphereNonAlloc(previousTip, radius, overlaps, ~0,
                QueryTriggerInteraction.Collide);
            if (count >= Capacity) return null;
            for (int i = 0; i < count; ++i)
            {
                var c = overlaps[i];
                if (!Contact(c, owner, root, out var unit)) continue;
                if (!unit) return null;
                // All initial contacts are simultaneous. Prefer the nearest body.
                var point = c.ClosestPoint(origin);
                float d = (point - origin).sqrMagnitude;
                if (d >= nearest) continue;
                nearest = d;
                target = unit;
                contact = point;
            }

            var delta = currentTip - previousTip;
            float length = delta.magnitude;
            if (!target && length > .00001f)
            {
                count = Physics.SphereCastNonAlloc(previousTip, radius, delta / length, hits,
                    length, ~0, QueryTriggerInteraction.Collide);
                if (count >= Capacity) return null;
                for (int i = 0; i < count; ++i)
                {
                    var hit = hits[i];
                    float distance = hit.distance;
                    if (distance > nearest || !Contact(hit.collider, owner, root, out var unit)) continue;
                    // In a tie, solid cover or a protected body takes precedence.
                    if (distance == nearest && unit) continue;
                    nearest = distance;
                    target = unit;
                    if (unit) contact = distance > 0 ? hit.point : hit.collider.ClosestPoint(previousTip);
                }
                if (!target && nearest < float.PositiveInfinity) return null;
            }

            // The tip may start on the far side of a thin wall, or graze an
            // enemy around a corner without its centre ever touching the wall.
            delta = contact - origin;
            length = delta.magnitude;
            if (length > .00001f)
            {
                count = Physics.RaycastNonAlloc(origin, delta / length, hits, length, ~0,
                    QueryTriggerInteraction.Collide);
                if (count >= Capacity) return null;
                for (int i = 0; i < count; ++i)
                {
                    if (!Contact(hits[i].collider, owner, root, out var unit)) continue;
                    if (!unit || unit != target) return null;
                }
            }
            obstructed = false;
            return target;
        }

        private static bool CombatFaction(string faction) =>
            !string.IsNullOrEmpty(faction) && !ResourcesManager.IsUnknown(faction) &&
            !ResourcesManager.IsCivilian(faction);

        // false = ignore, true + null = blocked, true + soldier = valid target.
        // Body hitboxes may be triggers. Other triggers (capture zones, pickup
        // volumes, vehicle sensors) and attached gear are never damage targets.
        private static bool Contact(Collider c, Soldier owner, Transform root, out Soldier victim)
        {
            victim = null;
            if (!c || c.transform.IsChildOf(root)) return false;
            var body = c.GetComponent<BodyPart>();
            Soldier soldier;
            if (body)
            {
                var creature = body.GetUnit();
                soldier = creature ? creature.TryCast<Soldier>() : c.GetComponentInParent<Soldier>();
            }
            else if (c.TryCast<CharacterController>())
                soldier = c.GetComponentInParent<Soldier>();
            else
                return !c.isTrigger && !c.GetComponentInParent<Soldier>();

            if (!soldier) return !c.isTrigger;
            if (soldier == owner || !soldier.IsAlive || soldier.IsDead) return false;
            if (soldier.IsInvincible || soldier.IsInjured || soldier.IsCarried() ||
                soldier.HasSurrended() || soldier.TryCast<Target>()) return true;
            var faction = soldier.faction;
            if (CombatFaction(faction) && ResourcesManager.IsEnemyFaction(owner.faction, faction))
                victim = soldier;
            return true;
        }
    }
}
