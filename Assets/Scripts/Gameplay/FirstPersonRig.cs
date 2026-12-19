using Kinesis.Core;
using Kinesis.Input;
using UnityEngine;

namespace Kinesis.Gameplay
{
    public class FirstPersonRig : MonoBehaviour
    {
        public Camera PlayerCamera { get; private set; }
        public float YawDeg { get; private set; }
        public float PitchDeg { get; private set; }
        public float CurrentHorizSpeed => new Vector2(_velocity.x, _velocity.z).magnitude;
        public float SignedLateralSpeed { get; private set; }
        public bool IsZoomed { get; private set; }
        public float EffectiveSensScale { get; private set; } = 1.0f;

        private RawMouseInput _rawInput;
        private bool _movementEnabled;
        private ExerciseMode _mode;
        private GameAxis _axis = GameAxis.Valorant;
        private Vector3 _velocity;
        private float _verticalVel;
        private bool _isGrounded = true;
        private float _eyeHeight = 1.65f;
        private float _hipHorizFov = 103f;
        private bool _adsAllowed;
        private float _adsZoomHorizFov = 51f;
        private float _adsSensScale = 1.0f;
        private float _currentHorizFov = 103f;

        // Visual recoil kick
        private float _recoilPitchOffsetDeg;
        private float _recoilRecoverRate = 18f;

        public void Initialize(RawMouseInput rawInput, float horizFov)
        {
            _rawInput = rawInput;
            _hipHorizFov = horizFov;
            _currentHorizFov = horizFov;

            var camGo = new GameObject("PlayerCamera");
            camGo.transform.SetParent(transform, false);
            camGo.transform.localPosition = new Vector3(0f, 1.65f, 0f);
            PlayerCamera = camGo.AddComponent<Camera>();
            PlayerCamera.nearClipPlane = 0.05f;
            PlayerCamera.farClipPlane = 120f;
            PlayerCamera.clearFlags = CameraClearFlags.Skybox;
            PlayerCamera.backgroundColor = new Color(0.05f, 0.07f, 0.11f, 1f);
            PlayerCamera.tag = "MainCamera";
            if (FindAnyObjectByType<AudioListener>() == null)
                camGo.AddComponent<AudioListener>();

            ApplyFov();
            ResetOrientation();
        }

        public void SetAdsEnabled(bool allowed, float zoomHorizFov, float adsSensScale)
        {
            _adsAllowed = allowed;
            _adsZoomHorizFov = Mathf.Clamp(zoomHorizFov, 25f, 95f);
            _adsSensScale = Mathf.Clamp(adsSensScale, 0.25f, 2.5f);
            if (!allowed)
            {
                IsZoomed = false;
                _currentHorizFov = _hipHorizFov;
                EffectiveSensScale = 1.0f;
                ApplyFov();
            }
        }

        public void ApplyRecoilKick(float pitchKickDeg, float resetSec)
        {
            _recoilPitchOffsetDeg = Mathf.Min(10f, _recoilPitchOffsetDeg + pitchKickDeg);
            _recoilRecoverRate = Mathf.Max(6f, _recoilPitchOffsetDeg / Mathf.Max(0.12f, resetSec * 0.7f));
        }

        public void ApplyFov()
        {
            if (PlayerCamera == null) return;
            float aspect = PlayerCamera.aspect > 0.1f ? PlayerCamera.aspect : (16f / 9f);
            PlayerCamera.fieldOfView = Camera.HorizontalToVerticalFieldOfView(_currentHorizFov, aspect);
        }

        public void ResetOrientation(bool movementEnabled = false, ExerciseMode mode = ExerciseMode.PrecisionClick, GameAxis axis = GameAxis.Valorant)
        {
            _movementEnabled = movementEnabled;
            _mode = mode;
            _axis = axis;
            transform.position = Vector3.zero;
            _velocity = Vector3.zero;
            _verticalVel = 0f;
            _isGrounded = true;
            _eyeHeight = 1.65f;
            if (PlayerCamera != null) PlayerCamera.transform.localPosition = new Vector3(0f, 1.65f, 0f);
            SignedLateralSpeed = 0;
            YawDeg = 0f;
            PitchDeg = 0f;
            _recoilPitchOffsetDeg = 0f;
            IsZoomed = false;
            _currentHorizFov = _hipHorizFov;
            EffectiveSensScale = 1.0f;
            ApplyFov();
            ApplyCameraTransform();
            if (_rawInput != null) _rawInput.ResetAccumulator();
        }

        // A rig without hardware is used only by the isolated player checks.
        internal float TestAxis { get; set; }
        internal bool TestZoom { get; set; }
        internal void FaceTestPoint(Vector3 point)
        {
            if (_rawInput != null) throw new System.InvalidOperationException();
            Vector3 d = point - PlayerCamera.transform.position;
            YawDeg = Mathf.Atan2(d.x,d.z)*Mathf.Rad2Deg;
            PitchDeg = Mathf.Atan2(d.y, new Vector2(d.x,d.z).magnitude)*Mathf.Rad2Deg;
            ApplyCameraTransform();
        }

        public void TickLookAndMove(float dt, float owSensitivity, float sensMultiplier)
        {
            if (_adsAllowed)
            {
                IsZoomed = _rawInput != null ? UnityEngine.Input.GetMouseButton(1) : TestZoom;
                float targetFov = IsZoomed ? _adsZoomHorizFov : _hipHorizFov;
                _currentHorizFov = Mathf.Lerp(_currentHorizFov, targetFov, Mathf.Clamp01(dt * 24f));

                if (IsZoomed && PlayerCamera != null)
                {
                    float aspect = PlayerCamera.aspect > 0.1f ? PlayerCamera.aspect : (16f / 9f);
                    float hipVfov = Camera.HorizontalToVerticalFieldOfView(_hipHorizFov, aspect) * Mathf.Deg2Rad;
                    float zoomVfov = Camera.HorizontalToVerticalFieldOfView(_adsZoomHorizFov, aspect) * Mathf.Deg2Rad;
                    EffectiveSensScale = (Mathf.Tan(zoomVfov * 0.5f) / Mathf.Max(0.01f, Mathf.Tan(hipVfov * 0.5f))) * _adsSensScale;
                }
                else
                {
                    EffectiveSensScale = 1.0f;
                }
            }
            else
            {
                IsZoomed = false;
                _currentHorizFov = _hipHorizFov;
                EffectiveSensScale = 1.0f;
            }

            ApplyFov();

            if (_recoilPitchOffsetDeg > 0.001f)
                _recoilPitchOffsetDeg = Mathf.MoveTowards(_recoilPitchOffsetDeg, 0f, _recoilRecoverRate * dt);

            if (_rawInput != null)
            {
                _rawInput.ConsumeDeltaDegrees(owSensitivity, sensMultiplier * EffectiveSensScale, out float dYaw, out float dPitch);
                YawDeg += dYaw;
                PitchDeg = Mathf.Clamp(PitchDeg + dPitch, -89f, 89f);
            }

            if (_movementEnabled)
                TickMovement(dt);
            else
                _velocity = Vector3.zero;

            ApplyCameraTransform();
        }

        private void TickMovement(float dt)
        {
            float moveX = 0f;
            float moveZ = 0f;
            if (UnityEngine.Input.GetKey(KeyCode.A)) moveX -= 1f;
            if (UnityEngine.Input.GetKey(KeyCode.D)) moveX += 1f;
            if (UnityEngine.Input.GetKey(KeyCode.W)) moveZ += 1f;
            if (UnityEngine.Input.GetKey(KeyCode.S)) moveZ -= 1f;

            MovementTuning tuning = (_axis == GameAxis.Overwatch || _mode == ExerciseMode.DodgeTrack)
                ? MovementTuning.Overwatch
                : MovementTuning.Valorant;

            bool walkHeld = _rawInput != null && UnityEngine.Input.GetKey(KeyCode.LeftShift);
            bool crouchHeld = _rawInput != null && (UnityEngine.Input.GetKey(KeyCode.LeftControl) || UnityEngine.Input.GetKey(KeyCode.C));
            bool jumpPressed = _rawInput != null && tuning.allowJump && _isGrounded && UnityEngine.Input.GetKeyDown(KeyCode.Space);

            if (_rawInput == null)
            {
                moveX = TestAxis;
                moveZ = 0f;
                walkHeld = false;
                crouchHeld = false;
                jumpPressed = false;
            }

            Vector3 inputDir = new Vector3(moveX, 0f, moveZ);
            if (inputDir.sqrMagnitude > 1f) inputDir.Normalize();

            Vector3 worldWish = Quaternion.Euler(0f, YawDeg, 0f) * inputDir;
            _velocity = PlayerMovementModel.StepHorizontalVelocity(_velocity, worldWish, walkHeld, crouchHeld, _isGrounded, tuning, dt);

            if (jumpPressed)
            {
                _verticalVel = tuning.jumpVelocity;
                _isGrounded = false;
            }
            else if (!_isGrounded)
            {
                _verticalVel -= tuning.gravity * dt;
            }

            float targetEye = crouchHeld ? tuning.crouchEyeHeight : tuning.standEyeHeight;
            _eyeHeight = Mathf.MoveTowards(_eyeHeight, targetEye, dt * 7.5f);
            if (PlayerCamera != null) PlayerCamera.transform.localPosition = new Vector3(0f, _eyeHeight, 0f);

            Vector3 pos = transform.position + new Vector3(_velocity.x * dt, _verticalVel * dt, _velocity.z * dt);
            pos.x = Mathf.Clamp(pos.x, -5.0f, 5.0f);
            pos.z = Mathf.Clamp(pos.z, -2.0f, 2.0f);
            if (pos.y <= 0f)
            {
                pos.y = 0f;
                _verticalVel = 0f;
                _isGrounded = true;
            }
            Vector3 displacement = new Vector3(pos.x - transform.position.x, 0f, pos.z - transform.position.z);
            SignedLateralSpeed = Vector3.Dot(displacement, transform.right) / Mathf.Max(dt, 0.0001f);
            transform.position = pos;
        }

        private void ApplyCameraTransform()
        {
            if (PlayerCamera == null) return;
            transform.rotation = Quaternion.Euler(0f, YawDeg, 0f);
            float effectivePitch = Mathf.Clamp(PitchDeg + _recoilPitchOffsetDeg, -89f, 89f);
            PlayerCamera.transform.localRotation = Quaternion.Euler(-effectivePitch, 0f, 0f);
        }
    }
}
