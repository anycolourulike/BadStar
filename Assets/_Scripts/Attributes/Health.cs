using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Rambler.SceneManagement;
using Rambler.Saving;
using Rambler.Combat;
using Rambler.Control;
using Rambler.Core;
using Rambler.Movement;
using Rambler.Utils;
using System;
using Random = UnityEngine.Random;
using UnityEngine.Animations.Rigging;
using UnityEngine.Events;
using Rambler.Stats;
using TMPro;

namespace Rambler.Attributes // Add Player & Companion Death SFX
{
    public class Health : MonoBehaviour, ISaveable
    {        
        public LazyValue<float> healthPoints; 
        LazyValue<float> HealthPoints { get{return healthPoints;} set{healthPoints = value;}}
        
        [SerializeField] GameObject playerCore;
        [SerializeField] PlayerSelector playerSelector;
        [SerializeField] Button activateBtn;
        [SerializeField] Image playerButtonX;
        [SerializeField] Image deathX;
        [SerializeField] GameObject RigLayer;
        [SerializeField] GameObject headFX;
        [SerializeField] GameObject legFX; 
        [SerializeField] GameObject armFX;
        [SerializeField] GameObject shield;
        [SerializeField] Mover mover;
        
        public delegate void TargetDeath();
        public static event TargetDeath targetDeath;
        public delegate void PlayerDied(GameObject obj);
        public static event PlayerDied playerDeath;
        public delegate void CompanionDied(GameObject obj);
        public static event CompanionDied companionDeath;
        public delegate void AIHit();
        public static event AIHit aIHit;
        //This character took a hit (amount after cover)
        public event Action<float> Damaged;
        UnityEngine.AI.NavMeshAgent agent;
        public float healthPts;
        bool isActivePlayer;
        CombatTarget combatTarget;
        EnemySpawner enemySpawner;
        GameObject hitScreenFX;
        CapsuleCollider capCol;
        SavingWrapper wrapper;
        float isDeadTimer = 0f;
        PlayerVitals vitals;
        public bool isDead;
        TimbertoesFOV TFOV;
        FieldOfView FOV;        
        Fighter fighter;
        float damage;        
        Animator anim;
        Rambler.Anim.CharacterAnimation anims; //All animation goes through this (Mecanim or Animancer)
        int dieRanNum;

        //Add death noise for Robot Players

        void Awake() 
        {
            healthPoints = new LazyValue<float>(GetInitialHealth);
            anim = GetComponent<Animator>();
            anims = Rambler.Anim.CharacterAnimation.For(this);
        }

        void Start() 
        {
            wrapper = GetComponent<SavingWrapper>();
            FOV = GetComponent<FieldOfView>();
            combatTarget = GetComponent<CombatTarget>();
            enemySpawner = FindObjectOfType<EnemySpawner>();
            fighter = GetComponent<Fighter>(); 
            capCol = GetComponent<CapsuleCollider>();  
            agent = GetComponent<UnityEngine.AI.NavMeshAgent>();
            if (this.gameObject.CompareTag("Player"))
            {
                hitScreenFX = GameObject.Find(name: "/PlayerCore/HUD/DamageScreen");
                if (hitScreenFX != null) hitScreenFX.SetActive(false); //Test scenes have no HUD
                vitals = GetComponent<PlayerVitals>();
            }
        }       

        void Update()
        {
            isDeadTimer += Time.deltaTime;
            healthPts = healthPoints.value;
        }

        public bool IsDead()
        {
            return isDead;
        } 

        public void TakeDamage(float damage) => TakeDamage(damage, false);

        //ignoreCover: blasts (grenades) hurt just as much in cover
        public void TakeDamage(float damage, bool ignoreCover)
        {
            if (isDead == true) return;
            var cover = GetComponent<CoverUser>();
            if (cover != null && !ignoreCover) damage *= cover.DamageMultiplier; //Shots that still land on someone in cover do less
            damage *= Rambler.Combat.CombatModifiers.DamageTakenOf(gameObject); //Armour (1 for anyone without gear)
            Damaged?.Invoke(damage);
            if (this.gameObject.CompareTag("Enemy") || (this.gameObject.CompareTag("Companion")))
            {
                aIHit?.Invoke();
            }            

            if (this.gameObject.CompareTag("Player") || (this.gameObject.CompareTag("Companion")))
            {
                if (vitals != null)
                {
                    StartCoroutine("HitFX");
                    vitals.TakeDamage(damage);
                    if (isDead == true) return;
                    anims.Hit();
                }
            }          

            healthPoints.value = Mathf.Max(healthPoints.value - damage, 0);
            mover.CancelNav();
            HitAnim();
            HealthCheck();
        }

        //Suffocation and cold from the ship: no hit reaction and no stopping, so the victim can still escape
        public void TakeEnvironmentalDamage(float damage)
        {
            if (isDead == true) return;
            var bar = vitals != null ? vitals : GetComponent<PlayerVitals>();
            if (bar != null) bar.TakeDamage(damage);
            healthPoints.value = Mathf.Max(healthPoints.value - damage, 0);
            HealthCheck();
        }

        public void HealthCheck()
        {
            //Debug.Log("HealthCheckCalled" + " " + gameObject.name + healthPoints.value);
            if (healthPoints.value <= 0)
            {
                if (gameObject.name == ("SuicideDrone"))
                {
                    var dronCon = GetComponent<DroneCon>();
                    dronCon.DroneDeath();
                    return;
                }
                if (enemySpawner != null) enemySpawner.RemoveEnemy(gameObject); //Not every level has a spawner
                healthPoints.value = 0f;
                if (isDeadTimer <= 1f)
                { 
                    Destroy(gameObject);
                }
                else
                {
                    Die();
                }
            }            
        } 
        
        //Healing pads and pickups: adds health up to the maximum. The HUD bar follows on its own.
        public void Heal(float amount)
        {
            if (isDead || amount <= 0f) return;
            healthPoints.value = Mathf.Min(healthPoints.value + amount, GetInitialHealth());
        }

        public float GetMaxHealth() => GetInitialHealth();

        public void RestoreHealth()
        {
            healthPoints = new LazyValue<float>(GetInitialHealth);
            vitals.Restore();
        }
 
        public void Die()
        {
            //disable Button effect; deathX and the death FX are only set up on some characters
            if (deathX != null) deathX.enabled = true;
            isDead = true;
            CheckTag(this.gameObject);           

            var rigBuilder = GetComponent<RigBuilder>();
            if (rigBuilder != null) rigBuilder.enabled = false;
            var capCol = GetComponent<CapsuleCollider>();
            if (capCol != null) capCol.enabled = false;
            //Enlarged tap targets (see Sandbox guards): a body shouldn't catch taps meant for the ground around it
            var tapTarget = transform.Find("TapTarget");
            if (tapTarget != null) tapTarget.gameObject.SetActive(false);
            if (fighter == null) fighter = GetComponent<Fighter>(); //Can die before its Start has run
            if (fighter != null) fighter.enabled = false;
            if (activateBtn != null)
            {
                activateBtn.enabled = false;
                if (deathX != null) deathX.enabled = true;
            }

            anims.CancelHit();
            dieRanNum = Random.Range(1, 4);            
            
            StartCoroutine(DeathPush()); //Knocked back a little, over a few frames rather than in one jump
            if(dieRanNum == 1)
            {
                anims.Die(1);
                if (armFX != null)
                {
                    armFX.transform.SetParent(null);
                    armFX.SetActive(true);
                }
                if(this.CompareTag("Enemy"))
                {                  
                  AudioManager.PlayHumanSound(AudioManager.HumanSound.Death1, this.transform.position);
                  this.tag = "Dead";                  
                  targetDeath?.Invoke();
                    return;
                }                                             
            }
            else if (dieRanNum == 2)
            {
                anims.Die(2);
                if (headFX != null) headFX.SetActive(true);
                if(this.CompareTag("Enemy"))
                {                  
                  AudioManager.PlayHumanSound(AudioManager.HumanSound.Death2, this.transform.position); 
                  this.tag = "Dead";
                  targetDeath?.Invoke();
                    return;
                }                                                           
            }
            else if (dieRanNum == 3)
            {
                anims.Die(3);
                if (legFX != null) legFX.SetActive(true);
                if(this.CompareTag("Enemy"))
                {
                  AudioManager.PlayHumanSound(AudioManager.HumanSound.Death3, this.transform.position); 
                  this.tag = "Dead";
                  targetDeath?.Invoke();
                    return;
                }                
            }                     
        }

        //Slides the body back about a third of a metre over a quarter second, away from the way it faces
        IEnumerator DeathPush()
        {
            const float distance = 0.35f, duration = 0.25f;
            Vector3 back = -transform.forward; back.y = 0f; back.Normalize();
            var navAgent = GetComponent<UnityEngine.AI.NavMeshAgent>();
            float t = 0f;
            while (t < duration)
            {
                float dt = Mathf.Min(Time.deltaTime, duration - t);
                Vector3 step = back * (distance * dt / duration);
                if (navAgent != null && navAgent.enabled && navAgent.isOnNavMesh) navAgent.Move(step);
                else transform.position += step;
                t += dt;
                yield return null;
            }
            //A body is done with the NavMesh: switch its agent off so the living don't steer around it (avoidance)
            //and nothing mistakes it for someone still moving. After the push, which slides the body along the agent.
            if (navAgent != null && navAgent.enabled)
            {
                if (navAgent.isOnNavMesh) { navAgent.isStopped = true; navAgent.ResetPath(); }
                navAgent.enabled = false;
            }
        }

        public void CheckTag(GameObject obj)
        {           
            string objTag = obj.tag;
            switch (objTag)
            {
                case "Enemy":
                    //Debug.Log("Object is an Enemy.");
                    var aiCon = GetComponent<AIController>();
                    if (aiCon != null) aiCon.isDead = true; //Not every enemy runs the old AI
                    Transform selectionUI = transform.Find("SelectionIcon");
                    if (selectionUI != null) selectionUI.gameObject.SetActive(false);
                    break;
                case "Companion":
                    //Debug.Log("Object is a Companion.");
                    if (shield != null) shield.SetActive(false); //Hacked robots have no shield
                    companionDeath?.Invoke(this.gameObject);                                     
                    break;
                case "Player":
                    //Debug.Log("Object is a Player.");
                    if (shield != null) shield.SetActive(false); //Hacked robots have no shield
                    playerDeath?.Invoke(this.gameObject);
                    break;
                default:
                    Debug.Log("Object has an unknown tag.");
                    // Perform default actions or handle unknown tags
                    break;
            }

        }

        public void HitTheFloor() 
        {
            AudioManager.PlayHumanSound(AudioManager.HumanSound.HumanHitGroundDeath, this.transform.position);
        }  

        public object CaptureState()
        {
            //Debug.Log(this.gameObject.name + " " + HealthPoints.value);
            Dictionary<string, object> data = new Dictionary<string, object>();
            data["healthPoints.value"] = healthPoints.value;            
            return data;
        }

        public void RestoreState(object state)
        {
            Dictionary<string, object> data = (Dictionary<string, object>)state;
            healthPoints.value = (float)data["healthPoints.value"];                      
            HealthCheck();
        }

        public void DeathSpeedNormal()
        {
            anims.SetPlaybackSpeed(1f);
        }

        float GetInitialHealth()
        {
            return GetComponent<BaseStats>().GetStat(Stat.Health);
        }

        //0..1, for HUD bars
        public float GetFraction()
        {
            float max = GetInitialHealth();
            return max > 0f ? Mathf.Clamp01(healthPoints.value / max) : 0f;
        }

        //Portrait slots are built at runtime, so they hand their button and death mark over here
        public void BindPortrait(Button button, Image deathMark)
        {
            activateBtn = button;
            deathX = deathMark;
        }

        void HitAnim()
        {  
            if(isDead) return;
            //Suicide drones blow up when hit (ship-deployed ones are renamed, so look for the controller)
            var droneCon = GetComponent<DroneCon>();
            if (droneCon != null)
            {
                droneCon.DroneDeath();
                return;
            }
            anims.Hit();
            if(gameObject.CompareTag("Player")) return;
            if (FOV != null) FOV.radius = 40f;
            AudioManager.PlayHumanSound(AudioManager.HumanSound.Hit1, position: this.transform.position); 
        }
        
        void OnParticleCollision(GameObject particleProj)
        {           
            var proj = particleProj.GetComponent<Projectile>();
            if (proj == null) return; //Some other particle effect with collisions on, not a bullet
            if (proj.Owner == gameObject) return; //Leaving the shooter's own body: let it fly on

            //A shooter's own side stops the bullet but takes no damage
            if (proj.CanHurt(gameObject))
            {
                damage = proj.GetDamage();
                TakeDamage(damage);
                if (proj.StunSeconds > 0f) GetComponent<Rambler.Combat.Fighter>()?.Stun(proj.StunSeconds); //EMP
            }

            //Impact effect and bullet both go back to the pool when done
            if (proj.HitEffect() != null)
                Rambler.Core.Pool.Spawn(proj.HitEffect(), proj.GetAimLocation(), particleProj.transform.rotation, null, 0f, 24);
            Rambler.Core.Pool.Despawn(proj.gameObject);
        }          

        IEnumerator HitFX()
        {
            hitScreenFX.SetActive(true);
            yield return new WaitForSeconds(0.3f);
            hitScreenFX.SetActive(false);
        }
    }
}