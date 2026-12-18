using System.Collections;
using UnityEngine;
using UnityEngine.AI;
using Rambler.Combat;
using Rambler.Movement;

namespace Rambler.Testing
{
    //One lane of the animation test scene. Runs its character through a fixed routine, on a loop:
    //walk forward to a low wall and crouch, shoot from it, run to tall cover and shoot round it,
    //move to a third spot and throw a grenade, then start again from the beginning.
    //The character's own AI is switched off; the routine drives it through the same calls the AI uses
    //(Mover, Fighter, CoverUser, GrenadeThrower), so what plays here is what plays in a mission.
    public class AnimTestLane : MonoBehaviour
    {
        [Tooltip("The character in this lane (a prefab instance in the scene).")]
        public GameObject character;
        [Tooltip("Optional: weapon to hold for the test, e.g. a gun for a character whose own weapon is melee. Empty = its own.")]
        public Weapon testWeapon;

        [Header("Weapon cycle")]
        [Tooltip("Weapons to test in turn. Each lap equips the next one (unless held). Empty = just testWeapon / its own.")]
        public Weapon[] testWeapons;
        [Tooltip("Stay on the current weapon lap after lap instead of moving to the next.")]
        public bool holdWeapon;
        [Tooltip("Show the weapon panel (current weapon, step, Prev/Next) on screen. Keys: [ and ] switch weapon, H holds.")]
        public bool showPanel = true;
        [Tooltip("A melee weapon's attack step lasts this long (it has to walk up to the target and swing).")]
        public float meleeTime = 7f;

        int weaponIndex = -1;
        public Weapon CurrentTestWeapon => testWeapons != null && weaponIndex >= 0 && weaponIndex < testWeapons.Length ? testWeapons[weaponIndex] : null;

        [Header("Route")]
        public Transform start;
        public CoverPoint lowCover;
        public Transform target1;
        public CoverPoint highCover;
        public Transform target2;
        public Transform grenadeSpot;
        public Transform grenadeTarget;

        [Header("Run")]
        [Tooltip("End each lap with a run from the grenade spot back to the start (tests the run with the weapon in hand).")]
        public bool runBack = true;
        [Tooltip("Run test only: each lap is just a run out to the grenade spot and back, no cover, shooting or grenade.")]
        public bool runOnly;

        [Header("Timing and pace")]
        [Range(0f, 1f)] public float walkSpeed = 0.4f;
        [Range(0f, 1f)] public float runSpeed = 1f;
        [Range(0f, 1f)] public float moveSpeed = 0.6f;
        public float settleTime = 1.5f;
        public float shootTime = 4f;
        public float afterThrowTime = 3f;
        public float restartPause = 2f;
        [Tooltip("Longest wait for a move to finish before going on anyway.")]
        public float moveTimeout = 15f;

        public string Step { get; private set; } = "waiting";
        public int Loops { get; private set; }

        static readonly string[] brains =
            { "EnemyAI", "GuardSocial", "CompanionBrain", "BehaviorTree", "AIController", "PlayerController" };

        NavMeshAgent agent;
        Mover mover;
        Fighter fighter;
        CoverUser cover;
        GrenadeThrower thrower;

        //Reloading is the AI's job, and the AI is off: refill an empty magazine after a reload-length pause, at any step
        //(a gun emptied at the end of one shooting step otherwise stays empty, replaying the reload, until the next)
        float refillAt = -1f;
        void Update()
        {
            if (fighter == null || character == null || !character.activeInHierarchy) return;
            if (showPanel && HasCycle && weaponIndex >= 0)
            {
                if (Input.GetKeyDown(KeyCode.RightBracket)) StepWeapon(1);
                if (Input.GetKeyDown(KeyCode.LeftBracket)) StepWeapon(-1);
                if (Input.GetKeyDown(KeyCode.H)) holdWeapon = !holdWeapon;
            }
            var gun = fighter.activeWeapon;
            if (gun == null || fighter.weaponConfig == null || fighter.weaponConfig.isMelee) return;
            if (gun.CurClip > 0) refillAt = -1f;
            else if (refillAt < 0f) refillAt = Time.time + 1.6f; //As EnemyAI's reloadTime
            else if (Time.time >= refillAt) { gun.Setup(fighter.weaponConfig, character, -1, 0); refillAt = -1f; }
        }

        IEnumerator Start()
        {
            if (character == null) { Step = "no character"; yield break; }
            //A switched-off character waits here: tick it on (even in play) and it starts the course
            while (!character.activeInHierarchy) { Step = "inactive"; yield return null; }
            Step = "waiting";
            foreach (var mb in character.GetComponents<MonoBehaviour>())
                if (System.Array.IndexOf(brains, mb.GetType().Name) >= 0) mb.enabled = false;

            agent = character.GetComponent<NavMeshAgent>();
            mover = character.GetComponent<Mover>();
            fighter = character.GetComponent<Fighter>();
            cover = character.GetComponent<CoverUser>();
            thrower = character.GetComponent<GrenadeThrower>();
            if (cover != null) cover.AutoSeek = false;

            yield return null; //Let the character's own Start equip its weapon first
            //Mover switches the agent on a moment after it starts: orders before then fail ("only on an active agent")
            while (agent == null || !agent.isActiveAndEnabled || !agent.isOnNavMesh) yield return null;
            if (HasCycle) SelectWeapon(0);
            else if (testWeapon != null && fighter != null) fighter.EquipWeapon(testWeapon);
            if (thrower == null) Debug.Log($"[AnimTest] {character.name} has no GrenadeThrower: the grenade step is skipped.", character);

            //Each lap runs on its own so switching the character off mid-lap (to test characters one at a time) can stop it
            //cleanly; switched back on, it starts again from the start
            while (true)
            {
                lapDone = false;
                var lap = StartCoroutine(RunLap());
                bool aborted = false;
                while (!lapDone)
                {
                    if (!character.activeInHierarchy) { StopCoroutine(lap); aborted = true; break; }
                    yield return null;
                }
                if (aborted)
                {
                    if (fighter != null) fighter.CancelTarget();
                    if (cover != null) cover.Suppressing = false;
                }
                else
                {
                    Loops++;
                    Step = "restarting";
                    yield return new WaitForSeconds(restartPause);
                }
                //Switched off (mid-lap or during the pause): wait to be switched back on, and onto the NavMesh, before the reset
                while (!character.activeInHierarchy) { Step = "inactive"; yield return null; }
                while (!agent.isActiveAndEnabled || !agent.isOnNavMesh) yield return null;
                ResetToStart();
                if (!aborted && HasCycle && !holdWeapon) SelectWeapon(weaponIndex + 1); //Next lap, next weapon
                yield return new WaitForSeconds(0.5f);
            }
        }

        bool lapDone;
        IEnumerator RunLap()
        {
            yield return Routine();
            lapDone = true;
        }

        IEnumerator Routine()
        {
            if (runOnly)
            {
                Step = "R1 run out";
                yield return MoveTo(grenadeSpot.position, runSpeed, false);
                yield return new WaitForSeconds(0.6f);
                Step = "R2 run back";
                yield return MoveTo(start.position, runSpeed, false);
                yield return new WaitForSeconds(0.6f);
                yield break;
            }
            Step = "1 walk to low wall";
            yield return MoveTo(lowCover.transform.position, walkSpeed, true);
            Step = "1 crouched behind low wall";
            yield return new WaitForSeconds(settleTime);

            Step = "2 shoot from low wall";
            yield return Shoot(target1, shootTime);

            Step = "3 run to tall cover";
            yield return MoveTo(highCover.transform.position, runSpeed, true);
            Step = "3 in tall cover";
            yield return new WaitForSeconds(settleTime);

            Step = "4 shoot round tall cover";
            yield return Shoot(target2, shootTime);

            Step = "5 move to grenade spot";
            yield return MoveTo(grenadeSpot.position, moveSpeed, false);
            if (thrower != null)
            {
                Step = "6 throw grenade";
                thrower.Restock(2);
                if (!thrower.Throw(grenadeTarget.position)) Debug.LogWarning($"[AnimTest] {character.name} could not throw.", character);
                while (thrower.IsThrowing) yield return null;
            }
            else Step = "6 (no grenades)";
            yield return new WaitForSeconds(afterThrowTime);
            if (runBack)
            {
                Step = "7 run back to start";
                yield return MoveTo(start.position, runSpeed, false);
            }
        }

        IEnumerator MoveTo(Vector3 point, float speed, bool untilInCover)
        {
            if (cover != null && cover.InCover) cover.Leave();
            mover.MoveTo(point, speed);
            float giveUp = Time.time + moveTimeout;
            yield return null;
            while (Time.time < giveUp)
            {
                if (untilInCover && cover != null && cover.InCover) yield break;
                if (!untilInCover && !agent.pathPending && agent.remainingDistance <= agent.stoppingDistance + 0.15f) break;
                yield return null;
            }
            if (!untilInCover) mover.CancelNav();
        }

        bool HasCycle
        {
            get
            {
                if (testWeapons == null) return false;
                foreach (var w in testWeapons) if (w != null) return true;
                return false;
            }
        }

        //Equips testWeapons[index] (wrapping, skipping empty slots). Safe to call mid-lap: the gun is drawn and the lap goes on.
        public void SelectWeapon(int index)
        {
            if (!HasCycle || fighter == null) return;
            int n = testWeapons.Length;
            for (int i = 0; i < n; i++)
            {
                int k = ((index + i) % n + n) % n;
                if (testWeapons[k] == null) continue;
                weaponIndex = k;
                break;
            }
            var w = testWeapons[weaponIndex];
            if (fighter.weaponConfig != w) fighter.EquipWeapon(w);
            refillAt = -1f;
            Debug.Log($"[AnimTest] {character.name} lap {Loops + 1}: {WeaponName(w)} ({weaponIndex + 1}/{n})", character);
        }

        static string WeaponName(Weapon w) =>
            w == null ? "-" : !string.IsNullOrEmpty(w.GetDisplayName()) ? w.GetDisplayName() : w.name;

        void StepWeapon(int dir)
        {
            if (!HasCycle) return;
            int n = testWeapons.Length;
            int k = weaponIndex;
            for (int i = 0; i < n; i++)
            {
                k = ((k + dir) % n + n) % n;
                if (testWeapons[k] != null) break;
            }
            SelectWeapon(k);
        }

        IEnumerator Shoot(Transform target, float seconds)
        {
            var capsule = target.GetComponentInChildren<CapsuleCollider>();
            if (fighter == null || capsule == null) { yield return new WaitForSeconds(seconds); yield break; }
            if (fighter.weaponConfig != null && fighter.weaponConfig.isMelee)
            {
                //A blade can't be used from cover: leave it, walk up and swing (Fighter closes the distance itself), then come back
                if (cover != null && cover.InCover) cover.Leave();
                fighter.TargetCap = capsule;
                fighter.CombatTarget = target.GetComponentInChildren<CombatTarget>();
                fighter.Attack(capsule.gameObject);
                float stop = Time.time + meleeTime;
                while (Time.time < stop) yield return null;
                fighter.CancelTarget();
                mover.CancelNav();
                yield break;
            }
            if (cover != null) cover.Suppressing = true; //Stay out firing: nothing here to see whether the target is visible
            fighter.TargetCap = capsule;
            fighter.CombatTarget = target.GetComponentInChildren<CombatTarget>(); //Fighter aims at its (leading) position
            fighter.Attack(capsule.gameObject);
            float end = Time.time + seconds;
            while (Time.time < end) yield return null;
            fighter.CancelTarget();
            if (cover != null) cover.Suppressing = false;
        }

        void ResetToStart()
        {
            if (fighter != null) fighter.CancelTarget();
            if (cover != null) { cover.Suppressing = false; cover.Leave(); }
            mover.CancelNav();
            agent.Warp(start.position);
            character.transform.SetPositionAndRotation(start.position, start.rotation);
        }

        GUIStyle panelText;
        void OnGUI()
        {
            if (!showPanel || !HasCycle || character == null || !character.activeInHierarchy) return;
            if (panelText == null) panelText = new GUIStyle(GUI.skin.label) { fontSize = 20, richText = true };
            const float w = 420f, h = 142f;
            const float y = 94f; //Below AnimTestCamera's box
            var r = new Rect(10f, y, w, h);
            GUI.Box(r, GUIContent.none);
            GUI.Box(r, GUIContent.none);
            var cur = CurrentTestWeapon;
            string kind = cur == null ? "" : cur.isMelee ? "melee" : cur.isEMP ? "EMP" : $"set {cur.CoverAnimSet}, {cur.weaponTitle}";
            GUI.Label(new Rect(22f, y + 6f, w - 24f, 30f),
                $"<b>{character.name}: {WeaponName(cur)}</b>  ({weaponIndex + 1}/{testWeapons.Length})", panelText);
            GUI.Label(new Rect(22f, y + 34f, w - 24f, 26f), $"{kind}   lap {Loops + 1}   {(holdWeapon ? "<color=#ffcc44>HELD</color>" : "next lap: next weapon")}", panelText);
            GUI.Label(new Rect(22f, y + 60f, w - 24f, 26f), Step, panelText);
            if (GUI.Button(new Rect(22f, y + 100f, 110f, 34f), "< Prev  [")) StepWeapon(-1);
            if (GUI.Button(new Rect(140f, y + 100f, 110f, 34f), "Next >  ]")) StepWeapon(1);
            if (GUI.Button(new Rect(258f, y + 100f, 140f, 34f), holdWeapon ? "Release  H" : "Hold  H")) holdWeapon = !holdWeapon;
        }

        void OnDrawGizmos()
        {
            if (start == null || lowCover == null || highCover == null || grenadeSpot == null) return;
            Gizmos.color = Color.yellow;
            Gizmos.DrawLine(start.position, lowCover.transform.position);
            Gizmos.DrawLine(lowCover.transform.position, highCover.transform.position);
            Gizmos.DrawLine(highCover.transform.position, grenadeSpot.position);
            if (grenadeTarget != null) { Gizmos.color = Color.red; Gizmos.DrawLine(grenadeSpot.position, grenadeTarget.position); }
        }
    }
}
