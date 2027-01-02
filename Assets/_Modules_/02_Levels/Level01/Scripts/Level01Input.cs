using System.Collections.Generic;
using SDGAdventure.SharedPlayer;
using UnityEngine;
using UnityEngine.InputSystem;

// Level-specific consumers share the same action bindings as weapons.
public static class Level01Input
{
    private struct CachedBindingEntry
    {
        public InputAction Action;
        public string LastEffectivePath;
        public string DisplayLabel;
    }

    private static readonly Dictionary<string, CachedBindingEntry> bindingCache = new Dictionary<string, CachedBindingEntry>(6);
    private static InputActionAsset cachedActionsAsset;

    private static scanball scanner;
    private static TreasureDetector detector;
    private static DoorInteraction powerDoor;
    private static NewDoor[] gates;
    public static void Configure(scanball scan, TreasureDetector treasure, DoorInteraction door, NewDoor[] levelGates)
    {
        scanner = scan; detector = treasure; powerDoor = door; gates = levelGates;
        InvalidateBindingCache();
    }
    public static void Clear()
    {
        scanner = null; detector = null; powerDoor = null; gates = null;
        InvalidateBindingCache();
    }
    private static void InvalidateBindingCache()
    {
        bindingCache.Clear();
        cachedActionsAsset = null;
    }
    public static bool IsBusy
    {
        get
        {
            if ((scanner != null && scanner.IsRunning) || (detector != null && detector.IsAnimating) ||
                (powerDoor != null && powerDoor.IsBusy)) return true;
            if (gates != null) foreach (NewDoor gate in gates) if (gate != null && gate.IsMoving) return true;
            return false;
        }
    }
    private static PlayerInputService Input => PlayerInputService.Instance;
    private static bool GameplayAllowed => Input != null &&
        Input.Context == PlayerInputContext.Gameplay && PlayerCursor.LockState == CursorLockMode.Locked &&
        (EcoAdventureRuntime.Instance == null || EcoAdventureRuntime.Instance.IsGameplayInputAllowed);
    public static bool CanUseTools => GameplayAllowed && !IsBusy &&
        (EcoAdventureRuntime.Instance == null || !EcoAdventureRuntime.Instance.IsQuantumWeaponEquipped);
    public static bool PrimaryPressed => Input != null && Input.PrimaryPressed;
    public static bool SecondaryPressed => Input != null && Input.SecondaryPressed;
    public static bool InteractPressed => GameplayAllowed && !IsBusy && Input.InteractWasPressed;
    public static string Binding(string action)
    {
        PlayerInputService input = Input;
        if (input == null || input.Actions == null) return "";

        if (input.Actions != cachedActionsAsset)
        {
            bindingCache.Clear();
            cachedActionsAsset = input.Actions;
        }

        if (!bindingCache.TryGetValue(action, out CachedBindingEntry entry))
        {
            entry.Action = input.Actions.FindAction("Gameplay/" + action);
        }

        string path = (entry.Action != null && entry.Action.bindings.Count > 0)
            ? entry.Action.bindings[0].effectivePath
            : null;

        if (entry.DisplayLabel != null && string.Equals(path, entry.LastEffectivePath, System.StringComparison.Ordinal))
        {
            return entry.DisplayLabel;
        }

        string resolved;
        if (!string.IsNullOrEmpty(path))
        {
            if (string.Equals(path, "<Mouse>/leftButton", System.StringComparison.OrdinalIgnoreCase)) resolved = "滑鼠左鍵";
            else if (string.Equals(path, "<Mouse>/rightButton", System.StringComparison.OrdinalIgnoreCase)) resolved = "滑鼠右鍵";
            else if (string.Equals(path, "<Mouse>/middleButton", System.StringComparison.OrdinalIgnoreCase)) resolved = "滑鼠中鍵";
            else resolved = input.Keybindings.BindingDisplay("Gameplay", action, 0);
        }
        else
        {
            resolved = input.Keybindings.BindingDisplay("Gameplay", action, 0);
        }

        entry.LastEffectivePath = path;
        entry.DisplayLabel = resolved;
        bindingCache[action] = entry;
        return resolved;
    }

    public static bool IsLookingAtGate()
    {
        Camera camera = Camera.main;
        if (camera == null || !Physics.Raycast(camera.transform.position, camera.transform.forward,
                out RaycastHit hit, 3f)) return false;
        return hit.transform.GetComponent<NewDoor>() != null;
    }
}
