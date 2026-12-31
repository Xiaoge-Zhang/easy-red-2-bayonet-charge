using System;
using UnityEngine;

namespace ER2BayonetCharge
{
    internal static class TipTests
    {
        private static Collider Solid(float z, float x = 0f, float radius = .1f) =>
            new() { transform = { position = new Vector3(x, 0, z) }, radius = radius };

        private static Collider Body(Soldier soldier, float z, float x = 0f)
        {
            var c = Solid(z, x);
            c.transform.parent = soldier.transform;
            c.parentUnit = soldier;
            c.isTrigger = true;
            c.part = new BodyPart { unit = soldier };
            return c;
        }

        internal static void Run()
        {
            var owner = new Soldier();
            var near = new Soldier { faction = "B" };
            var far = new Soldier { faction = "B" };
            var start = new Vector3(0, 0, 1.2f);
            // These tests place the normal tip at Y=0 and the feet at Y=-1.16.
            Collider AtHeight(Collider c, float aboveFeet)
            {
                c.transform.position += Vector3.up * (aboveFeet - ChargeState.TipHeight);
                return c;
            }
            int checks = 0;
            void Verify(string name, float end, Soldier expected, bool blocked, params Collider[] colliders)
            {
                Physics.world = colliders;
                var result = TipSweep.FindFirst(owner, Vector3.zero, start, new Vector3(0, 0, end),
                    .2f, out bool obstructed, out _);
                if (result != expected || blocked != obstructed)
                    throw new InvalidOperationException($"TipSweep: {name}. Expected unit {expected?.GetInstanceID()}, " +
                        $"obstructed={blocked}. Got unit {result?.GetInstanceID()}, obstructed={obstructed}.");
                checks++;
            }

            try
            {
                Verify("empty world", 3, null, false);
                Verify("empty initial position", 1.2f, null, false);
                Verify("initial overlap", 1.2f, near, false, Body(near, 1.33f));
                Verify("initial overlap wins before sweep", 3, near, false, Body(far, 2), Body(near, 1.15f));
                Verify("unsorted initial contacts", 1.2f, near, false, Body(far, 1.4f), Body(near, 1.15f));
                Verify("nearest first despite reverse ordering", 3, near, false, Body(far, 2.6f), Body(near, 1.8f));
                Verify("nearest remains first", 3, near, false, Body(near, 1.8f), Body(far, 2.6f));
                Verify("multiple hitboxes of one soldier", 3, near, false, Body(near, 2.1f), Body(near, 1.9f));
                Verify("lateral graze between frames", 3, near, false, Body(near, 2, .29f));
                Verify("just outside radius", 3, null, false, Body(near, 2, .31f));
                Verify("short sweep ends before enemy", 1.5f, null, false, Body(near, 2));
                Verify("body collider resolved by parent", 3, near, false,
                    new CharacterController { transform = { position = new Vector3(0, 0, 2) }, radius = .1f, parentUnit = near });

                var marker = Solid(1.6f);
                marker.isTrigger = true;
                var gear = Solid(1.7f);
                gear.parentUnit = far;
                var detached = Body(owner, 1.75f);
                detached.transform.parent = null;
                var owned = Solid(1.65f);
                owned.transform.parent = owner.transform;
                Verify("zone, owner and gear do not count", 3, near, false,
                    marker, gear, owned, Body(owner, 1.3f), detached, Body(near, 2));
                Verify("trigger alone cannot obstruct", 3, null, false, marker);
                Verify("dead bodies ignored", 3, far, false,
                    Body(new Soldier { faction = "B", IsDead = true }, 1.7f),
                    Body(new Soldier { faction = "B", IsAlive = false }, 2.1f), Body(far, 2.6f));

                foreach (var (reason, protectedUnit) in new (string, Soldier)[]
                {
                    ("friendly", new Soldier()), ("allied faction", new Soldier { faction = "A2" }),
                    ("surrendered", new Soldier { faction = "B", surrendered = true }),
                    ("civilian", new Soldier { faction = "Civilian" }),
                    ("unknown", new Soldier { faction = "Unknown" }),
                    ("missing faction", new Soldier { faction = null }),
                    ("invincible", new Soldier { faction = "B", IsInvincible = true }),
                    ("incapacitated", new Soldier { faction = "B", IsInjured = true }),
                    ("carried", new Soldier { faction = "B", carried = true }),
                    ("practice target", new Target { faction = "B" })
                })
                    Verify(reason + " shields enemy", 3, null, true, Body(far, 2.6f), Body(protectedUnit, 1.8f));

                Verify("wall first", 3, null, true, Body(near, 2.2f), Solid(1.8f));
                Verify("enemy before wall", 3, near, false, Solid(2.4f), Body(near, 1.8f));
                Verify("wall at identical distance", 3, null, true, Body(near, 1.8f), Solid(1.8f));
                Verify("wall at identical distance reversed", 3, null, true, Solid(1.8f), Body(near, 1.8f));
                Verify("tip embedded in wall", 1.2f, null, true, Solid(1.28f), Body(near, 1.35f));
                Verify("initial thin cover behind tip", 1.2f, null, true, Solid(.6f, 0, .01f), Body(near, 1.3f));
                Verify("thin cover behind moving tip", 3, null, true, Solid(.6f, 0, .01f), Body(near, 2.3f));
                Verify("friendly between player and starting tip", 1.2f, null, true,
                    Body(new Soldier(), .6f), Body(near, 1.3f));
                Verify("wall with no enemy", 3, null, true, Solid(2));
                Verify("shaft alone does not kill", 1.2f, null, true, Body(near, .6f));

                var prone = new Soldier { faction = "B", Pose = SoldierPose.Prone };
                var crouched = new Soldier { faction = "B", Pose = SoldierPose.Crouch };
                var ally = new Soldier { Pose = SoldierPose.Prone };
                Collider Low(Soldier s, float z, float height = .22f, float x = 0) =>
                    AtHeight(Body(s, z, x), height);
                Verify("prone in starting overlap", 1.2f, prone, false, Low(prone, 1.27f));
                Verify("starting low body before high moving contact", 3, prone, false,
                    Body(near, 1.75f), Low(prone, 1.2f));
                Verify("starting low body before farther high overlap", 3, prone, false,
                    Body(far, 1.42f), Low(prone, 1.1f));
                Verify("prone between frames", 3, prone, false, Low(prone, 2));
                Verify("crouching between frames", 3, crouched, false, Low(crouched, 2, .7f));
                Verify("low lateral graze", 3, crouched, false, Low(crouched, 2, .7f, .29f));
                Verify("no wider than the normal tip", 3, null, false, Low(crouched, 2, .7f, .31f));
                Verify("no extra forward reach", 1.6f, null, false, Low(prone, 1.92f));
                Verify("no extra hit along the shaft", 1.2f, null, false, Low(prone, .7f));
                Verify("very low prone body", 3, prone, false, Low(prone, 2, .06f));
                Verify("no lower floor hit", 3, null, false, Low(prone, 2, -.13f));
                Verify("standing legs ignored", 3, null, false, Low(near, 2, .72f));
                Verify("standing legs do not mask a valid high hit", 3, far, false,
                    Low(near, 1.65f), Body(far, 2.3f));
                Verify("prone teammate wins low tie", 3, null, true, Low(prone, 2), Low(ally, 2));
                Verify("crouched enemy behind prone teammate", 3, null, true,
                    Low(crouched, 2.5f, .72f), Low(ally, 1.7f));
                Verify("dead prone ally ignored", 3, prone, false,
                    Low(new Soldier { Pose = SoldierPose.Prone, IsDead = true }, 1.7f), Low(prone, 2));
                Verify("thin cover at knee level", 3, null, true,
                    Low(prone, 2), AtHeight(Solid(.65f, 0, .02f), .23f));
                Verify("low cover between tip and body", 3, null, true,
                    Low(prone, 2), AtHeight(Solid(1.62f), .25f));
                Verify("low cover in starting overlap", 1.2f, null, true,
                    Low(prone, 1.2f), AtHeight(Solid(.65f), .28f));
                Verify("low terrain never shields the normal tip", 3, near, false,
                    Body(near, 2), AtHeight(Solid(1.2f), .06f));
                Verify("ground grazing does not block a visible low hit", 3, prone, false,
                    Low(prone, 2), AtHeight(Solid(1.2f), .02f));
                Verify("wall before low hit", 3, null, true, Low(prone, 2), Solid(1.6f));
                Verify("low hit before wall", 3, prone, false, Low(prone, 1.7f), Solid(2.4f));
                Verify("low enemy beyond a friendly in the path", 3, null, true,
                    Low(prone, 2), Low(ally, .6f));
                owner.m_GroundNormal = new Vector3(0, 1, .2f).normalized;
                Verify("prone on a downhill slope", 3, prone, false, Low(prone, 2, -.16f));
                Verify("slope allowance cannot reach into a deep trench", 3, null, false, Low(prone, 2, -.5f));
                owner.m_GroundNormal = Vector3.up;
                // A moving player can pass the near side of a wall within a
                // long update. Check cover from the interpolated impact pose.
                void Moving(string name, Vector3 travel, Soldier expected, bool blocked, params Collider[] colliders)
                {
                    Physics.world = colliders;
                    var result = TipSweep.FindFirst(owner, travel, start, start + travel,
                        ChargeState.TipRadius, out bool obstructed, out _, Vector3.zero);
                    if (result != expected || blocked != obstructed)
                        throw new InvalidOperationException("Moving low tip: " + name);
                    checks++;
                }
                Moving("low target behind short cover during long step", new Vector3(0, 0, 1.2f), null, true,
                    Low(prone, 1.7f), AtHeight(Solid(.68f), .26f));
                Moving("rising ground", new Vector3(0, .15f, .6f), crouched, false, Low(crouched, 1.82f, .72f));
                Moving("descending ground", new Vector3(0, -.16f, .7f), prone, false, Low(prone, 1.91f, .10f));
                Moving("diagonal charge", new Vector3(.36f, .02f, .7f), prone, false, Low(prone, 1.8f, .22f, .31f));
                Moving("diagonal charge misses off-axis", new Vector3(.36f, .02f, .7f), null, false,
                    Low(prone, 1.8f, .22f, -.30f));

                var lowCrowd = new Collider[100];
                foreach (float z in new[] { 1.2f, 2f })
                {
                    for (int i = 0; i < lowCrowd.Length; ++i)
                    {
                        lowCrowd[i] = AtHeight(Solid(z), .3f);
                        lowCrowd[i].isTrigger = true;
                    }
                    Verify("saturated low contacts at " + z, 3, null, true, lowCrowd);
                }

                foreach (float depth in new[] { 1.2f, 1.8f, .6f })
                {
                    var crowded = new Collider[150];
                    for (int i = 0; i < crowded.Length; ++i)
                    {
                        crowded[i] = Solid(depth);
                        crowded[i].isTrigger = true;
                    }
                    Verify("saturated buffer at " + depth, 3, null, true, crowded);
                }
                Verify("stale results do not leak", 3, null, false);
                Console.WriteLine($"TipSweep: {checks} checks passed.");
            }
            finally { Physics.world = Array.Empty<Collider>(); }
        }
    }
}
