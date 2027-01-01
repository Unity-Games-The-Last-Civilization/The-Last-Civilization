using System;

namespace C3TreasurePuzzle
{
    // Scene-local audio scheduling only. No dependency on movement or combat rules.
    internal sealed class C3PlayerAudioTiming
    {
        internal enum Step { None, Walk, Run, Crouch, Stair, Prone, Land }
        internal enum Surface { Hard, Metal, Stair }
        internal enum Shot { Single, Burst, Continuous }

        private float distanceSinceStep, idleTime, airTime, drop, lowestVerticalSpeed;
        private float lastContact = -10f, lastStep = -10f, lastLand = -10f, stairMotionUntil = -10f;
        private bool moving, firstStep, jumping, airborne, descendingStair;
        private int shotCount;
        private float lastShot = -10f;

        // The baked V11 deck and top tread meet at the same elevation. On a raycast
        // tie, prefer the flat deck but never a deck materially below a tread.
        internal static bool PreferSupport(float distance, Surface candidate, float nearest, Surface current)
        {
            const float coplanarTolerance = .035f;
            if (candidate == Surface.Metal && current == Surface.Stair &&
                Math.Abs(distance - nearest) <= coplanarTolerance) return true;
            if (candidate == Surface.Stair && current == Surface.Metal &&
                Math.Abs(distance - nearest) <= coplanarTolerance) return false;
            return distance < nearest;
        }

        internal static Surface ClassifySupport(string leaf, string parent, bool verified, bool legacy)
        {
            if (verified)
            {
                if (leaf == "BOTTOM_LANDING" || leaf == "B_EAST_LEVEL_LANDING" ||
                    leaf == "2F_WEST_SERVICE_ROUTE" || leaf == "2F_EAST_SERVICE_ROUTE" ||
                    leaf == "2F_CONNECTING_REAR_ROUTE") return Surface.Metal;
                if ((parent == "STAIR_A_WEST" || parent == "STAIR_B_EAST") &&
                    leaf.StartsWith("TREAD_", StringComparison.OrdinalIgnoreCase)) return Surface.Stair;
            }
            if (legacy)
            {
                if (parent == "Floor2_Platforms" && (leaf == "F2_MainWalkway" ||
                    leaf == "F2_ControlChipBay" || leaf == "F2_ObservationDeck")) return Surface.Metal;
                if ((parent == "Stair_West_Up" || parent == "Stair_East_Down") &&
                    leaf.StartsWith("Tread_", StringComparison.OrdinalIgnoreCase)) return Surface.Stair;
            }
            return Surface.Hard;
        }

        // Audio-only foreground protection. Attack/release are independent of the
        // equipment start fade, and no mute/mixer/production state is changed.
        internal static float AdvanceForegroundMix(float current, bool foreground, float dt)
        {
            float target = foreground ? .58f : 1f;
            float rate = foreground ? 8f : 1.8f;
            float change = Math.Max(0f,dt) * rate;
            return current < target ? Math.Min(target,current+change) : Math.Max(target,current-change);
        }

        internal Shot RegisterShot(float now)
        {
            if (shotCount == 0 || now - lastShot > .34f) shotCount = 0;
            lastShot = now;
            if (shotCount < 4) shotCount++;
            return shotCount == 1 ? Shot.Single : shotCount < 4 ? Shot.Burst : Shot.Continuous;
        }

        internal void ReleaseFire() { shotCount = 0; lastShot = -10f; }

        internal void ResetSteps()
        {
            distanceSinceStep = idleTime = airTime = drop = lowestVerticalSpeed = 0f;
            lastContact = lastStep = lastLand = stairMotionUntil = -10f;
            moving = firstStep = jumping = airborne = descendingStair = false;
        }

        internal Step Tick(float now, float dt, bool grounded, bool wasGrounded,
            float distance, float deltaY, bool jumped, bool crouched, bool sprinting, bool prone,
            float verticalSpeed, float walkStride, float runStride, float crouchStride,
            float stairStride, float proneStride, Surface surface, float walkInterval, float runInterval,
            float crouchInterval, float stairUpInterval, float stairDownInterval, float proneInterval)
        {
            if (dt <= 0f) return Step.None;
            if (wasGrounded && lastContact < 0f) lastContact = now - dt;
            if (jumped)
            {
                jumping = airborne = true;
                stairMotionUntil = -10f;
                airTime = drop = lowestVerticalSpeed = 0f;
                moving = firstStep = false;
                distanceSinceStep = 0f;
                // The takeoff frame can still report contact; treat it as airborne for audio.
                grounded = false;
            }
            if (grounded)
            {
                lastContact = now;
                if (airborne)
                {
                    drop += Math.Max(0f, -deltaY);
                    lowestVerticalSpeed = Math.Min(lowestVerticalSpeed, verticalSpeed);
                    bool landed = (jumping && airTime >= .08f && drop >= .09f) ||
                        (airTime >= .17f && drop >= .25f && lowestVerticalSpeed <= -3f);
                    airborne = jumping = false;
                    airTime = drop = lowestVerticalSpeed = 0f;
                    if (landed && now - lastLand >= .38f)
                    {
                        lastLand = lastStep = now;
                        stairMotionUntil = -10f;
                        distanceSinceStep = 0f;
                        moving = firstStep = false;
                        return Step.Land;
                    }
                }
            }
            else
            {
                airborne = true;
                airTime += dt;
                drop += Math.Max(0f, -deltaY);
                lowestVerticalSpeed = Math.Min(lowestVerticalSpeed, verticalSpeed);
                // Short stair-edge contact gaps are not jumps/falls. Keep the distance
                // accumulator across these gaps, but never generate footsteps in a real jump.
                if (jumping || now - lastContact > .10f || drop > .20f)
                {
                    moving = firstStep = false;
                    distanceSinceStep = 0f;
                    return Step.None;
                }
            }

            if (distance < .0002f)
            {
                idleTime += dt;
                // Do not erase accumulated distance on a single zero-motion frame.
                if (idleTime >= .18f)
                {
                    distanceSinceStep = 0f;
                    moving = firstStep = false;
                }
                return Step.None;
            }

            idleTime = 0f;
            if (!moving)
            {
                moving = firstStep = true;
                distanceSinceStep = 0f;
            }

            // A stair support is only a candidate: flat travel on the top tread is metal walking.
            // An explicit deck or landing cancels stair gait immediately.
            if (surface != Surface.Stair)
            {
                descendingStair = false;
                stairMotionUntil = -10f;
            }
            else if (grounded && Math.Abs(deltaY) >= .025f)
            {
                descendingStair = deltaY < 0f;
                stairMotionUntil = now + .32f;
            }
            bool stair = surface == Surface.Stair && now <= stairMotionUntil && !crouched && !prone;
            Step kind = prone ? Step.Prone : crouched ? Step.Crouch :
                stair ? Step.Stair : sprinting ? Step.Run : Step.Walk;
            float stride = kind == Step.Prone ? proneStride : kind == Step.Crouch ? crouchStride :
                kind == Step.Stair ? stairStride : kind == Step.Run ? runStride : walkStride;
            stride = Math.Max(.15f, stride);
            float interval = kind == Step.Prone ? proneInterval : kind == Step.Crouch ? crouchInterval :
                kind == Step.Stair ? (descendingStair ? stairDownInterval : stairUpInterval) :
                kind == Step.Run ? runInterval : walkInterval;
            distanceSinceStep = Math.Min(stride, distanceSinceStep + distance);
            float needed = firstStep ? Math.Min(.05f, stride) : stride;
            if (!grounded || distanceSinceStep < needed || now - lastStep < Math.Max(.10f,interval)) return Step.None;
            firstStep = false;
            distanceSinceStep = 0f;
            lastStep = now;
            return kind;
        }
    }
}
