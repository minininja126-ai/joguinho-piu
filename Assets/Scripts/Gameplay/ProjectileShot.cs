using System;
using UnityEngine;

namespace Kinesis.Gameplay
{
    public class ProjectileShot : MonoBehaviour
    {
        private Vector3 _velocity;
        private float _gravity;
        private float _lifeLeft = 2.2f;
        public float FiredAt { get; private set; }
        public float LeadErrorDeg { get; private set; }
        public float PredictedRadiusDeg { get; private set; }
        private Action<ProjectileShot, bool, bool, TargetBot> _onResolved;
        private bool _resolved;
        private bool _pooled;
        private Renderer _visRenderer;

        public void Launch(
            Vector3 origin,
            Vector3 direction,
            float speed,
            float gravity,
            float firedAt, float leadErrorDeg, float predictedRadiusDeg,
            Material mat,
            Action<ProjectileShot, bool, bool, TargetBot> onResolved,
            bool pooled = false)
        {
            _pooled = pooled;
            _resolved = false;
            _lifeLeft = 2.2f;
            transform.position = origin;
            _velocity = direction.normalized * Mathf.Max(15f, speed);
            _gravity = Mathf.Max(0f, gravity);
            FiredAt = firedAt;
            LeadErrorDeg = leadErrorDeg;
            PredictedRadiusDeg = predictedRadiusDeg;
            _onResolved = onResolved;

            if (_visRenderer == null)
            {
                var vis = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                vis.transform.SetParent(transform, false);
                vis.transform.localScale = Vector3.one * 0.14f;
                Collider col = vis.GetComponent<Collider>();
                if (col != null) { col.enabled = false; Destroy(col); }
                _visRenderer = vis.GetComponent<Renderer>();
            }
            if (_visRenderer != null && mat != null)
                _visRenderer.sharedMaterial = mat;

            if (!gameObject.activeSelf)
                gameObject.SetActive(true);
        }

        public void Tick(float dt)
        {
            if (_resolved) return;

            _lifeLeft -= dt;
            if (_lifeLeft <= 0f)
            {
                Resolve(false, false, null);
                return;
            }

            if (_gravity > 0.01f)
                _velocity.y -= _gravity * dt;

            Vector3 start = transform.position;
            Vector3 step = _velocity * dt;
            float dist = step.magnitude;

            if (dist > 0.001f && Physics.Raycast(start, step.normalized, out RaycastHit hit, dist))
            {
                TargetBot hitBot = hit.collider.GetComponentInParent<TargetBot>();
                if (hitBot != null)
                {
                    bool isHead = hit.collider.gameObject.name.Contains("Head");
                    Resolve(true, isHead, hitBot);
                    return;
                }
                // Hit static cover or floor
                Resolve(false, false, null);
                return;
            }

            transform.position = start + step;
        }

        public void ForceReleaseToPool()
        {
            _resolved = true;
            _onResolved = null;
            gameObject.SetActive(false);
        }

        private void Resolve(bool hit, bool isHead, TargetBot bot)
        {
            if (_resolved) return;
            _resolved = true;
            var cb = _onResolved;
            _onResolved = null;
            cb?.Invoke(this, hit, isHead, bot);
            if (_pooled)
                gameObject.SetActive(false);
            else
                Destroy(gameObject);
        }
    }
}
