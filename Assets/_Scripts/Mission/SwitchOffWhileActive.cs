using UnityEngine;

namespace Rambler.Mission
{
    //For a Sandbox scenario without a ScenarioDirector (Waves): switches these objects off while this scenario root is
    //on, the same as ScenarioDirector.switchOffAtStart. ScenarioSwitcher only turns on the chosen scenario's root, so
    //this runs only for that scenario. The objects come back with the next scene load.
    public class SwitchOffWhileActive : MonoBehaviour
    {
        [Tooltip("Switched off while this scenario runs (e.g. the armed line-up in the corner, who would join the fight).")]
        [SerializeField] GameObject[] targets = new GameObject[0];

        void OnEnable()
        {
            if (targets == null) return;
            foreach (var g in targets) if (g != null) g.SetActive(false);
        }
    }
}
