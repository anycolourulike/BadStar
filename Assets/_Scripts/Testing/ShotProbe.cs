using UnityEngine;

namespace Rambler.Testing
{
    //Test tool: logs every shot this character fires: how far the gun has come up (CoverKneelAim aim weight), whether the
    //fire pose is playing, and how far the barrel points off the line to the target. Add it to a character in Play.
    public class ShotProbe : MonoBehaviour
    {
        public int shots, earlyShots;
        public float worstOffAngle, worstAimWeight = 1f;
        public float earlyAngle = 15f;
        public int maxLogs = 40;
        int logs;
        Rambler.Combat.Fighter fighter;
        Rambler.Combat.CoverKneelAim kneel;
        Rambler.Combat.ActiveWeapon hooked;
        static readonly System.Reflection.BindingFlags F = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        static readonly System.Reflection.FieldInfo aimField = typeof(Rambler.Combat.CoverKneelAim).GetField("aimWeight", F);
        static readonly System.Reflection.FieldInfo firingField = typeof(Rambler.Combat.CoverKneelAim).GetField("firing", F);

        void Start()
        {
            fighter = GetComponent<Rambler.Combat.Fighter>();
            kneel = GetComponent<Rambler.Combat.CoverKneelAim>();
        }

        void Update()
        {
            var gun = fighter != null ? fighter.activeWeapon : null;
            if (gun == hooked) return;
            if (hooked != null) hooked.Fired -= OnFired;
            hooked = gun;
            if (hooked != null) hooked.Fired += OnFired;
        }

        void OnFired()
        {
            shots++;
            float aimW = kneel != null ? (float)aimField.GetValue(kneel) : -1f;
            bool firing = kneel != null && (bool)firingField.GetValue(kneel);
            var muzzle = hooked.MuzPos();
            float off = -1f;
            if (muzzle != null && fighter.EnemyPos != null)
            {
                Vector3 to = fighter.EnemyPos.position + Vector3.up / 1.1f - muzzle.position;
                off = Vector3.Angle(muzzle.forward, to);
            }
            worstOffAngle = Mathf.Max(worstOffAngle, off);
            if (aimW >= 0f) worstAimWeight = Mathf.Min(worstAimWeight, aimW);
            bool early = off > earlyAngle || (aimW >= 0f && aimW < 0.9f);
            if (early) earlyShots++;
            if (logs++ < maxLogs)
                Debug.Log($"[ShotProbe] {(early ? "EARLY " : "")}shot {shots} {(fighter.weaponConfig != null ? fighter.weaponConfig.name : "")}: aimWeight={aimW:F2} firePose={firing} barrelOff={off:F1}° muzzleY={(muzzle != null ? muzzle.position.y - transform.position.y : 0f):F2}");
        }
    }
}
