using UnityEngine;

namespace Rambler.Testing
{
    //Animation test scene camera: follows one lane's character at a time.
    //Left / Right arrows (or A / D): previous / next character. 1-4: view angle. O: overview of every lane.
    //Space: pause. - / =: slow down / speed up time.
    //G: game view (on by default) - the in-game top-down camera (CameraManager: world-space offset at a fixed yaw,
    //narrow lens, looking at the character), so animations are judged as the player will see them. Q / E rotate it 45 degrees.
    public class AnimTestCamera : MonoBehaviour
    {
        public AnimTestLane[] lanes;
        public float distance = 6f;
        public float height = 2.2f;
        public float follow = 6f;

        [Header("Game view (as CameraManager in the levels)")]
        public bool gameView = true;
        public float gameDistance = 39.1f;
        public float gameHeight = 46.75f;
        public float gameYaw = 39f;
        public float gameFov = 15.66f;
        public float gameNear = 3.3f;
        public float gameFar = 99.4f;

        [Header("Test view lens (close-up views 1-4, overview)")]
        public float testFov = 50f;
        public float testNear = 0.3f;
        public float testFar = 1000f;

        Camera cam;
        float yawNow;

        int index;
        int view; //0 three-quarter front, 1 side, 2 behind, 3 front
        bool overview;
        float timeScale = 1f;
        bool paused;

        static readonly Vector3[] viewDirs =
        {
            new Vector3(0.7f, 0f, 0.7f), new Vector3(1f, 0f, 0f), new Vector3(0f, 0f, -1f), new Vector3(0f, 0f, 1f)
        };

        void Awake()
        {
            cam = GetComponent<Camera>();
            yawNow = gameYaw;
        }

        void ApplyLens()
        {
            if (cam == null) return;
            bool game = gameView && !overview;
            cam.fieldOfView = game ? gameFov : testFov;
            cam.nearClipPlane = game ? gameNear : testNear;
            cam.farClipPlane = game ? gameFar : testFar;
        }

        void Update()
        {
            if (lanes == null || lanes.Length == 0) return;
            if (Input.GetKeyDown(KeyCode.G)) gameView = !gameView;
            if (Input.GetKeyDown(KeyCode.Q)) gameYaw -= 45f;
            if (Input.GetKeyDown(KeyCode.E)) gameYaw += 45f;
            ApplyLens();
            if (Input.GetKeyDown(KeyCode.RightArrow) || Input.GetKeyDown(KeyCode.D)) Step(1);
            if (Input.GetKeyDown(KeyCode.LeftArrow) || Input.GetKeyDown(KeyCode.A)) Step(-1);
            if (!Live(index)) Step(1); //Followed character was switched off: move to the next active one
            for (int i = 0; i < viewDirs.Length; i++) if (Input.GetKeyDown(KeyCode.Alpha1 + i)) view = i;
            if (Input.GetKeyDown(KeyCode.O)) overview = !overview;
            if (Input.GetKeyDown(KeyCode.Space)) paused = !paused;
            if (Input.GetKeyDown(KeyCode.Minus)) timeScale = Mathf.Max(0.1f, timeScale - 0.1f);
            if (Input.GetKeyDown(KeyCode.Equals)) timeScale = Mathf.Min(2f, timeScale + 0.1f);
            Time.timeScale = paused ? 0f : timeScale;
        }

        //Only characters that are switched on are followed (the obstacle course keeps all but one off)
        bool Live(int i) => lanes[i] != null && lanes[i].isActiveAndEnabled && lanes[i].character != null && lanes[i].character.activeInHierarchy;

        void Step(int dir)
        {
            for (int n = 1; n <= lanes.Length; n++)
            {
                int i = ((index + dir * n) % lanes.Length + lanes.Length) % lanes.Length;
                if (Live(i)) { index = i; return; }
            }
        }

        void LateUpdate()
        {
            if (lanes == null || lanes.Length == 0) return;
            Vector3 pos; Vector3 look;
            if (overview)
            {
                Vector3 a = lanes[0].transform.position, b = lanes[lanes.Length - 1].transform.position;
                look = (a + b) / 2f + Vector3.forward * 10f;
                pos = look + new Vector3(0f, Vector3.Distance(a, b) * 0.6f + 15f, -Vector3.Distance(a, b) * 0.35f - 12f);
            }
            else if (gameView)
            {
                //CameraManager.OffsetForYaw: fixed in the world, not turning with the character; hard look-at on the character
                var c = lanes[index].character;
                if (c == null) return;
                yawNow = Mathf.LerpAngle(yawNow, gameYaw, 1f - Mathf.Exp(-10f * Time.unscaledDeltaTime));
                look = c.transform.position;
                pos = look + Quaternion.Euler(0f, yawNow, 0f) * new Vector3(0f, gameHeight, gameDistance);
            }
            else
            {
                var c = lanes[index].character;
                if (c == null) return;
                Vector3 dir = c.transform.rotation * viewDirs[view];
                look = c.transform.position + Vector3.up * 1.1f;
                pos = look + dir * distance + Vector3.up * (height - 1.1f);
            }
            float k = 1f - Mathf.Exp(-follow * Time.unscaledDeltaTime);
            transform.position = Vector3.Lerp(transform.position, pos, k);
            transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(look - transform.position), k);
        }

        void OnGUI()
        {
            if (lanes == null || lanes.Length == 0) return;
            var lane = lanes[index];
            string name = lane.character != null ? lane.character.name : "-";
            GUI.Box(new Rect(10, 10, 540, 76), "");
            GUI.Label(new Rect(20, 14, 520, 22), $"{index + 1}/{lanes.Length}  {name}   (loop {lane.Loops + 1})");
            GUI.Label(new Rect(20, 34, 520, 22), $"Step: {lane.Step}");
            GUI.Label(new Rect(20, 54, 520, 22), $"←/→ char  G {(gameView ? "game" : "test")} view  Q/E turn  1-4 view  O overview  Space pause  -/= speed {timeScale:0.0}x");
        }
    }
}
