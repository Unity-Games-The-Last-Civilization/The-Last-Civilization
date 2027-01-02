using SDGAdventure.SharedAudio;
using UnityEngine;

// 把第二關的背景音樂登記到共用音樂系統；切換場景與音量設定都由共用模組處理。
public static class Level02Music
{
    private const string ClipPath = "Level02Audio/Level02_BGM";

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Register()
    {
        var clip = Resources.Load<AudioClip>(ClipPath);
        if (!clip) { Debug.LogWarning("找不到第二關背景音樂：" + ClipPath); return; }
        if (!SharedAudioGameIntegration.RegisterLevelMusic(Level02ModuleAdapter.Id, clip))
            Debug.LogWarning("第二關背景音樂登記失敗：找不到模組 " + Level02ModuleAdapter.Id);
    }
}
