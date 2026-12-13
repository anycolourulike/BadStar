using System;
using UnityEngine;
using UnityEngine.AI;

namespace Rambler.Mission
{
    //The person the mission is about (the contact now, the Chair later). Killed by the drone strike or shot down
    //like anyone else; plays a death and stops moving. Mission scripts listen to Killed or read IsDead.
    public class MissionTarget : MonoBehaviour
    {
        [SerializeField] string displayName = "Target";

        public bool IsDead { get; private set; }
        public string DisplayName => displayName;
        public static event Action<MissionTarget> Killed;

        Rambler.Attributes.Health health;

        //Animation event on the death clips (Health handles it on other characters)
        public void HitTheFloor() { }

        void Awake() => health = GetComponent<Rambler.Attributes.Health>();

        //Shot down the ordinary way: Health has already played the death
        void Update()
        {
            if (!IsDead && health != null && health.IsDead()) MarkDead();
        }

        public void Kill()
        {
            if (IsDead) return;
            var agent = GetComponent<NavMeshAgent>();
            if (agent != null && agent.enabled && agent.isOnNavMesh) agent.isStopped = true;
            var mover = GetComponent<Rambler.Movement.Mover>();
            if (mover != null) mover.enabled = false;
            //Through the character's animation (Animancer or Mecanim), with one of its deaths
            var anims = GetComponent<Rambler.Anim.CharacterAnimation>();
            if (anims == null && GetComponent<Animator>() != null) anims = Rambler.Anim.CharacterAnimation.For(this);
            if (anims != null) anims.Die(UnityEngine.Random.Range(2, 4));
            if (health != null && !health.IsDead()) health.isDead = true; //So squad and enemies stop treating them as alive
            foreach (var c in GetComponents<Collider>()) c.enabled = false;
            MarkDead();
        }

        void MarkDead()
        {
            IsDead = true;
            Debug.Log("[Mission] " + displayName + " killed");
            Killed?.Invoke(this);
        }
    }
}
