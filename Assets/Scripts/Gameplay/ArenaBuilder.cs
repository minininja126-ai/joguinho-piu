using Kinesis.Core;
using UnityEngine;
using UnityEngine.Rendering;

namespace Kinesis.Gameplay
{
    public enum ArenaTheme
    {
        Lab = 0,
        ValorantTactical = 1,
        OverwatchArena = 2
    }

    public class ArenaBuilder : MonoBehaviour
    {
        private GameObject _arenaRoot;
        private GameObject _labGroup;
        private GameObject _valEnvGroup;
        private Renderer[] _valSurfaces;
        private Renderer[] _coverSurfaces;

        public bool ClearCounterStrafeShot(Vector3 eye, Vector3 head)
        {
            // The room meshes are boxes without physics colliders.
            _valSurfaces ??= _valEnvGroup.GetComponentsInChildren<Renderer>(true);
            _coverSurfaces ??= _headGlitchCoverGroup.GetComponentsInChildren<Renderer>(true);
            var ray = new Ray(eye, head - eye);
            float length = Vector3.Distance(eye, head);
            return ClearSegment(_valSurfaces, ray, length) && ClearSegment(_coverSurfaces, ray, length);
        }

        private static bool ClearSegment(Renderer[] surfaces, Ray ray, float length)
        {
            foreach (var surface in surfaces)
            {
                if (!surface.gameObject.activeInHierarchy) continue;
                Bounds box = surface.bounds;
                box.Expand(0.10f);
                if (box.IntersectRay(ray, out float distance) && distance <= length) return false;
            }
            return true;
        }

        private GameObject _owEnvGroup;
        private GameObject _peekWallsGroup;
        private GameObject _movementZoneGroup;
        private GameObject _gate;
        private GameObject _headGlitchCoverGroup;
        private Transform _headGlitchBox;
        private Transform _headGlitchTrim;
        private GameObject _holdDotRoot;
        private Renderer _holdDotRenderer;
        private Material _holdDotMat;
        private Light _keyLight;
        private Light _fillLight;

        public ArenaTheme CurrentTheme { get; private set; } = ArenaTheme.Lab;

        public void SetGate(bool visible)
        {
            if (_gate != null) _gate.SetActive(visible);
        }

        private Material _skyMat;
        private Material _wallMat;
        private Material _floorMat;
        private Material _coverMat;
        private Material _accentMat;
        private Material _valConcreteMat;
        private Material _valDarkWallMat;
        private Material _valTrimMat;
        private Material _valWarmStripMat;
        private Material _owDeckMat;
        private Material _owDarkMetalMat;
        private Material _owAccentMat;
        private Material _owGlassMat;

        public Material HeadMat { get; private set; }
        public Material BodyMat { get; private set; }
        public Material HitMat { get; private set; }
        public Material WeaponMat => _valDarkWallMat;
        public Material WeaponAccentMat => _valTrimMat;
        public Material OwAccentMat => _owAccentMat;
        public Material TracerHitMat => _owAccentMat;
        public Material TracerMissMat => _valWarmStripMat;

        public void BuildArena()
        {
            if (_arenaRoot != null) Destroy(_arenaRoot);
            _arenaRoot = new GameObject("ArenaEnvironment");
            _arenaRoot.transform.SetParent(transform, false);

            _valSurfaces = _coverSurfaces = null;
            SetupMaterials();
            SetupLighting();

            // Shared perimeter enclosure (collider-free, clean low-clutter backdrop)
            CreateBox("Floor", _arenaRoot.transform, new Vector3(0f, -0.5f, 8f), new Vector3(68f, 1f, 68f), _floorMat, false);
            CreateBox("WallBack", _arenaRoot.transform, new Vector3(0f, 9f, 26f), new Vector3(68f, 18f, 1f), _wallMat, false);
            CreateBox("WallLeft", _arenaRoot.transform, new Vector3(-28f, 9f, 8f), new Vector3(1f, 18f, 68f), _wallMat, false);
            CreateBox("WallRight", _arenaRoot.transform, new Vector3(28f, 9f, 8f), new Vector3(1f, 18f, 68f), _wallMat, false);
            CreateBox("WallBehind", _arenaRoot.transform, new Vector3(0f, 9f, -14f), new Vector3(68f, 18f, 1f), _wallMat, false);

            // 1. Clean Laboratory Reference Group (standardized probes & isolated sphere/smooth drills)
            BuildLabEnvironment();

            // 2. Valorant Tactical Bay Group (all decorative props have withCollider: false -> zero aim ray blockage)
            BuildValorantEnvironment();

            // 3. Overwatch Vertical Arena Group (all decorative props have withCollider: false -> zero aim ray blockage)
            BuildOverwatchEnvironment();

            // Toggleable Valorant Peek Cover Pillars (colliders ONLY on exact cover pillars!)
            _peekWallsGroup = new GameObject("PeekCoverGroup");
            _peekWallsGroup.transform.SetParent(_arenaRoot.transform, false);
            CreateBox("PeekPillarLeft", _peekWallsGroup.transform, new Vector3(-2.6f, 2.0f, 14.5f), new Vector3(2.8f, 4.0f, 0.8f), _coverMat, true);
            CreateBox("PeekPillarRight", _peekWallsGroup.transform, new Vector3(2.6f, 2.0f, 14.5f), new Vector3(2.8f, 4.0f, 0.8f), _coverMat, true);
            // Architectural doorway plinths, head-height trim, lintel, and extended outer site walls (collider-free)
            CreateBox("PeekTrimLeft", _peekWallsGroup.transform, new Vector3(-2.6f, 1.65f, 14.08f), new Vector3(2.82f, 0.06f, 0.06f), _valTrimMat, false);
            CreateBox("PeekTrimRight", _peekWallsGroup.transform, new Vector3(2.6f, 1.65f, 14.08f), new Vector3(2.82f, 0.06f, 0.06f), _valTrimMat, false);
            CreateBox("PeekLintel", _peekWallsGroup.transform, new Vector3(0f, 4.35f, 14.5f), new Vector3(16.8f, 0.7f, 0.86f), _valDarkWallMat, false);
            CreateBox("PeekFlankLeft", _peekWallsGroup.transform, new Vector3(-6.2f, 2.4f, 14.5f), new Vector3(4.4f, 4.8f, 0.8f), _valConcreteMat, false);
            CreateBox("PeekFlankRight", _peekWallsGroup.transform, new Vector3(6.2f, 2.4f, 14.5f), new Vector3(4.4f, 4.8f, 0.8f), _valConcreteMat, false);
            _peekWallsGroup.SetActive(false);

            // Dynamic calibrated head-glitch tactical cover box (only enabled on eligible non-probe Valorant spawns)
            _headGlitchCoverGroup = new GameObject("HeadGlitchCoverGroup");
            _headGlitchCoverGroup.transform.SetParent(_arenaRoot.transform, false);
            _headGlitchBox = CreateBox("HeadGlitchCoverBox", _headGlitchCoverGroup.transform, new Vector3(0f, 0.5f, 16f), new Vector3(2.65f, 1.0f, 0.72f), _coverMat, true).transform;
            _headGlitchTrim = CreateBox("HeadGlitchCoverTrim", _headGlitchCoverGroup.transform, new Vector3(0f, 0.98f, 15.63f), new Vector3(2.67f, 0.05f, 0.05f), _valTrimMat, false).transform;
            _headGlitchCoverGroup.SetActive(false);

            _gate = new GameObject("CenterGate");
            _gate.transform.SetParent(_arenaRoot.transform, false);
            CreateBox("Gate", _gate.transform, new Vector3(0f, 1.5f, 4.5f), new Vector3(1.24f, 3f, 0.2f), _coverMat, true);
            CreateBox("GateTop", _gate.transform, new Vector3(0f, 3.04f, 4.5f), new Vector3(1.30f, 0.08f, 0.26f), _valDarkWallMat, false);
            for (int side = -1; side <= 1; side += 2)
                CreateBox("Edge", _gate.transform, new Vector3(side * 0.615f, 1.5f, 4.38f), new Vector3(0.03f, 3f, 0.03f), _accentMat, false);
            _gate.SetActive(false);

            // Subtle collider-free 3D Hold Anchor Dot for variable-foreperiod peek drills
            _holdDotRoot = new GameObject("HoldAnchorDot");
            _holdDotRoot.transform.SetParent(_arenaRoot.transform, false);
            var dotSphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            dotSphere.name = "HoldDotCore";
            Destroy(dotSphere.GetComponent<Collider>());
            dotSphere.transform.SetParent(_holdDotRoot.transform, false);
            dotSphere.transform.localPosition = Vector3.zero;
            dotSphere.transform.localScale = Vector3.one * 0.15f;
            _holdDotRenderer = dotSphere.GetComponent<Renderer>();
            _holdDotMat = HeadMat != null ? new Material(HeadMat) : CreateTargetMat("Materials/TargetHeadMat", new Color(1.0f, 0.72f, 0.22f, 1f), Color.white, new Color(0.45f, 0.30f, 0.08f, 1f));
            _holdDotRenderer.sharedMaterial = _holdDotMat;
            _holdDotRenderer.shadowCastingMode = ShadowCastingMode.Off;
            _holdDotRenderer.receiveShadows = false;
            _holdDotRoot.SetActive(false);

            // Toggleable Movement Zone Floor Lines
            _movementZoneGroup = new GameObject("MovementZoneGroup");
            _movementZoneGroup.transform.SetParent(_arenaRoot.transform, false);
            CreateBox("LaneLeft", _movementZoneGroup.transform, new Vector3(-5.2f, 0.015f, 0f), new Vector3(0.08f, 0.02f, 4.5f), _accentMat, false);
            CreateBox("LaneRight", _movementZoneGroup.transform, new Vector3(5.2f, 0.015f, 0f), new Vector3(0.08f, 0.02f, 4.5f), _accentMat, false);
            CreateBox("LaneFront", _movementZoneGroup.transform, new Vector3(0f, 0.015f, 2.25f), new Vector3(10.5f, 0.02f, 0.08f), _accentMat, false);
            _movementZoneGroup.SetActive(false);

            SetTheme(ArenaTheme.Lab);
        }

        private void BuildLabEnvironment()
        {
            _labGroup = new GameObject("LabEnvGroup");
            _labGroup.transform.SetParent(_arenaRoot.transform, false);

            // Crisp eye-level horizon anchor + subtle studio framing columns outside 90 deg FOV core
            CreateBox("EyeHorizonLine", _labGroup.transform, new Vector3(0f, 1.65f, 25.44f), new Vector3(62f, 0.045f, 0.05f), _accentMat, false);
            CreateBox("LabBackPlinth", _labGroup.transform, new Vector3(0f, 0.14f, 25.38f), new Vector3(62f, 0.28f, 0.24f), _valDarkWallMat, false);
            CreateBox("LabUpperBand", _labGroup.transform, new Vector3(0f, 6.8f, 25.40f), new Vector3(62f, 0.06f, 0.10f), _accentMat, false);

            for (int side = -1; side <= 1; side += 2)
            {
                string tag = side < 0 ? "L" : "R";
                CreateBox("LabFrameNear_" + tag, _labGroup.transform, new Vector3(side * 15.5f, 4.5f, 10f), new Vector3(0.55f, 9f, 0.7f), _valDarkWallMat, false);
                CreateBox("LabFrameMid_" + tag, _labGroup.transform, new Vector3(side * 15.5f, 4.5f, 18f), new Vector3(0.55f, 9f, 0.7f), _valDarkWallMat, false);
                CreateBox("LabFloorTrim_" + tag, _labGroup.transform, new Vector3(side * 14.5f, 0.02f, 14f), new Vector3(0.08f, 0.02f, 24f), _accentMat, false);
            }
        }

        private void BuildValorantEnvironment()
        {
            _valEnvGroup = new GameObject("ValorantTacticalEnv");
            _valEnvGroup.transform.SetParent(_arenaRoot.transform, false);

            // Clean architectural concrete backdrop with headshot-height bronze trim (1.65m) and wainscot dado
            CreateBox("ValBackHorizonTrim", _valEnvGroup.transform, new Vector3(0f, 1.65f, 25.42f), new Vector3(46f, 0.075f, 0.10f), _valTrimMat, false);
            CreateBox("ValBackLowerWainscot", _valEnvGroup.transform, new Vector3(0f, 0.80f, 25.45f), new Vector3(46f, 1.60f, 0.06f), _valConcreteMat, false);
            CreateBox("ValBackUpperSoffit", _valEnvGroup.transform, new Vector3(0f, 6.45f, 25.10f), new Vector3(46f, 0.55f, 0.9f), _valDarkWallMat, false);

            for (int side = -1; side <= 1; side += 2)
            {
                string tag = side < 0 ? "L" : "R";
                // Side architectural site bulkheads & recessed structural bays (outside +/-10m sightline)
                CreateBox("ValSiteWall_" + tag, _valEnvGroup.transform, new Vector3(side * 12.6f, 3.8f, 15.5f), new Vector3(1.6f, 7.6f, 23f), _valConcreteMat, false);
                CreateBox("ValSitePlinth_" + tag, _valEnvGroup.transform, new Vector3(side * 11.6f, 0.18f, 15.5f), new Vector3(0.45f, 0.36f, 23f), _valDarkWallMat, false);
                CreateBox("ValSiteTrim_" + tag, _valEnvGroup.transform, new Vector3(side * 11.75f, 1.65f, 15.5f), new Vector3(0.08f, 0.08f, 23f), _valTrimMat, false);

                // Stepped pilasters with base plinth + warm recessed overhead light slit
                foreach (float zCol in new[] { 8.5f, 16.0f, 23.2f })
                {
                    CreateBox($"ValCol_{tag}_{zCol}", _valEnvGroup.transform, new Vector3(side * 9.8f, 3.5f, zCol), new Vector3(1.1f, 7.0f, 1.1f), _valConcreteMat, false);
                    CreateBox($"ValColBase_{tag}_{zCol}", _valEnvGroup.transform, new Vector3(side * 9.8f, 0.16f, zCol), new Vector3(1.26f, 0.32f, 1.26f), _valDarkWallMat, false);
                    CreateBox($"ValColCap_{tag}_{zCol}", _valEnvGroup.transform, new Vector3(side * 9.8f, 6.85f, zCol), new Vector3(1.26f, 0.30f, 1.26f), _valDarkWallMat, false);
                }

                // Tactical site decorative perimeter crates (far flanks)
                CreateBox("ValCrateTall_" + tag, _valEnvGroup.transform, new Vector3(side * 8.6f, 1.12f, 20.6f), new Vector3(1.45f, 2.24f, 1.45f), _coverMat, false);
                CreateBox("ValCrateTallPlinth_" + tag, _valEnvGroup.transform, new Vector3(side * 8.6f, 0.12f, 20.6f), new Vector3(1.52f, 0.24f, 1.52f), _valDarkWallMat, false);
                CreateBox("ValCrateCap_" + tag, _valEnvGroup.transform, new Vector3(side * 8.6f, 1.65f, 19.85f), new Vector3(1.46f, 0.05f, 0.05f), _valTrimMat, false);
            }

            // Playable Valorant Heaven Balconies & Mid Off-Angle Crates (exact coordinates from ArenaGeometryPlanner)
            for (int i = 0; i < ArenaGeometryPlanner.ValorantDecks.Length; i++)
            {
                PlatformDeck d = ArenaGeometryPlanner.ValorantDecks[i];
                bool isHeaven = d.Kind == ArenaSlotKind.ValHeavenLeft || d.Kind == ArenaSlotKind.ValHeavenRight;
                string deckName = "ValPlayableDeck_" + d.Kind;
                if (isHeaven)
                {
                    float slabH = 0.28f;
                    CreateBox(deckName + "_Slab", _valEnvGroup.transform, new Vector3(d.CenterX, d.TopY - slabH * 0.5f, d.CenterZ), new Vector3(d.WidthX, slabH, d.DepthZ), _valConcreteMat, false);
                    CreateBox(deckName + "_FrontLip", _valEnvGroup.transform, new Vector3(d.CenterX, d.TopY - 0.03f, d.CenterZ - d.DepthZ * 0.5f - 0.02f), new Vector3(d.WidthX + 0.04f, 0.06f, 0.06f), _valTrimMat, false);
                    // Structural concrete support wall beneath Heaven deck
                    float colH = d.TopY - slabH;
                    CreateBox(deckName + "_UnderWall", _valEnvGroup.transform, new Vector3(d.CenterX, colH * 0.5f, d.CenterZ + 0.25f), new Vector3(d.WidthX - 0.35f, colH, d.DepthZ - 0.50f), _valDarkWallMat, false);
                    // Side stair ramp silhouette connecting Heaven to side wall
                    float outerSign = d.CenterX < 0f ? -1f : 1f;
                    CreateBox(deckName + "_SidePier", _valEnvGroup.transform, new Vector3(d.CenterX + outerSign * (d.WidthX * 0.5f + 0.32f), d.TopY * 0.5f, d.CenterZ), new Vector3(0.64f, d.TopY + 0.85f, d.DepthZ + 0.2f), _valConcreteMat, false);
                }
                else
                {
                    // Mid tactical off-angle double-crate platform (exact top surface = d.TopY)
                    CreateBox(deckName + "_Crate", _valEnvGroup.transform, new Vector3(d.CenterX, d.TopY * 0.5f, d.CenterZ), new Vector3(d.WidthX, d.TopY, d.DepthZ), _coverMat, false);
                    CreateBox(deckName + "_Plinth", _valEnvGroup.transform, new Vector3(d.CenterX, 0.08f, d.CenterZ), new Vector3(d.WidthX + 0.08f, 0.16f, d.DepthZ + 0.08f), _valDarkWallMat, false);
                    CreateBox(deckName + "_TopTrim", _valEnvGroup.transform, new Vector3(d.CenterX, d.TopY - 0.025f, d.CenterZ - d.DepthZ * 0.5f - 0.015f), new Vector3(d.WidthX + 0.03f, 0.05f, 0.05f), _valTrimMat, false);
                }
            }

            // Overhead skylight beams with subtle warm architectural strip lights
            foreach (float zb in new[] { 10.5f, 18.0f })
            {
                CreateBox("ValBeam_" + zb, _valEnvGroup.transform, new Vector3(0f, 6.45f, zb), new Vector3(24f, 0.50f, 0.65f), _valDarkWallMat, false);
                CreateBox("ValBeamLight_" + zb, _valEnvGroup.transform, new Vector3(0f, 6.19f, zb), new Vector3(16f, 0.04f, 0.14f), _valWarmStripMat, false);
            }
            CreateBox("ValLaneMark1", _valEnvGroup.transform, new Vector3(0f, 0.01f, 12.0f), new Vector3(15f, 0.02f, 0.07f), _valTrimMat, false);
            CreateBox("ValLaneMark2", _valEnvGroup.transform, new Vector3(0f, 0.01f, 18.0f), new Vector3(15f, 0.02f, 0.07f), _valTrimMat, false);

            _valEnvGroup.SetActive(false);
        }

        private void BuildOverwatchEnvironment()
        {
            _owEnvGroup = new GameObject("OverwatchVerticalEnv");
            _owEnvGroup.transform.SetParent(_arenaRoot.transform, false);

            // Playable Overwatch High-Ground Decks (exact top surface & bounds from ArenaGeometryPlanner)
            PlatformDeck rear = ArenaGeometryPlanner.OwRearCatwalk;
            float rearSlab = 0.28f;
            CreateBox("OwRearCatwalkDeck", _owEnvGroup.transform, new Vector3(rear.CenterX, rear.TopY - rearSlab * 0.5f, rear.CenterZ), new Vector3(rear.WidthX, rearSlab, rear.DepthZ), _owDeckMat, false);
            CreateBox("OwRearCatwalkLip", _owEnvGroup.transform, new Vector3(rear.CenterX, rear.TopY - 0.03f, rear.CenterZ - rear.DepthZ * 0.5f - 0.02f), new Vector3(rear.WidthX + 0.06f, 0.06f, 0.07f), _owAccentMat, false);
            foreach (float rx in new[] { -6.2f, 0f, 6.2f })
            {
                float supH = rear.TopY - rearSlab;
                CreateBox("OwRearSupport_" + rx, _owEnvGroup.transform, new Vector3(rx, supH * 0.5f, rear.CenterZ), new Vector3(0.70f, supH, 0.70f), _owDarkMetalMat, false);
                CreateBox("OwRearSupportBase_" + rx, _owEnvGroup.transform, new Vector3(rx, 0.14f, rear.CenterZ), new Vector3(1.02f, 0.28f, 1.02f), _owDeckMat, false);
            }

            // Overhead high gantry arches framing aerial play space
            foreach (float zg in new[] { 12.5f, 19.5f })
            {
                CreateBox("OwGantryTop_" + zg, _owEnvGroup.transform, new Vector3(0f, 7.6f, zg), new Vector3(24f, 0.38f, 0.50f), _owDarkMetalMat, false);
                CreateBox("OwGantryStrip_" + zg, _owEnvGroup.transform, new Vector3(0f, 7.39f, zg), new Vector3(18f, 0.04f, 0.12f), _owAccentMat, false);
            }

            PlatformDeck[] owSides = { ArenaGeometryPlanner.OwBalconyLeft, ArenaGeometryPlanner.OwBalconyRight };
            for (int si = 0; si < owSides.Length; si++)
            {
                PlatformDeck bal = owSides[si];
                int side = bal.CenterX < 0f ? -1 : 1;
                string tag = side < 0 ? "L" : "R";
                float balSlab = 0.26f;

                // Playable High-Ground Balcony (exact TopY = 2.00m, unobstructed sightlines even while crouching)
                CreateBox("OwHighGroundDeck_" + tag, _owEnvGroup.transform, new Vector3(bal.CenterX, bal.TopY - balSlab * 0.5f, bal.CenterZ), new Vector3(bal.WidthX, balSlab, bal.DepthZ), _owDeckMat, false);
                CreateBox("OwHighGroundTrim_" + tag, _owEnvGroup.transform, new Vector3(bal.CenterX - side * (bal.WidthX * 0.5f + 0.02f), bal.TopY - 0.03f, bal.CenterZ), new Vector3(0.06f, 0.06f, bal.DepthZ + 0.04f), _owAccentMat, false);
                CreateBox("OwHighGroundFrontTrim_" + tag, _owEnvGroup.transform, new Vector3(bal.CenterX, bal.TopY - 0.03f, bal.CenterZ - bal.DepthZ * 0.5f - 0.02f), new Vector3(bal.WidthX + 0.04f, 0.06f, 0.06f), _owAccentMat, false);

                // Support pylons underneath the playable balcony
                float supH = bal.TopY - balSlab;
                foreach (float zp in new[] { bal.CenterZ - bal.DepthZ * 0.35f, bal.CenterZ + bal.DepthZ * 0.35f })
                {
                    CreateBox($"OwSupport_{tag}_{zp:0.0}", _owEnvGroup.transform, new Vector3(bal.CenterX + side * 0.6f, supH * 0.5f, zp), new Vector3(0.68f, supH, 0.68f), _owDarkMetalMat, false);
                    CreateBox($"OwSupportBase_{tag}_{zp:0.0}", _owEnvGroup.transform, new Vector3(bal.CenterX + side * 0.6f, 0.14f, zp), new Vector3(0.98f, 0.28f, 0.98f), _owDeckMat, false);
                }
                CreateBox("OwGantryLegNear_" + tag, _owEnvGroup.transform, new Vector3(side * 11.4f, 3.8f, 12.5f), new Vector3(0.55f, 7.6f, 0.55f), _owDarkMetalMat, false);
                CreateBox("OwGantryLegFar_" + tag, _owEnvGroup.transform, new Vector3(side * 11.4f, 3.8f, 19.5f), new Vector3(0.55f, 7.6f, 0.55f), _owDarkMetalMat, false);

                // Access ramp leading up to the back of the balcony + jump pad glow
                var ramp = CreateBox("OwJumpPadRamp_" + tag, _owEnvGroup.transform, new Vector3(bal.CenterX, 0.95f, bal.CenterZ + bal.DepthZ * 0.5f + 1.55f), new Vector3(1.85f, 0.22f, 3.4f), _owDeckMat, false);
                ramp.transform.localRotation = Quaternion.Euler(32f, 0f, 0f);
                CreateBox("OwJumpPadGlow_" + tag, _owEnvGroup.transform, new Vector3(bal.CenterX, 0.03f, bal.CenterZ + bal.DepthZ * 0.5f + 3.15f), new Vector3(1.75f, 0.04f, 0.45f), _owAccentMat, false);

                // Vertical height calibration ribs on outer rear frame
                CreateBox("OwHeightTickLow_" + tag, _owEnvGroup.transform, new Vector3(side * 12.0f, 1.65f, 25.4f), new Vector3(2.4f, 0.05f, 0.06f), _owAccentMat, false);
                CreateBox("OwHeightTickMid_" + tag, _owEnvGroup.transform, new Vector3(side * 12.0f, 3.2f, 25.4f), new Vector3(2.4f, 0.06f, 0.06f), _owAccentMat, false);
                CreateBox("OwHeightTickHigh_" + tag, _owEnvGroup.transform, new Vector3(side * 12.0f, 5.0f, 25.4f), new Vector3(2.4f, 0.06f, 0.06f), _owAccentMat, false);
            }

            // Crisp floor depth bands (z = 10, 14, 18, 22m) aiding 3D depth-strafe perception
            foreach (float zd in new[] { 10.0f, 14.0f, 18.0f, 22.0f })
                CreateBox("OwDepthBand_" + zd, _owEnvGroup.transform, new Vector3(0f, 0.01f, zd), new Vector3(14.5f, 0.02f, 0.06f), _owAccentMat, false);

            _owEnvGroup.SetActive(false);
        }

        public void SetTheme(ArenaTheme theme)
        {
            CurrentTheme = theme;
            if (_labGroup != null) _labGroup.SetActive(theme == ArenaTheme.Lab);
            if (_valEnvGroup != null) _valEnvGroup.SetActive(theme == ArenaTheme.ValorantTactical);
            if (_owEnvGroup != null) _owEnvGroup.SetActive(theme == ArenaTheme.OverwatchArena);

            if (theme == ArenaTheme.ValorantTactical)
            {
                RenderSettings.ambientLight = new Color(0.43f, 0.44f, 0.47f, 1f);
                if (_keyLight != null) _keyLight.color = new Color(1.00f, 0.95f, 0.89f);
                if (_fillLight != null) _fillLight.color = new Color(0.62f, 0.72f, 0.86f);
                UpdateSkyAndFloorColors(
                    new Color(0.055f, 0.055f, 0.075f, 1f),
                    new Color(0.115f, 0.110f, 0.125f, 1f),
                    new Color(0.32f, 0.24f, 0.18f, 1f),
                    new Color(0.095f, 0.100f, 0.115f, 1f),
                    new Color(0.24f, 0.21f, 0.18f, 1f));
            }
            else if (theme == ArenaTheme.OverwatchArena)
            {
                RenderSettings.ambientLight = new Color(0.40f, 0.46f, 0.54f, 1f);
                if (_keyLight != null) _keyLight.color = new Color(0.92f, 0.97f, 1.00f);
                if (_fillLight != null) _fillLight.color = new Color(0.48f, 0.70f, 0.90f);
                UpdateSkyAndFloorColors(
                    new Color(0.030f, 0.055f, 0.105f, 1f),
                    new Color(0.085f, 0.130f, 0.195f, 1f),
                    new Color(0.14f, 0.36f, 0.48f, 1f),
                    new Color(0.075f, 0.100f, 0.145f, 1f),
                    new Color(0.16f, 0.44f, 0.60f, 1f));
            }
            else
            {
                RenderSettings.ambientLight = new Color(0.42f, 0.46f, 0.54f, 1f);
                if (_keyLight != null) _keyLight.color = new Color(0.98f, 0.98f, 1f);
                if (_fillLight != null) _fillLight.color = new Color(0.55f, 0.66f, 0.80f);
                UpdateSkyAndFloorColors(
                    new Color(0.032f, 0.048f, 0.082f, 1f),
                    new Color(0.080f, 0.105f, 0.150f, 1f),
                    new Color(0.10f, 0.24f, 0.30f, 1f),
                    new Color(0.082f, 0.100f, 0.136f, 1f),
                    new Color(0.18f, 0.38f, 0.46f, 1f));
            }
        }

        private void UpdateSkyAndFloorColors(Color zenith, Color horizon, Color glow, Color floorBase, Color majorGrid)
        {
            if (_skyMat != null)
            {
                if (_skyMat.HasProperty("_ZenithColor")) _skyMat.SetColor("_ZenithColor", zenith);
                if (_skyMat.HasProperty("_HorizonColor")) _skyMat.SetColor("_HorizonColor", horizon);
                if (_skyMat.HasProperty("_GlowColor")) _skyMat.SetColor("_GlowColor", glow);
            }
            if (_floorMat != null)
            {
                if (_floorMat.HasProperty("_Color")) _floorMat.SetColor("_Color", floorBase);
                if (_floorMat.HasProperty("_MajorColor")) _floorMat.SetColor("_MajorColor", majorGrid);
            }
        }

        public void SetPeekWallsVisible(bool visible)
        {
            if (_peekWallsGroup != null) _peekWallsGroup.SetActive(visible);
        }

        public void SetPeekPillarDepth(float z)
        {
            if (_peekWallsGroup == null) return;
            float clampedZ = Mathf.Clamp(z, 10f, 22f);
            for (int i = 0; i < _peekWallsGroup.transform.childCount; i++)
            {
                Transform child = _peekWallsGroup.transform.GetChild(i);
                Vector3 p = child.localPosition;
                p.z = child.name.Contains("Trim") ? (clampedZ - 1.57f) : (clampedZ - 1.15f);
                child.localPosition = p;
            }
        }

        public void SetMovementZoneVisible(bool visible)
        {
            if (_movementZoneGroup != null) _movementZoneGroup.SetActive(visible);
        }

        public void SetHeadGlitchCover(bool visible, float centerX = 0f, float centerZ = 16f, float widthX = 2.65f, float depthZ = 0.72f, float topY = 0.95f)
        {
            if (_headGlitchCoverGroup == null) return;
            _headGlitchCoverGroup.SetActive(visible);
            if (!visible || _headGlitchBox == null) return;

            float h = Mathf.Clamp(topY, 0.45f, 1.15f);
            _headGlitchBox.localPosition = new Vector3(centerX, h * 0.5f, centerZ);
            _headGlitchBox.localScale = new Vector3(widthX, h, depthZ);
            if (_headGlitchTrim != null)
            {
                _headGlitchTrim.localPosition = new Vector3(centerX, h - 0.025f, centerZ - depthZ * 0.5f - 0.015f);
                _headGlitchTrim.localScale = new Vector3(widthX + 0.02f, 0.05f, 0.05f);
            }
        }

        public void SetHoldDot(bool visible, Vector3 worldPos, int stateCode)
        {
            if (_holdDotRoot == null) return;
            _holdDotRoot.SetActive(visible);
            if (!visible) return;

            _holdDotRoot.transform.position = worldPos;
            if (_holdDotMat != null)
            {
                Color c = stateCode == 2
                    ? new Color(0.32f, 1.0f, 0.56f, 1f)
                    : (stateCode == 1 ? new Color(0.28f, 0.92f, 0.88f, 1f) : new Color(1.0f, 0.72f, 0.22f, 1f));
                if (_holdDotMat.HasProperty("_Color")) _holdDotMat.SetColor("_Color", c);
                if (_holdDotMat.HasProperty("_RimColor")) _holdDotMat.SetColor("_RimColor", Color.Lerp(c, Color.white, 0.55f));
                if (_holdDotMat.HasProperty("_EmissionColor")) _holdDotMat.SetColor("_EmissionColor", c * 0.55f);
            }
            float scale = stateCode == 2 ? 0.17f : (stateCode == 1 ? 0.15f : 0.14f);
            _holdDotRoot.transform.localScale = Vector3.one * scale / 0.15f;
        }

        private void SetupMaterials()
        {
            Texture2D concreteColor = Resources.Load<Texture2D>("Textures/PBR/Concrete034_1K-JPG_Color");
            Texture2D concreteNorm = Resources.Load<Texture2D>("Textures/PBR/Concrete034_1K-JPG_NormalGL");
            Texture2D metalColor = Resources.Load<Texture2D>("Textures/PBR/Metal032_1K-JPG_Color");
            Texture2D metalNorm = Resources.Load<Texture2D>("Textures/PBR/Metal032_1K-JPG_NormalGL");
            Texture2D kenneyGrid = Resources.Load<Texture2D>("Textures/PBR/KenneyDarkGrid");
            Texture2D kenneyPanel = Resources.Load<Texture2D>("Textures/PBR/KenneyDarkPanel");

            _skyMat = LoadOrCreateShaderMat("Materials/EsportsSkyMat", "Kinesis/EsportsSky");

            _floorMat = CreateTacticalFloorMat(kenneyGrid != null ? kenneyGrid : CreateGridTexture(new Color(0.09f, 0.11f, 0.15f), new Color(0.15f, 0.19f, 0.25f), 256, 32));
            _wallMat = CreateTacticalSurfaceMat("Materials/ArenaWallMat", new Color(0.16f, 0.19f, 0.25f, 1f), kenneyPanel ?? concreteColor, concreteNorm, 0.16f, 0.24f, 0.25f);
            _coverMat = CreateTacticalSurfaceMat("Materials/CoverWallMat", new Color(0.24f, 0.27f, 0.33f, 1f), concreteColor, concreteNorm, 0.30f, 0.42f, 0.50f);
            _accentMat = CreateEmissiveAccentMat("Materials/AccentStripMat", new Color(0.18f, 0.62f, 0.76f, 1f), new Color(0.14f, 0.56f, 0.70f, 1f));

            _valConcreteMat = CreateTacticalSurfaceMat("Materials/ValConcreteMat", new Color(0.23f, 0.24f, 0.27f, 1f), concreteColor, concreteNorm, 0.28f, 0.42f, 0.55f);
            _valDarkWallMat = CreateTacticalSurfaceMat("Materials/ValDarkWallMat", new Color(0.15f, 0.17f, 0.20f, 1f), concreteColor, concreteNorm, 0.24f, 0.30f, 0.40f);
            _valTrimMat = CreateTacticalSurfaceMat("Materials/ValTrimMat", new Color(0.52f, 0.42f, 0.30f, 1f), metalColor, metalNorm, 0.50f, 0.30f, 0.30f);
            _valWarmStripMat = CreateEmissiveAccentMat("Materials/ValWarmStripMat", new Color(0.95f, 0.74f, 0.44f, 1f), new Color(0.88f, 0.62f, 0.28f, 1f));

            _owDeckMat = CreateTacticalSurfaceMat("Materials/OwDeckMat", new Color(0.20f, 0.27f, 0.36f, 1f), metalColor, metalNorm, 0.36f, 0.38f, 0.50f);
            _owDarkMetalMat = CreateTacticalSurfaceMat("Materials/OwDarkMetalMat", new Color(0.13f, 0.17f, 0.24f, 1f), metalColor, metalNorm, 0.32f, 0.30f, 0.45f);
            _owAccentMat = CreateEmissiveAccentMat("Materials/OwAccentMat", new Color(0.22f, 0.78f, 0.94f, 1f), new Color(0.16f, 0.68f, 0.88f, 1f));
            _owGlassMat = CreateEmissiveAccentMat("Materials/OwGlassMat", new Color(0.14f, 0.38f, 0.52f, 1f), new Color(0.06f, 0.24f, 0.36f, 1f));

            HeadMat = CreateTargetMat("Materials/TargetHeadMat", new Color(1.00f, 0.30f, 0.22f, 1f), new Color(1.00f, 0.72f, 0.52f, 1f), new Color(0.26f, 0.05f, 0.03f, 1f));
            BodyMat = CreateTargetMat("Materials/TargetBodyMat", new Color(0.92f, 0.45f, 0.22f, 1f), new Color(1.00f, 0.72f, 0.45f, 1f), new Color(0.16f, 0.06f, 0.02f, 1f));
            HitMat = CreateTargetMat("Materials/TargetHitMat", new Color(0.22f, 0.96f, 0.88f, 1f), new Color(0.75f, 1.00f, 0.98f, 1f), new Color(0.14f, 0.45f, 0.42f, 1f));
        }

        private static Material LoadOrCreateShaderMat(string resourcePath, string shaderName)
        {
            Material loaded = Resources.Load<Material>(resourcePath);
            if (loaded != null) return new Material(loaded);
            Shader sh = Shader.Find(shaderName) ?? Shader.Find("Standard") ?? Shader.Find("Unlit/Color");
            return new Material(sh);
        }

        private static Material CreateTacticalSurfaceMat(string resourcePath, Color tint, Texture2D albedo, Texture2D normal, float tiling, float texStrength, float bumpScale)
        {
            Material mat = LoadOrCreateShaderMat(resourcePath, "Kinesis/TacticalSurface");
            Shader tactical = Shader.Find("Kinesis/TacticalSurface");
            if (tactical != null) mat.shader = tactical;
            mat.color = tint;
            if (albedo != null) mat.SetTexture("_MainTex", albedo);
            if (normal != null) mat.SetTexture("_BumpMap", normal);
            if (mat.HasProperty("_WorldScale")) mat.SetFloat("_WorldScale", tiling);
            if (mat.HasProperty("_TexStrength")) mat.SetFloat("_TexStrength", texStrength);
            if (mat.HasProperty("_BumpScale")) mat.SetFloat("_BumpScale", bumpScale);
            if (mat.HasProperty("_EmissionColor")) mat.SetColor("_EmissionColor", Color.black);
            return mat;
        }

        private static Material CreateTacticalFloorMat(Texture2D tex)
        {
            Material mat = LoadOrCreateShaderMat("Materials/ArenaFloorMat", "Kinesis/TacticalFloor");
            Shader floorSh = Shader.Find("Kinesis/TacticalFloor");
            if (floorSh != null) mat.shader = floorSh;
            if (tex != null) mat.SetTexture("_MainTex", tex);
            return mat;
        }

        private static Material CreateEmissiveAccentMat(string resourcePath, Color tint, Color emission)
        {
            Material mat = LoadOrCreateShaderMat(resourcePath, "Kinesis/TacticalSurface");
            Shader tactical = Shader.Find("Kinesis/TacticalSurface");
            if (tactical != null) mat.shader = tactical;
            mat.color = tint;
            if (mat.HasProperty("_TexStrength")) mat.SetFloat("_TexStrength", 0.05f);
            if (mat.HasProperty("_GroundAOStrength")) mat.SetFloat("_GroundAOStrength", 0f);
            if (mat.HasProperty("_EmissionColor"))
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", emission);
            }
            return mat;
        }

        private static Material CreateTargetMat(string resourcePath, Color core, Color rim, Color emission)
        {
            Material mat = LoadOrCreateShaderMat(resourcePath, "Kinesis/TargetFresnel");
            Shader targetSh = Shader.Find("Kinesis/TargetFresnel");
            if (targetSh != null) mat.shader = targetSh;
            mat.color = core;
            if (mat.HasProperty("_RimColor")) mat.SetColor("_RimColor", rim);
            if (mat.HasProperty("_EmissionColor"))
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", emission);
            }
            return mat;
        }

        private static Texture2D CreateGridTexture(Color bg, Color line, int size, int step)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    bool isLine = (x % step == 0) || (y % step == 0);
                    pixels[y * size + x] = isLine ? line : bg;
                }
            }
            tex.SetPixels(pixels);
            tex.Apply();
            tex.wrapMode = TextureWrapMode.Repeat;
            tex.filterMode = FilterMode.Bilinear;
            return tex;
        }

        private void SetupLighting()
        {
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.42f, 0.46f, 0.54f, 1f);
            RenderSettings.fog = false;
            if (_skyMat != null) RenderSettings.skybox = _skyMat;

            var dirObj = new GameObject("KeyLight");
            dirObj.transform.SetParent(_arenaRoot.transform, false);
            dirObj.transform.rotation = Quaternion.Euler(48f, -25f, 0f);
            _keyLight = dirObj.AddComponent<Light>();
            _keyLight.type = LightType.Directional;
            _keyLight.intensity = 1.12f;
            _keyLight.color = new Color(0.98f, 0.98f, 1f);
            _keyLight.shadows = LightShadows.None; // Zero shadow overhead for 300+ FPS clarity

            var fillObj = new GameObject("CoolFillLight");
            fillObj.transform.SetParent(_arenaRoot.transform, false);
            fillObj.transform.rotation = Quaternion.Euler(28f, 152f, 0f);
            _fillLight = fillObj.AddComponent<Light>();
            _fillLight.type = LightType.Directional;
            _fillLight.intensity = 0.36f;
            _fillLight.color = new Color(0.55f, 0.66f, 0.80f);
            _fillLight.shadows = LightShadows.None;
        }

        private static GameObject CreateBox(string name, Transform parent, Vector3 pos, Vector3 scale, Material mat, bool withCollider)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = mat;
            if (!withCollider)
            {
                Collider col = go.GetComponent<Collider>();
                if (col != null) Destroy(col);
            }
            return go;
        }
    }
}
