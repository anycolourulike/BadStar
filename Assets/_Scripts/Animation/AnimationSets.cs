using System;
using UnityEngine;

namespace Rambler.Anim
{
    /// <summary>One clip as a state plays it: its own playback speed and whether it is mirrored.</summary>
    [Serializable]
    public struct AnimClip
    {
        public AnimationClip clip;
        [Tooltip("Playback speed of this clip (1 = as authored).")]
        public float speed;
        [Tooltip("Played mirrored left-right (needs a mirrored copy under Animancer).")]
        public bool mirror;

        public bool IsSet => clip != null;
        public static AnimClip Of(AnimationClip c, float speed = 1f, bool mirror = false) => new AnimClip { clip = c, speed = speed, mirror = mirror };
    }

    /// <summary>Clips blended by one value (ground speed for idle / walk / run).</summary>
    [Serializable]
    public class LinearMix
    {
        public AnimClip[] clips = new AnimClip[0];
        public float[] thresholds = new float[0];
        public bool IsSet => clips != null && clips.Length > 0;
    }

    /// <summary>Clips blended by a direction and speed (x right, y forward), freeform directional.</summary>
    [Serializable]
    public class DirectionalMix
    {
        public AnimClip[] clips = new AnimClip[0];
        public Vector2[] positions = new Vector2[0];
        public bool IsSet => clips != null && clips.Length > 0;
    }

    /// <summary>A one-off: how it fades in, plays and hands back.</summary>
    [Serializable]
    public class ActionClip
    {
        public AnimClip anim;
        [Tooltip("Seconds to fade in.")]
        public float fadeIn = 0.25f;
        [Tooltip("Normalized time it hands back to locomotion (0 = it holds until something else plays, e.g. deaths).")]
        public float exitTime = 0.9f;
        [Tooltip("Seconds to fade back out.")]
        public float fadeOut = 0.25f;
        public bool footIK;
        public bool IsSet => anim.IsSet;
    }
}
