using System.Linq;
using SDGAdventure.Shared;
using System;
using SDGAdventure.ModuleSystem;
using SDGAdventure.SharedPlayer;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;

public sealed class Level01ModuleAdapter : MonoBehaviour, IModuleAdapter
{
    public const string ScenePath = "Assets/_Modules_/02_Levels/Level01/Imported/Scenes/WTF.unity";
    public string ModuleId => "level01";
    private TreasureDetector detector;
    private PlayerTaskJournal journal;
    private TextMeshProUGUI tips;
    private ModuleCoordinator coordinator;
    private PlayerInputService input;
    private Func<bool> blockWeaponInput;
    private DoorInteraction powerDoor;
    private bool completed;
    private RollingDoorExit exit;
    private float startTime;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterAssembliesLoaded)]
    private static void Register()
    {
        if (!ModuleRegistry.TryRegister(new ModuleDefinition("level01", "第一關", ScenePath,
                typeof(Level01ModuleAdapter)), out string error)) Debug.LogError(error);
    }

    public bool Initialize(ModuleCoordinator owner)
    {
        coordinator = owner;
        Scene scene = SceneManager.GetActiveScene();
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (detector == null) detector = root.GetComponentInChildren<TreasureDetector>(true);
            if (journal == null) journal = root.GetComponentInChildren<PlayerTaskJournal>(true);
            foreach (TextMeshProUGUI text in root.GetComponentsInChildren<TextMeshProUGUI>(true))
                if (text.gameObject.name == "tips") tips = text;
        }
        if (detector == null || journal == null || tips == null) return false;
        var roots = scene.GetRootGameObjects();
        var scanner = detector.GetComponent<scanball>();
        var door = roots.SelectMany(x => x.GetComponentsInChildren<DoorInteraction>(true)).FirstOrDefault();
        var gates = roots.SelectMany(x => x.GetComponentsInChildren<NewDoor>(true)).ToArray();
        var player = journal.GetComponent<SharedFirstPersonController>();
        if (scanner == null || door == null || player == null) return false;
        powerDoor = door;
        startTime = Time.time;
        completed = false;
        exit = RollingDoorExit.BindLevel(player.transform, CanLeave, Complete, "開啟出口鐵捲門，前往第二關",
            topInset: DynamicCompass.BelowHud(() => tips ? tips.rectTransform : null));
        Level01Input.Configure(scanner, detector, door, gates);
        input = PlayerInputService.Instance;
        if (input == null) return false;
        blockWeaponInput = () => Level01Input.IsBusy;
        input.SetGameplayActionBlocker(blockWeaponInput);
        var menu = journal.GetComponent<PlayerPauseMenu>();
        if (menu != null) menu.SetLevelActions(Restart, ReturnToSelection, () => true);
        detector.ProgressChanged += UpdateTasks;
        UpdateTasks();
        return true;
    }

    private bool CanLeave() => detector && powerDoor && detector.TotalCount == 10 &&
        detector.CollectedCount == 10 && powerDoor.IsOpen && !powerDoor.IsBusy;

    private bool Complete()
    {
        if (!coordinator || !CanLeave()) return false;
        if (completed) return true;
        completed = coordinator.ReportCompletion(this, new ModuleResult { ModuleId = ModuleId,
            Completed = true, CollectedParts = detector.CollectedCount, PlaySeconds = Time.time - startTime });
        return completed;
    }

    internal void RestoreCompletion()
    {
        if (!CanLeave()) throw new InvalidOperationException("Invalid restored completion.");
        completed = true;
        exit.RestoreReceipt(Level02ModuleAdapter.Id);
    }

    internal void UpdateTasks()
    {
        if (journal == null || detector == null) return;
        journal.SetTasks(new[] { new PlayerTaskItem("level01_recycle", "回收垃圾",
            $"依序回收 {detector.CollectedCount}/{detector.TotalCount} 個目標。",
            detector.IsAllTreasuresFound()) });
    }

    private void Update()
    {
        if (tips != null && PlayerInputService.Instance != null)
        {
            tips.rectTransform.sizeDelta = new Vector2(Mathf.Min(700f, Mathf.Max(0f, Screen.width - 32f)), 50f);
            tips.text = CanLeave() ? $"對準鐵捲門按 [{Level01Input.Binding("Interact")}] 前往第二關" : $"掃描：{Level01Input.Binding("ScanAim")}　互動：{Level01Input.Binding("Interact")}　挖掘：{Level01Input.Binding("Fire")}";
        }
    }

    private void Restart() { if (coordinator != null && !coordinator.RestartCurrent(out string error)) Debug.LogError(error); }
    private void ReturnToSelection() { if (coordinator != null && !coordinator.ReturnToSelection(out string error)) Debug.LogError(error); }
    public void Shutdown()
    {
        exit = null; powerDoor = null; completed = false;
        if (input != null) input.ClearGameplayActionBlocker(blockWeaponInput);
        input = null; blockWeaponInput = null;
        Level01Input.Clear();
        if (detector != null) detector.ProgressChanged -= UpdateTasks;
        detector = null; journal = null; tips = null; coordinator = null;
    }
    private void OnDestroy() => Shutdown();
}
