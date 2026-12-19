using UnityEngine;

namespace Kinesis.Core
{
    /// <summary>
    /// Distinct movement physics models differentiating Valorant (counter-strafe inertia + deadzone)
    /// from Overwatch (near-instant directional snappy acceleration + air/jump control).
    /// </summary>
    public struct MovementTuning
    {
        public float maxRunSpeed;
        public float walkSpeed;
        public float crouchSpeed;
        public float groundAccel;
        public float passiveFriction;
        public float counterStrafeBrake;
        public float airAccel;
        public float jumpVelocity;
        public float gravity;
        public bool allowJump;
        public float standEyeHeight;
        public float crouchEyeHeight;

        public static readonly MovementTuning Valorant = new MovementTuning
        {
            maxRunSpeed = 5.40f,
            walkSpeed = 2.97f,
            crouchSpeed = 2.15f,
            groundAccel = 38.0f,
            passiveFriction = 36.0f,
            counterStrafeBrake = 84.0f,
            airAccel = 0f,
            jumpVelocity = 0f,
            gravity = 19.6f,
            allowJump = false,
            standEyeHeight = 1.65f,
            crouchEyeHeight = 1.18f
        };

        public static readonly MovementTuning Overwatch = new MovementTuning
        {
            maxRunSpeed = 5.85f,
            walkSpeed = 5.85f,
            crouchSpeed = 3.20f,
            groundAccel = 96.0f,
            passiveFriction = 78.0f,
            counterStrafeBrake = 110.0f,
            airAccel = 28.0f,
            jumpVelocity = 6.4f,
            gravity = 19.6f,
            allowJump = true,
            standEyeHeight = 1.65f,
            crouchEyeHeight = 1.24f
        };
    }

    public static class PlayerMovementModel
    {
        public static Vector3 StepHorizontalVelocity(
            Vector3 currentVel,
            Vector3 wishDir,
            bool walkHeld,
            bool crouchHeld,
            bool isGrounded,
            in MovementTuning t,
            float dt)
        {
            if (dt <= 0f) return currentVel;

            float targetSpeed = crouchHeld ? t.crouchSpeed : (walkHeld ? t.walkSpeed : t.maxRunSpeed);
            Vector3 hVel = new Vector3(currentVel.x, 0f, currentVel.z);

            if (wishDir.sqrMagnitude > 0.001f)
            {
                Vector3 wishNorm = wishDir.normalized;
                Vector3 desiredVel = wishNorm * targetSpeed;

                if (!isGrounded)
                {
                    if (t.airAccel > 0.01f)
                        hVel = Vector3.MoveTowards(hVel, desiredVel, t.airAccel * dt);
                }
                else
                {
                    bool oppositeInput = hVel.sqrMagnitude > 0.25f && Vector3.Dot(wishNorm, hVel.normalized) < -0.25f;
                    float accel = oppositeInput ? t.counterStrafeBrake : t.groundAccel;
                    hVel = Vector3.MoveTowards(hVel, desiredVel, accel * dt);
                }
            }
            else
            {
                float decel = isGrounded ? t.passiveFriction : 4.0f;
                hVel = Vector3.MoveTowards(hVel, Vector3.zero, decel * dt);
            }

            return new Vector3(hVel.x, currentVel.y, hVel.z);
        }
    }
}
