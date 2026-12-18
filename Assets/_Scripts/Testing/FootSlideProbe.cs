using UnityEngine;

namespace Rambler.Testing
{
    //Test tool: measures foot sliding on a humanoid. Each frame, after animation and IK, a foot that is down (within
    //plantHeight of the lowest point the feet reach) should not move across the ground; its horizontal speed is the slide.
    //Reports the average planted-foot speed and the body's ground speed over the last `window` seconds.
    [DefaultExecutionOrder(1000)]
    public class FootSlideProbe : MonoBehaviour
    {
        public float plantHeight = 0.06f;
        public float window = 1.5f;

        /// <summary>Average horizontal speed (m/s) of feet while planted, over the window.</summary>
        public float PlantedSlide { get; private set; }
        /// <summary>Average ground speed (m/s) of the character over the window.</summary>
        public float GroundSpeed { get; private set; }
        /// <summary>PlantedSlide / GroundSpeed: 0 = feet stay put, 1 = feet move with the body (skating).</summary>
        public float SlideShare => GroundSpeed > 0.1f ? PlantedSlide / GroundSpeed : 0f;

        Animator anim;
        Transform[] feet;
        Vector3[] last;
        float[] floor;
        Vector3 lastBody;
        float slideSum, slideTime, groundSum, groundTime;

        void Start()
        {
            anim = GetComponentInChildren<Animator>();
            if (anim == null || !anim.isHuman) { enabled = false; return; }
            feet = new[] { anim.GetBoneTransform(HumanBodyBones.LeftToes) ?? anim.GetBoneTransform(HumanBodyBones.LeftFoot),
                           anim.GetBoneTransform(HumanBodyBones.RightToes) ?? anim.GetBoneTransform(HumanBodyBones.RightFoot) };
            last = new Vector3[feet.Length];
            floor = new float[feet.Length];
            for (int i = 0; i < feet.Length; i++) { last[i] = feet[i].position; floor[i] = feet[i].position.y - transform.position.y; }
            lastBody = transform.position;
        }

        void LateUpdate()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f) return;
            //Decay old samples so the averages cover about `window` seconds
            float keep = Mathf.Exp(-dt / Mathf.Max(0.1f, window));
            slideSum *= keep; slideTime *= keep; groundSum *= keep; groundTime *= keep;

            Vector3 body = transform.position; Vector3 bd = body - lastBody; bd.y = 0f;
            groundSum += bd.magnitude; groundTime += dt; lastBody = body;

            for (int i = 0; i < feet.Length; i++)
            {
                Vector3 p = feet[i].position;
                float h = p.y - body.y;
                floor[i] = Mathf.Min(floor[i] + dt * 0.05f, h); //The lowest this foot gets, creeping up slowly
                Vector3 d = p - last[i]; d.y = 0f;
                if (h < floor[i] + plantHeight) { slideSum += d.magnitude; slideTime += dt; }
                last[i] = p;
            }
            PlantedSlide = slideTime > 0f ? slideSum / slideTime : 0f;
            GroundSpeed = groundTime > 0f ? groundSum / groundTime : 0f;
        }
    }
}
