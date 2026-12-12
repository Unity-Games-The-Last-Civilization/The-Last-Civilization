using System;
using System.Globalization;
using SDGAdventure.ModuleSystem;
using UnityEngine;
using UnityEngine.UI;

namespace SDGAdventure.FrontEnd
{
    public sealed class SDGLoadRowR1 : MonoBehaviour
    {
        public SDGLoadButtonR1 button;
        public GameObject empty, occupied;
        public Image cover;
        public Text title, level, duration, recycling, stamp;
        public int Slot { get; private set; }
        public string SavedUtc { get; private set; }

        public void Bind(int slot, SDGProgressRecordV1 record, Sprite[] covers)
        {
            Slot = slot;
            SavedUtc = record?.savedUtc;
            name = "Slot " + slot;
            button.Mark(false);
            button.interactable = record != null;
            empty.SetActive(record == null);
            occupied.SetActive(record != null);
            if (record == null) return;

            // The legacy last-save PNG is global and has no owner or slot identity.
            cover.sprite = covers[Mathf.Max(0, slot - 1) % covers.Length];
            title.text = slot == 0 ? "自動存檔" : $"存檔 {slot:00}";
            level.text = $"Level {record.levelNumber:00}";
            if (ModuleRegistry.TryGetByScene(record.scenePath, out var module))
                level.text += "   " + module.DisplayName;

            int time = record.totalPlaySeconds;
            duration.text = time < 0 ? "—" : $"{time / 3600:00}:{time / 60 % 60:00}:{time % 60:00}";
            // No uniform recycling metric exists. Level 04 tracks five successfully sorted parts.
            recycling.text = "—";
            if (record.levelNumber == 4 && record.level04World != null && record.level04World.items != null)
            {
                int count = 0;
                for (int i = 0; i < 5; i++)
                    count += (record.level04World.successfullyRecycledMask >> i) & 1;
                recycling.text = (count * 20) + "%";
            }
            stamp.text = DateTime.TryParse(record.savedUtc, CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind, out var saved)
                ? saved.ToLocalTime().ToString("yyyy / MM / dd    HH:mm", CultureInfo.InvariantCulture) : "—";
        }
    }
}
