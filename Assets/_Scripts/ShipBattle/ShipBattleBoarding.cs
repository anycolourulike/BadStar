using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using Rambler.Core;
using Rambler.Ship;

namespace Rambler.Crew.Battle
{
    //Boarding the enemy (the ShipBattle partial). Once their engines are down they're dead in space: BOARD (on the
    //battle bar or the Navigation screen) docks them against our starboard airlock (BoardingDock) and their crew take
    //up posts aboard. The ship-to-ship fight stops (no volleys, no boarders, our guns hold fire) and the squad
    //crosses over: put every one of their crew down to win "Boarded" (the victory reward, a bonus and their cargo).
    //Lose the squad and it's lost as usual. Boarders already aboard us keep fighting.
    public partial class ShipBattle
    {
        [Header("Boarding the enemy")]
        [Tooltip("Enemy crew waiting aboard their ship (uses the boarder prefabs).")]
        [SerializeField] int enemyCrew = 4;
        [Tooltip("Paid on top of the victory reward for taking the ship.")]
        [SerializeField] int boardedBonus = 1000;
        [Tooltip("What their cargo hold is worth.")]
        [SerializeField] int enemyCargo = 800;

        BoardingDock dock;
        readonly List<GameObject> defenders = new List<GameObject>();

        public bool Boarding { get; private set; }
        BoardingDock Dock => dock != null ? dock : (dock = BoardingDock.Find());
        public int DefendersAlive { get { defenders.RemoveAll(d => !ShipCharacters.IsAlive(d)); return defenders.Count; } }
        public int BoardedReward => victoryReward + boardedBonus + enemyCargo;
        public int Plunder => boardedBonus + enemyCargo;

        public bool CanBoard => State == BattleState.Fighting && !Boarding && BoardNote == null;

        //Why boarding isn't on (null when it is)
        public string BoardNote
        {
            get
            {
                if (!boarding || Dock == null || boarderPrefabs == null || boarderPrefabs.Length == 0) return "no boarding";
                if (Boarding) return "boarding";
                if (!EnemyEnginesDown) return "knock out their engines first";
                return null;
            }
        }

        public bool StartBoarding()
        {
            if (!CanBoard) return false;
            Boarding = true;
            Escaping = false;
            Dock.Dock();

            var posts = new List<Transform>(Dock.Posts);
            var spawner = FindObjectOfType<EnemySpawner>();
            for (int i = 0; i < enemyCrew && posts.Count > 0; i++)
            {
                var prefab = boarderPrefabs[boarderIndex++ % boarderPrefabs.Length];
                if (prefab == null) continue;
                var post = posts[i % posts.Count];
                var at = post.position + (i >= posts.Count ? new Vector3(Random.Range(-0.6f, 0.6f), 0f, Random.Range(-0.6f, 0.6f)) : Vector3.zero);
                if (NavMesh.SamplePosition(at, out var hit, 1.5f, NavMesh.AllAreas)) at = hit.position;
                var unit = Instantiate(prefab, at, post.rotation, transform);
                unit.name = prefab.name + " (" + enemyName + " crew)";
                unit.tag = "Enemy";
                var morale = unit.GetComponent<Rambler.Control.Morale>();
                if (morale == null) morale = unit.AddComponent<Rambler.Control.Morale>();
                morale.ConfineTo(Dock.aboard); //Their cowards hide aboard their own ship
                var agent = unit.GetComponent<NavMeshAgent>();
                if (agent != null && agent.isActiveAndEnabled) agent.Warp(at);
                defenders.Add(unit);
                if (spawner != null) spawner.RegisterEnemy(unit);
                StartCoroutine(Defend(unit, post));
            }
            Log("Docking clamps lock on and the starboard airlock opens. Board the " + enemyName + " and take down its " + defenders.Count + " crew!");
            Changed?.Invoke();
            return true;
        }

        //Each one holds its post until it sees someone to fight
        IEnumerator Defend(GameObject unit, Transform post)
        {
            yield return null;
            if (unit == null) yield break;
            var brain = unit.GetComponent<Rambler.Control.EnemyAI>();
            if (brain != null && brain.isActiveAndEnabled) brain.SetHome(post);
        }

        //While docked: only the fight aboard matters
        void BoardingUpdate(float dt)
        {
            ShieldsUpdate(dt);
            BreakersUpdate(dt);
            CrewUpdate(dt);
            RoomsUpdate(dt);
            if (State != BattleState.Fighting) return;
            if (DefendersAlive == 0) { End(BattleState.Boarded); return; }
            if (!SquadAlive()) End(BattleState.Lost);
            Changed?.Invoke();
        }
    }
}
