using UnityEngine;
using SDGAdventure.SharedPlayer;

namespace SDGAdventure.Experience
{
    /// <summary>Lightweight per-scene owner, destroyed automatically at unload.</summary>
    public sealed class SDGExperienceLevelRuntime : MonoBehaviour
    {
        private int level;
        private SDGLevel01HeldTools tools;
        private SDGLevel04BossOverlay bossUI;
        private float nextSearch;

        public void Configure(int targetLevel) { level = targetLevel; }

        private void Update()
        {
            if (Time.unscaledTime < nextSearch) return;
            nextSearch = Time.unscaledTime + .5f;

            if (level == 1 && tools == null)
            {
                Camera playerCamera = FindGameplayCamera();
                if (playerCamera != null)
                {
                    tools = playerCamera.GetComponent<SDGLevel01HeldTools>();
                    if (tools == null) tools = playerCamera.gameObject.AddComponent<SDGLevel01HeldTools>();
                }
            }
            else if (level == 4 && bossUI == null)
            {
                BossHealth found = null;
                foreach (GameObject root in gameObject.scene.GetRootGameObjects())
                {
                    found = root.GetComponentInChildren<BossHealth>(true);
                    if (found != null) break;
                }
                if (found != null)
                {
                    bossUI = gameObject.AddComponent<SDGLevel04BossOverlay>();
                    bossUI.Bind(found);
                }
            }
        }

        private Camera FindGameplayCamera()
        {
            // Only adopt the camera attached to the Level01 player; never a UI preview camera.
            var all = FindObjectsOfType<Camera>(true);
            foreach (Camera cam in all)
                if (cam != null && cam.enabled && cam.gameObject.scene == gameObject.scene &&
                    cam.GetComponentInParent<SharedFirstPersonController>() != null)
                    return cam;
            return null;
        }
    }
}
