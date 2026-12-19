using System;

namespace Kinesis.Core
{
    public enum ArenaSlotKind
    {
        Ground = 0,
        ValHeavenLeft = 1,
        ValHeavenRight = 2,
        ValMidCrateLeft = 3,
        ValMidCrateRight = 4,
        ValHeadGlitchCover = 5,
        OwBalconyLeft = 6,
        OwBalconyRight = 7,
        OwRearCatwalk = 8
    }

    public struct PlatformDeck
    {
        public ArenaSlotKind Kind;
        public float CenterX;
        public float TopY;
        public float CenterZ;
        public float WidthX;
        public float DepthZ;
        public float EdgeMargin;

        public float WalkMinX => CenterX - WidthX * 0.5f + EdgeMargin;
        public float WalkMaxX => CenterX + WidthX * 0.5f - EdgeMargin;
        public float WalkMinZ => CenterZ - DepthZ * 0.5f + EdgeMargin;
        public float WalkMaxZ => CenterZ + DepthZ * 0.5f - EdgeMargin;
    }

    public struct ArenaSpawnPlan
    {
        public ArenaSlotKind Kind;
        public float SpawnX;
        public float SpawnY;
        public float SpawnZ;
        public bool HasStrafeBounds;
        public float MinX;
        public float MaxX;
        public float MinZ;
        public float MaxZ;
        public bool DisableCrouch;
        public bool HasHeadGlitchCover;
        public float CoverCenterX;
        public float CoverCenterZ;
        public float CoverWidthX;
        public float CoverDepthZ;
        public float CoverTopY;
    }

    public struct SilhouetteProfile
    {
        public float WidthMult;
        public float HeightMult;
        public float DepthMult;
        public float HeadScaleMult;
        public float AerialPitchDeg;
        public float AerialRollMaxDeg;
        public bool HasJetpackCue;
    }

    /// <summary>
    /// Single source of truth for playable Valorant/Overwatch elevations, tactical off-angles,
    /// mathematically guaranteed head-glitch sightlines, and distinct Overwatch visual silhouettes.
    /// Pure C# (no UnityEngine dependency) so every invariant is analytically unit-tested.
    /// </summary>
    public static class ArenaGeometryPlanner
    {
        public const float PlayerEyeY = 1.65f;
        public const float PlayerMoveMinZ = -2.0f;
        public const float PlayerMoveMaxZ = 2.0f;
        public const float MinHeadSightlineMargin = 0.14f;
        public const float DefaultStandingHeadLocalY = 1.52f; // Conservative lower bound across Relay (1.62m) and Valorant agents

        // Playable Valorant Tactical Decks (shared identically by ArenaBuilder and DrillController)
        public static readonly PlatformDeck ValHeavenLeft = new PlatformDeck
        {
            Kind = ArenaSlotKind.ValHeavenLeft,
            CenterX = -5.1f,
            TopY = 2.05f,
            CenterZ = 19.4f,
            WidthX = 4.2f,
            DepthZ = 2.8f,
            EdgeMargin = 0.52f
        };

        public static readonly PlatformDeck ValHeavenRight = new PlatformDeck
        {
            Kind = ArenaSlotKind.ValHeavenRight,
            CenterX = 5.1f,
            TopY = 2.05f,
            CenterZ = 19.4f,
            WidthX = 4.2f,
            DepthZ = 2.8f,
            EdgeMargin = 0.52f
        };

        public static readonly PlatformDeck ValMidCrateLeft = new PlatformDeck
        {
            Kind = ArenaSlotKind.ValMidCrateLeft,
            CenterX = -4.9f,
            TopY = 1.05f,
            CenterZ = 15.2f,
            WidthX = 2.6f,
            DepthZ = 2.2f,
            EdgeMargin = 0.48f
        };

        public static readonly PlatformDeck ValMidCrateRight = new PlatformDeck
        {
            Kind = ArenaSlotKind.ValMidCrateRight,
            CenterX = 4.9f,
            TopY = 1.05f,
            CenterZ = 15.2f,
            WidthX = 2.6f,
            DepthZ = 2.2f,
            EdgeMargin = 0.48f
        };

        // Playable Overwatch Vertical Decks (shared identically by ArenaBuilder and DrillController)
        public static readonly PlatformDeck OwBalconyLeft = new PlatformDeck
        {
            Kind = ArenaSlotKind.OwBalconyLeft,
            CenterX = -7.2f,
            TopY = 2.00f,
            CenterZ = 13.8f,
            WidthX = 4.4f,
            DepthZ = 5.6f,
            EdgeMargin = 0.55f
        };

        public static readonly PlatformDeck OwBalconyRight = new PlatformDeck
        {
            Kind = ArenaSlotKind.OwBalconyRight,
            CenterX = 7.2f,
            TopY = 2.00f,
            CenterZ = 13.8f,
            WidthX = 4.4f,
            DepthZ = 5.6f,
            EdgeMargin = 0.55f
        };

        public static readonly PlatformDeck OwRearCatwalk = new PlatformDeck
        {
            Kind = ArenaSlotKind.OwRearCatwalk,
            CenterX = 0.0f,
            TopY = 2.50f,
            CenterZ = 21.0f,
            WidthX = 14.4f,
            DepthZ = 2.6f,
            EdgeMargin = 0.55f
        };

        public static readonly PlatformDeck[] ValorantDecks =
        {
            ValHeavenLeft,
            ValHeavenRight,
            ValMidCrateLeft,
            ValMidCrateRight
        };

        public static readonly PlatformDeck[] OverwatchDecks =
        {
            OwBalconyLeft,
            OwBalconyRight,
            OwRearCatwalk
        };

        /// <summary>
        /// Exact closed-form maximum top height for a head-glitch cover crate in front of a bot.
        /// Evaluates the ray from player eye (at worst-case player Z in [PlayerMoveMinZ, PlayerMoveMaxZ])
        /// to the bottom of the bot's head hitbox minus safetyMargin, checking BOTH the front and back
        /// top edges of the cover box so the head sphere is mathematically guaranteed 100% unobstructed.
        /// </summary>
        public static float ComputeSafeHeadGlitchTopY(
            float eyeY,
            float botBaseY,
            float headLocalY,
            float headRadius,
            float botZ,
            float coverCenterZ,
            float coverDepthZ = 0.72f,
            float safetyMargin = MinHeadSightlineMargin)
        {
            float headBottomY = botBaseY + headLocalY - headRadius - Math.Max(0.05f, safetyMargin);
            float zFront = coverCenterZ - coverDepthZ * 0.5f;
            float zBack = coverCenterZ + coverDepthZ * 0.5f;

            float minRayY = float.MaxValue;
            float[] playerZs = { PlayerMoveMinZ, 0f, PlayerMoveMaxZ };
            float[] coverZs = { zFront, zBack };

            for (int i = 0; i < playerZs.Length; i++)
            {
                float zp = playerZs[i];
                float denom = botZ - zp;
                if (denom <= 0.5f) continue;

                for (int j = 0; j < coverZs.Length; j++)
                {
                    float zc = coverZs[j];
                    if (zc <= zp) continue;
                    float t = (zc - zp) / denom;
                    if (t > 1f) t = 1f;
                    float rayY = eyeY + (headBottomY - eyeY) * t;
                    if (rayY < minRayY) minRayY = rayY;
                }
            }

            if (minRayY == float.MaxValue) return 0.72f;
            // Clamp to a realistic tactical cover box height while NEVER exceeding minRayY
            float capped = Math.Min(minRayY, 1.12f);
            return capped < 0.45f ? 0.45f : capped;
        }

        /// <summary>
        /// Verifies whether a sightline ray from player (playerY, playerZ) to a target point (targetY, targetZ)
        /// passes strictly above an intervening box top edge (boxTopY, boxFrontZ..boxBackZ) by at least minClearance.
        /// </summary>
        public static bool IsSightlineClearOverBox(
            float playerY,
            float playerZ,
            float targetY,
            float targetZ,
            float boxTopY,
            float boxFrontZ,
            float boxBackZ,
            float minClearance = 0.02f)
        {
            float denom = targetZ - playerZ;
            if (denom <= 0.1f) return false;

            float tFront = (boxFrontZ - playerZ) / denom;
            float tBack = (boxBackZ - playerZ) / denom;
            if (tFront > 0f && tFront < 1f)
            {
                float yFront = playerY + (targetY - playerY) * tFront;
                if (yFront < boxTopY + minClearance) return false;
            }
            if (tBack > 0f && tBack < 1f)
            {
                float yBack = playerY + (targetY - playerY) * tBack;
                if (yBack < boxTopY + minClearance) return false;
            }
            return true;
        }

        /// <summary>
        /// Computes visual silhouette proportions for Overwatch/Valorant archetypes.
        /// HeadScaleMult is always 1.0f so the mathematical HeadHitbox collider radius is never distorted.
        /// Standardized probes always receive exact neutral (1, 1, 1) proportions.
        /// </summary>
        public static SilhouetteProfile GetSilhouette(BotArchetypeId archetype, GameAxis axis, bool isStandardizedProbe)
        {
            var neutral = new SilhouetteProfile
            {
                WidthMult = 1.0f,
                HeightMult = 1.0f,
                DepthMult = 1.0f,
                HeadScaleMult = 1.0f,
                AerialPitchDeg = 0f,
                AerialRollMaxDeg = 4.0f,
                HasJetpackCue = false
            };

            if (isStandardizedProbe || axis != GameAxis.Overwatch)
                return neutral;

            switch (archetype)
            {
                case BotArchetypeId.OwFlanker:
                    return new SilhouetteProfile
                    {
                        WidthMult = 0.85f,
                        HeightMult = 0.96f,
                        DepthMult = 0.88f,
                        HeadScaleMult = 1.0f,
                        AerialPitchDeg = 0f,
                        AerialRollMaxDeg = 7.0f,
                        HasJetpackCue = false
                    };
                case BotArchetypeId.OwBruiser:
                    return new SilhouetteProfile
                    {
                        WidthMult = 1.28f,
                        HeightMult = 1.06f,
                        DepthMult = 1.22f,
                        HeadScaleMult = 1.0f,
                        AerialPitchDeg = 0f,
                        AerialRollMaxDeg = 3.0f,
                        HasJetpackCue = false
                    };
                case BotArchetypeId.OwAerialSpecialist:
                    return new SilhouetteProfile
                    {
                        WidthMult = 1.04f,
                        HeightMult = 1.00f,
                        DepthMult = 1.02f,
                        HeadScaleMult = 1.0f,
                        AerialPitchDeg = 13.0f,
                        AerialRollMaxDeg = 15.0f,
                        HasJetpackCue = true
                    };
                case BotArchetypeId.OwDuelist:
                default:
                    return neutral;
            }
        }

        /// <summary>
        /// Plans a playable tactical elevation, off-angle, or calibrated head-glitch spawn slot
        /// for non-probe AdaptiveCore blocks. Returns false when the bot should use its default
        /// ground/bandit spawn (including ALL standardized probes and micro/reveal/peek drills).
        /// </summary>
        public static bool TryPlanTacticalSpawn(
            SkillId skillId,
            GameAxis axis,
            BotPatternParams p,
            bool isStandardizedProbe,
            System.Random rng,
            out ArenaSpawnPlan plan)
        {
            plan = default;
            if (isStandardizedProbe || p == null || !p.useHumanoid || rng == null)
                return false;

            // Valorant playable architecture: Heaven balconies, Mid off-angle crates, calibrated Head-Glitch cover.
            // Excluded: VAL_MICRO_HEAD (narrow head-level micro span + QA torso/head check), VAL_REVEAL (center gate), VAL_ANGLE_PEEK (peek doorway).
            if (skillId == SkillId.VAL_COUNTER_STRAFE ||
                skillId == SkillId.VAL_BURST_RECOIL ||
                (skillId == SkillId.SHARED_ADS_PRECISION && axis != GameAxis.Overwatch))
            {
                double roll = rng.NextDouble();
                if (roll < 0.24)
                {
                    PlatformDeck deck = rng.NextDouble() < 0.5 ? ValHeavenLeft : ValHeavenRight;
                    plan = BuildDeckPlan(deck, rng);
                    return true;
                }
                if (roll < 0.42)
                {
                    PlatformDeck deck = rng.NextDouble() < 0.5 ? ValMidCrateLeft : ValMidCrateRight;
                    plan = BuildDeckPlan(deck, rng);
                    return true;
                }
                if (roll < 0.58)
                {
                    // Calibrated Head-Glitch Crate Cover (standing behind low crate, crouch disabled, head 100% clear)
                    float archScale = p.archetypeScale > 0.2f ? p.archetypeScale : 1.0f;
                    // Use conservative lowest scale factor (0.76) or live diffScale so head is guaranteed unobstructed
                    float diffScale = Clamp((p.headRadius / 0.125f) * archScale * 0.96f, 0.76f, 1.22f);
                    float headR = Math.Max(0.08f, p.headRadius * archScale);
                    float headLocalY = DefaultStandingHeadLocalY * diffScale;

                    float botZ = Lerp(15.6f, 18.8f, (float)rng.NextDouble());
                    float botX = Lerp(-2.8f, 2.8f, (float)rng.NextDouble());
                    float coverZ = botZ - 1.15f;
                    float coverDepth = 0.72f;
                    float coverTopY = ComputeSafeHeadGlitchTopY(
                        PlayerEyeY, 0f, headLocalY, headR, botZ, coverZ, coverDepth, MinHeadSightlineMargin);

                    plan = new ArenaSpawnPlan
                    {
                        Kind = ArenaSlotKind.ValHeadGlitchCover,
                        SpawnX = botX,
                        SpawnY = 0f,
                        SpawnZ = botZ,
                        HasStrafeBounds = true,
                        MinX = botX - 1.05f,
                        MaxX = botX + 1.05f,
                        MinZ = botZ - 0.15f,
                        MaxZ = botZ + 0.15f,
                        DisableCrouch = true,
                        HasHeadGlitchCover = true,
                        CoverCenterX = botX,
                        CoverCenterZ = coverZ,
                        CoverWidthX = 2.65f,
                        CoverDepthZ = coverDepth,
                        CoverTopY = coverTopY
                    };
                    return true;
                }
                return false;
            }

            // Overwatch playable vertical decks: Side High-Ground Balconies & Rear Catwalk
            if (skillId == SkillId.OW_PROJECTILE_LEAD)
            {
                double roll = rng.NextDouble();
                if (roll < 0.36)
                {
                    plan = BuildDeckPlan(OwRearCatwalk, rng);
                    return true;
                }
                if (roll < 0.56)
                {
                    PlatformDeck deck = rng.NextDouble() < 0.5 ? OwBalconyLeft : OwBalconyRight;
                    plan = BuildDeckPlan(deck, rng);
                    return true;
                }
                return false;
            }

            if (skillId == SkillId.OW_REACTIVE_STRAFE || skillId == SkillId.OW_DODGE_DUEL)
            {
                if (rng.NextDouble() < 0.34)
                {
                    PlatformDeck deck = rng.NextDouble() < 0.5 ? OwBalconyLeft : OwBalconyRight;
                    plan = BuildDeckPlan(deck, rng);
                    return true;
                }
                return false;
            }

            return false;
        }

        // The side decks start closer to the center than their ramps. Keeping
        // the full ground lane between them also protects diagonal steps.
        public static ArenaSpawnPlan OwGroundStrafe(float x, float z, float depthSpan)
        {
            const float clearance = 0.8f;
            float limit = OwBalconyRight.CenterX - OwBalconyRight.WidthX * 0.5f - clearance;
            x = Clamp(x, -limit, limit);
            return new ArenaSpawnPlan
            {
                SpawnX = x, SpawnZ = z, HasStrafeBounds = true,
                MinX = Math.Max(-limit, x - 5.7f), MaxX = Math.Min(limit, x + 5.7f),
                MinZ = Math.Max(7.5f, z - depthSpan), MaxZ = z + depthSpan
            };
        }

        private static ArenaSpawnPlan BuildDeckPlan(PlatformDeck deck, System.Random rng)
        {
            float minX = deck.WalkMinX;
            float maxX = deck.WalkMaxX;
            float minZ = deck.WalkMinZ;
            float maxZ = deck.WalkMaxZ;

            float sx = Lerp(minX, maxX, (float)rng.NextDouble());
            float sz = Lerp(minZ, maxZ, (float)rng.NextDouble());

            return new ArenaSpawnPlan
            {
                Kind = deck.Kind,
                SpawnX = sx,
                SpawnY = deck.TopY,
                SpawnZ = sz,
                HasStrafeBounds = true,
                MinX = minX,
                MaxX = maxX,
                MinZ = minZ,
                MaxZ = maxZ,
                DisableCrouch = false,
                HasHeadGlitchCover = false
            };
        }

        private static float Lerp(float a, float b, float t) => a + (b - a) * Clamp(t, 0f, 1f);
        private static float Clamp(float v, float min, float max) => v < min ? min : (v > max ? max : v);
    }
}
