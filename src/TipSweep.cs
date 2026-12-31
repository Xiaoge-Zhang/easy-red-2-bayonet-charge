using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace ER2BayonetCharge
{
    // Keep the original tip sphere. A second, vertical sweep at the same
    // reach can select crouched and prone bodies below it, never standing legs.
    internal static class TipSweep
    {
        private const int Capacity = 96;
        private static readonly Il2CppReferenceArray<Collider> overlaps = new(Capacity);
        private static readonly Il2CppStructArray<RaycastHit> hits = new(Capacity);

        internal static Soldier FindFirst(Soldier owner, Vector3 origin, Vector3 previousTip,
            Vector3 currentTip, float radius, out bool obstructed, out Vector3 contact,
            Vector3? previousOrigin = null)
        {
            // Physics queries have no ordering guarantee. If the buffer fills,
            // a nearer obstacle may be missing, so fail closed for this charge.
            obstructed = true;
            contact = currentTip;
            if (!owner || !CombatFaction(owner.faction)) return null;
            var root = owner.transform;
            // Project the soldier's support plane to the tip on a descent.
            // Limit the correction so a cliff cannot turn into a long reach.
            var normal = owner.m_GroundNormal;
            float descent = normal.y > .65f && float.IsFinite(normal.sqrMagnitude)
                ? System.Math.Clamp(Vector3.Dot(normal, currentTip - origin) / normal.y, 0f, .35f) : 0f;
            var bottom = previousTip - Vector3.up *
                (ChargeState.TipHeight - radius - ChargeState.GroundClearance + descent);

            Soldier target = null;
            bool lower = false;
            float nearest = float.PositiveInfinity;
            // Neither cast reports all starting overlaps. Check both volumes
            // before casting either, so a low overlap wins over a later hit.
            for (int pass = 0; pass < 2; ++pass)
            {
                bool low = pass == 1;
                int count = low
                    ? Physics.OverlapCapsuleNonAlloc(previousTip, bottom, radius, overlaps, ~0, QueryTriggerInteraction.Collide)
                    : Physics.OverlapSphereNonAlloc(previousTip, radius, overlaps, ~0, QueryTriggerInteraction.Collide);
                if (count >= Capacity) return null;
                for (int i = 0; i < count; ++i)
                {
                    var c = overlaps[i];
                    if (!Contact(c, owner, root, out var unit, low)) continue;
                    if (!unit) return null;
                    var point = c.ClosestPoint(previousOrigin ?? origin);
                    var offset = point - (previousOrigin ?? origin);
                    offset.y = 0;
                    if (offset.sqrMagnitude >= nearest) continue;
                    nearest = offset.sqrMagnitude;
                    target = unit;
                    contact = point;
                    lower = low;
                }
            }

            var delta = currentTip - previousTip;
            float length = delta.magnitude;
            float fraction = 0f;
            if (!target && length > .00001f)
            {
                var direction = delta / length;
                // Compare both casts by travel along the same segment. The
                // physics engine may return hits in any order, even on a tie.
                for (int pass = 0; pass < 2; ++pass)
                {
                    bool low = pass == 1;
                    int count = low
                        ? Physics.CapsuleCastNonAlloc(previousTip, bottom, radius, direction, hits, length, ~0, QueryTriggerInteraction.Collide)
                        : Physics.SphereCastNonAlloc(previousTip, radius, direction, hits, length, ~0, QueryTriggerInteraction.Collide);
                    if (count >= Capacity) return null;
                    for (int i = 0; i < count; ++i)
                    {
                        var hit = hits[i];
                        float distance = hit.distance;
                        if (distance > nearest || !Contact(hit.collider, owner, root, out var unit, low)) continue;
                        // Solid cover and protected bodies win ties.
                        if (distance == nearest && unit) continue;
                        nearest = distance;
                        target = unit;
                        lower = low;
                        if (unit) contact = distance > 0 ? hit.point : hit.collider.ClosestPoint(previousTip);
                    }
                }
                if (!target && nearest < float.PositiveInfinity) return null;
                if (target) fraction = nearest / length;
            }

            // Check at the moment of impact even on long frames. Low cover
            // can sit below the diagonal from the chest, so check a second
            // line near the hit height as well. Neither ray can select a body.
            if (lower && target)
            {
                var start = previousOrigin ?? origin;
                var atHit = start + (origin - start) * fraction;
                if (!ClearPath(atHit, contact, owner, root, target)) return null;
                var lowStart = atHit;
                lowStart.y = System.Math.Max(atHit.y - ChargeState.TipHeight + .10f, contact.y);
                if (!ClearPath(lowStart, contact, owner, root, target)) return null;
            }
            else if (!ClearPath(origin, contact, owner, root, target)) return null;
            obstructed = false;
            return target;
        }

        private static bool ClearPath(Vector3 origin, Vector3 contact, Soldier owner, Transform root, Soldier target)
        {
            var delta = contact - origin;
            float length = delta.magnitude;
            if (length > .00001f)
            {
                int count = Physics.RaycastNonAlloc(origin, delta / length, hits, length, ~0,
                    QueryTriggerInteraction.Collide);
                if (count >= Capacity) return false;
                for (int i = 0; i < count; ++i)
                {
                    if (!Contact(hits[i].collider, owner, root, out var unit)) continue;
                    if (!unit || unit != target) return false;
                }
            }
            return true;
        }

        private static bool CombatFaction(string faction) =>
            !string.IsNullOrEmpty(faction) && !ResourcesManager.IsUnknown(faction) &&
            !ResourcesManager.IsCivilian(faction);

        // false = ignore, true + null = blocked, true + soldier = valid target.
        // Body hitboxes may be triggers. Other triggers (capture zones, pickup
        // volumes, vehicle sensors) and attached gear are never damage targets.
        private static bool Contact(Collider c, Soldier owner, Transform root, out Soldier victim, bool low = false)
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
                // The extended volume can brush the ground. Only the normal
                // tip and the candidate-specific path tests treat it as cover.
                return !low && !c.isTrigger && !c.GetComponentInParent<Soldier>();

            if (!soldier) return !low && !c.isTrigger;
            if (soldier == owner || !soldier.IsAlive || soldier.IsDead) return false;
            if (low && soldier.Pose is not (SoldierPose.Crouch or SoldierPose.Prone)) return false;
            if (soldier.IsInvincible || soldier.IsInjured || soldier.IsCarried() ||
                soldier.HasSurrended() || soldier.TryCast<Target>()) return true;
            var faction = soldier.faction;
            if (CombatFaction(faction) && ResourcesManager.IsEnemyFaction(owner.faction, faction))
                victim = soldier;
            return true;
        }
    }
}
