using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using SDGAdventure.SharedAudio;
using SDGAdventure.SharedPlayer;

namespace SDGAdventure.FrontEnd
{
    [DisallowMultipleComponent]
    public sealed class SDGGameSettingsPanelV1 : MonoBehaviour
    {
        public GameObject[] pages;
        public Button[] tabs;
        public Image[] tabBackgrounds;
        public TMP_Text[] tabLabels;
        public Slider master, music, effects, sensitivity;
        public TMP_Text masterValue, musicValue, effectsValue, sensitivityValue;
        public Slider ui;
        public TMP_Text uiValue;
        public Button fullscreenButton, resolutionPrev, resolutionNext, qualityPrev, qualityNext;
        public Button invertButton, autoButton;
        public TMP_Text fullscreenValue, resolutionValue, qualityValue, invertValue, autoValue, status;
        public Button defaultsButton, backButton, applyButton;

        SDGSettingsDataV1 draft;
        bool musicSelected;
        readonly List<Vector2Int> resolutions = new List<Vector2Int>();
        int selectedTab, resolutionIndex;
        internal SDGControlsR1 controls;
        internal void SyncControls(float sensitivityValue, bool inverted)
        {
            draft.sensitivity = sensitivityValue;
            draft.invertY = inverted;
            Render();
        }

        internal SDGSettingsDataV1 Draft => draft;
        internal bool CanSelectMenuMusic => gameObject.scene.path == OfficialFrontEndSession.ScenePath;
        internal string ResolutionCaption => resolutions.Count == 0 ? "目前解析度" :
            resolutions[resolutionIndex].x + " × " + resolutions[resolutionIndex].y;
        internal string QualityCaption => QualitySettings.names.Length == 0 ? "預設" :
            QualitySettings.names[Mathf.Clamp(draft.quality, 0, QualitySettings.names.Length - 1)];

        void Awake()
        {
            InstallAudioRow();
            if (tabs != null) for (int i = 0; i < tabs.Length; i++)
            {
                int index = i;
                if (tabs[i] != null) tabs[i].onClick.AddListener(() =>
                {
                    if (index == 2 && controls) controls.Open(draft);
                    else SelectTab(index);
                });
            }
            if (master != null) master.onValueChanged.AddListener(v => { if (draft != null) { draft.master = v; PreviewAudio(); } });
            if (music != null) music.onValueChanged.AddListener(v => { if (draft != null) { draft.music = v; PreviewAudio(); } });
            if (ui != null) ui.onValueChanged.AddListener(v => { if (draft != null) { draft.ui = v; PreviewAudio(); } });
            if (effects != null) effects.onValueChanged.AddListener(v => { if (draft != null) { draft.effects = v; PreviewAudio(); } });
            if (sensitivity != null) sensitivity.onValueChanged.AddListener(v => { if (draft != null) { draft.sensitivity = v; Render(); } });
            if (fullscreenButton != null) fullscreenButton.onClick.AddListener(() => { draft.fullscreen = !draft.fullscreen; Render(); });
            if (invertButton != null) invertButton.onClick.AddListener(() => { draft.invertY = !draft.invertY; Render(); });
            if (autoButton != null) autoButton.onClick.AddListener(() => { draft.autoSave = !draft.autoSave; Render(); });
            if (resolutionPrev != null) resolutionPrev.onClick.AddListener(() => SelectResolution(-1));
            if (resolutionNext != null) resolutionNext.onClick.AddListener(() => SelectResolution(1));
            if (qualityPrev != null) qualityPrev.onClick.AddListener(() => SelectQuality(-1));
            if (qualityNext != null) qualityNext.onClick.AddListener(() => SelectQuality(1));
            if (defaultsButton != null) defaultsButton.onClick.AddListener(Defaults);
            if (backButton != null) backButton.onClick.AddListener(() => gameObject.SetActive(false));
            if (applyButton != null) applyButton.onClick.AddListener(Save);
        }

        void InstallAudioRow()
        {
            if (ui || !master || !music || !effects || !effectsValue) return;
            Transform page = effects.transform.parent;
            TMP_Text masterLabel = null, musicLabel = null, effectsLabel = null;
            foreach (var label in page.GetComponentsInChildren<TMP_Text>(true))
            {
                if (label.text == "主音量") masterLabel = label;
                else if (label.text == "背景音樂") musicLabel = label;
                else if (label.text == "遊戲音效") effectsLabel = label;
            }
            if (!masterLabel || !musicLabel || !effectsLabel)
            {
                Debug.LogError("SharedAudio: existing settings row labels are missing.");
                return;
            }
            ui = Instantiate(effects, page, false);
            ui.name = "Interface volume";
            ui.onValueChanged = new Slider.SliderEvent();
            uiValue = Instantiate(effectsValue, page, false);
            uiValue.name = "Interface volume reading";
            TMP_Text uiLabel = Instantiate(effectsLabel, page, false);
            uiLabel.name = "Interface volume label";
            uiLabel.text = "介面音效";
            PlaceAudioRow(masterLabel, master, masterValue, 93f);
            PlaceAudioRow(musicLabel, music, musicValue, 31f);
            PlaceAudioRow(uiLabel, ui, uiValue, -31f);
            PlaceAudioRow(effectsLabel, effects, effectsValue, -93f);
            int separator = 0;
            foreach (Transform child in page)
            {
                if (child.name == "Row separator") SetY((RectTransform)child, 62f - 62f * separator++);
                if (child.name == "Audio tip")
                {
                    SetY((RectTransform)child, -132f);
                    child.GetComponent<TMP_Text>().text = "即時預聽，套用設定後儲存。0% 為靜音。";
                }
            }
        }

        static void PlaceAudioRow(TMP_Text label, Slider slider, TMP_Text value, float y)
        {
            SetY(label.rectTransform, y);
            SetY((RectTransform)slider.transform, y);
            SetY(value.rectTransform, y);
            // The original handle extends beyond its track. Keep it inside the new four-row spacing.
            if (slider.handleRect)
            {
                Vector2 size = slider.handleRect.sizeDelta;
                size.y = Mathf.Min(size.y, 12f);
                slider.handleRect.sizeDelta = size;
            }
        }

        static void SetY(RectTransform rect, float y)
        {
            rect.anchoredPosition = new Vector2(rect.anchoredPosition.x, y);
        }

        internal void PreviewAudio()
        {
            SharedAudioSettings.Preview(draft.Audio);
            Render();
        }

        internal void PreviewMenuMusic()
        {
            if (!CanSelectMenuMusic) return;
            musicSelected = true;
            SharedAudioGameIntegration.PreviewMenuMusic(draft.useAlternateMenuMusic);
        }

        void OnEnable()
        {
            draft = SDGGameSettingsRuntimeV1.Load();
            musicSelected = false;
            if (CanSelectMenuMusic) draft.useAlternateMenuMusic = SharedAudioGameIntegration.MenuSelection;
            BuildResolutions();
            if (controls)
            {
                Render();
                controls.Open(draft);
                return;
            }
            SelectTab(selectedTab);
            if (status != null) status.text = "調整後按「套用設定」儲存";
        }

        void OnDisable()
        {
            if (draft == null) return;
            SharedAudioSettings.Preview(SharedAudioSettings.Load());
            if (!CanSelectMenuMusic) return;
            bool savedMenuMusic = SharedAudioGameIntegration.MenuSelection;
            if (draft.useAlternateMenuMusic != savedMenuMusic)
                SharedAudioGameIntegration.PreviewMenuMusic(savedMenuMusic);
        }
        void BuildResolutions()
        {
            resolutions.Clear();
            foreach (Resolution mode in Screen.resolutions)
            {
                if (mode.width < 960 || mode.height < 540) continue;
                Vector2Int item = new Vector2Int(mode.width, mode.height);
                if (!resolutions.Contains(item)) resolutions.Add(item);
            }
            Vector2Int current = new Vector2Int(Mathf.Max(1, Screen.width), Mathf.Max(1, Screen.height));
            if (!resolutions.Contains(current)) resolutions.Add(current);
            Vector2Int selected = new Vector2Int(draft.width, draft.height);
            if (selected.x > 0 && selected.y > 0 && !resolutions.Contains(selected)) resolutions.Add(selected);
            resolutions.Sort((a,b) => (a.x * a.y).CompareTo(b.x * b.y));
            resolutionIndex = resolutions.IndexOf(selected);
            if (resolutionIndex < 0) resolutionIndex = resolutions.IndexOf(current);
            resolutionIndex = Mathf.Max(0, resolutionIndex);
        }
        internal void SelectResolution(int delta)
        {
            if (resolutions.Count == 0) return;
            resolutionIndex = (resolutionIndex + delta + resolutions.Count) % resolutions.Count;
            draft.width = resolutions[resolutionIndex].x;
            draft.height = resolutions[resolutionIndex].y;
            Render();
        }
        internal void SelectQuality(int delta)
        {
            int length = QualitySettings.names.Length;
            if (length <= 0) return;
            draft.quality = (Mathf.Clamp(draft.quality, 0, length - 1) + delta + length) % length;
            Render();
        }
        void SelectTab(int tab)
        {
            selectedTab = Mathf.Clamp(tab, 0, 3);
            if (pages != null) for (int i = 0; i < pages.Length; i++)
                if (pages[i] != null) pages[i].SetActive(i == selectedTab);
            if (tabBackgrounds != null) for (int i = 0; i < tabBackgrounds.Length; i++)
                if (tabBackgrounds[i] != null) tabBackgrounds[i].color = i == selectedTab
                    ? new Color(.035f, .43f, .38f, .98f) : new Color(.017f, .17f, .16f, .92f);
            Render();
        }
        void Render()
        {
            if (draft == null) return;
            if (master != null) master.SetValueWithoutNotify(draft.master);
            if (music != null) music.SetValueWithoutNotify(draft.music);
            if (effects != null) effects.SetValueWithoutNotify(draft.effects);
            if (ui != null) ui.SetValueWithoutNotify(draft.ui);
            if (sensitivity != null) sensitivity.SetValueWithoutNotify(draft.sensitivity);
            if (masterValue != null) masterValue.text = Mathf.RoundToInt(draft.master * 100) + "%";
            if (musicValue != null) musicValue.text = Mathf.RoundToInt(draft.music * 100) + "%";
            if (effectsValue != null) effectsValue.text = Mathf.RoundToInt(draft.effects * 100) + "%";
            if (uiValue != null) uiValue.text = Mathf.RoundToInt(draft.ui * 100) + "%";
            if (sensitivityValue != null) sensitivityValue.text = draft.sensitivity.ToString("0.0") + "x";
            if (fullscreenValue != null) fullscreenValue.text = draft.fullscreen ? "開" : "關";
            if (resolutionValue != null) resolutionValue.text = ResolutionCaption;
            if (qualityValue != null) qualityValue.text = QualityCaption;
            if (invertValue != null) invertValue.text = draft.invertY ? "開" : "關";
            if (autoValue != null) autoValue.text = draft.autoSave ? "開" : "關";
        }
        internal void Save()
        {
            bool saveMusic = CanSelectMenuMusic && musicSelected;
            SDGGameSettingsRuntimeV1.SaveAndApply(draft, saveMusic);
            if (saveMusic) SharedAudioGameIntegration.ConfirmMenuSelection();
            musicSelected = false;
            // Runtime keeps the instance passed to Apply. Subsequent edits need a separate draft.
            draft = SDGGameSettingsRuntimeV1.Load();
            if (CanSelectMenuMusic) draft.useAlternateMenuMusic = SharedAudioGameIntegration.MenuSelection;
            BuildResolutions();
            Render();
            if (status != null) status.text = "設定已儲存，切換關卡後仍會保留";
        }
        internal void Defaults()
        {
            bool previousMenuMusic = draft.useAlternateMenuMusic;
            draft = new SDGSettingsDataV1
            {
                useAlternateMenuMusic = CanSelectMenuMusic || previousMenuMusic
            };
            draft.fullscreen = Screen.fullScreen;
            draft.quality = QualitySettings.GetQualityLevel();
            draft.width = Screen.width;
            draft.height = Screen.height;
            BuildResolutions();
            PreviewAudio();
            if (previousMenuMusic != draft.useAlternateMenuMusic) PreviewMenuMusic();
            if (status != null) status.text = "已載入預設值，按「套用設定」才會儲存";
        }
    }
}
