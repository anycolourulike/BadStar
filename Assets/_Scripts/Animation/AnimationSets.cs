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

    /// <summary>One cut of a blade, full body: a stretch of a clip (several cuts can share one combo clip).
    /// Times are seconds into the clip as authored; anim.speed scales them.</summary>
    [Serializable]
    public class SwingClip
    {
        public AnimClip anim;
        [Tooltip("Seconds into the clip the cut starts (its wind-up).")]
        public float start;
        [Tooltip("Seconds into the clip the blade strikes: the hit lands (Fighter.MeleeEvent), unless the clip has its own MeleeEvent.")]
        public float hit = 0.5f;
        [Tooltip("Seconds into the clip the cut is done: it hands back, or the next cut follows on.")]
        public float end = 1f;
        [Tooltip("Seconds to fade in.")]
        public float fadeIn = 0.1f;
        [Tooltip("Seconds to fade back out.")]
        public float fadeOut = 0.2f;
        public bool IsSet => anim.IsSet;
    }

    /// <summary>Drawing a gun, on the upper body: the hand reaches the holster (the old gun goes, the new one appears),
    /// then brings the gun up to aim. Times are seconds into the clip as authored; anim.speed scales them.</summary>
    [Serializable]
    public class DrawClip
    {
        public AnimClip anim;
        [Tooltip("Seconds into the clip the draw starts (skips a still lead-in).")]
        public float start;
        [Tooltip("Seconds into the clip the hand is at the holster: the old gun goes, the new one appears.")]
        public float grab = 0.5f;
        [Tooltip("Seconds into the clip the gun is up: the overlay fades out and firing may start.")]
        public float ready = 1.5f;
        [Tooltip("Seconds the overlay fades in (from whatever the arms were doing).")]
        public float fadeIn = 0.15f;
        [Tooltip("Seconds the overlay fades out at the ready time.")]
        public float fadeOut = 0.2f;
        public bool IsSet => anim.IsSet;
        float Speed => anim.speed > 0.01f ? anim.speed : 1f;
        /// <summary>Real seconds from the start of the draw to the hand reaching the holster.</summary>
        public float GrabDelay => Mathf.Max(0f, grab - start) / Speed;
        /// <summary>Real seconds from the start of the draw until the overlay has faded and the gun is ready.</summary>
        public float ReadyDelay => Mathf.Max(0f, ready - start) / Speed + fadeOut;
    }
}
