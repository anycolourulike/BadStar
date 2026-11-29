using UnityEngine;

namespace Rambler.Crew.Battle
{
    //The tactical map a ship battle is fought on: a layer far below the ship interior with the Titan contour surface
    //and a light for each ship. The Weapons screen's target picture is a still of the enemy ship's model (rendered once
    //by Tools > Company > Render Enemy Picture), so the battle needs no second ship model.
    //Built into the ShipBattle scene by Tools > Company > Build Tactical Space.
    public class TacticalSpace : MonoBehaviour
    {
        public static TacticalSpace Instance { get; private set; }

        public TacticalShip playerShip;
        public TacticalShip enemyShip;
        [Tooltip("A still of the enemy ship from above, nose to the right (Tools > Company > Render Enemy Picture).")]
        public Texture2D enemyPicture;
        [Tooltip("Where the ship sits in that picture (0-1), so the room areas land on it.")]
        public Rect enemyPictureShip = new Rect(0f, 0f, 1f, 1f);
        [Tooltip("Old scenes: an enemy model photographed live when there is no still.")]
        public Transform portrait;
        [Tooltip("Missile and rocket prefabs (TacticalMissile).")]
        public TacticalMissile missilePrefab;
        public TacticalMissile rocketPrefab;
        public TacticalMissile enemyRocketPrefab;

        void Awake() { Instance = this; }
        void OnDestroy() { if (Instance == this) Instance = null; }
    }
}
