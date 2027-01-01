using System.Collections;
using UnityEngine;

namespace C3TreasurePuzzle
{
    // Startup lighting/audio only. Phase 2's line is the material/cycle authority.
    public sealed class C3FactoryPresentation : MonoBehaviour
    {
        [SerializeField] private C3DeviceState device;
        [SerializeField] private Transform sortingLine;
        [SerializeField, Min(.1f)] private float lightRestoreSeconds=2f;
        [SerializeField, Min(.1f)] private float motorStartSeconds=1f;
        [SerializeField] private Light[] factoryLights;
        private float[] lightLevels;
        private Light faultLight;
        private float faultIntensity;
        private Coroutine startup;
        internal bool MotorStarted => motorActive && isActiveAndEnabled;
        private bool motorActive;
        private C3RecyclingLine line;
        public bool MotorActive => line && line.IsOperational;
        public int CompletedCycles => line?line.ProcessedBatches:0;
        public int CurrentWasteKind => line?line.LastCompletedLegacyKind:0;

        private void Awake()
        {
            if (!device) device=GetComponent<C3DeviceState>();
            if (!sortingLine) { GameObject old=GameObject.Find("WasteSortingLine"); if (old) sortingLine=old.transform; }
            if (factoryLights==null || factoryLights.Length==0)
            {
                string[] names={"Warm_EntrySafety","Warm_WestService","Warm_CentralReactor","Warm_EastService","Warm_UpperWalkway"};
                factoryLights=new Light[names.Length];
                for (int i=0;i<names.Length;i++) { GameObject g=GameObject.Find(names[i]); if (g) factoryLights[i]=g.GetComponent<Light>(); }
            }
            lightLevels=new float[factoryLights.Length];
            for (int i=0;i<factoryLights.Length;i++) if (factoryLights[i])
            { lightLevels[i]=factoryLights[i].intensity; factoryLights[i].intensity*=.45f; }
            GameObject fault=GameObject.Find("Red_EntryFault");
            if (fault) faultLight=fault.GetComponent<Light>();
            if (faultLight) faultIntensity=faultLight.intensity;
            if (!GetComponent<EcoFactoryWorkshop>()) gameObject.AddComponent<EcoFactoryWorkshop>();
            if (!GetComponent<C3ReferenceFactoryEnvironment>()) gameObject.AddComponent<C3ReferenceFactoryEnvironment>();
            if (!GetComponent<C3RecyclingLineGeometry>()) gameObject.AddComponent<C3RecyclingLineGeometry>();
            line=GetComponent<C3RecyclingLine>();
            if (!line) line=gameObject.AddComponent<C3RecyclingLine>();
            if (!GetComponent<C3V3Circulation>()) gameObject.AddComponent<C3V3Circulation>();
            if (!GetComponent<C3WorkstationVisualUpgrade>()) gameObject.AddComponent<C3WorkstationVisualUpgrade>();
        }

        private void OnEnable()
        {
            if (!device) return;
            device.Activated += BeginStartup;
            if (device.FactoryState == C3FactoryState.Starting && startup == null) BeginStartup();
            if (motorActive || device.FactoryState >= C3FactoryState.Running) StartMotor();
        }
        private void OnDisable()
        {
            if (device) device.Activated -= BeginStartup;
            if (startup != null) StopCoroutine(startup);
            startup = null;
        }

        private void BeginStartup()
        {
            if (startup == null) startup = StartCoroutine(StartupSequence());
        }

        private void LateUpdate()
        {
            // Save restoration can set the factory phase without replaying activation.
            if (!motorActive && device && device.FactoryState >= C3FactoryState.Running) StartMotor();
        }

        private void StartMotor()
        {
            motorActive = true;
        }

        private IEnumerator StartupSequence()
        {
            float elapsed = 0f;
            while (elapsed < lightRestoreSeconds)
            {
                elapsed += Time.deltaTime;
                float progress = Mathf.Clamp01(elapsed / lightRestoreSeconds);
                if (faultLight) faultLight.intensity = faultIntensity * (1f - progress);
                for (int i = 0; i < factoryLights.Length; i++)
                {
                    if (!factoryLights[i]) continue;
                    float local = Mathf.Clamp01(progress * 1.8f - i * 0.16f);
                    factoryLights[i].intensity = lightLevels[i] * Mathf.Lerp(0.45f, 1f, local);
                }
                yield return null;
            }
            for (int i = 0; i < factoryLights.Length; i++)
                if (factoryLights[i]) factoryLights[i].intensity = lightLevels[i];
            StartMotor();
            yield return new WaitForSeconds(motorStartSeconds);
            device.NotifyStartupFinished();
            startup = null;
        }

    }
}
