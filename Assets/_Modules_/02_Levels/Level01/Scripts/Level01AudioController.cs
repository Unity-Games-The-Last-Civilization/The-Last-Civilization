using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Self-contained procedural DSP sound effects controller strictly for Level01.
/// Synthesizes warm, layered 44.1kHz AudioClips at runtime with zero external audio dependencies
/// and zero cross-level references:
/// - Scan wave sonar pulse & expanding sweep
/// - Shovel dig strike & ground hit
/// - Buried item anti-gravity float & discovery chime
/// - 9-in-1 battery synthesis charge swirl & luminous completion chord
/// - Seamless 3D spatial battery hover/rotation hum loop (pauses on Time.timeScale == 0)
/// </summary>
public sealed class Level01AudioController : MonoBehaviour
{
    private const int SampleRate = 44100;

    private AudioSource uiOneShotSource;
    private AudioSource worldOneShotSource;
    private AudioSource batteryHoverLoopSource;

    private readonly List<AudioClip> generatedClips = new List<AudioClip>();

    private AudioClip scanWaveClip;
    private AudioClip digStrikeClip;
    private AudioClip digMissClip;
    private AudioClip itemFloatClip;
    private AudioClip itemCollectedClip;
    private AudioClip synthesisChargeClip;
    private AudioClip synthesisBurstClip;
    private AudioClip batteryHoverLoopClip;
    private AudioClip batteryInsertClip;
    private AudioClip doorOpenClip;

    private bool hoverLoopWanted;
    private Transform hoverFollowTarget;
    private float hoverTargetVolume = 0.42f;
    private float hoverCurrentVolume;

    public static Level01AudioController GetOrCreate(Scene scene)
    {
        if (!scene.IsValid() || !scene.isLoaded) return null;

        GameObject[] roots = scene.GetRootGameObjects();
        for (int i = 0; i < roots.Length; i++)
        {
            Level01AudioController existing = roots[i].GetComponentInChildren<Level01AudioController>(true);
            if (existing != null) return existing;
        }

        GameObject host = new GameObject("Level01_AudioController");
        SceneManager.MoveGameObjectToScene(host, scene);
        return host.AddComponent<Level01AudioController>();
    }

    private void Awake()
    {
        uiOneShotSource = CreateAudioSource("Level01_Audio2D", spatialBlend: 0f, loop: false);
        worldOneShotSource = CreateAudioSource("Level01_Audio3D", spatialBlend: 0.65f, loop: false);
        batteryHoverLoopSource = CreateAudioSource("Level01_BatteryHoverLoop", spatialBlend: 0.85f, loop: true);

        BuildAllClips();
    }

    private AudioSource CreateAudioSource(string childName, float spatialBlend, bool loop)
    {
        GameObject go = new GameObject(childName);
        go.transform.SetParent(transform, false);
        AudioSource src = go.AddComponent<AudioSource>();
        src.playOnAwake = false;
        src.loop = loop;
        src.spatialBlend = spatialBlend;
        src.rolloffMode = AudioRolloffMode.Logarithmic;
        src.minDistance = 2.5f;
        src.maxDistance = 18f;
        src.dopplerLevel = 0f;
        return src;
    }

    private void Update()
    {
        if (batteryHoverLoopSource == null) return;

        bool paused = Time.timeScale <= 0.001f;
        if (paused)
        {
            if (batteryHoverLoopSource.isPlaying)
            {
                batteryHoverLoopSource.Pause();
            }
            return;
        }

        if (hoverLoopWanted)
        {
            if (hoverFollowTarget != null)
            {
                batteryHoverLoopSource.transform.position = hoverFollowTarget.position;
            }
            if (!batteryHoverLoopSource.isPlaying)
            {
                batteryHoverLoopSource.clip = batteryHoverLoopClip;
                batteryHoverLoopSource.Play();
            }
            hoverCurrentVolume = Mathf.MoveTowards(hoverCurrentVolume, hoverTargetVolume, Time.deltaTime * 1.4f);
            batteryHoverLoopSource.volume = hoverCurrentVolume;
        }
        else if (batteryHoverLoopSource.isPlaying)
        {
            hoverCurrentVolume = Mathf.MoveTowards(hoverCurrentVolume, 0f, Time.deltaTime * 3.5f);
            batteryHoverLoopSource.volume = hoverCurrentVolume;
            if (hoverCurrentVolume <= 0.002f)
            {
                batteryHoverLoopSource.Stop();
            }
        }
    }

    public void PlayScanWave()
    {
        if (uiOneShotSource != null && scanWaveClip != null)
        {
            uiOneShotSource.PlayOneShot(scanWaveClip, 0.72f);
        }
    }

    public void PlayDigStrike(Vector3 worldPos)
    {
        PlayWorldOr2D(digStrikeClip, worldPos, 0.78f);
    }

    public void PlayDigMiss(Vector3 worldPos)
    {
        PlayWorldOr2D(digMissClip, worldPos, 0.48f);
    }

    public void PlayItemFloat(Vector3 worldPos)
    {
        PlayWorldOr2D(itemFloatClip, worldPos, 0.72f);
    }

    public void PlayItemCollected()
    {
        if (uiOneShotSource != null && itemCollectedClip != null)
        {
            uiOneShotSource.PlayOneShot(itemCollectedClip, 0.65f);
        }
    }

    public void PlaySynthesisCharge(Vector3 worldPos)
    {
        PlayWorldOr2D(synthesisChargeClip, worldPos, 0.78f);
    }

    public void PlaySynthesisBurst(Vector3 worldPos)
    {
        PlayWorldOr2D(synthesisBurstClip, worldPos, 0.85f);
    }

    public void StartBatteryHoverLoop(Transform batteryTransform)
    {
        hoverFollowTarget = batteryTransform;
        hoverLoopWanted = true;
        if (batteryHoverLoopSource != null && batteryTransform != null)
        {
            batteryHoverLoopSource.transform.position = batteryTransform.position;
            if (!batteryHoverLoopSource.isPlaying && batteryHoverLoopClip != null)
            {
                batteryHoverLoopSource.clip = batteryHoverLoopClip;
                hoverCurrentVolume = 0f;
                batteryHoverLoopSource.volume = 0f;
                batteryHoverLoopSource.Play();
            }
        }
    }

    public void StopBatteryHoverLoop()
    {
        hoverLoopWanted = false;
        hoverFollowTarget = null;
    }

    public void PlayBatteryInsert(Vector3 worldPos)
    {
        PlayWorldOr2D(batteryInsertClip, worldPos, 0.76f);
    }

    public void PlayDoorOpen(Vector3 worldPos)
    {
        PlayWorldOr2D(doorOpenClip, worldPos, 0.74f);
    }

    private void PlayWorldOr2D(AudioClip clip, Vector3 worldPos, float volume)
    {
        if (clip == null) return;
        if (worldOneShotSource != null)
        {
            worldOneShotSource.transform.position = worldPos;
            worldOneShotSource.PlayOneShot(clip, volume);
        }
        else if (uiOneShotSource != null)
        {
            uiOneShotSource.PlayOneShot(clip, volume);
        }
    }

    private void BuildAllClips()
    {
        scanWaveClip = SynthesizeScanWaveClip();
        digStrikeClip = SynthesizeDigStrikeClip();
        digMissClip = SynthesizeDigMissClip();
        itemFloatClip = SynthesizeItemFloatClip();
        itemCollectedClip = SynthesizeItemCollectedClip();
        synthesisChargeClip = SynthesizeSynthesisChargeClip();
        synthesisBurstClip = SynthesizeSynthesisBurstClip();
        batteryHoverLoopClip = SynthesizeBatteryHoverLoopClip();
        batteryInsertClip = SynthesizeBatteryInsertClip();
        doorOpenClip = SynthesizeDoorOpenClip();
    }

    private AudioClip RegisterClip(string clipName, float[] samples)
    {
        // Soft peak normalization with headroom to guarantee zero clipping
        float peak = 0.0001f;
        for (int i = 0; i < samples.Length; i++)
        {
            float a = Mathf.Abs(samples[i]);
            if (a > peak) peak = a;
        }
        if (peak > 0.92f)
        {
            float scale = 0.92f / peak;
            for (int i = 0; i < samples.Length; i++) samples[i] *= scale;
        }

        AudioClip clip = AudioClip.Create(clipName, samples.Length, 1, SampleRate, false);
        clip.SetData(samples, 0);
        generatedClips.Add(clip);
        return clip;
    }

    /// <summary>
    /// 1. 掃描音效：深沉聲納低頻脈衝 + 清脆科技水波共鳴 + 擴散氣流掃描波 + 空間微回音
    /// </summary>
    private AudioClip SynthesizeScanWaveClip()
    {
        const float duration = 1.90f;
        int len = Mathf.RoundToInt(duration * SampleRate);
        float[] data = new float[len];

        uint rng = 0x13579BDFu;
        float lpNoise = 0f;
        float bpPrev = 0f;
        float phasePing = 0f;
        float phaseSub = 0f;
        float phaseSweep = 0f;

        for (int i = 0; i < len; i++)
        {
            float t = i / (float)SampleRate;

            // Sub-bass sonar pulse (120Hz -> 44Hz)
            float subFreq = Mathf.Lerp(120f, 44f, Mathf.Clamp01(t / 0.42f));
            phaseSub += TwoPi * subFreq / SampleRate;
            float subEnv = AttackDecay(t, 0.012f, 0.45f) * Mathf.Exp(-t * 4.5f);
            float sub = Mathf.Sin(phaseSub) * subEnv * 0.42f;

            // Crystalline sonar ping (980Hz -> 1360Hz with gentle harmonic shimmer)
            float pingFreq = Mathf.Lerp(980f, 1360f, 1f - Mathf.Exp(-t * 8f));
            phasePing += TwoPi * pingFreq / SampleRate;
            float pingEnv = AttackDecay(t, 0.010f, 0.95f) * Mathf.Exp(-t * 3.8f);
            float ping = (Mathf.Sin(phasePing) * 0.65f + Mathf.Sin(phasePing * 1.5f) * 0.25f + Mathf.Sin(phasePing * 2.0f) * 0.12f) * pingEnv * 0.45f;

            // Expanding wave sweep hum (320Hz -> 620Hz -> 210Hz)
            float sweepCurve = Mathf.Sin(Mathf.Clamp01(t / 1.55f) * Mathf.PI);
            float sweepFreq = 210f + 410f * sweepCurve;
            phaseSweep += TwoPi * sweepFreq / SampleRate;
            float sweepEnv = AttackDecay(t, 0.08f, 1.85f) * Mathf.Exp(-Mathf.Max(0f, t - 0.35f) * 1.7f);
            float sweepTone = (Mathf.Sin(phaseSweep) * 0.7f + Mathf.Sin(phaseSweep * 2f) * 0.18f) * sweepEnv * 0.24f;

            // Airy bandpass-like wave whoosh
            float white = NextNoise(ref rng);
            float alpha = Mathf.Lerp(0.03f, 0.16f, sweepCurve);
            lpNoise += (white - lpNoise) * alpha;
            float band = lpNoise - bpPrev * 0.86f;
            bpPrev = lpNoise;
            float whooshEnv = Mathf.Sin(Mathf.Clamp01(t / 1.5f) * Mathf.PI) * Mathf.Exp(-t * 0.9f);
            float whoosh = band * whooshEnv * 0.45f;

            data[i] = sub + ping + sweepTone + whoosh;
        }

        // Add soft spatial sonar echo taps at 0.52s and 1.02s
        AddDelayedEcho(data, 0.52f, 0.26f);
        AddDelayedEcho(data, 1.02f, 0.11f);
        ApplyEdgeFades(data, 0.008f, 0.08f);
        return RegisterClip("Level01_SFX_ScanWave", data);
    }

    /// <summary>
    /// 2A. 挖掘命中音效：鐵鏟插入土石的沉實撞擊 + 碎石泥土翻飛顆粒感 + 輕微金屬鏟刃共鳴
    /// </summary>
    private AudioClip SynthesizeDigStrikeClip()
    {
        const float duration = 0.48f;
        int len = Mathf.RoundToInt(duration * SampleRate);
        float[] data = new float[len];

        uint rng = 0x2468ACE1u;
        float lpDirt = 0f;
        float lpHigh = 0f;
        float phaseThud = 0f;

        for (int i = 0; i < len; i++)
        {
            float t = i / (float)SampleRate;

            // Ground impact thud (165Hz -> 46Hz)
            float thudFreq = Mathf.Lerp(165f, 46f, Mathf.Clamp01(t / 0.13f));
            phaseThud += TwoPi * thudFreq / SampleRate;
            float thud = Mathf.Sin(phaseThud) * AttackDecay(t, 0.004f, 0.18f) * Mathf.Exp(-t * 16f) * 0.62f;

            // Earthy gravel/dirt crunch with micro-granular bursts
            float white = NextNoise(ref rng);
            lpDirt += (white - lpDirt) * 0.14f;
            lpHigh += (white - lpHigh) * 0.42f;
            float grit = (lpHigh - lpDirt * 0.55f);
            float granuleMod = 0.65f + 0.35f * Mathf.Sin(t * 95f) * Mathf.Sin(t * 210f);
            float dirtEnv = AttackDecay(t, 0.012f, 0.44f) * Mathf.Exp(-t * 6.5f);
            float dirt = (lpDirt * 0.55f + grit * 0.45f) * granuleMod * dirtEnv * 0.78f;

            // Subtle metallic shovel bite chime
            float metalEnv = AttackDecay(t, 0.003f, 0.22f) * Mathf.Exp(-t * 14f);
            float metal = (Mathf.Sin(TwoPi * 1580f * t) * 0.5f + Mathf.Sin(TwoPi * 2420f * t) * 0.35f + Mathf.Sin(TwoPi * 3190f * t) * 0.2f) * metalEnv * 0.20f;

            data[i] = thud + dirt + metal;
        }

        ApplyEdgeFades(data, 0.004f, 0.04f);
        return RegisterClip("Level01_SFX_DigStrike", data);
    }

    /// <summary>
    /// 2B. 空挖（距離不足）音效：較輕短促的土石敲擊聲
    /// </summary>
    private AudioClip SynthesizeDigMissClip()
    {
        const float duration = 0.26f;
        int len = Mathf.RoundToInt(duration * SampleRate);
        float[] data = new float[len];

        uint rng = 0x55AA1234u;
        float lp = 0f;
        float phase = 0f;

        for (int i = 0; i < len; i++)
        {
            float t = i / (float)SampleRate;
            float freq = Mathf.Lerp(120f, 52f, Mathf.Clamp01(t / 0.11f));
            phase += TwoPi * freq / SampleRate;
            float thud = Mathf.Sin(phase) * AttackDecay(t, 0.005f, 0.14f) * Mathf.Exp(-t * 18f) * 0.48f;

            float white = NextNoise(ref rng);
            lp += (white - lp) * 0.12f;
            float scrape = lp * AttackDecay(t, 0.010f, 0.24f) * Mathf.Exp(-t * 11f) * 0.45f;
            data[i] = thud + scrape;
        }

        ApplyEdgeFades(data, 0.004f, 0.03f);
        return RegisterClip("Level01_SFX_DigMiss", data);
    }

    /// <summary>
    /// 3A. 物品上浮音效：反重力柔和升頻共鳴 + 輕盈微顫泛音 + 發現清脆和弦鈴音
    /// </summary>
    private AudioClip SynthesizeItemFloatClip()
    {
        const float duration = 1.65f;
        int len = Mathf.RoundToInt(duration * SampleRate);
        float[] data = new float[len];

        uint rng = 0x9E3779B9u;
        float lpAir = 0f;
        float phaseA = 0f;
        float phaseB = 0f;
        float phaseC = 0f;

        // Soft sparkling discovery arpeggio notes (C5, E5, G5, C6)
        float[] bellFreqs = { 523.25f, 659.25f, 783.99f, 1046.50f };
        float[] bellStarts = { 0.18f, 0.34f, 0.50f, 0.68f };

        for (int i = 0; i < len; i++)
        {
            float t = i / (float)SampleRate;

            // Smooth rising levitation glide over the 0.5s ascent + gentle hover bloom
            float rise = 1f - Mathf.Exp(-t * 3.4f);
            float baseFreq = Mathf.Lerp(260f, 520f, rise);
            float vibrato = 1f + 0.012f * Mathf.Sin(TwoPi * 5.8f * t);

            phaseA += TwoPi * baseFreq * vibrato / SampleRate;
            phaseB += TwoPi * (baseFreq * 1.5f) * vibrato / SampleRate;
            phaseC += TwoPi * (baseFreq * 2.0f) / SampleRate;

            float floatEnv = AttackDecay(t, 0.08f, 1.58f) * Mathf.Exp(-Mathf.Max(0f, t - 0.55f) * 2.4f);
            float levitate = (Mathf.Sin(phaseA) * 0.52f + Mathf.Sin(phaseB) * 0.28f + Mathf.Sin(phaseC) * 0.16f) * floatEnv * 0.38f;

            // Soft upward breeze shimmer
            float white = NextNoise(ref rng);
            lpAir += (white - lpAir) * Mathf.Lerp(0.04f, 0.12f, rise);
            float breeze = lpAir * Mathf.Sin(Mathf.Clamp01(t / 0.85f) * Mathf.PI) * 0.16f;

            // Sparkling discovery chimes
            float bells = 0f;
            for (int b = 0; b < bellFreqs.Length; b++)
            {
                float bt = t - bellStarts[b];
                if (bt <= 0f) continue;
                float bEnv = AttackDecay(bt, 0.008f, 0.85f) * Mathf.Exp(-bt * 4.2f);
                float tone = Mathf.Sin(TwoPi * bellFreqs[b] * bt) * 0.7f + Mathf.Sin(TwoPi * bellFreqs[b] * 2f * bt) * 0.22f;
                bells += tone * bEnv * 0.20f;
            }

            data[i] = levitate + breeze + bells;
        }

        ApplyEdgeFades(data, 0.01f, 0.08f);
        return RegisterClip("Level01_SFX_ItemFloat", data);
    }

    /// <summary>
    /// 3B. 物品回收完成提示音：俐落雙音水晶提示
    /// </summary>
    private AudioClip SynthesizeItemCollectedClip()
    {
        const float duration = 0.65f;
        int len = Mathf.RoundToInt(duration * SampleRate);
        float[] data = new float[len];

        for (int i = 0; i < len; i++)
        {
            float t = i / (float)SampleRate;
            float n1 = (Mathf.Sin(TwoPi * 659.25f * t) * 0.7f + Mathf.Sin(TwoPi * 1318.5f * t) * 0.25f) *
                       AttackDecay(t, 0.006f, 0.32f) * Mathf.Exp(-t * 7.5f);

            float t2 = t - 0.11f;
            float n2 = 0f;
            if (t2 > 0f)
            {
                n2 = (Mathf.Sin(TwoPi * 987.77f * t2) * 0.7f + Mathf.Sin(TwoPi * 1975.53f * t2) * 0.25f) *
                     AttackDecay(t2, 0.006f, 0.52f) * Mathf.Exp(-t2 * 5.2f);
            }

            data[i] = (n1 * 0.42f + n2 * 0.52f);
        }

        ApplyEdgeFades(data, 0.004f, 0.05f);
        return RegisterClip("Level01_SFX_ItemCollected", data);
    }

    /// <summary>
    /// 4A. 合成蓄能與 9 物件旋轉向圓心靠攏音效（約 2.30 秒，對應 0.65s 浮現 + 1.65s 加速匯聚）
    /// </summary>
    private AudioClip SynthesizeSynthesisChargeClip()
    {
        const float duration = 2.32f;
        int len = Mathf.RoundToInt(duration * SampleRate);
        float[] data = new float[len];

        uint rng = 0xCAFEBABEu;
        float lp = 0f;
        float phase1 = 0f;
        float phase2 = 0f;
        float phase3 = 0f;
        float phaseLfo = 0f;

        for (int i = 0; i < len; i++)
        {
            float t = i / (float)SampleRate;
            float u = Mathf.Clamp01(t / duration);
            float accel = u * u;

            // Accelerating harmonic energy core rising from 150Hz to 660Hz
            float freq = Mathf.Lerp(150f, 660f, accel);
            phase1 += TwoPi * freq / SampleRate;
            phase2 += TwoPi * (freq * 1.503f) / SampleRate; // slight chorus fifth
            phase3 += TwoPi * (freq * 2.005f) / SampleRate;

            // Accelerating orbital swirl LFO matching the 9 spinning items (2.5Hz -> 13Hz)
            float lfoFreq = Mathf.Lerp(2.5f, 13.5f, accel);
            phaseLfo += TwoPi * lfoFreq / SampleRate;
            float swirl = 0.72f + 0.28f * Mathf.Sin(phaseLfo);

            float buildEnv = AttackDecay(t, 0.14f, duration) * Mathf.Lerp(0.32f, 1.0f, u);
            float core = (Mathf.Sin(phase1) * 0.50f + Mathf.Sin(phase2) * 0.30f + Mathf.Sin(phase3) * 0.18f) * swirl * buildEnv * 0.44f;

            // Rising energy air rush
            float white = NextNoise(ref rng);
            lp += (white - lp) * Mathf.Lerp(0.03f, 0.26f, accel);
            float rush = lp * accel * buildEnv * 0.42f;

            // 9 delicate staggered crystal pings as the 9 items appear around the circle (0.04s .. 0.62s)
            float itemChimes = 0f;
            for (int k = 0; k < 9; k++)
            {
                float kt = t - (0.04f + k * 0.068f);
                if (kt <= 0f || kt > 0.32f) continue;
                float kFreq = 523.25f * Mathf.Pow(1.06f, k);
                itemChimes += Mathf.Sin(TwoPi * kFreq * kt) * AttackDecay(kt, 0.004f, 0.30f) * Mathf.Exp(-kt * 11f) * 0.12f;
            }

            data[i] = core + rush + itemChimes;
        }

        ApplyEdgeFades(data, 0.015f, 0.025f);
        return RegisterClip("Level01_SFX_SynthesisCharge", data);
    }

    /// <summary>
    /// 4B. 合成亮光綻放 & 電池生成音效：能量閃光衝擊 + 明亮和諧大九和弦（電池由小變大誕生感）
    /// </summary>
    private AudioClip SynthesizeSynthesisBurstClip()
    {
        const float duration = 1.65f;
        int len = Mathf.RoundToInt(duration * SampleRate);
        float[] data = new float[len];

        uint rng = 0x778899AAu;
        float lp = 0f;
        float phaseSub = 0f;
        // C4, G4, D5, E5, B5 luminous synthesis chord
        float[] chord = { 261.63f, 392.00f, 587.33f, 659.25f, 987.77f };

        for (int i = 0; i < len; i++)
        {
            float t = i / (float)SampleRate;

            // Warm sub-bass flash bloom
            float subFreq = Mathf.Lerp(105f, 46f, Mathf.Clamp01(t / 0.55f));
            phaseSub += TwoPi * subFreq / SampleRate;
            float sub = Mathf.Sin(phaseSub) * AttackDecay(t, 0.008f, 0.70f) * Mathf.Exp(-t * 3.8f) * 0.48f;

            // Luminous burst sparkle noise
            float white = NextNoise(ref rng);
            lp += (white - lp) * Mathf.Lerp(0.38f, 0.06f, Mathf.Clamp01(t / 0.7f));
            float flashNoise = lp * AttackDecay(t, 0.004f, 0.65f) * Mathf.Exp(-t * 5.2f) * 0.42f;

            // Shimmering synth chord blooming as battery grows to full size
            float harmony = 0f;
            for (int c = 0; c < chord.Length; c++)
            {
                float delay = c * 0.032f;
                float ct = t - delay;
                if (ct <= 0f) continue;
                float cEnv = AttackDecay(ct, 0.020f, 1.50f) * Mathf.Exp(-ct * (1.8f + c * 0.22f));
                float detune = 1f + (c % 2 == 0 ? 0.002f : -0.002f);
                float tone = Mathf.Sin(TwoPi * chord[c] * ct) * 0.65f + Mathf.Sin(TwoPi * chord[c] * detune * 2f * ct) * 0.20f;
                harmony += tone * cEnv * (0.19f - c * 0.015f);
            }

            data[i] = sub + flashNoise + harmony;
        }

        ApplyEdgeFades(data, 0.005f, 0.10f);
        return RegisterClip("Level01_SFX_SynthesisBurst", data);
    }

    /// <summary>
    /// 5. 電池原地旋轉音效（2.0 秒無縫循環）：溫潤電磁懸浮嗡鳴 + 隨旋轉起伏的高頻光暈泛音
    /// 所有頻率皆為 0.5Hz 整數倍，確保頭尾相位完全連續、零爆音無縫循環
    /// </summary>
    private AudioClip SynthesizeBatteryHoverLoopClip()
    {
        const float duration = 2.00f;
        int len = Mathf.RoundToInt(duration * SampleRate);
        float[] data = new float[len];

        for (int i = 0; i < len; i++)
        {
            float t = i / (float)SampleRate;

            // Exact integer cycles over 2.0s: 0.5Hz (1 cycle) and 1.0Hz (2 cycles)
            float breathe = 0.78f + 0.22f * Mathf.Sin(TwoPi * 0.5f * t);
            float spinPulse = 0.68f + 0.32f * Mathf.Sin(TwoPi * 1.0f * t);
            float shimmerLfo = 0.60f + 0.40f * Mathf.Sin(TwoPi * 2.0f * t + 0.8f);

            // Warm electromagnetic core drone (110Hz, 220Hz, 330Hz - exact multiples of 0.5Hz)
            float lowHum = (Mathf.Sin(TwoPi * 110f * t) * 0.48f +
                            Mathf.Sin(TwoPi * 220f * t) * 0.26f +
                            Mathf.Sin(TwoPi * 330f * t) * 0.14f) * breathe;

            // Soft spinning crystalline aura (440Hz, 660Hz, 880Hz)
            float spinAura = (Mathf.Sin(TwoPi * 440f * t) * 0.14f +
                              Mathf.Sin(TwoPi * 660f * t) * 0.09f) * spinPulse +
                             Mathf.Sin(TwoPi * 880f * t) * 0.045f * shimmerLfo;

            data[i] = (lowHum + spinAura) * 0.55f;
        }

        return RegisterClip("Level01_SFX_BatteryHoverLoop", data);
    }

    /// <summary>
    /// 額外銜接音效：按 F 塞入電池卡榫鎖定與充能上線聲
    /// </summary>
    private AudioClip SynthesizeBatteryInsertClip()
    {
        const float duration = 1.15f;
        int len = Mathf.RoundToInt(duration * SampleRate);
        float[] data = new float[len];

        float phaseUp = 0f;
        for (int i = 0; i < len; i++)
        {
            float t = i / (float)SampleRate;

            // Mechanical latch click at t=0.02
            float click = Mathf.Sin(TwoPi * 420f * t) * AttackDecay(t, 0.002f, 0.06f) * Mathf.Exp(-t * 48f) * 0.5f;

            // Rising power-online turbine hum (140Hz -> 540Hz)
            float u = Mathf.Clamp01(t / 0.95f);
            float freq = Mathf.Lerp(140f, 540f, u * u);
            phaseUp += TwoPi * freq / SampleRate;
            float humEnv = AttackDecay(t, 0.06f, 1.10f) * Mathf.Exp(-Mathf.Max(0f, t - 0.65f) * 3.8f);
            float powerUp = (Mathf.Sin(phaseUp) * 0.6f + Mathf.Sin(phaseUp * 2f) * 0.22f) * humEnv * 0.42f;

            data[i] = click + powerUp;
        }

        ApplyEdgeFades(data, 0.004f, 0.06f);
        return RegisterClip("Level01_SFX_BatteryInsert", data);
    }

    /// <summary>
    /// 額外銜接音效：大門開啟低沉液壓滑動聲
    /// </summary>
    private AudioClip SynthesizeDoorOpenClip()
    {
        const float duration = 1.60f;
        int len = Mathf.RoundToInt(duration * SampleRate);
        float[] data = new float[len];

        uint rng = 0x31415926u;
        float lp = 0f;
        for (int i = 0; i < len; i++)
        {
            float t = i / (float)SampleRate;
            float env = AttackDecay(t, 0.12f, 1.55f) * Mathf.Exp(-Mathf.Max(0f, t - 0.95f) * 2.5f);
            float rumbleTone = (Mathf.Sin(TwoPi * 62f * t) * 0.55f + Mathf.Sin(TwoPi * 93f * t) * 0.28f) * env * 0.45f;

            float white = NextNoise(ref rng);
            lp += (white - lp) * 0.045f;
            float slide = lp * env * 0.65f;

            data[i] = rumbleTone + slide;
        }

        ApplyEdgeFades(data, 0.01f, 0.08f);
        return RegisterClip("Level01_SFX_DoorOpen", data);
    }

    private const float TwoPi = Mathf.PI * 2f;

    private static float NextNoise(ref uint state)
    {
        state ^= state << 13;
        state ^= state >> 17;
        state ^= state << 5;
        return ((state & 0x00FFFFFFu) / 8388608f) - 1f;
    }

    private static float AttackDecay(float t, float attack, float total)
    {
        if (t < 0f || t > total) return 0f;
        float a = attack > 0.0001f ? Mathf.Clamp01(t / attack) : 1f;
        float r = Mathf.Clamp01((total - t) / Mathf.Max(0.01f, total * 0.15f));
        return a * r;
    }

    private static void AddDelayedEcho(float[] samples, float delaySeconds, float gain)
    {
        int delaySamples = Mathf.RoundToInt(delaySeconds * SampleRate);
        if (delaySamples <= 0 || delaySamples >= samples.Length) return;
        for (int i = samples.Length - 1; i >= delaySamples; i--)
        {
            samples[i] += samples[i - delaySamples] * gain;
        }
    }

    private static void ApplyEdgeFades(float[] samples, float fadeInSec, float fadeOutSec)
    {
        int fadeIn = Mathf.Min(samples.Length / 2, Mathf.RoundToInt(fadeInSec * SampleRate));
        int fadeOut = Mathf.Min(samples.Length / 2, Mathf.RoundToInt(fadeOutSec * SampleRate));

        for (int i = 0; i < fadeIn; i++)
        {
            samples[i] *= i / (float)fadeIn;
        }
        for (int i = 0; i < fadeOut; i++)
        {
            int idx = samples.Length - 1 - i;
            samples[idx] *= i / (float)fadeOut;
        }
    }

    private void OnDestroy()
    {
        hoverLoopWanted = false;
        if (batteryHoverLoopSource != null)
        {
            batteryHoverLoopSource.Stop();
        }
        for (int i = 0; i < generatedClips.Count; i++)
        {
            if (generatedClips[i] != null)
            {
                Destroy(generatedClips[i]);
            }
        }
        generatedClips.Clear();
    }
}
