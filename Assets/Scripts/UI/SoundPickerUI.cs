using System;
using System.Collections.Generic;
using Kinesis.Audio;
using Kinesis.Core;
using UnityEngine;
using UnityEngine.UI;

namespace Kinesis.UI
{
    using M = UIStyleKit.Mineral;

    public partial class AppUI
    {
        private AudioManager _audio;
        private bool _allowExternalModels = true;
        private List<BotModelOption> _botModelOptions = new List<BotModelOption>();
        private Text _botModelLabel;
        private Text _botModelStatus;
        private Text _soundSourceSummary;
        private readonly Text[] _soundSlotLabels = new Text[3];

        private GameObject _soundPickerOverlay;
        private Text _soundPickerTitle;
        private Text _soundPickerSubtitle;
        private ScrollRect _soundPickerScroll;
        private RectTransform _soundPickerContent;
        private readonly Button[] _soundFilterBtns = new Button[5];
        private readonly List<Button> _soundPickerItems = new List<Button>(160);
        private List<SoundOption> _pickerOptions;
        private Text _soundPicked;
        private SoundSlot _activePickerSlot = SoundSlot.Hit;
        private SoundFilter _activePickerFilter = SoundFilter.Recommended;

        private void BuildSoundPreferenceSection(Transform drawer, Transform overlayRoot)
        {
            var sound = PreferenceCard(drawer, new Rect(772, 112, 716, 464), "Som");
            Menu.Label(sound, new Rect(168, 20, 516, 44), "Clique no nome para ouvir", M.Type.Note, M.Quiet, TextAnchor.MiddleRight);
            _volumeSlider = PreferenceRange(sound, 92, "VolSlider", "Volume geral", 0, 1, out _volumeValue, v =>
            {
                _profile.settings.masterVolume = v;
                RefreshPreferenceValues();
                OnSettingsChanged?.Invoke();
            });
            BuildSoundSlotRow(sound, SoundSlot.Hit, "Acerto", 196);
            BuildSoundSlotRow(sound, SoundSlot.Kill, "Eliminação", 268);
            BuildSoundSlotRow(sound, SoundSlot.Spawn, "Surgimento", 340);
            _soundSourceSummary = Menu.Label(sound, new Rect(32, 404, 652, 52), "", M.Type.Note, M.Quiet);

            var card = PreferenceCard(drawer, new Rect(772, 600, 716, 264), "Modelo 3D e vídeo");
            _botModelOptions = OpenVaimAgentPack.BuildModelOptions(OpenVaimAgentPack.GetOrLoadShared(_allowExternalModels));
            var prev = PreferenceButton(card, new Rect(32, 92, 56, 52), "ModelPrev", "‹", () => StepBotModel(-1));
            _botModelLabel = Menu.Label(card, new Rect(100, 92, 516, 52), "", M.Type.Body, M.Ink, TextAnchor.MiddleCenter, true);
            var next = PreferenceButton(card, new Rect(628, 92, 56, 52), "ModelNext", "›", () => StepBotModel(1));
            prev.interactable = next.interactable = _botModelOptions.Count > 1;
            prev.GetComponent<MineralControl>().Render();
            next.GetComponent<MineralControl>().Render();
            _botModelStatus = Menu.Label(card, new Rect(32, 144, 652, 40), "", M.Type.Note, M.Quiet);
            _fpsLabel = Menu.Label(card, new Rect(32, 188, 132, 52), "", M.Type.Body, M.Ink, strong: true);
            PreferenceButton(card, new Rect(172, 188, 192, 52), "CycleFps", "Alterar FPS", () =>
            {
                int idx = Array.IndexOf(_fpsOptions, _profile.settings.targetFps);
                ApplyFpsLimitFromUi(_fpsOptions[(idx + 1) % _fpsOptions.Length]);
            });
            PreferenceButton(card, new Rect(380, 188, 304, 52), "DisplaySettingsBtn", "Vídeo e desempenho",
                OpenDisplaySettingsModal, M.ActionKind.Primary);
            BuildSoundPickerModal(overlayRoot);
        }

        private void StepBotModel(int delta)
        {
            if (_profile == null || _botModelOptions == null || _botModelOptions.Count <= 1) return;
            _profile.settings.botModelName = OpenVaimAgentPack.StepModelSelection(_botModelOptions, _profile.settings.botModelName, delta);
            RefreshSoundPreferenceLabels();
            OnSettingsChanged?.Invoke();
        }

        private void BuildSoundSlotRow(Transform card, SoundSlot slot, string caption, int y)
        {
            Menu.Label(card, new Rect(32, y, 120, 56), caption, M.Type.Body, M.Ink);
            PreferenceButton(card, new Rect(156, y, 48, 56), "SndPrev_" + slot, "‹", () => StepSlotSound(slot, -1));
            var preview = PreferenceButton(card, new Rect(212, y, 264, 56), "SndName_" + slot, "",
                () => _audio?.PreviewSlot(slot));
            _soundSlotLabels[(int)slot] = preview.GetComponent<MineralControl>().caption;
            PreferenceButton(card, new Rect(484, y, 48, 56), "SndNext_" + slot, "›", () => StepSlotSound(slot, 1));
            PreferenceButton(card, new Rect(544, y, 140, 56), "SndPick_" + slot, "Escolher", () => OpenSoundPicker(slot));
        }

        private void BuildSoundPickerModal(Transform overlayRoot)
        {
            var page = PreferencePage(overlayRoot, "SoundPickerOverlay", _settingsDrawer.transform,
                "PREFERÊNCIAS    /    SOM", "Escolher som", "CloseSoundPicker",
                () => _soundPickerOverlay.SetActive(false), out _soundPickerOverlay);
            _soundPickerTitle = page.Find("Label").GetComponent<Text>();
            _soundPickerSubtitle = Menu.Label(page, new Rect(32, 96, 1456, 36), "", M.Type.Body, M.Quiet);
            string[] names = { "Recomendados", "Acertos e pops", "Eliminações e vozes", "Surgimento e outros", "Todos" };
            for (int i = 0; i < names.Length; i++)
            {
                var filter = (SoundFilter)i;
                _soundFilterBtns[i] = PreferenceButton(page, new Rect(32 + i * 292, 152, 280, 56),
                    "SndFilter_" + i, names[i], () =>
                    {
                        _activePickerFilter = filter;
                        PopulateSoundPickerGrid();
                    }, M.ActionKind.Choice);
            }

            var view = Menu.Box(page, "SoundViewport", new Rect(32, 232, 1432, 528));
            Menu.Paint(view, M.Surface, M.Face, true);
            view.gameObject.AddComponent<RectMask2D>();
            _soundPickerContent = Menu.Box(view, "SoundGridContent", new Rect(0, 0, 1432, 0));
            var track = Menu.Box(page, "SoundScrollbar", new Rect(1476, 232, 12, 528));
            Menu.Paint(track, M.Divider, M.Face, true);
            var handle = Menu.Box(track, "Handle", Rect.zero);
            var bar = track.gameObject.AddComponent<Scrollbar>();
            bar.direction = Scrollbar.Direction.BottomToTop;
            bar.targetGraphic = Menu.Paint(handle, M.Action, M.Face, true);
            bar.transition = Selectable.Transition.None;
            bar.handleRect = handle;
            bar.navigation = new Navigation { mode = Navigation.Mode.None };
            _soundPickerScroll = view.gameObject.AddComponent<ScrollRect>();
            _soundPickerScroll.viewport = view;
            _soundPickerScroll.content = _soundPickerContent;
            _soundPickerScroll.horizontal = false;
            _soundPickerScroll.movementType = ScrollRect.MovementType.Clamped;
            _soundPickerScroll.scrollSensitivity = 48;
            _soundPickerScroll.verticalScrollbar = bar;
            _soundPickerScroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            _soundPicked = Menu.Label(page, new Rect(32, 772, 1456, 56), "", M.Type.Body, M.Action, strong: true);
            Menu.Label(page, new Rect(32, 832, 1456, 40),
                "Escolher aplica e toca o som na hora. Use Tab ou as setas para navegar e Esc para voltar.",
                M.Type.Body, M.Quiet);
        }

        private string GetProfileSoundKey(SoundSlot slot)
        {
            if (_profile == null) return SoundCatalog.DefaultKey;
            switch (slot)
            {
                case SoundSlot.Hit: return _profile.settings.hitSoundName ?? SoundCatalog.DefaultKey;
                case SoundSlot.Kill: return _profile.settings.killSoundName ?? SoundCatalog.DefaultKey;
                default: return _profile.settings.spawnSoundName ?? SoundCatalog.DefaultKey;
            }
        }

        private void SetProfileSoundKey(SoundSlot slot, string key)
        {
            if (_profile == null) return;
            string v = key ?? SoundCatalog.DefaultKey;
            switch (slot)
            {
                case SoundSlot.Hit: _profile.settings.hitSoundName = v; break;
                case SoundSlot.Kill: _profile.settings.killSoundName = v; break;
                case SoundSlot.Spawn: _profile.settings.spawnSoundName = v; break;
            }
        }

        private void StepSlotSound(SoundSlot slot, int delta)
        {
            if (_profile == null) return;
            IReadOnlyList<SoundOption> catalog = _audio != null ? _audio.Catalog : null;
            List<SoundOption> cycle = SoundCatalog.GetSlotCycleOrder(catalog, slot);
            string nextKey = SoundCatalog.StepSelection(cycle, GetProfileSoundKey(slot), delta);
            ApplyAndPreviewSlotSound(slot, nextKey);
        }

        private void ApplyAndPreviewSlotSound(SoundSlot slot, string key)
        {
            SetProfileSoundKey(slot, key);
            RefreshSoundPreferenceLabels();
            if (_audio != null) _audio.SelectAndPreview(slot, key);
            OnSettingsChanged?.Invoke();
        }

        private void OpenSoundPicker(SoundSlot slot)
        {
            _activePickerSlot = slot;
            _activePickerFilter = SoundFilter.Recommended;

            _soundPickerTitle.text = "PREFERÊNCIAS    /    SOM    /    " + (slot == SoundSlot.Hit ? "ACERTO"
                : slot == SoundSlot.Kill ? "ELIMINAÇÃO" : "SURGIMENTO");
            _soundPickerOverlay.SetActive(true);
            PopulateSoundPickerGrid();
        }

        private void PopulateSoundPickerGrid()
        {
            for (int i = 0; i < _soundFilterBtns.Length; i++)
                _soundFilterBtns[i].GetComponent<MineralControl>().SelectChoice(i == (int)_activePickerFilter);

            _pickerOptions = SoundCatalog.GetFilteredOptions(_audio?.Catalog, _activePickerSlot, _activePickerFilter);
            _soundPickerSubtitle.text = _pickerOptions.Count == 0 ? "Nenhum som disponível."
                : $"{_pickerOptions.Count} opções    /    {_soundSourceSummary.text}";
            _soundPickerContent.sizeDelta = new Vector2(1432, ((_pickerOptions.Count + 2) / 3) * 72 + 16);
            for (int i = 0; i < _pickerOptions.Count; i++)
            {
                var option = _pickerOptions[i];
                if (i == _soundPickerItems.Count)
                {
                    int index = i;
                    var button = PreferenceButton(_soundPickerContent,
                        new Rect(16 + i % 3 * 472, 12 + i / 3 * 72, 456, 56), "SndOpt_" + i, "", () =>
                        {
                            ApplyAndPreviewSlotSound(_activePickerSlot, _pickerOptions[index].Key);
                            RefreshPickedSound();
                        }, M.ActionKind.Choice);
                    button.gameObject.AddComponent<SoundItemFocus>().scroll = _soundPickerScroll;
                    _soundPickerItems.Add(button);
                }
                var item = _soundPickerItems[i];
                item.gameObject.SetActive(true);
                string source = option.IsKovaaks ? "  ·  KovaaK" : option.IsCustom ? "  ·  Local" : "";
                item.GetComponent<MineralControl>().caption.text = ShortSound(option.DisplayName, 26) + source;
            }
            for (int i = _pickerOptions.Count; i < _soundPickerItems.Count; i++)
                _soundPickerItems[i].gameObject.SetActive(false);
            RefreshPickedSound();
            _soundPickerScroll.StopMovement();
            _soundPickerContent.anchoredPosition = Vector2.zero;
        }

        private static string ShortSound(string name, int limit) =>
            name.Length <= limit ? name : name.Substring(0, limit - 1) + "…";

        private void RefreshPickedSound()
        {
            string key = GetProfileSoundKey(_activePickerSlot);
            for (int i = 0; i < _pickerOptions.Count; i++)
                _soundPickerItems[i].GetComponent<MineralControl>().SelectChoice(
                    string.Equals(_pickerOptions[i].Key, key, StringComparison.OrdinalIgnoreCase));
            string name = SoundCatalog.GetDisplayLabel(_audio?.Catalog, key);
            string status = _profile.settings.masterVolume <= 0 ? "Volume geral silenciado" : "";
            if (IsMissingSound(key)) status += "   Som padrão em uso";
            _soundPicked.text = $"Seleção    /    {ShortSound(name, 70)}    {status}";
            _soundPicked.color = status.Length > 0 ? M.Warning : M.Action;
        }

        private bool IsMissingSound(string key)
        {
            if (string.IsNullOrEmpty(key) || string.Equals(key, SoundCatalog.MuteKey, StringComparison.OrdinalIgnoreCase))
                return false;
            if (_audio != null)
                foreach (var option in _audio.Catalog)
                    if (string.Equals(key, option.Key, StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }

        private void RefreshSoundPreferenceLabels()
        {
            if (_profile == null) return;
            _soundSourceSummary.text = _audio != null ? _audio.GetSourceSummaryPt() : "Áudio indisponível";
            for (int i = 0; i < _soundSlotLabels.Length; i++)
            {
                string key = GetProfileSoundKey((SoundSlot)i);
                string label = SoundCatalog.GetDisplayLabel(_audio?.Catalog, key);
                _soundSlotLabels[i].text = IsMissingSound(key) ? "Ausente · usa padrão" : ShortSound(label, 19);
            }

            string model = _profile.settings.botModelName ?? "";
            bool missing = model.Length > 0 && !_botModelOptions.Exists(o =>
                string.Equals(o.Key, model, StringComparison.OrdinalIgnoreCase));
            _botModelLabel.text = missing ? "Relay (Padrão Kinesis)" :
                OpenVaimAgentPack.GetModelDisplayLabel(_botModelOptions, model);
            _botModelStatus.color = missing ? M.Warning : M.Quiet;
            _botModelStatus.text = missing ? $"Seleção ausente ({ShortSound(model, 28)}). Relay em uso."
                : _botModelOptions.Count <= 1 ? "Relay em uso. Nenhum modelo opcional disponível."
                : "Seleção aplicada. As áreas de acerto permanecem iguais.";
        }
    }

    public sealed class SoundItemFocus : MonoBehaviour, UnityEngine.EventSystems.ISelectHandler
    {
        internal ScrollRect scroll;
        public void OnSelect(UnityEngine.EventSystems.BaseEventData data)
        {
            var item = (RectTransform)transform;
            float top = -item.anchoredPosition.y;
            float y = scroll.content.anchoredPosition.y;
            float bottom = top + item.rect.height + 8;
            if (top - 8 < y || bottom > y + scroll.viewport.rect.height)
            {
                scroll.StopMovement();
                scroll.content.anchoredPosition = new Vector2(0, Mathf.Max(0, top - 8 < y ? top - 8 : bottom - scroll.viewport.rect.height));
            }
        }
    }
}
