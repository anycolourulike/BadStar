using System;
using System.Collections.Generic;
using UnityEngine;
using Random = UnityEngine.Random;

namespace Rambler.Crew.Battle
{
    public enum WeaponKind { Missile, Rocket, Laser, RailGun, Emp, AttackDrone, DefenceDrone }
    //What a weapon does to shields: stopped by a layer, goes through, breaks a layer and still hits, or drains them all
    public enum ShieldEffect { Blocked, Pierces, Breaks, Drains }

    //One of the ship's weapons: its ammunition, reload and how well it hits
    [Serializable]
    public class Launcher
    {
        public WeaponKind kind = WeaponKind.Missile;
        public string name = "Missiles";
        public int rounds = 8;
        [Tooltip("Projectiles per shot (a rocket salvo fires several).")]
        public int salvo = 1;
        [Tooltip("Seconds to reload at 100% Weapons.")]
        public float reloadSeconds = 10f;
        [Tooltip("Damage per projectile at firepower 70 (the Shearwater).")]
        public int damage = 45;
        [Range(0f, 1f)] public float accuracy = 0.85f;
        [Tooltip("Hit chance lost against a target at full speed.")]
        [Range(0f, 1f)] public float speedPenalty = 0.25f;
        [Tooltip("Weapons skill (trait included) needed to use it.")]
        public int minSkill = 0;
        public ShieldEffect shields = ShieldEffect.Pierces;
        [Tooltip("Hits at once (a beam or slug) instead of flying across the map.")]
        public bool instant;
        [Tooltip("No hit chance lost to range, and reaches 40% further.")]
        public bool longRange;

        [NonSerialized] public float charge;
        [NonSerialized] public int left;
        public bool Charged => charge >= 1f;
        //Rounds 0 = never runs out (the laser runs on power)
        public bool Unlimited => rounds <= 0;
        public bool HasAmmo => Unlimited || left > 0;
        public string AmmoText => Unlimited ? "no ammo needed" : left + " / " + rounds;
        public Launcher Copy() => (Launcher)MemberwiseClone();
    }

    //A part of the enemy ship you can aim at on the target picture
    [Serializable]
    public class EnemyRoom
    {
        public string name = "Engines";
        public EnemyTarget system = EnemyTarget.Engines;
        [Tooltip("Where it is on the target picture (0-1, nose to the right).")]
        public Rect area = new Rect(0f, 0f, 0.25f, 1f);
        [Tooltip("Weapons skill (trait included) needed to aim at it.")]
        public int minSkill = 3;
    }

    //The ship-to-ship fight on the tactical map (the ShipBattle partial). Both ships are lights moving over the Titan
    //surface: Navigation flies us (ShipBattleNavigation; faster = harder to hit, more fuel), the enemy circles the other
    //way. The Weapons station scans the enemy (its rooms and systems show on the target picture once scanned), then
    //fires missiles and rockets at the hull or at a room. Each shot's chance falls with the target's speed and range
    //and rises with the gunner's skill; aiming at a room is harder than the hull, and an unscanned ship can only be hit
    //in the hull. A better gunner can pick out more rooms. Projectiles fly on the map (Missile and Rocket Behavior)
    //and hit or miss when they arrive. The enemy's volleys fly at us the same way. Fuel is burnt by speed; a good
    //engineer at Engines makes it go further; out of fuel, the ship drifts.
    public partial class ShipBattle
    {
        //A projectile in flight and what it does when it arrives
        class Shot
        {
            public bool incoming;
            public bool hit;
            public WeaponKind kind;
            //What the enemy's shields do to it
            public ShieldEffect shields;
            public int damage;
            public EnemyTarget target;
            //Shot down on the way in by a defence drone: nothing happens when it arrives
            public bool downed;
            //A drone's chip shot: a miss isn't worth a line in the log
            public bool quiet;
        }

        [Header("Weapons (tactical map)")]
        [Tooltip("Every weapon's numbers; a ship's loadout (built-in weapons and weapon parts) picks from these.")]
        [SerializeField] Launcher[] weaponCatalogue = DefaultCatalogue();

        //Rounds on a drone bay are drones; a launched drone works for a while on its own (ShipBattleDrones)
        static Launcher[] DefaultCatalogue() => new[]
        {
            new Launcher { kind = WeaponKind.Missile, name = "Missiles", rounds = 8, salvo = 1, reloadSeconds = 10f, damage = 45, accuracy = 0.85f, speedPenalty = 0.25f, shields = ShieldEffect.Pierces },
            new Launcher { kind = WeaponKind.Rocket, name = "Rockets", rounds = 24, salvo = 3, reloadSeconds = 6f, damage = 14, accuracy = 0.72f, speedPenalty = 0.4f, shields = ShieldEffect.Blocked },
            new Launcher { kind = WeaponKind.Laser, name = "Laser", rounds = 0, salvo = 2, reloadSeconds = 5f, damage = 12, accuracy = 0.8f, speedPenalty = 0.1f, minSkill = 2, shields = ShieldEffect.Blocked, instant = true },
            new Launcher { kind = WeaponKind.RailGun, name = "Rail gun", rounds = 6, salvo = 1, reloadSeconds = 15f, damage = 60, accuracy = 0.9f, speedPenalty = 0.7f, minSkill = 5, shields = ShieldEffect.Breaks, instant = true, longRange = true },
            new Launcher { kind = WeaponKind.Emp, name = "EMP", rounds = 4, salvo = 1, reloadSeconds = 12f, damage = 0, accuracy = 0.8f, speedPenalty = 0.3f, minSkill = 4, shields = ShieldEffect.Drains, instant = true },
            new Launcher { kind = WeaponKind.AttackDrone, name = "Attack drone", rounds = 3, salvo = 1, reloadSeconds = 8f, damage = 6, accuracy = 0.75f, speedPenalty = 0.3f, minSkill = 6, shields = ShieldEffect.Blocked, longRange = true },
            new Launcher { kind = WeaponKind.DefenceDrone, name = "Defence drone", rounds = 3, salvo = 1, reloadSeconds = 8f, damage = 0, accuracy = 0.6f, speedPenalty = 0f, minSkill = 6, shields = ShieldEffect.Blocked, longRange = true },
        };
        [Tooltip("The loadout when the battle runs without a Company ship (testing from the scene).")]
        [SerializeField] ShipWeapon[] fallbackWeapons = { ShipWeapon.Missiles, ShipWeapon.Rockets, ShipWeapon.Laser, ShipWeapon.AttackDrone, ShipWeapon.DefenceDrone };
        [Tooltip("Seconds an EMP knocks the targeted system out.")]
        [SerializeField] float empKnockout = 12f;
        [SerializeField] float scanSeconds = 6f;
        [Tooltip("Map units; beyond this nothing can be fired.")]
        [SerializeField] float weaponRange = 700f;
        [Tooltip("Hit chance each point of the gunner's skill adds.")]
        [SerializeField] float skillAccuracy = 0.025f;
        [Tooltip("Hit chance lost aiming at a room instead of the hull.")]
        [SerializeField] float roomAimPenalty = 0.1f;
        [Tooltip("Hit chance lost before the target is scanned.")]
        [SerializeField] float unscannedPenalty = 0.15f;
        [SerializeField] EnemyRoom[] enemyRooms =
        {
            new EnemyRoom { name = "Engines", system = EnemyTarget.Engines, area = new Rect(0f, 0.15f, 0.24f, 0.7f), minSkill = 3 },
            new EnemyRoom { name = "Hold", system = EnemyTarget.Hull, area = new Rect(0.24f, 0.1f, 0.16f, 0.8f), minSkill = 0 },
            new EnemyRoom { name = "Shields", system = EnemyTarget.Shields, area = new Rect(0.4f, 0.1f, 0.16f, 0.8f), minSkill = 4 },
            new EnemyRoom { name = "Weapons", system = EnemyTarget.Weapons, area = new Rect(0.56f, 0.1f, 0.22f, 0.8f), minSkill = 3 },
            new EnemyRoom { name = "Bridge", system = EnemyTarget.Bridge, area = new Rect(0.78f, 0.2f, 0.22f, 0.6f), minSkill = 6 },
        };

        [Header("Movement and fuel")]
        [Tooltip("Distance Navigation keeps from the enemy (map units).")]
        [SerializeField] float playerRange = 320f;
        [SerializeField] float enemyRange = 260f;
        [SerializeField] float maxFuel = 100f;
        [Tooltip("Fuel used a second at full speed, with Engines at 100%.")]
        [SerializeField] float fuelBurn = 0.12f;

        TacticalSpace space;
        readonly List<Launcher> launchers = new List<Launcher>();
        float bridgeDown;
        bool fuelWarned;

        public bool HasTacticalMap => space != null && space.playerShip != null && space.enemyShip != null;
        public TacticalShip PlayerShip => space != null ? space.playerShip : null;
        public TacticalShip EnemyShip => space != null ? space.enemyShip : null;
        public TacticalSpace Space => space;
        public float Fuel { get; private set; }
        public float MaxFuel => maxFuel;
        public bool Scanned { get; private set; }
        public bool Scanning { get; private set; }
        public float ScanProgress { get; private set; }
        public IReadOnlyList<Launcher> Launchers => launchers;
        public IReadOnlyList<EnemyRoom> EnemyRooms => enemyRooms;
        public int EnemyBridge { get; private set; }
        public bool EnemyBridgeDown => bridgeDown > 0f;
        public float WeaponRange => weaponRange;
        public float Range => HasTacticalMap ? Vector3.Distance(space.playerShip.Position, space.enemyShip.Position) : weaponRange * 0.5f;
        public int GunnerSkill { get { var t = Terminal(Station.Weapons); return t != null ? t.OperatorSkill : 0; } }

        void WeaponsStart()
        {
            space = TacticalSpace.Instance != null ? TacticalSpace.Instance : FindObjectOfType<TacticalSpace>();
            Fuel = maxFuel;
            EnemyBridge = enemySystemHealth;
            //The ship's weapons: built in, then the weapon parts on its mounts
            launchers.Clear();
            var loadout = record != null && record.Definition != null ? record.Weapons : new List<ShipWeapon>(fallbackWeapons);
            foreach (var w in loadout)
            {
                var src = CatalogueEntry(w);
                if (src == null) continue;
                var l = src.Copy();
                l.left = l.rounds; l.charge = 0.5f;
                launchers.Add(l);
            }
            if (space != null && space.enemyShip != null) space.enemyShip.DisplayName = enemyName;
            if (space != null && space.playerShip != null) space.playerShip.DisplayName = ShipName;
        }

        void WeaponsUpdate(float dt)
        {
            bool manned = IsManned(Station.Weapons);
            float eff = Effect(Station.Weapons);
            foreach (var l in launchers)
                if (manned && l.HasAmmo) l.charge = Mathf.Min(1f, l.charge + eff * dt / Mathf.Max(0.5f, l.reloadSeconds));

            if (Scanning && manned)
            {
                ScanProgress = Mathf.Min(1f, ScanProgress + CrewFactor(Station.Weapons) * dt / Mathf.Max(0.5f, scanSeconds));
                if (ScanProgress >= 1f)
                {
                    Scanning = false;
                    Scanned = true;
                    Log("Scan complete: the " + enemyName + "'s rooms and systems are on the targeting screen.");
                }
            }

            if (bridgeDown > 0f && (bridgeDown -= dt) <= 0f) { EnemyBridge = Mathf.Max(EnemyBridge, enemySystemHealth / 2); Log("The " + enemyName + "'s bridge is back in action."); }

            //Crew at Weapons (not you) scan, then fire whatever is loaded at their chosen target
            if (manned && eff > 0f && !IsPlayerControlled(Station.Weapons)) AutoGunner();

            Manoeuvre(dt);
        }

        // ---------- Scanning and aiming ----------

        public bool StartScan()
        {
            if (Scanned || Scanning || !IsManned(Station.Weapons)) return false;
            Scanning = true;
            ScanProgress = 0f;
            Log("Scanning the " + enemyName + "...");
            return true;
        }

        //Can the current gunner aim at this part of the enemy?
        public bool CanAim(EnemyRoom room) => Scanned ? GunnerSkill >= room.minSkill : room.system == EnemyTarget.Hull;

        //Chance one projectile from this launcher hits this target right now
        public float Chance(Launcher l, EnemyTarget target)
        {
            float c = l.accuracy + skillAccuracy * GunnerSkill;
            var foe = EnemyShip;
            if (foe != null && !EnemyBridgeDown) c -= l.speedPenalty * foe.SpeedShare;
            if (!l.longRange) c -= 0.15f * Mathf.Clamp01(Range / Mathf.Max(1f, weaponRange));
            if (target != EnemyTarget.Hull) c -= roomAimPenalty;
            if (!Scanned) c -= unscannedPenalty;
            return Mathf.Clamp(c, 0.05f, 0.95f);
        }

        //Why this launcher can't fire now (null when it can)
        public string NotReady(Launcher l)
        {
            if (State != BattleState.Fighting) return "battle over";
            if (Boarding) return "docked";
            if (BreakerNote(ShipSystem.Weapons) != null) return "weapons " + BreakerNote(ShipSystem.Weapons);
            if (!IsManned(Station.Weapons) || Effect(Station.Weapons) <= 0f) return IsDamaged(Station.Weapons) ? "weapons damaged" : "no power";
            if (IsDrone(l) && BreakerNote(ShipSystem.Drones) != null) return "drones " + BreakerNote(ShipSystem.Drones);
            if (GunnerSkill < l.minSkill) return "needs Weapons skill " + l.minSkill;
            if (IsDrone(l) && DroneOut(l)) return "drone out " + Mathf.CeilToInt(DroneLeft(l)) + "s";
            if (!l.HasAmmo) return IsDrone(l) ? "no drones left" : "no rounds";
            if (Range > RangeOf(l)) return "out of range";
            if (!l.Charged) return "reloading " + Mathf.CeilToInt((1f - l.charge) * l.reloadSeconds / Mathf.Max(0.1f, Effect(Station.Weapons))) + "s";
            return null;
        }

        public bool FireAt(Launcher l, EnemyTarget target)
        {
            if (l == null || NotReady(l) != null) return false;
            if (!Scanned) target = EnemyTarget.Hull;
            l.charge = 0f;
            if (IsDrone(l)) { l.left--; LaunchDrone(l, target); return true; }
            int count = l.Unlimited ? l.salvo : Mathf.Min(l.salvo, l.left);
            if (!l.Unlimited) l.left -= count;
            float chance = Chance(l, target);
            int dmg = l.damage <= 0 ? 0 : Mathf.Max(1, Mathf.RoundToInt(l.damage * firepower / 70f));
            var prefab = space != null ? (l.kind == WeaponKind.Missile ? space.missilePrefab : space.rocketPrefab) : null;
            string what = target == EnemyTarget.Hull ? "hull" : target.ToString().ToLowerInvariant();
            string shots = count > 1 ? count + " " + (l.instant ? l.name.ToLowerInvariant() + " shots" : l.name.ToLowerInvariant()) : (l.instant ? l.name + " shot" : l.name.TrimEnd('s'));
            Log(shots + " away at the " + enemyName + "'s " + what + " (" + Mathf.RoundToInt(chance * 100f) + "%).");
            for (int i = 0; i < count; i++)
            {
                var shot = new Shot { hit = Random.value < chance, damage = dmg, target = target, kind = l.kind, shields = l.shields };
                //Beams and slugs land at once; missiles and rockets fly (and with no map, land at once too)
                if (l.instant) { Beam(l.kind, shot.hit, i); Resolve(shot); }
                else if (!Launch(prefab, PlayerShip, EnemyShip, shot, i)) Resolve(shot);
            }
            return true;
        }

        void AutoGunner()
        {
            if (!Scanned && !Scanning) StartScan();
            var target = Scanned ? Target : EnemyTarget.Hull;
            //Whatever is loaded that does the most good right now
            Launcher pick = null;
            float best = 0f;
            foreach (var l in launchers)
            {
                if (NotReady(l) != null) continue;
                float v = Worth(l, target);
                if (v > best) { best = v; pick = l; }
            }
            if (pick != null) FireAt(pick, target);
        }

        //Roughly the damage a shot is worth: rockets and lasers lose what the shields stop (though stripping layers
        //counts for something), an EMP is worth it to drop shields or a system, and limited rounds are kept a little
        float Worth(Launcher l, EnemyTarget target)
        {
            float c = Chance(l, target);
            int layers = EnemyShieldLayers;
            if (l.kind == WeaponKind.AttackDrone) return 40f * c;
            if (l.kind == WeaponKind.DefenceDrone) return EnemyWeaponsDown ? 0f : 30f;
            if (l.kind == WeaponKind.Emp) return (layers > 0 ? 30f : 0f) + (target != EnemyTarget.Hull ? 15f : 0f) * c;
            int through = l.shields == ShieldEffect.Blocked ? Mathf.Max(0, l.salvo - layers) : l.salvo;
            float v = c * l.damage * through + (l.shields == ShieldEffect.Blocked || l.shields == ShieldEffect.Breaks ? Mathf.Min(layers, l.salvo) * 6f : 0f);
            return l.Unlimited ? v : v * 0.85f;
        }

        public float RangeOf(Launcher l) => l.longRange ? weaponRange * 1.4f : weaponRange;

        Launcher CatalogueEntry(ShipWeapon w)
        {
            WeaponKind kind;
            switch (w)
            {
                case ShipWeapon.Missiles: kind = WeaponKind.Missile; break;
                case ShipWeapon.Rockets: kind = WeaponKind.Rocket; break;
                case ShipWeapon.Laser: kind = WeaponKind.Laser; break;
                case ShipWeapon.RailGun: kind = WeaponKind.RailGun; break;
                case ShipWeapon.Emp: kind = WeaponKind.Emp; break;
                case ShipWeapon.AttackDrone: kind = WeaponKind.AttackDrone; break;
                case ShipWeapon.DefenceDrone: kind = WeaponKind.DefenceDrone; break;
                default: return null;
            }
            foreach (var l in weaponCatalogue) if (l != null && l.kind == kind) return l;
            //A weapon added after the scene was saved: its numbers from the code
            foreach (var l in DefaultCatalogue()) if (l.kind == kind) return l;
            return null;
        }

        //The line an instant shot leaves on the map: a red laser, a white rail streak, a blue EMP arc
        void Beam(WeaponKind kind, bool hit, int index)
        {
            if (!HasTacticalMap) return;
            Vector3 from = PlayerShip.Position, to = EnemyShip.Position;
            Vector3 side = Vector3.Cross(Vector3.up, (to - from).normalized);
            if (!hit) to += side * Random.Range(28f, 45f) * (Random.value < 0.5f ? -1f : 1f);
            from += side * (index - 0.5f) * 5f;
            switch (kind)
            {
                case WeaponKind.Laser: TacticalBeam.Fire(space.transform, from, to, new Color(1f, 0.25f, 0.2f, 1f), 4f, 0.35f, false); break;
                case WeaponKind.RailGun: TacticalBeam.Fire(space.transform, from, to, new Color(0.85f, 0.95f, 1f, 1f), 2.5f, 0.6f, false); break;
                default: TacticalBeam.Fire(space.transform, from, to, new Color(0.45f, 0.75f, 1f, 1f), 5f, 0.5f, true); break;
            }
        }

        // ---------- Projectiles ----------

        //Puts a projectile on the map, flying at the target (or a point beside it if it's going to miss)
        bool Launch(TacticalMissile prefab, TacticalShip from, TacticalShip to, Shot shot, int index)
        {
            if (prefab == null || from == null || to == null) return false;
            Vector3 toTarget = to.Position - from.Position; toTarget.y = 0f;
            Vector3 side = Vector3.Cross(Vector3.up, toTarget.normalized);
            Vector3 start = from.Position + toTarget.normalized * 10f + side * (index - 1) * 6f;
            var rot = Quaternion.LookRotation(Quaternion.Euler(0f, Random.Range(-35f, 35f) + (index - 1) * 20f, 0f) * toTarget.normalized, Vector3.up);
            var m = Instantiate(prefab, start, rot, space.transform);
            GameObject aim = to.gameObject;
            if (!shot.hit)
            {
                aim = new GameObject("MissPoint");
                aim.transform.SetParent(to.transform, false);
                aim.transform.localPosition = new Vector3(Random.Range(26f, 44f) * (Random.value < 0.5f ? -1f : 1f), 0f, Random.Range(-30f, 30f));
            }
            m.Payload = shot;
            m.Launch(aim, shot.hit ? 9f : 5f);
            var missPoint = shot.hit ? null : aim;
            if (shot.incoming) incoming.Add(m);
            m.Arrived = arrived =>
            {
                incoming.Remove(arrived);
                if (missPoint != null) Destroy(missPoint, 0.1f);
                Resolve(shot);
            };
            return true;
        }

        void Resolve(Shot shot)
        {
            if (State != BattleState.Fighting || shot.downed) return;
            if (shot.incoming)
            {
                if (DodgedByEvade(shot)) Log("<color=#59CC73>Dodged!</color> The hard burn slipped a shot that had us.");
                else if (shot.hit) { if (!OurShieldsStop()) TakeHit(shot.damage); }
                else Log("Evaded a shot!");
                return;
            }
            if (shot.hit)
            {
                if (EnemyShieldsStop(shot)) return;
                if (shot.kind == WeaponKind.Emp) EmpEnemy(shot.target);
                else ApplyEnemyDamage(shot.target, shot.damage);
            }
            else if (!shot.quiet) Log("Missed the " + enemyName + ".");
        }

        //An enemy shot: flies on the map when there is one. Whether it hits is our evasion (speed) at launch.
        bool SpawnIncoming(int dmg)
        {
            if (!HasTacticalMap || space.enemyRocketPrefab == null) return false;
            var shot = new Shot { incoming = true, damage = dmg, hit = Random.value >= Evade };
            return Launch(space.enemyRocketPrefab, EnemyShip, PlayerShip, shot, 1);
        }

        // ---------- Movement ----------

        void Manoeuvre(float dt)
        {
            if (!HasTacticalMap) return;
            var me = space.playerShip;
            var foe = space.enemyShip;

            //Navigation flies us on the course and throttle set on its screen (ShipBattleNavigation)
            FlyPlayer(dt);

            //The enemy circles the other way; engines down, it stops; bridge down, it can't steer
            float enemyWant = EnemyEnginesDown ? 0f : foe.maxSpeed * 0.8f;
            Vector3 enemyDir = EnemyBridgeDown ? foe.Heading : Orbit(foe.Position, me.Position, enemyRange, -1f);
            foe.Drive(enemyDir, enemyWant, dt);

            me.SetGlow(me.SpeedShare);
            foe.SetGlow(EnemyEnginesDown ? 0f : foe.SpeedShare);
        }

        //Circle a point at a set distance: sideways, plus in or out to hold the range
        static Vector3 Orbit(Vector3 me, Vector3 centre, float range, float sign)
        {
            Vector3 to = centre - me; to.y = 0f;
            float d = Mathf.Max(0.01f, to.magnitude);
            Vector3 radial = to / d;
            Vector3 tangent = Vector3.Cross(Vector3.up, radial) * sign;
            return (tangent + radial * Mathf.Clamp((d - range) / range * 2f, -1f, 1f)).normalized;
        }

        // ---------- Damage to the enemy ----------

        //An EMP: drains every shield layer and knocks the targeted system out for a while (no hull damage)
        void EmpEnemy(EnemyTarget target)
        {
            bool hadShields = EnemyShieldCharge >= 1f;
            EnemyShieldCharge = 0f;
            if (hadShields && HasTacticalMap) space.enemyShip.FlashShield();
            string what = null;
            switch (target)
            {
                case EnemyTarget.Weapons: weaponsDown = Mathf.Max(weaponsDown, empKnockout); what = "weapons"; break;
                case EnemyTarget.Engines: enginesDown = Mathf.Max(enginesDown, empKnockout); what = "engines"; break;
                case EnemyTarget.Bridge: bridgeDown = Mathf.Max(bridgeDown, empKnockout); what = "bridge"; break;
                case EnemyTarget.Shields: StunEnemyShields(empKnockout); what = "shield generator"; break;
            }
            Log("<color=#73BFFF>EMP hit!</color> " + (hadShields ? "The " + enemyName + "'s shields are drained" : "No shields to drain") +
                (what != null ? " and its " + what + " is out for " + Mathf.RoundToInt(empKnockout) + "s." : "."));
        }

        void ApplyEnemyDamage(EnemyTarget target, int dmg)
        {
            switch (target)
            {
                case EnemyTarget.Hull:
                    EnemyHull -= dmg;
                    Log("Hit the " + enemyName + "'s hull for " + dmg + ".");
                    break;
                case EnemyTarget.Weapons:
                    EnemyHull -= dmg / 2;
                    if (!EnemyWeaponsDown && (EnemyWeapons -= dmg) <= 0) { EnemyWeapons = 0; weaponsDown = systemDownSeconds; Log("The " + enemyName + "'s weapons are down!"); }
                    else Log("Hit the " + enemyName + "'s weapons.");
                    break;
                case EnemyTarget.Engines:
                    EnemyHull -= dmg / 2;
                    if (!EnemyEnginesDown && (EnemyEngines -= dmg) <= 0) { EnemyEngines = 0; enginesDown = systemDownSeconds; Log("The " + enemyName + "'s engines are down: it's dead in space, and no more boarders for now!"); }
                    else Log("Hit the " + enemyName + "'s engines.");
                    break;
                case EnemyTarget.Shields:
                    DamageEnemyShields(dmg);
                    break;
                case EnemyTarget.Bridge:
                    EnemyHull -= dmg / 2;
                    if (!EnemyBridgeDown && (EnemyBridge -= dmg) <= 0) { EnemyBridge = 0; bridgeDown = systemDownSeconds; Log("The " + enemyName + "'s bridge is knocked out: it can't steer or dodge!"); }
                    else Log("Hit the " + enemyName + "'s bridge.");
                    break;
            }
            if (EnemyHull <= 0) { EnemyHull = 0; End(BattleState.Won); }
        }
    }
}
