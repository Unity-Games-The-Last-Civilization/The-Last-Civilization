using System;
using SDGAdventure.UI;
using UnityEngine;

public sealed class Level04FailureView : MonoBehaviour
{
    private SharedDeathView overlay;
    public bool Visible => overlay && overlay.isActiveAndEnabled;

    public void Show(Func<bool> returnToMainMenu, Func<bool> retry, string feedback)
    {
        if (overlay) return;
        overlay = SharedDeathView.Open(transform, "第四關挑戰失敗", feedback, returnToMainMenu, retry);
    }

    public void Close()
    {
        if (overlay) overlay.Close();
        overlay = null;
    }
}
