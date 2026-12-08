using Rambler.Core;
using Rambler.Movement;
using Rambler.Control;
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Random = UnityEngine.Random;

namespace Rambler.Combat
{
  public class Projectile : MonoBehaviour, IPoolable
  {    
    [SerializeField] GameObject hitEffect = null;   
    [SerializeField] float maxLifeTime = 0.8f; 
    [SerializeField] float speed = 5f; 
    [SerializeField] float damage;     
    public Vector3 target;
    public bool isGrenade;
    //Who fired it (set by ActiveWeapon). Null for projectiles from other sources (boulders, turrets).
    public GameObject Owner { get; set; }
    Rigidbody Rb;

    //Should this projectile hurt the character "victim"? Not its own shooter, and not the shooter's side:
    //enemies don't hurt enemies, and the player's side (Player, Companion) doesn't hurt itself.
    public bool CanHurt(GameObject victim)
    {
      if (Owner == null || victim == null) return true;
      if (victim == Owner || victim.transform.IsChildOf(Owner.transform)) return false;
      return !SameSide(Owner, victim);
    }

    static bool SameSide(GameObject a, GameObject b)
    {
      bool aEnemy = a.CompareTag("Enemy"), bEnemy = b.CompareTag("Enemy");
      if (aEnemy || bEnemy) return aEnemy && bEnemy;
      bool aPlayerSide = a.CompareTag("Player") || a.CompareTag("Companion");
      bool bPlayerSide = b.CompareTag("Player") || b.CompareTag("Companion");
      return aPlayerSide && bPlayerSide;
    }

    void Awake() => Rb = GetComponent<Rigidbody>();

    //Pooled: set up again each time it comes out (the gun fills in owner, damage, range and target straight after)
    public void OnSpawned()
    {
      CancelInvoke();
      begun = false; rangeReady = false; isGrenade = false;
      Owner = null; MaxRange = 0f; DamageOverride = -1f; StunSeconds = 0f; DamageMultiplier = 1f;
      worldParticles.Clear();
    }

    public void OnDespawned() => CancelInvoke();

    bool begun;
    void Start() { if (!begun) Begin(); }

    //What Start used to do, once per flight (pooled copies fly many times)
    void Begin()
    {
      begun = true;
      if (Rb == null) Rb = GetComponent<Rigidbody>();
      transform.parent = null;

      if (isGrenade == true)
      {
          //Single throw impulse, then gravity takes over
          Vector3 throwDirection = transform.forward + transform.up * 5f;
          Rb.AddForce(throwDirection.normalized * 10f, ForceMode.Impulse);
          Invoke(nameof(ObjActiveFalse), 3f);
      }
      else
      {
          //With a weapon range the distance flown decides when it fades (the lifetime is only a backstop)
          Invoke(nameof(ObjActiveFalse), MaxRange > 0f ? Mathf.Max(maxLifeTime, 4f) : maxLifeTime);
      }
      if (!rangeReady) ApplyRange();
    }

    //Called by the gun straight after setting MaxRange (before the first particle step), else from Start
    public void ApplyRange()
    {
      rangeReady = true;
      startPos = transform.position;
      spawnTime = Time.time;
      if (MaxRange <= 0f) return;
      //Some bullets are particles flying on their own in world space (SMG, shotgun), not riding this object
      worldParticles.Clear();
      foreach (var ps in GetComponentsInChildren<ParticleSystem>())
        if (ps.main.simulationSpace == ParticleSystemSimulationSpace.World) worldParticles.Add(ps);
      if (worldParticles.Count > 0) CullParticlesPastRange(MaxRange * MaxRange, false);
    }
    bool rangeReady;

    void Update()
    {
        if (!begun) Begin();
        if (isGrenade == true) return;
        Rb.AddForce(transform.forward * Time.deltaTime * speed);
        if (MaxRange <= 0f) return;
        float max2 = MaxRange * MaxRange;
        if ((transform.position - startPos).sqrMagnitude > max2) { ObjActiveFalse(); return; }
        if (worldParticles.Count > 0) CullParticlesPastRange(max2);
    }

    //World-space bullet particles (and their trails) past the weapon's range fade out; the object goes once none are left
    void CullParticlesPastRange(float max2, bool removeWhenEmpty = true)
    {
      int alive = 0;
      foreach (var ps in worldParticles)
      {
        if (ps == null) continue;
        int n = ps.GetParticles(particleBuffer);
        bool changed = false;
        for (int i = 0; i < n; i++)
        {
          if (particleBuffer[i].remainingLifetime <= 0f) continue;
          float dist = (particleBuffer[i].position - startPos).magnitude;
          if (dist * dist > max2)
          {
            particleBuffer[i].remainingLifetime = 0f;
            changed = true;
            continue;
          }
          alive++;
          //Fast bullets cover metres per frame: end its life at the range itself, whatever the frame rate
          float speed = particleBuffer[i].totalVelocity.magnitude;
          if (speed > 0.01f)
          {
            float left = (Mathf.Sqrt(max2) - dist) / speed;
            if (particleBuffer[i].remainingLifetime > left) { particleBuffer[i].remainingLifetime = left; changed = true; }
          }
        }
        if (changed) ps.SetParticles(particleBuffer, n);
      }
      if (removeWhenEmpty && alive == 0 && Time.time - spawnTime > 0.1f) ObjActiveFalse();
    }

    readonly List<ParticleSystem> worldParticles = new List<ParticleSystem>();
    static readonly ParticleSystem.Particle[] particleBuffer = new ParticleSystem.Particle[64];
    float spawnTime;
    Vector3 startPos;
    //Set at launch from the Weapon asset (ActiveWeapon): metres before it fades (0 = lifetime only),
    //damage in place of the prefab's (below 0 = the prefab's), and seconds of stun for whoever it hits
    public float MaxRange { get; set; }
    public float DamageOverride { get; set; } = -1f;
    public float StunSeconds { get; set; }

    public void SetTarget(Vector3 target)
    {
      this.target = target;
      transform.LookAt(target);
    }

    //Set at launch from the shooter's upgrades (CombatModifiers); 1 = the prefab's damage
    public float DamageMultiplier { get; set; } = 1f;

    public float GetDamage()
    {
      return (DamageOverride >= 0f ? DamageOverride : damage) * DamageMultiplier;
    }

    public Vector3 GetAimLocation()
    {        
      return target;                      
    }        
    
    public GameObject HitEffect()
    {
      return hitEffect;
    } 

    void ObjActiveFalse() 
    {      
      Rambler.Core.Pool.Despawn(gameObject); //Back to the pool (destroyed if it did not come from one)
    }
  }
}