using System.Collections.Generic;
using UnityEngine;

namespace Rambler.Crew.Battle
{
    //The ship's systems, each on its own breaker
    public enum ShipSystem { Weapons, Drones, Shields, Navigation, Systems }
    public enum BreakerState { On, Off, Tripped, Resetting }

    //Breakers (the ShipBattle partial). The reactor's pips are still shared out at Engines; each system also sits
    //behind its own breaker, switched on the Ship Systems screen's Power panel.
    //  Off (switched by hand) or Tripped (a hit can trip one): the system does nothing, though its pips stay put.
    //  A tripped breaker has to be reset: from the Systems screen, or by crew running the Systems station.
    //    Resetting takes a few seconds; switching one off and on again is instant.
    //  Weapons, Navigation and Systems are the stations; Shields is the generator; Drones is the drone control link.
    public partial class ShipBattle
    {
        [Header("Breakers")]
        [Tooltip("Chance a hit on the hull trips one of the breakers that's on.")]
        [Range(0f, 1f)] [SerializeField] float breakerTripChance = 0.15f;
        [Tooltip("Seconds to reset a tripped breaker.")]
        [SerializeField] float breakerResetSeconds = 4f;

        public static readonly ShipSystem[] AllSystems = { ShipSystem.Weapons, ShipSystem.Drones, ShipSystem.Shields, ShipSystem.Navigation, ShipSystem.Systems };

        readonly Dictionary<ShipSystem, BreakerState> breakers = new Dictionary<ShipSystem, BreakerState>();
        readonly Dictionary<ShipSystem, float> resetLeft = new Dictionary<ShipSystem, float>();

        public BreakerState Breaker(ShipSystem s) => breakers.TryGetValue(s, out var b) ? b : BreakerState.On;
        public bool IsOn(ShipSystem s) => Breaker(s) == BreakerState.On;
        public float ResetLeft(ShipSystem s) => resetLeft.TryGetValue(s, out float t) ? t : 0f;
        public float BreakerResetSeconds => breakerResetSeconds;

        //The breaker a station's console sits behind (Engines has none: it's the reactor)
        public static ShipSystem? SystemOf(Station s)
        {
            switch (s)
            {
                case Station.Weapons: return ShipSystem.Weapons;
                case Station.Navigation: return ShipSystem.Navigation;
                case Station.Systems: return ShipSystem.Systems;
                default: return null;
            }
        }

        bool StationPowered(Station s) { var sys = SystemOf(s); return !sys.HasValue || IsOn(sys.Value); }

        public static string SystemName(ShipSystem s) => s == ShipSystem.Systems ? "Ship Systems" : s.ToString();

        //What the system runs, for the Power panel
        public static string SystemRole(ShipSystem s)
        {
            switch (s)
            {
                case ShipSystem.Weapons: return "guns and launchers";
                case ShipSystem.Drones: return "drone control";
                case ShipSystem.Shields: return "shield generator";
                case ShipSystem.Navigation: return "helm and jump drive";
                default: return "doors, air, shield charging";
            }
        }

        void BreakersStart()
        {
            breakers.Clear();
            resetLeft.Clear();
            foreach (var s in AllSystems) breakers[s] = BreakerState.On;
        }

        //Flip a breaker by hand: on goes off, off goes on, tripped starts resetting
        public bool ToggleBreaker(ShipSystem s)
        {
            if (State != BattleState.Fighting) return false;
            switch (Breaker(s))
            {
                case BreakerState.On: breakers[s] = BreakerState.Off; Log(SystemName(s) + " switched off."); break;
                case BreakerState.Off: breakers[s] = BreakerState.On; Log(SystemName(s) + " switched on."); break;
                case BreakerState.Tripped: StartReset(s); break;
                default: return false;
            }
            Changed?.Invoke();
            return true;
        }

        void StartReset(ShipSystem s)
        {
            breakers[s] = BreakerState.Resetting;
            resetLeft[s] = breakerResetSeconds;
            Log("Resetting the " + SystemName(s) + " breaker.");
        }

        //A hit can trip one of the breakers that's on
        string TripBreakerFromHit()
        {
            if (Random.value >= breakerTripChance) return "";
            var on = new List<ShipSystem>();
            foreach (var s in AllSystems) if (IsOn(s)) on.Add(s);
            if (on.Count == 0) return "";
            var pick = on[Random.Range(0, on.Count)];
            breakers[pick] = BreakerState.Tripped;
            return " The " + SystemName(pick) + " breaker tripped!";
        }

        void BreakersUpdate(float dt)
        {
            foreach (var s in AllSystems)
            {
                if (Breaker(s) != BreakerState.Resetting) continue;
                float left = ResetLeft(s) - dt;
                if (left > 0f) { resetLeft[s] = left; continue; }
                resetLeft.Remove(s);
                breakers[s] = BreakerState.On;
                Log(SystemName(s) + " back on.");
                Changed?.Invoke();
            }
        }

        //Crew running Ship Systems reset anything that's tripped (never what you've switched off)
        void ThinkBreakers()
        {
            foreach (var s in AllSystems) if (Breaker(s) == BreakerState.Tripped) { StartReset(s); return; }
        }

        //"switched off" / "breaker tripped" / "resetting 3s", or null when it's on
        public string BreakerNote(ShipSystem s)
        {
            switch (Breaker(s))
            {
                case BreakerState.Off: return "switched off";
                case BreakerState.Tripped: return "breaker tripped";
                case BreakerState.Resetting: return "resetting " + Mathf.CeilToInt(ResetLeft(s)) + "s";
                default: return null;
            }
        }
    }
}
