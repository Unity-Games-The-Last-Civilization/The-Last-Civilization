using System.Collections;
using System.Collections.Generic;
using SDGAdventure.FrontEnd;
using SDGAdventure.Shared;
using SDGAdventure.SharedAudio;
using SDGAdventure.SharedPlayer;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace C3TreasurePuzzle
{
    // Scene-owned playback only. The existing shared settings runtime remains
    // responsible for volume, mute and audio routing.
    [DisallowMultipleComponent]
    public sealed class C3LevelAudio : MonoBehaviour
    {
        private const string ScenePath = "Assets/_Modules_/02_Levels/Level03/Scenes/C_Main.unity";
        private static C3LevelAudio instance;
        private C3AudioProfile profile;
        private readonly Dictionary<string,C3AudioProfile.Cue> cues = new Dictionary<string,C3AudioProfile.Cue>();
        private readonly Dictionary<AudioSource,float> loopLevels = new Dictionary<AudioSource,float>();
        private readonly HashSet<string> missingCues = new HashSet<string>();
        private readonly Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>();
        private readonly List<RollingDoorExit> doors = new List<RollingDoorExit>();
        // R5f: one height-mixed roof loop avoids stacking five copies of the same recording.
        private AudioSource roofVent;
        private C3FirstPersonController levelPlayer;
        private bool gameplayMusicPaused;
        // R5f-1: prioritize audible background beds while preserving foreground effects.
        private const float R5fDormantGain=.90f;
        private const float R5fRoofGain=1f;
        private const float R5fGroundRatio=.90f;
        private const float R5fFadeSeconds=.65f;
        private float roofHeightMix = R5fGroundRatio;
        private readonly HashSet<string> r5fAudioDiagnostics = new HashSet<string>();
        private AudioSource music, effects, ui, pickup;
        private readonly Dictionary<AudioSource,float> loopFadeLevels = new Dictionary<AudioSource,float>();
        private readonly HashSet<AudioSource> foregroundProtectedLoops = new HashSet<AudioSource>();
        private float foregroundUntil = -100f, foregroundMix = 1f;
        private readonly AudioSource[] weaponShotVoices = new AudioSource[6];
        private int nextWeaponVoice;
        private AudioSource quantumReload, quantumEquip, weaponDryFire;
        private bool quantumReloadStarted;
        private readonly HashSet<string> missingRecyclingClips = new HashSet<string>();
        private AudioSource fault;
        private AudioSource dormantRoom, purifier, motor;
        private C3FactoryPresentation factory;
        private float nextFaultTime;
        private C3DeviceState device;
        private AudioSource footsteps, footstepsTail;
        private AudioSource circuitCurrent, circuitCompletion;
        private Coroutine circuitUnlockCue;
        private AudioSource conveyor;
        private readonly AudioSource[] lowerConveyors = new AudioSource[3];
        private readonly Dictionary<string, AudioSource> recyclingImpacts = new Dictionary<string, AudioSource>();
        private readonly AudioSource[] recyclingPresses = new AudioSource[3];
        private readonly bool[] recyclingPressActive = new bool[3];
        private bool wasPaused;
        private readonly C3PlayerAudioTiming playerAudioTiming = new C3PlayerAudioTiming();
        private readonly HashSet<string> playerCueDiagnostics = new HashSet<string>();
        // Local shuffle bags avoid fixed musical cycles, without touching Unity's global random state.
        private readonly System.Random footstepRandom = new System.Random();
        private readonly Dictionary<string, List<int>> footstepBags = new Dictionary<string, List<int>>();
        private readonly Dictionary<string, int> lastFootstepVariant = new Dictionary<string, int>();
        private float lastFootstepUpdate = -100f;
        private bool OwnScene => SceneManager.GetActiveScene() == gameObject.scene;
        private static bool CanPlay => instance && instance.isActiveAndEnabled && instance.OwnScene &&
            !SDGSaveProgressRuntimeV1.IsRestoringWorld;
        private static bool CanPlayLiveAudio => CanPlay && Time.timeScale > 0f &&
            !AudioListener.pause && !RollingDoorExit.DepartureInProgress;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Register()
        {
            instance = null;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (scene.path != ScenePath) return;
            foreach (GameObject root in scene.GetRootGameObjects())
                if (root.GetComponentInChildren<C3LevelAudio>()) return;
            var go = new GameObject("Level03_Audio_R5");
            SceneManager.MoveGameObjectToScene(go, scene);
            go.AddComponent<C3LevelAudio>();
        }

        private AudioSource CreateSource(string name, float level, bool loop, SDGAudioRoleV1.Category role)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var a = go.AddComponent<AudioSource>();
            a.playOnAwake = false;
            a.loop = loop;
            a.spatialBlend = 0;
            a.volume = level;
            a.ignoreListenerPause = role != SDGAudioRoleV1.Category.Effects;
            go.AddComponent<SDGAudioRoleV1>().category = role;
            SharedAudioManager.TryRoute(a, role == SDGAudioRoleV1.Category.Music ? AudioChannel.Music :
                role == SDGAudioRoleV1.Category.Interface ? AudioChannel.Interface : AudioChannel.Effects);
            return a;
        }

        private C3AudioProfile.Cue Cue(string key) => cues.TryGetValue(key,out var cue) ? cue : null;
        private float Gain(string key,float fallback) => Cue(key)!=null ? Mathf.Clamp01(Cue(key).volume) : fallback;
        private AudioClip ResolveClip(string key,string fallback=null)
        {
            var cue=Cue(key);
            if(cue!=null && cue.clip) return cue.clip;
            if(cue!=null && missingCues.Add(key))
                Debug.LogWarning("Level03 R5 missing configured clip: "+key,this);
            if(clips.TryGetValue(fallback??key,out var clip) && clip) return clip;
            if(missingCues.Add(key))Debug.LogWarning("Level03 R5 missing cue: "+key,this);
            return null;
        }

        private void ApplyCue(AudioSource source,string key)
        {
            var cue=Cue(key);
            if(!source || cue==null)return;
            source.volume=Mathf.Clamp01(cue.volume);
            source.spatialBlend=Mathf.Clamp01(cue.spatialBlend);
            source.minDistance=Mathf.Max(.1f,cue.minDistance);
            source.maxDistance=Mathf.Max(source.minDistance+.1f,cue.maxDistance);
            source.rolloffMode=cue.rolloff;
            source.priority=Mathf.Clamp(cue.priority,0,256);
            if(source.loop)loopLevels[source]=source.volume;
        }

        internal static void ConfigureSceneCue(AudioSource source,string key)
        {
            if(!instance || !source || source.gameObject.scene!=instance.gameObject.scene)return;
            instance.ApplyCue(source,key);
            var clip=instance.ResolveClip(key);
            if(clip)source.clip=clip;
            SharedAudioManager.TryRoute(source,AudioChannel.Effects);
        }

        private void Awake()
        {
            if (gameObject.scene.path != ScenePath) { enabled = false; return; }
            if (OwnScene) instance = this;
            profile=Resources.Load<C3AudioProfile>("Level03AudioProfile_R5");
            if(profile)
                foreach(var entry in profile.cues)
                {
                    if(entry==null || string.IsNullOrWhiteSpace(entry.id))continue;
                    if(cues.ContainsKey(entry.id))Debug.LogError("Level03 duplicate cue ID: "+entry.id,this);
                    else cues.Add(entry.id,entry);
                }
            else Debug.LogError("Level03 R5 audio profile missing; legacy fallback used.",this);
            foreach (var clip in Resources.LoadAll<AudioClip>("Level03AudioR1"))
            {
                if(clips.ContainsKey(clip.name))Debug.LogWarning("Level03 duplicate resource name: "+clip.name,this);
                else clips.Add(clip.name,clip);
            }
            music = CreateSource("Level03_BGM_Music", 0.85f, true, SDGAudioRoleV1.Category.Music);

            effects = CreateSource("Level03_SFX", 1f, false, SDGAudioRoleV1.Category.Effects);
            pickup = CreateSource("Level03_Pickup", .85f, false, SDGAudioRoleV1.Category.Effects);
            pickup.priority = 35;
            footsteps = CreateSource("Level03_Footsteps", 1f, false, SDGAudioRoleV1.Category.Effects);
            footstepsTail = CreateSource("Level03_Footsteps_Tail", 1f, false, SDGAudioRoleV1.Category.Effects);
            ui = CreateSource("Level03_UI", 1f, false, SDGAudioRoleV1.Category.Interface);
            SceneManager.activeSceneChanged += OnActiveSceneChanged;
        }

        private void Start()
        {
            FindDevice();
            wasPaused = Time.timeScale <= 0f;
            GameObject[] roots = gameObject.scene.GetRootGameObjects();
            foreach (var root in roots)
                foreach (var exit in root.GetComponentsInChildren<RollingDoorExit>(true))
                {
                    if (exit.Chapter != 3) continue;
                    exit.InteractionRejected += OnDoorRejected;
                    doors.Add(exit);
                }
            ConfigureAmbience(roots);
        }

        private void OnDoorRejected() => Play("Error", true);

        private void ConfigureAmbience(GameObject[] roots)
        {
            if (device) factory = device.GetComponent<C3FactoryPresentation>();
            dormantRoom=CreateLevelLoop("R5f_DormantAmbience", R5fDormantGain);
            roofVent=CreateLevelLoop("R5f_RoofVent", R5fRoofGain,"RoofVent");
            foreach (var root in roots)
            {
                if (root.name != "C_Factory_Art") continue;
                var existingHum = root.transform.Find("Audio/DormantFactoryAmbientHum");
                if (existingHum && existingHum.TryGetComponent<AudioSource>(out var oldHum))
                {
                    // Disable only the superseded audio source, not the scene object.
                    oldHum.Stop();
                    oldHum.playOnAwake=false;
                    oldHum.enabled=false;
                }
                var faultLight = root.transform.Find("Lighting/Red_EntryFault");
                var relay=ResolveClip("Fault","Relay");
                if (faultLight && relay)
                {
                    fault = CreateSpatialSource("Level03_Fault", faultLight.position, relay, 0.6f, false);
                    ApplyCue(fault,"Fault");
                    fault.pitch = .82f;
                }
                break;
            }
            foreach (var root in roots)
                foreach (var item in root.GetComponentsInChildren<Transform>())
                {
                    if (item.name == "WASTEWATER treatment grated foundation")
                        purifier = CreateEquipmentLoop("Purifier", item.position, 0.7f, 10f);
                    else if (item.name == "SORTER_MAIN_BODY_1")
                        motor = CreateEquipmentLoop("MachineMotor", item.position, 0.65f, 15f);
                }
        }

        private AudioSource CreateLevelLoop(string key, float volume, string fallback=null)
        {
            var source=CreateSource("Level03_"+key,volume,true,SDGAudioRoleV1.Category.Effects);
            source.clip=ResolveClip(key,fallback);
            ApplyCue(source,key);
            source.spatialBlend=0f;
            source.dopplerLevel=0f;
            R5fClipReady(source);
            return source;
        }

        // Only the three R5f sources use this preparation and diagnostic path.
        private bool R5fClipReady(AudioSource source)
        {
            if(!source)return false;
            var clip=source.clip;
            if(!clip)
            {
                if(r5fAudioDiagnostics.Add(source.name+"_missing"))
                    Debug.LogError("Level03 R5f-1 missing audio clip: "+source.name,this);
                return false;
            }
            if(clip.loadState==AudioDataLoadState.Unloaded)
            {
                if(!clip.LoadAudioData() && r5fAudioDiagnostics.Add(source.name+"_loadRequest"))
                    Debug.LogError("Level03 R5f-1 could not load audio: "+clip.name,this);
            }
            if(clip.loadState==AudioDataLoadState.Failed &&
                r5fAudioDiagnostics.Add(source.name+"_loadFailed"))
                Debug.LogError("Level03 R5f-1 audio load failed: "+clip.name,this);
            return clip.loadState==AudioDataLoadState.Loaded;
        }

        internal static float R5fAmbienceDuck(float previousMix)
        {
            // Preserve a small amount of foreground space without burying the new beds.
            return .80f+.20f*System.Math.Max(0f,System.Math.Min(1f,(previousMix-.58f)/.42f));
        }

        private void LogR5fPlayback(AudioSource source,string stage,AudioChannel channel)
        {
            if(!Debug.isDebugBuild || !source || !source.clip || !source.isPlaying)return;
            bool virtualVoice=source.isVirtual;
            if(!r5fAudioDiagnostics.Add(stage+(virtualVoice?"_virtual":"_real")))return;
            var group=source.outputAudioMixerGroup;
            var vol=SharedAudioSettings.Current;
            string details="Level03 R5f-1 audio playing: "+stage+" | "+source.clip.name+
                " | gain="+source.volume.ToString("F2")+" | virtual="+virtualVoice+
                " | route="+(group?group.name:"legacy fallback")+" | Master="+vol.master.ToString("F2")+
                " | channel="+vol.Get(channel).ToString("F2")+" | load="+source.clip.loadState;
            if(virtualVoice)Debug.LogWarning(details,this);
            else Debug.Log(details,this);
        }

        private void SetR5fAmbience(AudioSource source,bool playing,float target,string stage,float peakGain)
        {
            if(!source)return;
            if(!playing)
            {
                if(source.isPlaying || loopFadeLevels.ContainsKey(source))source.Stop();
                loopFadeLevels.Remove(source);
                source.volume=0f;
                return;
            }
            if(!R5fClipReady(source))return;
            SharedAudioManager.TryRoute(source,AudioChannel.Effects);
            if(!source.isPlaying)
            {
                source.volume=0f;
                source.Play();
                loopFadeLevels[source]=0f;
            }
            loopFadeLevels.TryGetValue(source,out float fade);
            fade=Mathf.MoveTowards(fade,target,Time.unscaledDeltaTime*peakGain/R5fFadeSeconds);
            loopFadeLevels[source]=fade;
            source.volume=Mathf.Clamp01(fade*R5fAmbienceDuck(foregroundMix));
            if(!string.IsNullOrEmpty(stage) && fade>=target*.95f)
                LogR5fPlayback(source,stage,AudioChannel.Effects);
        }

        private AudioSource CreateEquipmentLoop(string key, Vector3 position, float volume, float radius)
        {
            var clip=ResolveClip(key);
            if(!clip)return null;
            var source = CreateSpatialSource("Level03_" + key, position, clip, volume, true);
            source.maxDistance = radius;
            ApplyCue(source,key);
            foregroundProtectedLoops.Add(source);
            SharedAudioManager.TryRoute(source, AudioChannel.Effects);
            return source;
        }

        private void SetLoop(AudioSource source, bool playing, float fadeSeconds=0f, float phase=0f)
        {
            if (!source) return;
            if (!playing)
            {
                if (source.isPlaying) source.Stop();
                loopFadeLevels[source] = 0f;
                return;
            }
            if(!loopLevels.TryGetValue(source,out var target))
            {
                target=source.volume;
                loopLevels[source]=target;
            }
            if (!source.isPlaying)
            {
                loopFadeLevels[source]=0f;
                source.volume=0f;
                source.Play();
                if(source.clip && phase>0f) source.timeSamples=Mathf.Clamp(
                    Mathf.FloorToInt(source.clip.samples*phase),0,source.clip.samples-1);
            }
            float seconds=fadeSeconds>0f?fadeSeconds:profile?profile.ambienceFadeSeconds:1.75f;
            loopFadeLevels.TryGetValue(source,out float fade);
            fade=Mathf.MoveTowards(fade,target,Time.deltaTime*target/Mathf.Max(.05f,seconds));
            loopFadeLevels[source]=fade;
            source.volume=fade*(foregroundProtectedLoops.Contains(source)?foregroundMix:1f);
        }

        private void StopEnvironment()
        {
            SetR5fAmbience(dormantRoom,false,0f,null,R5fDormantGain);
            SetLoop(purifier, false);
            SetLoop(motor, false);
            SetR5fAmbience(roofVent,false,0f,null,R5fRoofGain);
        }

        private AudioSource CreateSpatialSource(string name, Vector3 position, AudioClip clip, float level, bool loop)
        {
            AudioSource source = CreateSource(name, level, loop, SDGAudioRoleV1.Category.Effects);
            source.transform.position = position;
            source.clip = clip;
            source.spatialBlend = 1f;
            source.rolloffMode = AudioRolloffMode.Linear;
            source.maxDistance = 7f;
            source.dopplerLevel = 0f;
            return source;
        }

        private void UpdateAmbience()
        {
            bool audible = CanPlayLiveAudio;
            bool ventsOn = audible && device && device.FactoryState >= C3FactoryState.Running;
            float roomGain=Gain("R5f_DormantAmbience",R5fDormantGain);
            SetR5fAmbience(dormantRoom,audible && R5fDormantWanted(device ? device.FactoryState : C3FactoryState.Dormant),
                roomGain,"DormantAmbience",roomGain);
            float targetHeightMix=levelPlayer ? R5fRoofHeightMix(levelPlayer.transform.position.y) : R5fGroundRatio;
            roofHeightMix=Mathf.MoveTowards(roofHeightMix,targetHeightMix,Time.unscaledDeltaTime*2f);
            float roofGain=Gain("R5f_RoofVent",R5fRoofGain);
            string roofStage=roofHeightMix<=R5fGroundRatio+.02f?"RoofVent_1F":roofHeightMix>=.98f?"RoofVent_2F":null;
            SetR5fAmbience(roofVent,audible,roofGain*roofHeightMix,roofStage,roofGain);
            SetLoop(purifier, ventsOn);
            SetLoop(motor, audible && device && device.IsActivated && factory && factory.MotorStarted);

            if (!fault) return;
            if (!audible || !device || device.FactoryState != C3FactoryState.Dormant)
            {
                if (fault.isPlaying) fault.Stop();
                return;
            }
            if (Time.time < nextFaultTime) return;
            fault.Play();
            nextFaultTime = Time.time + 8f;
        }

        private void FindDevice()
        {
            if (device) return;
            foreach (var root in gameObject.scene.GetRootGameObjects())
            {
                device = root.GetComponentInChildren<C3DeviceState>();
                if (device) break;
            }
            if (device) device.Running += OnRunning;
        }

        private void OnRunning()
        {
            Play("MissionComplete", true);
        }

        private void OnActiveSceneChanged(Scene previous, Scene next)
        {
            if (next == gameObject.scene)
            {
                instance = this;
                wasPaused = Time.timeScale <= 0f;
            }
            else if (previous == gameObject.scene)
            {
                if (instance == this) instance = null;
                StopMusic();
                effects.Stop();
                StopPickup();
                ui.Stop();
                StopEnvironment();
                if (fault) fault.Stop();
                StopFootsteps();
                StopCircuitAudio();
                StopRecyclingAudio();
                StopWeaponAudio();
            }
        }

        private void FindLevelPlayer()
        {
            if(levelPlayer && levelPlayer.isActiveAndEnabled && levelPlayer.gameObject.scene==gameObject.scene)return;
            var cam=Camera.main;
            if(cam)levelPlayer=cam.GetComponentInParent<C3FirstPersonController>();
            if(!levelPlayer || levelPlayer.gameObject.scene!=gameObject.scene)
            {
                levelPlayer=null;
                foreach(var root in gameObject.scene.GetRootGameObjects())
                {
                    var candidate=root.GetComponentInChildren<C3FirstPersonController>();
                    if(candidate && candidate.isActiveAndEnabled){levelPlayer=candidate;break;}
                }
            }

        }



        internal static bool R5fDormantWanted(C3FactoryState state)
            => state==C3FactoryState.Dormant || state==C3FactoryState.Starting;

        internal static float R5fRoofHeightMix(float feetY)
        {
            float t=(feetY-(C3V3Circulation.GroundSurface+.20f))/
                (C3V3Circulation.WalkSurface-C3V3Circulation.GroundSurface-.40f);
            t=System.Math.Max(0f,System.Math.Min(1f,t));
            return R5fGroundRatio+(1f-R5fGroundRatio)*t*t*(3f-2f*t);
        }

        private void StopMusic()
        {
            if(music)music.Stop();
            gameplayMusicPaused=false;
        }

        private void PauseGameplayMusic()
        {
            if(music && music.isPlaying)
            {
                music.Pause();
                gameplayMusicPaused=true;
            }
        }

        private void ChangeMusic()
        {
            if(!CanPlay || RollingDoorExit.DepartureInProgress){StopMusic();return;}
            // R5g: no dedicated pause-menu BGM. Gameplay BGM pauses/resumes normally.
            if(!CanPlayLiveAudio){PauseGameplayMusic();return;}
            if(!music)return;
            bool restored = device && (device.FactoryState == C3FactoryState.Running ||
                            device.FactoryState == C3FactoryState.Completed);
            string key = restored ? "BGM_Restored" : "BGM_Dormant";
            var clip=ResolveClip(key);
            if(!clip)return;
            if(music.clip==clip)
            {
                if(gameplayMusicPaused){music.UnPause();gameplayMusicPaused=false;return;}
                if(music.isPlaying)return;
            }
            music.Stop();
            gameplayMusicPaused=false;
            music.clip=clip;
            ApplyCue(music,key);
            music.Play();
        }

        public static void Play(string key, bool isUI = false)
        {
            if (!CanPlay || (!isUI && !CanPlayLiveAudio)) return;
            if (key == "Pickup" && !isUI)
            {
                instance.PlayPickup();
                return;
            }
            AudioClip clip=instance.ResolveClip(key);
            AudioSource source = isUI ? instance.ui : instance.effects;
            if (source && clip) source.PlayOneShot(clip,instance.Gain(key,isUI?.85f:.9f));
        }

        private void PlayPickup()
        {
            // Existing inventory/energy grant paths call this once after success.
            // Use the original Pickup recording on a dedicated routed source.
            var clip=ResolveClip("Pickup");
            if (!pickup || !clip) return;
            ApplyCue(pickup,"Pickup");
            SharedAudioManager.TryRoute(pickup,AudioChannel.Effects);
            pickup.clip=clip;
            pickup.loop=false;
            pickup.pitch=1f;
            // An isolated pickup uses explicit clip + Play. A second legitimate
            // pickup during the tail does not restart the first recording.
            if (pickup.isPlaying) pickup.PlayOneShot(clip);
            else pickup.Play();
            foregroundUntil=Mathf.Max(foregroundUntil,Time.unscaledTime+clip.length+.12f);
            LogPlayerCueOnce("R5c_Pickup",pickup);
        }

        private void StopPickup()
        {
            if (pickup) pickup.Stop();
            foregroundUntil=-100f;
            foregroundMix=1f;
        }

        // The active Level03 controller owns audio even if a persistent camera was moved
        // into another scene. Never route a different active level through this controller.
        internal static bool HandlesWeaponAudio(Scene scene) => scene.path == ScenePath ||
            (instance && instance.OwnScene && SceneManager.GetActiveScene().path == ScenePath);

        private void LogPlayerCueOnce(string category, AudioSource source)
        {
            if (!Debug.isDebugBuild || !source || !source.clip || !playerCueDiagnostics.Add(category)) return;
            var group = source.outputAudioMixerGroup;
            Debug.Log("Level03 audio scheduled: " + category + " | " + source.clip.name +
                " | gain=" + source.volume.ToString("F2") + " | route=" + (group ? group.name : "legacy fallback"), this);
        }

        internal static void SetQuantumFireHeld(bool held)
        {
            if (instance && (!held || !CanPlayLiveAudio)) instance.playerAudioTiming.ReleaseFire();
        }

        internal static void PlayQuantumEquip()
        {
            if (!CanPlayLiveAudio) return;
            var audio = instance;
            audio.playerAudioTiming.ReleaseFire();
            var clip = audio.ResolveClip("M4A1_Equip");
            if (!clip) return;
            if (!audio.quantumEquip)
                audio.quantumEquip = audio.CreateSource("Level03_QuantumEquip", .8f, false, SDGAudioRoleV1.Category.Effects);
            var source = audio.quantumEquip;
            source.Stop();
            source.clip = clip;
            audio.ApplyCue(source,"M4A1_Equip");
            SharedAudioManager.TryRoute(source, AudioChannel.Effects);
            source.Play();
            audio.LogPlayerCueOnce("M4A1_Equip",source);
        }

        // Each accepted gameplay shot schedules one voice; tails can finish naturally.
        // The empty-magazine sample is deliberately never selected here.
        internal static void PlayQuantumShot()
        {
            if (!CanPlayLiveAudio) return;
            var audio = instance;
            var phase = audio.playerAudioTiming.RegisterShot(Time.time);
            string key = phase == C3PlayerAudioTiming.Shot.Single ? "M4A1_Shot" : "MachineGun_Continuous";
            // Never fall back to the full multi-shot MP3 or a synthesized energy shot.
            var clip = audio.ResolveClip(key, phase == C3PlayerAudioTiming.Shot.Single ?
                "M4A1_Shot" : "R5d_Weapon_Continuous");
            if (!clip) { key = "M4A1_Shot"; clip = audio.ResolveClip(key); }
            if (!clip) return;
            var source = audio.AcquireWeaponVoice();
            audio.PlayWeaponClip(source,key,clip);
        }

        private AudioSource AcquireWeaponVoice()
        {
            int index = nextWeaponVoice;
            for (int n=0; n<weaponShotVoices.Length; n++)
            {
                int candidate = (nextWeaponVoice+n)%weaponShotVoices.Length;
                if (!weaponShotVoices[candidate] || !weaponShotVoices[candidate].isPlaying)
                { index=candidate; break; }
            }
            nextWeaponVoice=(index+1)%weaponShotVoices.Length;
            if (!weaponShotVoices[index])
                weaponShotVoices[index]=CreateSource("Level03_M4A1_Shot_"+index,.9f,false,SDGAudioRoleV1.Category.Effects);
            return weaponShotVoices[index];
        }

        private void PlayWeaponClip(AudioSource source,string key,AudioClip clip)
        {
            source.Stop(); // only this free/oldest bounded voice; not all previous shots
            source.clip=clip;
            source.loop=false;
            source.pitch=1f;
            ApplyCue(source,key);
            SharedAudioManager.TryRoute(source,AudioChannel.Effects);
            source.Play();
            LogPlayerCueOnce(key,source);
        }

        internal static void PlayQuantumDryFire()
        {
            if (!CanPlayLiveAudio) return;
            var audio=instance;
            audio.playerAudioTiming.ReleaseFire();
            var clip=audio.ResolveClip("M4A1_DryFire","M4A1_Burst");
            if (!clip) return;
            if (!audio.weaponDryFire)
                audio.weaponDryFire=audio.CreateSource("Level03_M4A1_DryFire",.85f,false,SDGAudioRoleV1.Category.Effects);
            audio.PlayWeaponClip(audio.weaponDryFire,"M4A1_DryFire",clip);
        }

        internal static void UpdateQuantumReload(float elapsed, float duration)
        {
            if (!CanPlayLiveAudio || duration <= 0f) return;
            var audio = instance;
            audio.playerAudioTiming.ReleaseFire();
            if (!audio.quantumReload)
            {
                var clip=audio.ResolveClip("M4A1_Reload");
                if(!clip)clip=audio.ResolveClip("Reload");
                if(!clip)return;
                audio.quantumReload = audio.CreateSource("Level03_QuantumReload", audio.effects.volume, false,
                    SDGAudioRoleV1.Category.Effects);
                audio.quantumReload.clip = clip;
                audio.ApplyCue(audio.quantumReload,"M4A1_Reload");
                SharedAudioManager.TryRoute(audio.quantumReload, AudioChannel.Effects);
            }
            var source = audio.quantumReload;
            source.pitch = source.clip.length / duration * Time.timeScale;
            if (audio.quantumReloadStarted) return;
            source.Play();
            source.time = Mathf.Clamp01(elapsed / duration) * source.clip.length;
            audio.quantumReloadStarted = true;
            audio.LogPlayerCueOnce("M4A1_Reload",source);
        }

        internal static void StopQuantumReload()
        {
            if (instance) instance.StopReloadSource();
        }

        private void StopReloadSource()
        {
            if (quantumReload) quantumReload.Stop();
            quantumReloadStarted = false;
        }

        private void StopWeaponAudio()
        {
            foreach (var source in weaponShotVoices) if (source) source.Stop();
            nextWeaponVoice=0;
            if (weaponDryFire) weaponDryFire.Stop();
            if (quantumEquip) quantumEquip.Stop();
            playerAudioTiming.ReleaseFire();
            StopReloadSource();
        }

        internal static void SetCircuitCurrent(bool active)
        {
            var audio = instance;
            if (!audio) return;
            if (!active || !CanPlayLiveAudio)
            {
                if (audio.circuitCurrent) audio.circuitCurrent.Stop();
                return;
            }
            if (!audio.circuitCurrent)
            {
                var clip=audio.ResolveClip("Current_Loop");
                if(!clip)return;
                audio.circuitCurrent = audio.CreateSource("Level03_CircuitCurrent", audio.ui.volume, true,
                    SDGAudioRoleV1.Category.Interface);
                SharedAudioManager.TryRoute(audio.circuitCurrent, AudioChannel.Interface);
                audio.circuitCurrent.clip = clip;
                audio.ApplyCue(audio.circuitCurrent,"Current_Loop");
            }
            if (!audio.circuitCurrent.isPlaying) audio.circuitCurrent.Play();
        }

        internal static void PlayCircuitCompletion(bool unlocked)
        {
            if (!CanPlay) return;
            var audio = instance;
            var clip=audio.ResolveClip("Level_Clear");
            if (!clip)
            {
                if (unlocked) Play("MissionComplete", true);
                return;
            }
            if (!audio.circuitCompletion)
            {
                audio.circuitCompletion = audio.CreateSource("Level03_CircuitCompletion", audio.ui.volume, false,
                    SDGAudioRoleV1.Category.Interface);
                SharedAudioManager.TryRoute(audio.circuitCompletion, AudioChannel.Interface);
            }
            audio.circuitCompletion.clip = clip;
            audio.ApplyCue(audio.circuitCompletion,"Level_Clear");
            audio.circuitCompletion.Play();
            if (unlocked && audio.circuitUnlockCue == null)
                audio.circuitUnlockCue = audio.StartCoroutine(audio.PlayCircuitUnlock());
        }

        private IEnumerator PlayCircuitUnlock()
        {
            // Let the circuit cue end before the existing mission cue starts.
            yield return new WaitWhile(() => circuitCompletion && circuitCompletion.isPlaying);
            yield return new WaitForSecondsRealtime(.08f);
            Play("MissionComplete", true);
            circuitUnlockCue = null;
        }

        private void StopCircuitAudio()
        {
            if (circuitCurrent) circuitCurrent.Stop();
            if (circuitCompletion) circuitCompletion.Stop();
            if (circuitUnlockCue != null) StopCoroutine(circuitUnlockCue);
            circuitUnlockCue = null;
        }

        private AudioClip RecyclingClip(string key)
        {
            if (clips.TryGetValue(key, out var clip) && clip) return clip;
            if (missingRecyclingClips.Contains(key)) return null;
            clip = Resources.Load<AudioClip>("Level03AudioR1/RecyclingSFX/" + key);
            if (clip) clips[key] = clip;
            else if (missingRecyclingClips.Add(key))
                Debug.LogWarning("Level03: missing RecyclingSFX/" + key + ".", this);
            return clip;
        }

        internal static void SetRecyclingConveyor(bool active, Vector3 start, Vector3 end)
        {
            var audio = instance;
            if (!audio) return;
            audio.SetConveyorLoop(ref audio.conveyor, active, start, end,
                "Level03_RecyclingConveyor", .9f, 4f, 22f, 0f);
        }

        internal static void SetRecyclingLowerConveyor(int lane, bool active, Vector3 start, Vector3 end)
        {
            var audio = instance;
            if (!audio || lane < 0 || lane >= audio.lowerConveyors.Length) return;
            audio.SetConveyorLoop(ref audio.lowerConveyors[lane], active, start, end,
                "Level03_LowerConveyor_" + lane, .55f, 2.5f, 16f, .19f * (lane + 1));
        }

        private void SetConveyorLoop(ref AudioSource source, bool active, Vector3 start, Vector3 end,
            string name, float volume, float minDistance, float maxDistance, float phase)
        {
            if (!active || !CanPlayLiveAudio)
            {
                if (source && source.isPlaying) source.Stop();
                return;
            }
            Vector3 position = (start + end) * .5f;
            Camera camera = Camera.main;
            Vector3 segment = end - start;
            if (camera && segment.sqrMagnitude > .0001f)
                position = start + segment * Mathf.Clamp01(Vector3.Dot(camera.transform.position - start, segment) / segment.sqrMagnitude);
            if (!source)
            {
                string cueKey=phase==0f?"MainConveyor":"LowerConveyor";
                var clip=ResolveClip(cueKey,"01_Conveyor_Loop");
                if (!clip) return;
                source = CreateSpatialSource(name, position, clip, volume, true);
                source.minDistance = minDistance;
                source.maxDistance = maxDistance;
                ApplyCue(source,cueKey);
                foregroundProtectedLoops.Add(source);
            }
            source.transform.position = position;
            SharedAudioManager.TryRoute(source, AudioChannel.Effects);
            SetLoop(source,true,profile?profile.conveyorFadeSeconds:1.1f,phase);
        }

        internal static void PlayRecyclingImpact(int lane, Vector3 position, string key)
        {
            if (!CanPlayLiveAudio || lane < 0 || lane > 2) return;
            var audio = instance;
            var clip=audio.ResolveClip(key,
                key=="02_Bin_Drop" || key=="04_Bale_Eject" ? key+"_R2" : key);
            if (!clip && (key == "02_Bin_Drop" || key == "04_Bale_Eject"))
                clip = audio.RecyclingClip(key);
            // If an optional imported cue is unavailable, keep the event audible
            // using an existing project recording, with a warning from RecyclingClip.
            if (!clip && key == "05_Bale_Lower_Land") clip = audio.RecyclingClip("04_Bale_Eject");
            if (!clip && key == "06_Bale_Collection_Impact") clip = audio.RecyclingClip("02_Bin_Drop");
            if (!clip) return;
            string sourceKey = lane + "_" + key;
            if (!audio.recyclingImpacts.TryGetValue(sourceKey, out var source) || !source)
            {
                source = audio.CreateSpatialSource("Level03_RecyclingImpact_" + sourceKey, position, null, .86f, false);
                source.minDistance = 3f;
                source.maxDistance = 18f;
                audio.ApplyCue(source,key);
                audio.recyclingImpacts[sourceKey] = source;
            }
            // Each lane AND event has an independent source so a later impact
            // cannot relocate the previous event's decay to another stage.
            source.transform.position = position;
            SharedAudioManager.TryRoute(source, AudioChannel.Effects);
            source.PlayOneShot(clip);
        }

        internal static void UpdateRecyclingPress(int lane, Vector3 position, bool pressing, float elapsed, float duration)
        {
            var audio = instance;
            if (!audio) return;
            var source = audio.recyclingPresses[lane];
            if (!pressing || !CanPlayLiveAudio)
            {
                if (source) source.Stop();
                audio.recyclingPressActive[lane] = false;
                return;
            }
            if (!source)
            {
                var clip=audio.ResolveClip("03_Hydraulic_Press","03_Hydraulic_Press_R2");
                if (!clip) clip = audio.RecyclingClip("03_Hydraulic_Press");
                if (!clip) return;
                source = audio.CreateSpatialSource("Level03_RecyclingPress_" + lane, position, clip, 0.85f, false);
                SharedAudioManager.TryRoute(source, AudioChannel.Effects);
                source.minDistance = 3f;
                source.maxDistance = 18f;
                audio.ApplyCue(source,"03_Hydraulic_Press");
                audio.recyclingPresses[lane] = source;
            }
            source.pitch = source.clip.length / duration * Time.timeScale;
            if (audio.recyclingPressActive[lane]) return;
            source.Play();
            source.timeSamples = Mathf.Clamp(Mathf.FloorToInt(elapsed / duration * source.clip.samples),
                0, source.clip.samples - 1);
            audio.recyclingPressActive[lane] = true;
        }

        internal static void ClearRecyclingAudio(bool preserveImpactTails = false)
        {
            if (instance) instance.StopRecyclingAudio(preserveImpactTails);
        }

        private void StopRecyclingAudio(bool preserveImpactTails = false)
        {
            // Successful demo completion must not cut the final collection hit
            // or restart a factory belt that remains operational.
            // Cancellation, pause, departure and disable always stop everything.
            if (!preserveImpactTails)
            {
                if (conveyor) conveyor.Stop();
                foreach (var source in lowerConveyors)
                    if (source) source.Stop();
                foreach (var source in recyclingImpacts.Values)
                    if (source) source.Stop();
            }
            for (int lane = 0; lane < recyclingPresses.Length; lane++)
            {
                if (recyclingPresses[lane]) recyclingPresses[lane].Stop();
                recyclingPressActive[lane] = false;
            }
        }

        internal static void PlaySharedButton()
        {
            if (CanPlay && !RollingDoorExit.DepartureInProgress)
                SharedAudioManager.PlayButton();
        }

        // R5b: real movement, actual support surface, and separate single-step recordings.
        internal static void UpdateFootsteps(bool grounded,bool wasGrounded,float distance,
            float deltaY,bool jumped,bool crouched,bool sprinting,bool prone,float verticalSpeed,float dt,
            C3PlayerAudioTiming.Surface surface)
        {
            if (!CanPlay) return;
            var a = instance;
            a.lastFootstepUpdate = Time.unscaledTime;
            if (!a.CanPlayFootsteps()) { a.StopFootsteps(); return; }
            if (grounded && distance>.0002f)
                a.foregroundUntil=Mathf.Max(a.foregroundUntil,Time.unscaledTime+.24f);
            var p = a.profile;
            var step = a.playerAudioTiming.Tick(Time.time,dt,grounded,wasGrounded,distance,deltaY,
                jumped,crouched,sprinting,prone,verticalSpeed,
                p?p.walkStride:2.08f,p?p.runStride:2.17f,p?p.crouchStride:1.34f,
                p?p.stairStride:1.55f,p?p.proneStride:.70f,surface,
                p?p.walkMinInterval:.52f,p?p.runMinInterval:.31f,p?p.crouchMinInterval:.67f,
                p?p.stairUpMinInterval:.60f,p?p.stairDownMinInterval:.45f,p?p.proneMinInterval:.67f);
            if (step == C3PlayerAudioTiming.Step.None) return;
            bool metal = surface == C3PlayerAudioTiming.Surface.Metal || surface == C3PlayerAudioTiming.Surface.Stair;
            string kind = step == C3PlayerAudioTiming.Step.Land ? "Land" :
                step == C3PlayerAudioTiming.Step.Prone || step == C3PlayerAudioTiming.Step.Crouch ?
                    (metal ? "MetalCrouch" : "Crouch") :
                metal || step == C3PlayerAudioTiming.Step.Stair ? "Metal" :
                step == C3PlayerAudioTiming.Step.Run ? "Run" : "Walk";
            int count = kind == "Metal" ? 4 : kind == "MetalCrouch" ? 5 : 6;
            string key = a.NextFootstepKey(kind,count);
            // Do not silently play the rejected rhythmic R5a recordings if a new cue is absent.
            var clip = a.ResolveClip(key);
            if (!clip || !a.footsteps || !a.footstepsTail) return;
            // Keep R5a's explicit clip/Play method. Two bounded voices preserve natural tails
            // across the rare metal running overlap; never restart an already-playing clip.
            var source = !a.footsteps.isPlaying ? a.footsteps :
                !a.footstepsTail.isPlaying ? a.footstepsTail : null;
            if (!source) return;
            source.clip = clip;
            source.loop = false;
            source.pitch = 1f;
            a.ApplyCue(source,key);
            source.volume = a.Gain(key,1f) * (prone && step != C3PlayerAudioTiming.Step.Land ? .65f : 1f);
            SharedAudioManager.TryRoute(source,AudioChannel.Effects);
            source.Play();
            var gaitSurface = surface == C3PlayerAudioTiming.Surface.Stair &&
                step != C3PlayerAudioTiming.Step.Stair ? C3PlayerAudioTiming.Surface.Metal : surface;
            a.LogPlayerCueOnce("R5c_Footstep_" + step + "_" + gaitSurface,source);
        }

        private string NextFootstepKey(string kind,int count)
        {
            if (!footstepBags.TryGetValue(kind,out var bag))
                footstepBags.Add(kind,bag = new List<int>(count));
            if (bag.Count == 0)
            {
                for (int i=1;i<=count;i++) bag.Add(i);
                for (int i=bag.Count-1;i>0;i--)
                {
                    int j=footstepRandom.Next(i+1);
                    int v=bag[i]; bag[i]=bag[j]; bag[j]=v;
                }
                if (bag.Count>1 && lastFootstepVariant.TryGetValue(kind,out int previous) && bag[0]==previous)
                {
                    int v=bag[0]; bag[0]=bag[1]; bag[1]=v;
                }
            }
            int next=bag[0];
            bag.RemoveAt(0);
            lastFootstepVariant[kind]=next;
            return "R5b_" + kind + "_" + next;
        }

        private void StopFootsteps()
        {
            if (footsteps && footsteps.isPlaying) footsteps.Stop();
            if (footstepsTail && footstepsTail.isPlaying) footstepsTail.Stop();
            playerAudioTiming.ResetSteps();
        }

        private bool CanPlayFootsteps()
        {
            var input = PlayerInputService.Instance;
            return CanPlayLiveAudio && !C3PuzzleConsole.BlocksGameplayInputThisFrame &&
                !C3CompletionScreen.BlocksGameplayInputThisFrame &&
                (!input || input.Context == PlayerInputContext.Gameplay) &&
                PlayerCursor.LockState == CursorLockMode.Locked &&
                !SDGSaveProgressRuntimeV1.IsRestoringWorld;
        }

        private void LateUpdate()
        {
            if (!OwnScene) return;
            FindDevice();
            FindLevelPlayer();
            ChangeMusic();
            bool foreground = CanPlayLiveAudio && Time.unscaledTime<foregroundUntil;
            foregroundMix=C3PlayerAudioTiming.AdvanceForegroundMix(foregroundMix,foreground,Time.unscaledDeltaTime);
            UpdateAmbience();
            if (!CanPlayLiveAudio)
            {
                StopPickup();
                StopRecyclingAudio();
                StopWeaponAudio();
                if (circuitCurrent) circuitCurrent.Stop();
            }
            bool paused = Time.timeScale <= 0f;
            if (paused != wasPaused)
            {
                wasPaused = paused;
                if (paused) effects.Stop();
                PlaySharedButton();
            }
            if (Time.unscaledTime - lastFootstepUpdate > .20f || !CanPlayFootsteps()) StopFootsteps();
        }

        private void OnDisable()
        {
            StopMusic();
            StopPickup();
            StopFootsteps();
            StopEnvironment();
            StopCircuitAudio();
            StopRecyclingAudio();
            StopWeaponAudio();
        }

        private void OnDestroy()
        {
            SceneManager.activeSceneChanged -= OnActiveSceneChanged;
            if (device) device.Running -= OnRunning;
            foreach (var exit in doors)
                if (exit) exit.InteractionRejected -= OnDoorRejected;
            if (instance == this) instance = null;
        }
    }
}