using System;
using System.Collections.Generic;
using UnityEngine;

namespace C3TreasurePuzzle
{
    [CreateAssetMenu(menuName = "Level03/Audio Mix Profile", fileName = "Level03AudioProfile_R5")]
    public sealed class C3AudioProfile : ScriptableObject
    {
        [Serializable]
        public sealed class Cue
        {
            public string id;
            public AudioClip clip;
            [Range(0,1)] public float volume = 1f;
            [Range(0,1)] public float spatialBlend;
            [Min(.1f)] public float minDistance=1f;
            [Min(.1f)] public float maxDistance=20f;
            public AudioRolloffMode rolloff=AudioRolloffMode.Linear;
            [Range(0,256)] public int priority=128;
        }
        public List<Cue> cues = new List<Cue>();
        [Min(.05f)] public float ambienceFadeSeconds=1.75f;
        [Min(.05f)] public float conveyorFadeSeconds=1.1f;
        [Min(.05f)] public float walkStride=2.08f;
        [Min(.05f)] public float runStride=2.17f;
        [Min(.05f)] public float crouchStride=1.34f;
        [Min(.05f)] public float stairStride=1.55f;
        [Min(.05f)] public float proneStride=.70f;
        [Min(.05f)] public float walkMinInterval=.52f;
        [Min(.05f)] public float runMinInterval=.31f;
        [Min(.05f)] public float crouchMinInterval=.67f;
        [Min(.05f)] public float stairUpMinInterval=.60f;
        [Min(.05f)] public float stairDownMinInterval=.45f;
        [Min(.05f)] public float proneMinInterval=.67f;
    }
}
