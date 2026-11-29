using System.Collections.Generic;
using UnityEngine;

namespace Rambler.Crew.Battle
{
    //Drones (the ShipBattle partial). A drone bay is a weapon mount holding three drones a battle; launching one takes
    //a moment's reload, and only one from each bay is out at a time. Both need Weapons skill 6.
    //  Attack drone: flies out and circles the enemy, firing a small shot every couple of seconds at the target it was
    //    launched at. Shields stop its shots like a laser's, so it strips layers and keeps them down for the rest.
    //  Defence drone: circles us and shoots down incoming rockets near the ship.
    //A drone runs for its time and is then spent. It can't be shot down, but it goes idle (and its clock stops) while
    //the Weapons station is damaged, unpowered or unmanned.
    public partial class ShipBattle
    {
        [Header("Drones")]
        [SerializeField] float attackDroneSeconds = 30f;
        [SerializeField] float attackDroneInterval = 2f;
        [SerializeField] float defenceDroneSeconds = 40f;
        [SerializeField] float defenceDroneInterval = 3f;
        [Tooltip("How close to us (map units) an incoming rocket must be for a defence drone to shoot at it.")]
        [SerializeField] float defenceDroneReach = 170f;

        class Drone
        {
            public Launcher bay;
            public EnemyTarget target;
            public float left, cool;
            public TacticalDrone view;
        }

        readonly List<Drone> drones = new List<Drone>();

        public float AttackDroneSeconds => attackDroneSeconds;
        public float DefenceDroneSeconds => defenceDroneSeconds;
        public static bool IsDrone(Launcher l) => l != null && (l.kind == WeaponKind.AttackDrone || l.kind == WeaponKind.DefenceDrone);
        public bool DroneOut(Launcher l) => drones.Exists(d => d.bay == l);
        public float DroneLeft(Launcher l) { var d = drones.Find(x => x.bay == l); return d != null ? d.left : 0f; }
        public bool DronesWorking => IsOn(ShipSystem.Drones) && Effect(Station.Weapons) > 0f;

        //Chance a defence drone shot brings a rocket down
        public float DefenceChance(Launcher l) => Mathf.Clamp(l.accuracy + skillAccuracy * GunnerSkill, 0.05f, 0.95f);

        void LaunchDrone(Launcher l, EnemyTarget target)
        {
            bool attack = l.kind == WeaponKind.AttackDrone;
            var d = new Drone { bay = l, target = target, left = attack ? attackDroneSeconds : defenceDroneSeconds, cool = 1.5f };
            if (HasTacticalMap)
                d.view = TacticalDrone.Launch(space.transform, PlayerShip.Position, attack ? EnemyShip.transform : PlayerShip.transform,
                                              attack ? 70f : 55f, attack ? new Color(1f, 0.75f, 0.3f) : new Color(0.4f, 1f, 0.55f));
            drones.Add(d);
            string what = target == EnemyTarget.Hull ? "hull" : target.ToString().ToLowerInvariant();
            Log(attack ? "Attack drone launched at the " + enemyName + "'s " + what + "." : "Defence drone launched: it's guarding the ship.");
        }

        void DronesUpdate(float dt)
        {
            bool on = DronesWorking && State == BattleState.Fighting;
            for (int i = drones.Count - 1; i >= 0; i--)
            {
                var d = drones[i];
                if (d.view != null) d.view.SetWorking(on);
                if (!on) continue;
                if ((d.left -= dt) <= 0f)
                {
                    Log(d.bay.name + " spent" + (d.bay.left > 0 ? " (" + d.bay.left + " left in the bay)." : "."));
                    if (d.view != null) d.view.Expire();
                    drones.RemoveAt(i);
                    continue;
                }
                if ((d.cool -= dt) > 0f) continue;
                if (d.bay.kind == WeaponKind.AttackDrone) { DroneShot(d); d.cool = attackDroneInterval; }
                else if (DefenceShot(d)) d.cool = defenceDroneInterval;
            }
        }

        //A chip shot from close in: no range penalty, through whatever shields they have
        void DroneShot(Drone d)
        {
            var target = Scanned ? d.target : EnemyTarget.Hull;
            var l = d.bay;
            var shot = new Shot
            {
                hit = Random.value < Chance(l, target), kind = l.kind, shields = l.shields, target = target, quiet = true,
                damage = Mathf.Max(1, Mathf.RoundToInt(l.damage * firepower / 70f)),
            };
            if (HasTacticalMap && d.view != null)
            {
                Vector3 from = d.view.transform.position, to = EnemyShip.Position;
                if (!shot.hit) to += Vector3.Cross(Vector3.up, (to - from).normalized) * Random.Range(22f, 34f) * (Random.value < 0.5f ? -1f : 1f);
                TacticalBeam.Fire(space.transform, from, to, new Color(1f, 0.8f, 0.35f, 1f), 2.2f, 0.25f, false);
            }
            Resolve(shot);
        }

        //Shoots at the nearest rocket coming at us, if one is close enough. False when there was nothing to shoot.
        bool DefenceShot(Drone d)
        {
            if (!HasTacticalMap) return false;
            TacticalMissile pick = null;
            float best = defenceDroneReach;
            foreach (var m in incoming)
            {
                if (m == null || !(m.Payload is Shot s) || s.downed) continue;
                float dist = Vector3.Distance(m.transform.position, PlayerShip.Position);
                if (dist < best) { best = dist; pick = m; }
            }
            if (pick == null) return false;
            bool hit = Random.value < DefenceChance(d.bay);
            Vector3 from = d.view != null ? d.view.transform.position : PlayerShip.Position, to = pick.transform.position;
            if (!hit) to += Vector3.Cross(Vector3.up, (to - from).normalized) * Random.Range(10f, 18f);
            TacticalBeam.Fire(space.transform, from, to, new Color(0.45f, 1f, 0.6f, 1f), 2.2f, 0.25f, false);
            if (hit)
            {
                ((Shot)pick.Payload).downed = true;
                pick.MissileContact(); //Blows up where it is; arriving does nothing now
                Log("<color=#59CC73>Defence drone shot down a rocket!</color>");
            }
            else Log("Defence drone missed a rocket.");
            return true;
        }
    }
}
