using System.Collections.Generic;
using UnityEngine;
using Rambler.Crew.Battle;

namespace Rambler.Ship
{
    //Watches the ship and has its AI tell the player (ShipComms) when:
    //  1. the ship is attacked      (hull falls during a ShipBattle)
    //  2. the ship is boarded       (boarders come aboard, and when they are cleared)
    //  3. fuel runs low             (ShipBattle tactical fuel)
    //  4. oxygen runs low           (any room's air, and life support going down)
    //  5. weapons run low           (a launcher's rounds or drones)
    //A hostile ship AI also speaks: as it raises its alert and when it hands the ship over.
    //Each warning fires once and re-arms when things recover, so the log doesn't fill with repeats.
    //Added at runtime by ShipCommsUI.
    public class ShipCommsMonitor : MonoBehaviour
    {
        [SerializeField] float checkInterval = 0.5f;
        [Tooltip("Seconds between repeat 'taking fire' reports (a crossing of 50% or 25% hull always reports).")]
        [SerializeField] float attackRepeat = 12f;
        [Range(0f, 1f)] [SerializeField] float lowFuel = 0.25f, criticalFuel = 0.1f;
        [SerializeField] float lowOxygen = 50f, criticalOxygen = 25f;
        [Tooltip("A launcher is low at or below this share of its rounds.")]
        [Range(0f, 1f)] [SerializeField] float lowRounds = 0.25f;

        float timer;
        ShipBattle battle;      //The battle the baselines below belong to
        bool battleStarted;
        int lastHull = -1;
        float lastAttackReport = -1f;
        int lastBoarders;
        int fuelStage;          //0 fine, 1 low, 2 critical
        bool lifeSupportDown;
        readonly Dictionary<ShipRoom, int> roomStage = new Dictionary<ShipRoom, int>();
        readonly Dictionary<Launcher, int> launcherStage = new Dictionary<Launcher, int>();

        void OnEnable()
        {
            ShipComms.Clear();
            UnityEngine.SceneManagement.SceneManager.sceneLoaded += OnSceneLoaded;
            ShipAI.AlertChanged += OnAlertChanged;
            ShipAI.ControllerChanged += OnControllerChanged;
        }

        void OnDisable()
        {
            UnityEngine.SceneManagement.SceneManager.sceneLoaded -= OnSceneLoaded;
            ShipAI.AlertChanged -= OnAlertChanged;
            ShipAI.ControllerChanged -= OnControllerChanged;
        }

        //PlayerCore can outlive a level: each level starts with an empty log
        void OnSceneLoaded(UnityEngine.SceneManagement.Scene scene, UnityEngine.SceneManagement.LoadSceneMode mode)
        {
            if (mode != UnityEngine.SceneManagement.LoadSceneMode.Single) return;
            ShipComms.Clear();
            roomStage.Clear();
            battle = null;
            ResetBattle();
        }

        void Update()
        {
            timer += Time.unscaledDeltaTime;
            if (timer < checkInterval) return;
            timer = 0f;
            CheckBattle();
            CheckOxygen();
        }

        // ---------- 1, 2, 3, 5: the ship battle ----------

        void CheckBattle()
        {
            var b = ShipBattle.Instance;
            if (b != battle) { battle = b; ResetBattle(); }
            if (b == null || b.State != BattleState.Fighting) return;

            if (!battleStarted)
            {
                battleStarted = true;
                lastHull = b.Hull;
                lastBoarders = b.BoardersAlive;
                ShipComms.Send("Hostile contact: the " + b.EnemyName + " is closing on us. Crew to stations.", CommsLevel.Warning);
                foreach (var l in b.Launchers) launcherStage[l] = RoundsStage(l);
                return;
            }

            //1. Attacked
            if (b.Hull < lastHull)
            {
                float before = (float)lastHull / Mathf.Max(1, b.MaxHull), now = (float)b.Hull / Mathf.Max(1, b.MaxHull);
                bool crossed = (before > 0.5f && now <= 0.5f) || (before > 0.25f && now <= 0.25f);
                bool first = lastAttackReport < 0f;
                if (first || crossed || Time.timeSinceLevelLoad - lastAttackReport >= attackRepeat)
                {
                    int pct = Mathf.RoundToInt(now * 100f);
                    string text = first ? "We're under attack! The " + b.EnemyName + " has hit us. Hull " + pct + "%."
                                : now <= 0.25f ? "Hull critical: " + pct + "%. We can't take much more."
                                : "Taking fire. Hull " + pct + "%.";
                    ShipComms.Send(text, now <= 0.25f ? CommsLevel.Critical : CommsLevel.Warning);
                    lastAttackReport = Time.timeSinceLevelLoad;
                }
            }
            lastHull = b.Hull;

            //2. Boarded
            int boarders = b.BoardersAlive;
            if (boarders > lastBoarders)
                ShipComms.Send(lastBoarders == 0 ? "We've been boarded! " + Count(boarders, "intruder") + " aboard." : "More boarders: " + Count(boarders, "intruder") + " aboard now.", CommsLevel.Critical);
            else if (boarders == 0 && lastBoarders > 0)
                ShipComms.Send("Boarders cleared. The ship is ours again.", CommsLevel.Info);
            lastBoarders = boarders;

            //3. Fuel
            if (b.HasTacticalMap && b.MaxFuel > 0f)
            {
                float f = b.Fuel / b.MaxFuel;
                int stage = f <= criticalFuel ? 2 : f <= lowFuel ? 1 : 0;
                if (stage > fuelStage)
                    ShipComms.Send(stage == 2 ? "Fuel critical: " + Pct(f) + ". Manoeuvres and the jump drive will fail soon." : "Fuel low: " + Pct(f) + ".", stage == 2 ? CommsLevel.Critical : CommsLevel.Warning);
                //Re-arm only once it has clearly recovered
                if (stage < fuelStage && f > (fuelStage == 2 ? criticalFuel : lowFuel) + 0.05f) fuelStage = stage;
                else if (stage > fuelStage) fuelStage = stage;
            }

            //5. Weapons
            foreach (var l in b.Launchers)
            {
                if (l == null || l.Unlimited) continue;
                int stage = RoundsStage(l);
                launcherStage.TryGetValue(l, out int was);
                if (stage > was)
                {
                    bool drone = ShipBattle.IsDrone(l);
                    if (stage == 2) ShipComms.Send("Out of " + l.name.ToLowerInvariant() + "." + (drone ? "" : " That launcher is dry."), CommsLevel.Critical);
                    else ShipComms.Send(l.name + " running low: " + l.left + " of " + l.rounds + " left.", CommsLevel.Warning);
                }
                launcherStage[l] = stage;
            }

            //4b. Life support (part of Ship Systems in a battle)
            bool down = !b.LifeSupportOnline;
            if (down && !lifeSupportDown) ShipComms.Send("Life support is offline. The air won't last: get Systems working.", CommsLevel.Critical);
            else if (!down && lifeSupportDown) ShipComms.Send("Life support restored.", CommsLevel.Info);
            lifeSupportDown = down;
        }

        int RoundsStage(Launcher l) => l.Unlimited ? 0 : l.left <= 0 ? 2 : l.left <= Mathf.Max(1, Mathf.FloorToInt(l.rounds * lowRounds)) ? 1 : 0;

        void ResetBattle()
        {
            battleStarted = false;
            lastHull = -1;
            lastAttackReport = -1f; //Negative: the first hit gets the 'under attack' report
            lastBoarders = 0;
            fuelStage = 0;
            lifeSupportDown = false;
            launcherStage.Clear();
        }

        // ---------- 4: oxygen, any level with ship rooms ----------

        void CheckOxygen()
        {
            List<string> low = null, critical = null;
            foreach (var room in ShipRoom.All)
            {
                if (room == null) continue;
                float o = room.Oxygen;
                int stage = o < criticalOxygen ? 2 : o < lowOxygen ? 1 : 0;
                roomStage.TryGetValue(room, out int was);
                if (stage > was)
                {
                    string name = string.IsNullOrEmpty(room.roomName) ? room.name : room.roomName;
                    if (stage == 2) (critical ??= new List<string>()).Add(name);
                    else (low ??= new List<string>()).Add(name);
                    roomStage[room] = stage;
                }
                else if (stage < was && o > (was == 2 ? criticalOxygen : lowOxygen) + 15f) roomStage[room] = stage;
            }
            bool hostile = ShipComms.Hostile;
            if (critical != null)
                ShipComms.Send(hostile ? "Atmosphere purged from the " + Join(critical) + ". Breathe while you can."
                                       : "Oxygen critical in the " + Join(critical) + "! Get the crew out or patch it.", CommsLevel.Critical);
            if (low != null)
                ShipComms.Send(hostile ? "Venting the " + Join(low) + "." : "Oxygen low in the " + Join(low) + ".", CommsLevel.Warning);
        }

        // ---------- A hostile ship AI's own voice ----------

        void OnAlertChanged(AlertState state)
        {
            if (!ShipComms.Hostile) return;
            switch (state)
            {
                case AlertState.Suspicious: ShipComms.Send("Movement detected. Who's there?", CommsLevel.Info); break;
                case AlertState.Alert: ShipComms.Send("Intruders confirmed. Sealing the area.", CommsLevel.Warning); break;
                case AlertState.Lockdown: ShipComms.Send("Lockdown. Every door is sealed. Nobody leaves.", CommsLevel.Critical); break;
                case AlertState.Dormant: ShipComms.Send("Sensors clear. Standing down.", CommsLevel.Info); break;
            }
        }

        void OnControllerChanged(ShipFaction faction)
        {
            //In a battle the hand-over happens at the start, before anything worth saying
            if (faction == ShipFaction.Player && ShipBattle.Instance == null)
                ShipComms.Send("Control transferred. Ship systems are yours, captain.", CommsLevel.Info);
        }

        static string Pct(float f) => Mathf.RoundToInt(f * 100f) + "%";
        static string Count(int n, string what) => n + " " + what + (n == 1 ? "" : "s");
        static string Join(List<string> names) =>
            names.Count == 1 ? names[0] : string.Join(", ", names.GetRange(0, names.Count - 1)) + " and " + names[names.Count - 1];
    }
}
