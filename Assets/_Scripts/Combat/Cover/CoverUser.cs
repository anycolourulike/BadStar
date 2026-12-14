using UnityEngine;
using UnityEngine.AI;
using Rambler.Attributes;
using Rambler.Movement;

namespace Rambler.Combat
{
    //Lets a character use CoverPoints. When it comes to a stop inside a cover zone it snaps to the point,
    //settles into the cover pose; moving away stands it back up.
    //Low cover: crouched facing the cover, popping up while it has a target to shoot.
    //High cover: facing the wall and leaning out past the open edge to shoot (TacticalMoves pistol / SMG), or back to the
    //wall and stepping out to face the target (rifles, or a target the lean can't reach).
    //Enemies (seekCover) pick a free point between themselves and their target, within weapon range, and run to it.
    //While in cover the character takes the point's share of damage (see Health.TakeDamage).
    [RequireComponent(typeof(NavMeshAgent))]
    public class CoverUser : MonoBehaviour
    {
        [Tooltip("Agent speed below which the character counts as stopped.")]
        [SerializeField] float stoppedSpeed = 0.15f;
        [Tooltip("How quickly the character slides onto the cover point.")]
        [SerializeField] float snapSpeed = 5f;
        [SerializeField] float turnSpeed = 540f;
        [Tooltip("High cover: how far the character steps past the edge to shoot.")]
        [SerializeField] float stepOut = 0.6f;
        [Tooltip("Tall cover: to shoot, side-step out past the wall's open edge and fire standing (the normal aim), instead of " +
                 "leaning the gun out round the edge. Hides facing the wall as usual.")]
        [SerializeField] bool stepOutToShoot = false;
        [Tooltip("Tall cover with a pistol, SMG or shotgun: to shoot, stand at the wall's open edge on the standing aim and lean " +
                 "the upper body out round it (CoverKneelAim tilts the spine), instead of stepping out or the pack's lean clips. " +
                 "Takes over from stepOutToShoot for those guns; rifles still step out.")]
        [SerializeField] bool leanOutToShoot = true;
        [Tooltip("Leaning out: how far (m) the muzzle reaches past the edge. The stand spot is adjusted until it does.")]
        [SerializeField] float leanMuzzleClear = 0.2f;
        [Tooltip("With stepOutToShoot: how far past the open edge the body stands to shoot.")]
        [SerializeField] float stepOutPastEdge = 0.45f;
        [Tooltip("Wall-facing tall cover (TacticalMoves pistol / SMG): how far sideways the lean-out clip carries the gun " +
                 "(x pistol, y SMG). The character hides and leans from one spot, just far enough along the wall for the gun " +
                 "to clear the edge, so popping out to shoot needs no step at all.")]
        [SerializeField] Vector2 leanReach = new Vector2(0.55f, 0.35f);
        [Tooltip("The same for the shotgun's lean-out.")]
        [SerializeField] float leanReachShotgun = 0.45f;
        [Tooltip("Extra clearance (m) past the wall's edge for the leaning gun.")]
        [SerializeField] float leanClearance = 0.05f;
        [Tooltip("Getting onto the cover spot (or stepping out to shoot) further than this is walked, with the feet moving, " +
                 "instead of sliding the body there in the cover pose.")]
        [SerializeField] float walkRepositionOver = 0.15f;
        [Tooltip("Slowest walking pace (m/s) for those short repositions. They are walked at least at the walk clip's own " +
                 "speed, so the steps play at their natural rate instead of a slow-motion drift.")]
        [SerializeField] float repositionSpeed = 1.0f;
        float RepositionPace => mover != null ? Mathf.Max(repositionSpeed, mover.WalkPace / 1.2f) : repositionSpeed;
        bool repositioning;
        Vector3 repositionTarget;
        float repositionSince;
        float slideOnlyUntil;
        /// <summary>Walking a short way onto (or out from) the cover spot: Fighter must not cancel the move.</summary>
        public bool Repositioning => repositioning;
        [Tooltip("Tall cover with lean-out clips: the target must be within these angles (degrees from straight at the wall, " +
                 "positive towards the open edge) to shoot leaning out while still facing the wall. Outside them the " +
                 "character steps out and turns to face the target instead.")]
        [SerializeField] Vector2 leanCone = new Vector2(-15f, 100f);

        [Header("Cover fire rhythm (guards and companions, not the player)")]
        [Tooltip("In cover with a target: hide, pop out and fire a burst, duck back, repeat. Off: fires the whole time.")]
        [SerializeField] bool useFireRhythm = true;
        [Tooltip("Seconds spent hidden before each burst; one is picked at random each time, so players can learn the rhythm.")]
        [SerializeField] float[] hideTimes = { 1.5f, 2.5f, 4f };
        [Tooltip("Seconds spent out of cover firing each burst.")]
        [SerializeField] float burstTime = 2f;

        [Header("AI")]
        [Tooltip("Run to nearby cover when fighting. On by default for enemies.")]
        [SerializeField] bool seekCover;
        [SerializeField] float searchRadius = 10f;
        [Tooltip("Seconds between looking for better cover.")]
        [SerializeField] float searchInterval = 4f;
        [Tooltip("Give up running to a cover point after this long.")]
        [SerializeField] float giveUpAfter = 6f;

        bool hasLowFire;
        [Tooltip("Low cover, pistol: seconds the kneeling shot may be blocked by the cover itself before standing up over it.")]
        [SerializeField] float kneelBlockedStand = 0.4f;
        CoverPoint kneelCheckedCover;
        bool kneelBlockedHere;
        float kneelBlockedFor;

        [Tooltip("How many versions of each cover pose the animator has (CoverVariant 0, 1, 2...). One is picked at random per cover spot.")]
        [SerializeField] int poseVariants = 3;

        NavMeshAgent agent;
        Rambler.Anim.CharacterAnimation anims; //All animation goes through this (Mecanim or Animancer)
        Fighter fighter;
        Mover mover;
        Health health;
        CoverPoint current;
        CoverPoint heading;
        float nextSearch;
        float headingSince;
        int variant; //Which version of the cover pose plays at the current spot
        CoverPoint lastPoint; //Where it last took cover, and when it left: dropping straight back in keeps the same pose
        float lastLeft = -99f;
        bool exposed;    //Fire rhythm: out of cover firing (true) or hidden (false)
        float phaseEnds; //Fire rhythm: when the current hide/burst ends (0 = not started)

        public bool InCover => current != null;
        public bool IsMovingToCover => heading != null && current == null;
        public CoverPoint Current => current;
        public float DamageMultiplier => current != null ? current.DamageTaken : 1f;
        //Off when something else (EnemyAI) decides where to take cover
        public bool AutoSeek { get => seekCover; set => seekCover = value; }
        //Stands the character out of its cover pose while it does something else (e.g. throws a grenade)
        public bool PoseSuspended { get; set; }
        //The fire rhythm runs for AI only; the character the player controls fires when told to
        bool RhythmActive => useFireRhythm && !CompareTag("Player") && !Suppressing;
        //Laying down covering fire for a squadmate who is moving: stays out and keeps shooting instead of hiding
        public bool Suppressing { get; set; }
        //In cover with a target but in the hidden part of the fire rhythm: Fighter neither aims nor fires
        public bool HoldingFire => current != null && RhythmActive && fighter != null && fighter.EnemyPos != null && !exposed;
        //Shooting from tall cover by leaning out past the edge while still facing the wall: the body must not turn
        //onto the target (Fighter leaves the facing alone; CoverKneelAim's IK brings the gun onto it)
        public bool LeanAiming { get; private set; }
        bool ownCornerClips; //Tall cover, target outside the lean cone: step out and turn using our own corner clips
        CoverKneelAim kneelAim;
        float leanStand;          //Leaning out: where the root stands, along the wall from its open edge (negative: behind it)
        float leanExtra;          //...and how much further the muzzle must reach at this cover for the gun to clear its corner
        CoverPoint leanStandFor;  //...worked out for this cover
        /// <summary>Shooting from tall cover by leaning the upper body out round the edge (on the standing aim).</summary>
        public bool LeaningOut { get; private set; }

        void Awake()
        {
            agent = GetComponent<NavMeshAgent>();
            fighter = GetComponent<Fighter>();
            mover = GetComponent<Mover>();
            health = GetComponent<Health>();
            if (CompareTag("Enemy")) seekCover = true;
            anims = Rambler.Anim.CharacterAnimation.For(this);
            hasLowFire = anims != null && anims.Has(Rambler.Anim.AnimFeature.CoverLowFire);
            kneelAim = GetComponent<CoverKneelAim>();
        }

        void OnDisable() => Leave();

        void Update()
        {
            if (health != null && health.IsDead())
            {
                Leave();
                heading = null;
                return;
            }
            if (!agent.enabled || !agent.isOnNavMesh) return;

            //Fighting hand to hand: no hiding, the punch has to land
            bool melee = fighter != null && fighter.EnemyPos != null && fighter.weaponConfig != null && fighter.weaponConfig.isMelee;
            if (melee)
            {
                if (current != null || heading != null) { Leave(); heading = null; }
                return;
            }

            if (current != null) HoldCover();
            else if (IsStopped()) TryEnter();
            if (IsMovingToCover && Time.time - headingSince > giveUpAfter) GiveUpHeading(); //Never got there

            if (seekCover) SeekCover();
        }

        bool IsStopped()
        {
            if (agent.pathPending) return false;
            bool arrived = !agent.hasPath || agent.isStopped || agent.remainingDistance <= agent.stoppingDistance + 0.05f;
            return arrived && agent.velocity.sqrMagnitude < stoppedSpeed * stoppedSpeed;
        }

        void TryEnter()
        {
            var point = CoverPoint.FindAt(transform.position, gameObject);
            if (point == null || !point.TryOccupy(gameObject)) return;
            if (heading != null && heading != point) heading.Release(gameObject); //Stopped short at other cover
            current = point;
            heading = null;
            //A fresh pose for each spot, kept until the character leaves it (a brief slip off the same spot keeps it)
            if (point != lastPoint || Time.time - lastLeft > 3f) variant = Random.Range(0, Mathf.Max(1, poseVariants));
            if (anims != null) anims.SetCoverVariant(variant);
        }

        void HoldCover()
        {
            //Heading somewhere else: give the cover up (but not for its own short walk onto the spot)
            bool ownWalk = repositioning && Flat(agent.destination - repositionTarget).sqrMagnitude < 0.04f;
            bool leaving = !ownWalk && !agent.isStopped && agent.hasPath && !agent.pathPending &&
                           agent.remainingDistance > current.Radius + 0.3f && agent.velocity.sqrMagnitude > 0.09f;
            if (leaving)
            {
                Leave();
                return;
            }

            //Walk onto the spot (a last few cm slide) and settle into the pose, unless busy shooting (Fighter faces the target).
            //Low cover: crouch facing the cover.
            //High cover with lean-out clips (TacticalMoves pistol / SMG): face the wall from a spot just far enough along it
            //for the gun to clear the edge; to shoot, lean the gun out round it from that same spot, still facing the wall
            //(if the target is round that edge).
            //High cover otherwise (rifles, or a target the lean can't reach): back to the wall; to shoot, step out past
            //the edge and turn to face the target.
            bool hasTarget = fighter != null && fighter.EnemyPos != null;
            bool shooting = UpdateFireRhythm(hasTarget);
            bool low = current.Type == CoverPoint.CoverType.Low;
            bool left = current.Side == CoverPoint.CoverSide.Left;
            Vector3 spot = current.transform.position;
            int set = fighter != null ? fighter.PackAnimSet : 0;
            bool leanClips = set > 0 && set < 4;           //TacticalMoves pistol / SMG / shotgun lean round the edge
            bool wallFacing = !low && set > 0;             //...and the rifle set hides facing the wall too
            //Pistol: stands at the edge on the ordinary aim and leans the upper body out round it
            bool procLean = !low && shooting && leanOutToShoot && kneelAim != null && LeanGun() && current.OpenEdge > 0f;
            bool sideStep = !low && !procLean && (stepOutToShoot || set == 4); //Steps clear of the wall to fire, on the ordinary aim (rifles have no lean clips)
            bool standingShot = sideStep || procLean;
            LeanAiming = wallFacing && leanClips && shooting && !standingShot && InLeanCone(current, fighter.EnemyPos.position);
            ownCornerClips = !low && shooting && !LeanAiming && !standingShot;
            LeaningOut = procLean;
            if (kneelAim != null) kneelAim.SetLean(procLean && !repositioning ? OpenSide(current) : Vector3.zero);
            if (!low)
            {
                //Wall-facing: one spot for hiding and leaning out. Otherwise step out past the edge to shoot.
                if (wallFacing && (!shooting || LeanAiming)) spot += OpenSide(current) * LeanOffset(current, fighter.PackAnimSet);
                else if (procLean) spot += OpenSide(current) * (current.OpenEdge + LeanStand());
                else if (shooting && sideStep)
                {
                    float edge = current.OpenEdge; //0: no wall found, -1: wall runs on past 1.5 m
                    spot += OpenSide(current) * (edge > 0f ? edge + stepOutPastEdge : stepOut);
                }
                else if (shooting) spot += OpenSide(current) * stepOut;
            }
            Vector3 offset = spot - transform.position;
            offset.y = 0f;
            //Far from the spot: walk there (cover pose released, so the feet step) rather than slide
            //(Gives up after a while if something keeps stopping the walk, and slides the rest as before)
            if (!repositioning) repositionSince = Time.time;
            if (repositioning && Time.time - repositionSince > 2.5f) slideOnlyUntil = Time.time + 1.5f;
            bool walkTimedOut = Time.time < slideOnlyUntil;
            if (offset.magnitude > walkRepositionOver && mover != null && !PoseSuspended && !walkTimedOut)
            {
                bool walkStalled = agent.isStopped || (!agent.hasPath && !agent.pathPending); //e.g. stopped for a throw
                if (!repositioning || walkStalled || Flat(repositionTarget - spot).sqrMagnitude > 0.01f)
                {
                    mover.MoveTo(spot, Mathf.Clamp01(RepositionPace / Mathf.Max(0.1f, mover.maxSpeed)));
                    repositionTarget = spot;
                }
                repositioning = true;
                if (mover != null) mover.StepOutPace = shooting && standingShot;
                if (!shooting || LeanAiming)
                {
                    var walkFace = Quaternion.LookRotation(Flat(low || wallFacing ? current.Facing : -current.Facing));
                    transform.rotation = Quaternion.RotateTowards(transform.rotation, walkFace, turnSpeed * Time.deltaTime);
                }
                SetParams(false, false, false, false, false);
                return;
            }
            if (repositioning)
            {
                repositioning = false;
                if (mover != null) mover.StepOutPace = false;
                if (agent.hasPath) agent.ResetPath(); //Arrived: stand on the spot
            }
            if (offset.sqrMagnitude > 0.0004f) agent.Move(offset * Mathf.Min(1f, snapSpeed * Time.deltaTime));
            if (!shooting || LeanAiming)
            {
                var face = Quaternion.LookRotation(Flat(low || wallFacing ? current.Facing : -current.Facing));
                transform.rotation = Quaternion.RotateTowards(transform.rotation, face, turnSpeed * Time.deltaTime);
            }

            //Pop up over low cover / lean out round high cover to shoot
            if (PoseSuspended) { SetParams(false, false, false, false, false); return; }
            //Pistols and rifles fire from a kneel behind low cover (Cover Low Fire); other guns still stand up over it
            bool kneelFire = low && shooting && hasLowFire && fighter != null && fighter.weaponConfig != null && (fighter.weaponConfig.isPistol || set == 4);
            //...unless the wall is too tall to shoot over from the kneel: once the kneeling muzzle has had its line of fire
            //blocked for a moment, stand up over this cover instead (until the character leaves it)
            if (current != kneelCheckedCover) { kneelCheckedCover = current; kneelBlockedHere = false; kneelBlockedFor = 0f; }
            if (kneelFire && !kneelBlockedHere)
            {
                kneelBlockedFor = fighter.LineOfFireClear() ? 0f : kneelBlockedFor + Time.deltaTime;
                if (kneelBlockedFor > kneelBlockedStand) kneelBlockedHere = true;
            }
            if (kneelBlockedHere) kneelFire = false;
            if (hasLowFire) anims.SetCoverLowFire(kneelFire);
            SetParams(low && !shooting,
                      !low && !shooting && left, !low && !shooting && !left,
                      !low && shooting && !standingShot && left, !low && shooting && !standingShot && !left);
        }

        //Hide for one of the hide times, fire for burstTime, repeat. Returns true while it should be out firing.
        bool UpdateFireRhythm(bool hasTarget)
        {
            if (!hasTarget || !RhythmActive)
            {
                exposed = false;
                phaseEnds = 0f;
                return hasTarget; //No rhythm: fire the whole time it has a target
            }
            if (phaseEnds == 0f)
            {
                //A new fight from this cover starts hidden
                exposed = false;
                phaseEnds = Time.time + PickHideTime();
            }
            else if (Time.time >= phaseEnds)
            {
                exposed = !exposed;
                phaseEnds = Time.time + (exposed ? burstTime : PickHideTime());
            }
            return exposed;
        }

        float PickHideTime() =>
            hideTimes != null && hideTimes.Length > 0 ? Mathf.Max(0f, hideTimes[Random.Range(0, hideTimes.Length)]) : 2f;

        void SeekCover()
        {
            if (current != null || fighter == null || fighter.EnemyPos == null) { heading = null; return; }
            if (heading != null)
            {
                if (!heading.IsFree && heading.Occupant != gameObject || Time.time - headingSince > giveUpAfter) heading = null;
                else return;
            }
            if (Time.time < nextSearch) return;
            nextSearch = Time.time + searchInterval;

            var point = PickCover(fighter.EnemyPos.position);
            if (point == null || !point.TryOccupy(gameObject)) return;
            heading = point;
            headingSince = Time.time;
            if (mover != null) mover.MoveTo(point.transform.position, 1f);
            else agent.SetDestination(point.transform.position);
        }

        //Nearest free point with its cover between it and the target, and close enough to shoot from
        CoverPoint PickCover(Vector3 target)
        {
            float range = fighter.AttackRange > 0f ? fighter.AttackRange * 0.9f : 12f;
            return FindCover(target, transform.position, searchRadius, range, 0f, float.MaxValue);
        }

        //The free point nearest to searchFrom (within searchRadius of it) whose cover faces the threat,
        //between minRange and maxRange from it, and closer to it than closerThan
        public CoverPoint FindCover(Vector3 threat, Vector3 searchFrom, float searchRadius, float maxRange, float minRange, float closerThan)
        {
            CoverPoint best = null;
            float bestDist = searchRadius;
            foreach (var point in CoverPoint.All)
            {
                if (!point.IsFree && point.Occupant != gameObject) continue;
                Vector3 p = point.transform.position;
                if (Mathf.Abs(p.y - transform.position.y) > 2f) continue; //Another floor
                float dist = Vector3.Distance(p, searchFrom);
                if (dist >= bestDist) continue;
                Vector3 toTarget = Flat(threat - p);
                float range = toTarget.magnitude;
                if (range > maxRange || range < minRange || range >= closerThan) continue;
                if (Vector3.Dot(Flat(point.Facing).normalized, toTarget.normalized) < 0.35f) continue;
                best = point;
                bestDist = dist;
            }
            return best;
        }

        //Claims a point and runs to it; takes the cover on arrival like any other stop
        public bool MoveToCover(CoverPoint point, float speedFraction)
        {
            if (point == null) return false;
            if (point == current) return true;
            if (!point.IsFree && point.Occupant != gameObject) return false;
            Leave();
            if (!point.TryOccupy(gameObject)) return false;
            heading = point;
            headingSince = Time.time;
            if (mover != null) mover.MoveTo(point.transform.position, speedFraction);
            else agent.SetDestination(point.transform.position);
            return true;
        }

        public void GiveUpHeading()
        {
            if (heading != null && heading != current) heading.Release(gameObject);
            heading = null;
        }

        public void Leave()
        {
            if (mover != null) mover.StepOutPace = false;
            if (current != null)
            {
                current.Release(gameObject);
                lastPoint = current;
                lastLeft = Time.time;
            }
            if (heading != null) heading.Release(gameObject);
            current = null;
            exposed = false;
            phaseEnds = 0f;
            LeanAiming = false;
            LeaningOut = false;
            if (kneelAim != null) kneelAim.SetLean(Vector3.zero);
            ownCornerClips = false;
            repositioning = false;
            SetParams(false, false, false, false, false);
        }

        void SetParams(bool low, bool left, bool right, bool peekLeft, bool peekRight)
        {
            if (anims == null) return;
            if (hasLowFire && !(current != null && current.Type == CoverPoint.CoverType.Low && !PoseSuspended)) anims.SetCoverLowFire(false);
            anims.SetCoverPose(low, left, right, peekLeft, peekRight);
            //Stepping out and turning to the target (outside the lean cone) uses our own corner clips, not the pack's wall-facing lean
            anims.SetCoverWeapon(fighter != null && !ownCornerClips ? fighter.PackAnimSet : 0,
                                 fighter != null && fighter.weaponConfig != null && fighter.weaponConfig.isPistol);   //one-handed guns lean out with the pistol pose
        }

        //How far along the wall from the point to stand so the leaning gun just clears the edge (0 when it already does)
        float LeanOffset(CoverPoint point, int set)
        {
            float edge = point.OpenEdge;
            if (edge <= 0f || set == 4) return 0f; //No edge found (or no wall), or the rifle (it steps out instead): from the point itself
            float reach = set == 3 ? leanReachShotgun : set == 2 ? leanReach.y : leanReach.x;
            return Mathf.Clamp(edge + leanClearance - reach, 0f, stepOut);
        }

        //Guns that lean out round tall cover: pistols (pack or own), the pack SMG and shotgun. Not rifles (they step out).
        bool LeanGun()
        {
            if (fighter == null || fighter.weaponConfig == null) return false;
            int set = fighter.PackAnimSet;
            return fighter.weaponConfig.isPistol || set == 2 || set == 3;
        }

        //Leaning out: where along the wall to stand, from the open edge. Starts just behind it, then (once fully leaned)
        //creeps until the muzzle reaches leanMuzzleClear past the edge: each character's reach and each edge differ.
        float LeanStand()
        {
            if (leanStandFor != current) { leanStandFor = current; leanStand = -0.1f; leanExtra = 0f; }
            var muzzle = fighter.activeWeapon != null ? fighter.activeWeapon.MuzPos() : null;
            if (muzzle != null && !repositioning && kneelAim.Leaning)
            {
                //Still clipping the wall's corner (close to the wall, short reach): reach further out, and keep that here
                if (!fighter.GunClear(muzzle.position)) leanExtra = Mathf.Min(0.35f, leanExtra + 0.4f * Time.deltaTime);
                Vector3 side = OpenSide(current);
                float past = Vector3.Dot(muzzle.position - (current.transform.position + side * current.OpenEdge), side);
                float want = leanMuzzleClear + leanExtra;
                leanStand = Mathf.Clamp(leanStand + (want - past) * Mathf.Min(1f, 3f * Time.deltaTime), -0.6f, stepOutPastEdge);
            }
            return leanStand;
        }

        //Can a character facing this tall cover's wall lean out past its open edge and reach the target?
        //Angle from straight at the wall, positive towards the open edge.
        bool InLeanCone(CoverPoint point, Vector3 target)
        {
            Vector3 to = Flat(target - point.transform.position);
            float a = Vector3.SignedAngle(Flat(point.Facing), to, Vector3.up);
            if (point.Side == CoverPoint.CoverSide.Left) a = -a;
            //Already leaning: a 10 degree margin, so a target on the cone's edge doesn't flip it between leaning
            //and stepping out (each flip is a walk to a different spot)
            float margin = LeanAiming ? 10f : 0f;
            return a >= leanCone.x - margin && a <= leanCone.y + margin;
        }

        //Direction of the open edge of high cover. Side is given as seen when facing the cover.
        static Vector3 OpenSide(CoverPoint point)
        {
            Vector3 right = Vector3.Cross(Vector3.up, Flat(point.Facing)).normalized;
            return point.Side == CoverPoint.CoverSide.Left ? -right : right;
        }

        static Vector3 Flat(Vector3 v)
        {
            v.y = 0f;
            return v.sqrMagnitude > 0.0001f ? v : Vector3.forward;
        }
    }
}
