using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Kinesis.Core;
using UnityEngine;
using UnityEngine.Networking;

namespace Kinesis.Audio
{
    public class AudioManager : MonoBehaviour
    {
        private AudioSource _sfxSource;
        private AudioSource _trackSource;
        private AudioSource _spatialSource;
        private Transform _spatialTransform;
        private readonly Dictionary<string, AudioClip> _clips = new Dictionary<string, AudioClip>();
        private readonly Dictionary<string, AudioClip> _externalClips = new Dictionary<string, AudioClip>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _loadingKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, SoundOption> _catalogByKey = new Dictionary<string, SoundOption>(StringComparer.OrdinalIgnoreCase);
        private List<SoundOption> _catalog = new List<SoundOption>();

        private int _kovaaksSoundCount;
        private int _customSoundCount;
        private string _selectedHitKey = SoundCatalog.DefaultKey;
        private string _selectedKillKey = SoundCatalog.DefaultKey;
        private string _selectedSpawnKey = SoundCatalog.DefaultKey;
        private int _previewRequestSerial;

        private float _volume = 0.65f;
        private float _lastTrackTickTime = -10f;
        private float _trackStreakTime = 0f;
        private int _lastHeadIdx = -1;
        private int _lastStepIdx = -1;
        private float _lastStepCueTime = -10f;
        private float _lastJumpCueTime = -10f;

        private AudioClip _fallbackHit;
        private AudioClip _fallbackHead;
        private AudioClip _fallbackMiss;
        private AudioClip _fallbackClick;
        private AudioClip _stepCueClip;
        private AudioClip _jumpCueClip;

        public IReadOnlyList<SoundOption> Catalog => _catalog;
        public int KovaaksSoundCount => _kovaaksSoundCount;
        public int CustomSoundCount => _customSoundCount;

        private float PerceptualGain => _volume <= 0.001f ? 0f : Mathf.Pow(_volume, 1.45f);

        public void Initialize(float initialVolume, UserSettings settings = null, bool allowExternal = true)
        {
            _volume = Mathf.Clamp01(initialVolume);
            _sfxSource = gameObject.AddComponent<AudioSource>();
            _sfxSource.playOnAwake = false;
            _sfxSource.spatialBlend = 0f;

            _trackSource = gameObject.AddComponent<AudioSource>();
            _trackSource.playOnAwake = false;
            _trackSource.spatialBlend = 0f;

            var spatialGo = new GameObject("SpatialCueEmitter");
            spatialGo.transform.SetParent(transform, false);
            _spatialTransform = spatialGo.transform;
            _spatialSource = spatialGo.AddComponent<AudioSource>();
            _spatialSource.playOnAwake = false;
            _spatialSource.spatialBlend = 0.85f;
            _spatialSource.minDistance = 4f;
            _spatialSource.maxDistance = 32f;
            _spatialSource.rolloffMode = AudioRolloffMode.Linear;

            LoadClip("headShot01");
            LoadClip("headShot02");
            LoadClip("bodyShot01");
            LoadClip("blip 1");
            LoadClip("killConfirmed01");
            LoadClip("miss");
            LoadClip("spawn01");
            LoadClip("MenuClick");
            LoadClip("MenuHover");
            LoadClip("footstep_0");
            LoadClip("footstep_1");
            LoadClip("footstep_2");

            _fallbackHit = CreateToneClip(740f, 0.045f, 0.35f);
            _fallbackHead = CreateToneClip(1120f, 0.065f, 0.45f);
            _fallbackMiss = CreateToneClip(190f, 0.04f, 0.2f);
            _fallbackClick = CreateToneClip(560f, 0.03f, 0.25f);
            _stepCueClip = CreateStepScuffClip(0.045f, 0.18f);
            _jumpCueClip = CreateSweepClip(260f, 520f, 0.085f, 0.16f);

            RefreshExternalCatalog(allowExternal);

            if (settings != null)
                ApplySoundSettings(settings.hitSoundName, settings.killSoundName, settings.spawnSoundName);
        }

        private void OnDestroy()
        {
            foreach (var kv in _externalClips)
            {
                if (kv.Value != null) Destroy(kv.Value);
            }
            _externalClips.Clear();
        }

        public void RefreshExternalCatalog(bool allowExternal)
        {
            string customDir = allowExternal ? SoundCatalog.GetCustomSoundsDir() : null;
            string kovaaksDir = allowExternal ? SoundCatalog.DefaultKovaaksSoundsPath : null;
            _catalog = SoundCatalog.Scan(customDir, kovaaksDir, out _kovaaksSoundCount, out _customSoundCount);
            _catalogByKey.Clear();
            for (int i = 0; i < _catalog.Count; i++)
                _catalogByKey[_catalog[i].Key] = _catalog[i];

            if (allowExternal && (_kovaaksSoundCount > 0 || _customSoundCount > 0))
            {
                Debug.Log($"[Kinesis] Catálogo de áudio (somente leitura): {_kovaaksSoundCount} sons do KovaaK's, {_customSoundCount} sons customizados.");
            }
        }

        public string GetSourceSummaryPt()
        {
            if (_kovaaksSoundCount > 0 && _customSoundCount > 0)
                return $"{_kovaaksSoundCount} sons do KovaaK's + {_customSoundCount} custom (somente leitura)";
            if (_kovaaksSoundCount > 0)
                return $"{_kovaaksSoundCount} sons do KovaaK's detectados (somente leitura)";
            if (_customSoundCount > 0)
                return $"{_customSoundCount} sons em UserData/CustomSounds";
            return "Padrão Kinesis  •  adicione .ogg/.wav em UserData/CustomSounds";
        }

        public void ApplySoundSettings(string hitKey, string killKey, string spawnKey)
        {
            _selectedHitKey = hitKey ?? SoundCatalog.DefaultKey;
            _selectedKillKey = killKey ?? SoundCatalog.DefaultKey;
            _selectedSpawnKey = spawnKey ?? SoundCatalog.DefaultKey;

            EnsureExternalLoaded(_selectedHitKey, playSlotAfterLoad: null, previewSerial: -1);
            EnsureExternalLoaded(_selectedKillKey, playSlotAfterLoad: null, previewSerial: -1);
            EnsureExternalLoaded(_selectedSpawnKey, playSlotAfterLoad: null, previewSerial: -1);
        }

        public void SelectAndPreview(SoundSlot slot, string key)
        {
            string normalized = key ?? SoundCatalog.DefaultKey;
            switch (slot)
            {
                case SoundSlot.Hit: _selectedHitKey = normalized; break;
                case SoundSlot.Kill: _selectedKillKey = normalized; break;
                case SoundSlot.Spawn: _selectedSpawnKey = normalized; break;
            }
            PreviewSlot(slot);
        }

        public void PreviewSlot(SoundSlot slot)
        {
            string key = GetSelectedKey(slot);
            int serial = ++_previewRequestSerial;

            if (IsMuted(key)) return;
            if (string.IsNullOrEmpty(key) || _externalClips.ContainsKey(key) || !_catalogByKey.ContainsKey(key))
            {
                PlayPreviewImmediate(slot);
                return;
            }

            EnsureExternalLoaded(key, playSlotAfterLoad: slot, previewSerial: serial);
        }

        public bool IsExternalClipLoaded(string key)
        {
            return !string.IsNullOrEmpty(key) && _externalClips.TryGetValue(key, out AudioClip c) && c != null;
        }

        private string GetSelectedKey(SoundSlot slot)
        {
            switch (slot)
            {
                case SoundSlot.Hit: return _selectedHitKey;
                case SoundSlot.Kill: return _selectedKillKey;
                default: return _selectedSpawnKey;
            }
        }

        private static bool IsMuted(string key)
        {
            return string.Equals(key, SoundCatalog.MuteKey, StringComparison.OrdinalIgnoreCase);
        }

        private void EnsureExternalLoaded(string key, SoundSlot? playSlotAfterLoad, int previewSerial)
        {
            if (string.IsNullOrEmpty(key) || IsMuted(key)) return;
            if (_externalClips.ContainsKey(key)) return;
            if (!_catalogByKey.TryGetValue(key, out SoundOption opt) || string.IsNullOrEmpty(opt.FilePath)) return;
            if (!File.Exists(opt.FilePath)) return;
            if (_loadingKeys.Contains(key))
            {
                if (playSlotAfterLoad.HasValue)
                    StartCoroutine(WaitAndPreview(key, playSlotAfterLoad.Value, previewSerial));
                return;
            }

            StartCoroutine(LoadExternalClipRoutine(opt, playSlotAfterLoad, previewSerial));
        }

        private IEnumerator WaitAndPreview(string key, SoundSlot slot, int previewSerial)
        {
            float timeout = 2.0f;
            while (_loadingKeys.Contains(key) && timeout > 0f)
            {
                timeout -= Time.unscaledDeltaTime;
                yield return null;
            }
            if (previewSerial == _previewRequestSerial && _externalClips.ContainsKey(key))
                PlayPreviewImmediate(slot);
        }

        private IEnumerator LoadExternalClipRoutine(SoundOption opt, SoundSlot? playSlotAfterLoad, int previewSerial)
        {
            _loadingKeys.Add(opt.Key);
            string uri = new Uri(Path.GetFullPath(opt.FilePath)).AbsoluteUri;
            AudioType audioType = opt.IsOgg ? AudioType.OGGVORBIS : AudioType.WAV;

            using (var req = UnityWebRequestMultimedia.GetAudioClip(uri, audioType))
            {
                yield return req.SendWebRequest();

                if (req.result == UnityWebRequest.Result.Success)
                {
                    AudioClip clip = DownloadHandlerAudioClip.GetContent(req);
                    if (clip != null && clip.length > 0.001f)
                    {
                        clip.name = "Ext_" + opt.Key;
                        _externalClips[opt.Key] = clip;
                    }
                    else if (clip != null)
                    {
                        Destroy(clip);
                    }
                }
                else
                {
                    Debug.LogWarning($"[Kinesis] Falha ao carregar áudio externo '{opt.Key}': {req.error}");
                }
            }

            _loadingKeys.Remove(opt.Key);

            if (playSlotAfterLoad.HasValue && previewSerial == _previewRequestSerial)
                PlayPreviewImmediate(playSlotAfterLoad.Value);
        }

        private void PlayPreviewImmediate(SoundSlot slot)
        {
            float prevVol = _volume;
            if (_volume < 0.08f) _volume = 0.45f;
            switch (slot)
            {
                case SoundSlot.Hit: PlayHeadshot(); break;
                case SoundSlot.Kill: PlayKill(); break;
                case SoundSlot.Spawn: PlaySpawn(); break;
            }
            _volume = prevVol;
        }

        private void LoadClip(string name)
        {
            AudioClip clip = Resources.Load<AudioClip>("Sounds/" + name);
            if (clip != null)
                _clips[name] = clip;
        }

        public void SetVolume(float volume)
        {
            _volume = Mathf.Clamp01(volume);
        }

        public void PlayHeadshot()
        {
            if (IsMuted(_selectedHitKey)) return;
            if (!string.IsNullOrEmpty(_selectedHitKey) && _externalClips.TryGetValue(_selectedHitKey, out AudioClip ext) && ext != null)
            {
                PlayOneShot(_sfxSource, ext, 0.85f, UnityEngine.Random.Range(1.03f, 1.07f));
                return;
            }

            AudioClip c1 = GetClip("headShot01");
            AudioClip c2 = GetClip("headShot02");
            AudioClip c;
            if (c1 != null && c2 != null)
            {
                _lastHeadIdx = _lastHeadIdx == 0 ? 1 : 0;
                c = _lastHeadIdx == 0 ? c1 : c2;
            }
            else
            {
                c = c1 ?? c2 ?? _fallbackHead;
            }
            PlayOneShot(_sfxSource, c, 0.85f, UnityEngine.Random.Range(0.97f, 1.03f));
        }

        public void PlayBodyHit()
        {
            if (IsMuted(_selectedHitKey)) return;
            if (!string.IsNullOrEmpty(_selectedHitKey) && _externalClips.TryGetValue(_selectedHitKey, out AudioClip ext) && ext != null)
            {
                PlayOneShot(_sfxSource, ext, 0.72f, UnityEngine.Random.Range(0.95f, 1.00f));
                return;
            }

            AudioClip c = GetClip("bodyShot01") ?? _fallbackHit;
            PlayOneShot(_sfxSource, c, 0.72f, UnityEngine.Random.Range(0.97f, 1.03f));
        }

        public void PlayKill()
        {
            if (IsMuted(_selectedKillKey)) return;
            if (!string.IsNullOrEmpty(_selectedKillKey) && _externalClips.TryGetValue(_selectedKillKey, out AudioClip ext) && ext != null)
            {
                PlayOneShot(_sfxSource, ext, 0.84f, 1.0f);
                return;
            }

            AudioClip c = GetClip("killConfirmed01") ?? _fallbackHead;
            PlayOneShot(_sfxSource, c, 0.8f, 1.0f);
        }

        public void PlayMiss()
        {
            AudioClip c = GetClip("miss") ?? _fallbackMiss;
            PlayOneShot(_sfxSource, c, 0.42f, UnityEngine.Random.Range(0.98f, 1.02f));
        }

        public void PlaySpawn()
        {
            if (IsMuted(_selectedSpawnKey)) return;
            if (!string.IsNullOrEmpty(_selectedSpawnKey) && _externalClips.TryGetValue(_selectedSpawnKey, out AudioClip ext) && ext != null)
            {
                PlayOneShot(_sfxSource, ext, 0.48f, 1.0f);
                return;
            }

            AudioClip c = GetClip("spawn01") ?? _fallbackClick;
            PlayOneShot(_sfxSource, c, 0.35f, 1.0f);
        }

        public void PlayMenuClick()
        {
            AudioClip c = GetClip("MenuClick") ?? _fallbackClick;
            PlayOneShot(_sfxSource, c, 0.55f, 1.0f);
        }

        public void PlayMenuHover()
        {
            AudioClip c = GetClip("MenuHover") ?? _fallbackClick;
            PlayOneShot(_sfxSource, c, 0.25f, 1.0f);
        }

        public void PlaySpatialStep(Vector3 worldPos, float intensity = 0.24f)
        {
            if (_spatialSource == null || _volume <= 0.001f) return;
            if (Time.unscaledTime - _lastStepCueTime < 0.22f) return;
            _lastStepCueTime = Time.unscaledTime;
            _lastStepIdx = (_lastStepIdx + 1) % 3;
            AudioClip c = GetClip("footstep_" + _lastStepIdx) ?? _stepCueClip;
            if (c == null) return;
            _spatialTransform.position = worldPos;
            _spatialSource.pitch = UnityEngine.Random.Range(0.95f, 1.07f);
            _spatialSource.PlayOneShot(c, Mathf.Clamp01(intensity) * PerceptualGain);
        }

        public void PlaySpatialJump(Vector3 worldPos)
        {
            if (_spatialSource == null || _jumpCueClip == null || _volume <= 0.001f) return;
            if (Time.unscaledTime - _lastJumpCueTime < 0.35f) return;
            _lastJumpCueTime = Time.unscaledTime;
            _spatialTransform.position = worldPos;
            _spatialSource.pitch = UnityEngine.Random.Range(0.96f, 1.06f);
            _spatialSource.PlayOneShot(_jumpCueClip, 0.28f * PerceptualGain);
        }

        public void UpdateTrackingTick(bool onTarget, float dt)
        {
            if (!onTarget)
            {
                _trackStreakTime = 0f;
                return;
            }

            if (IsMuted(_selectedHitKey)) return;

            _trackStreakTime += dt;
            if (Time.unscaledTime - _lastTrackTickTime >= 0.075f)
            {
                _lastTrackTickTime = Time.unscaledTime;
                AudioClip c = null;
                if (!string.IsNullOrEmpty(_selectedHitKey) &&
                    _externalClips.TryGetValue(_selectedHitKey, out AudioClip ext) &&
                    ext != null && ext.length <= 0.35f)
                {
                    c = ext;
                }
                if (c == null) c = GetClip("blip 1") ?? _fallbackHit;
                float pitch = Mathf.Clamp(0.96f + _trackStreakTime * 0.08f, 0.96f, 1.18f);
                PlayOneShot(_trackSource, c, 0.45f, pitch);
            }
        }

        private void PlayOneShot(AudioSource src, AudioClip clip, float relVol, float pitch)
        {
            if (src == null || clip == null || _volume <= 0.001f) return;
            src.pitch = pitch;
            src.PlayOneShot(clip, relVol * PerceptualGain);
        }

        private AudioClip GetClip(string name)
        {
            return _clips.TryGetValue(name, out AudioClip c) ? c : null;
        }

        private static AudioClip CreateToneClip(float freq, float duration, float amp)
        {
            int sr = 44100;
            int samples = Mathf.Max(64, Mathf.RoundToInt(sr * duration));
            var data = new float[samples];
            for (int i = 0; i < samples; i++)
            {
                float t = i / (float)sr;
                float env = 1f - (i / (float)samples);
                data[i] = Mathf.Sin(2f * Mathf.PI * freq * t) * env * amp;
            }
            var clip = AudioClip.Create("Tone_" + freq, samples, 1, sr, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip CreateStepScuffClip(float duration, float amp)
        {
            int sr = 44100;
            int samples = Mathf.Max(64, Mathf.RoundToInt(sr * duration));
            var data = new float[samples];
            for (int i = 0; i < samples; i++)
            {
                float frac = i / (float)samples;
                float t = i / (float)sr;
                float env = (1f - frac) * (1f - frac);
                float body = Mathf.Sin(2f * Mathf.PI * (185f - 65f * frac) * t) * 0.65f +
                             Mathf.Sin(2f * Mathf.PI * 390f * t) * 0.25f;
                data[i] = body * env * amp;
            }
            var clip = AudioClip.Create("SpatialStepCue", samples, 1, sr, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip CreateSweepClip(float fStart, float fEnd, float duration, float amp)
        {
            int sr = 44100;
            int samples = Mathf.Max(64, Mathf.RoundToInt(sr * duration));
            var data = new float[samples];
            float phase = 0f;
            for (int i = 0; i < samples; i++)
            {
                float frac = i / (float)samples;
                float freq = Mathf.Lerp(fStart, fEnd, frac);
                phase += 2f * Mathf.PI * freq / sr;
                float env = Mathf.Sin(Mathf.PI * frac);
                data[i] = Mathf.Sin(phase) * env * amp;
            }
            var clip = AudioClip.Create("SpatialJumpCue", samples, 1, sr, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
