using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using Rambler.Anim;

//Builds the animation-set assets for the Animancer migration from the existing Animator Controllers, so nothing is
//copied by hand and the Animancer version starts out playing exactly what the controllers played:
//  Weapon sets (shared): Pistol, SMG, Shotgun (TacticalMoves pack) and Own Rifle / Own Pistol (original cover clips),
//  read from Player Controller; Rifle straight from the Pro Rifle Pack clips (no controller has them).
//  Character profiles: Squad, Hayes, Pervis, Guard, all from Player Controller (every character shares it since 9 Dec 2026;
//  the profiles are kept separate so a character can get its own clips later): own walks, unarmed aim, one-offs, deaths,
//  socials and the crossfade times.
//Re-running updates the assets in place (references to them survive).
public static class AnimationSetBuilder
{
    const string Root = "Assets/_Animations/Sets";
    const string SquadController = "Assets/_Prefabs/Weapons/Contollers/Player Controller.controller";

    const string RiflePack = "Assets/_Animations/Pro Rifle Pack";
    const string UpperBodyMaskPath = Root + "/UpperBody.mask";

    /// <summary>The overlay layer's humanoid mask: spine, head, arms, fingers and hand IK. The root, legs and foot IK
    /// stay with the body layer, so a shot, reload, draw or throw on top leaves the feet to the walk / idle under it.
    /// Made if it isn't there.</summary>
    public static AvatarMask UpperBodyMask()
    {
        var m = AssetDatabase.LoadAssetAtPath<AvatarMask>(UpperBodyMaskPath);
        if (m != null) return m;
        m = new AvatarMask();
        for (var part = AvatarMaskBodyPart.Root; part < AvatarMaskBodyPart.LastBodyPart; part++)
        {
            bool lower = part == AvatarMaskBodyPart.Root || part == AvatarMaskBodyPart.LeftLeg || part == AvatarMaskBodyPart.RightLeg ||
                         part == AvatarMaskBodyPart.LeftFootIK || part == AvatarMaskBodyPart.RightFootIK;
            m.SetHumanoidBodyPartActive(part, !lower);
        }
        AssetDatabase.CreateAsset(m, UpperBodyMaskPath);
        return m;
    }

    static readonly (string name, string controller, string overrideController)[] Profiles =
    {
        ("Squad", SquadController, null),
        ("Hayes", SquadController, null),
        ("Pervis", SquadController, null),
        ("Guard", SquadController, null),
    };

    [MenuItem("Tools/Animation/Build Animation Sets")]
    public static void BuildMenu()
    {
        string report = Build();
        Debug.Log(report);
        EditorUtility.DisplayDialog("Animation sets", report.Length > 1500 ? report.Substring(0, 1500) + "\n..." : report, "OK");
    }

    public static string Build()
    {
        var r = new StringBuilder();
        Folder(Root); Folder(Root + "/Weapons"); Folder(Root + "/Profiles");
        var squad = AssetDatabase.LoadAssetAtPath<AnimatorController>(SquadController);
        if (squad == null) return "Player Controller not found.";

        //Weapon sets from the squad controller (no overrides: the override controllers only swap unarmed clips)
        var sets = new Dictionary<string, WeaponAnimationSet>();
        var none = new Dictionary<AnimationClip, AnimationClip>();
        sets["Pistol"] = BuildPackSet(Asset<WeaponAnimationSet>("Weapons/Pistol"), squad, 1, none);
        sets["SMG"] = BuildPackSet(Asset<WeaponAnimationSet>("Weapons/SMG"), squad, 2, none);
        sets["Shotgun"] = BuildPackSet(Asset<WeaponAnimationSet>("Weapons/Shotgun"), squad, 3, none);
        sets["Own Rifle"] = BuildOwnSet(Asset<WeaponAnimationSet>("Weapons/Own Rifle"), squad, false, none);
        sets["Own Pistol"] = BuildOwnSet(Asset<WeaponAnimationSet>("Weapons/Own Pistol"), squad, true, none);
        sets["Rifle"] = BuildRifleSet(Asset<WeaponAnimationSet>("Weapons/Rifle"), r);
        foreach (var kv in sets) { EditorUtility.SetDirty(kv.Value); r.AppendLine("Weapon set " + kv.Key + ": " + Describe(kv.Value)); }


        foreach (var (name, controllerPath, overridePath) in Profiles)
        {
            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(controllerPath);
            var map = new Dictionary<AnimationClip, AnimationClip>();
            RuntimeAnimatorController source = controller;
            if (overridePath != null)
            {
                var oc = AssetDatabase.LoadAssetAtPath<AnimatorOverrideController>(overridePath);
                if (oc != null)
                {
                    source = oc;
                    var pairs = new List<KeyValuePair<AnimationClip, AnimationClip>>();
                    oc.GetOverrides(pairs);
                    foreach (var p in pairs) if (p.Key != null && p.Value != null) map[p.Key] = p.Value;
                }
                else r.AppendLine("  Override controller missing: " + overridePath);
            }
            var profile = Asset<CharacterAnimationProfile>("Profiles/" + name);
            BuildProfile(profile, controller, map, sets);
            profile.source = source;
            EditorUtility.SetDirty(profile);
            r.AppendLine("Profile " + name + ": " + Describe(profile) + (map.Count > 0 ? " (" + map.Count + " override clips)" : ""));
        }
        AssetDatabase.SaveAssets();
        r.Insert(0, "Animation sets written to " + Root + "\n");
        return r.ToString();
    }

    // ---------- weapon sets ----------

    //Rifles: the Pro Rifle Pack (Mixamo) holds a rifle in both hands throughout. CoverKneelAim fits the rifle along the line
    //between the hands of its aiming idle and puts the left hand on the fore-grip, so no weapon rig is needed.
    //Tall cover: hide facing the wall in the idle, step out past the edge and fire on the aim (no lean clips).
    static WeaponAnimationSet BuildRifleSet(WeaponAnimationSet s, StringBuilder r)
    {
        var clips = new Dictionary<string, AnimationClip>();
        foreach (var g in AssetDatabase.FindAssets("t:AnimationClip", new[] { RiflePack }))
            foreach (var o in AssetDatabase.LoadAllAssetsAtPath(AssetDatabase.GUIDToAssetPath(g)))
                if (o is AnimationClip c && !c.name.StartsWith("__")) clips[c.name] = c;
        AnimClip C(string n)
        {
            if (clips.TryGetValue("Rifle " + n, out var c)) return AnimClip.Of(c);
            r.AppendLine("  Rifle pack clip missing: " + n);
            return default;
        }
        s.packSet = 4; s.oneHanded = false;
        var idle = C("idle"); var aimIdle = C("idle aiming");
        //Walk / run thresholds and directions from the clips' own root motion
        var loco = new[] { idle, C("walk forward"), C("run forward") };
        s.locomotion = new LinearMix { clips = loco, thresholds = new[] { 0f, Forward(loco[1]), Forward(loco[2]) } };
        var dirs = new List<AnimClip> { aimIdle }; var pos = new List<Vector2> { Vector2.zero };
        foreach (var gait in new[] { "walk", "run" })
            foreach (var d in new[] { "forward", "forward right", "right", "backward right", "backward", "backward left", "left", "forward left" })
            {
                var c = C(gait + " " + d);
                if (!c.IsSet) continue;
                dirs.Add(c); pos.Add(RifleLegsBuilder.Speed(c.clip));
            }
        s.aimMove = new DirectionalMix { clips = dirs.ToArray(), positions = pos.ToArray() };
        var crouch = C("idle crouching"); var crouchAim = C("idle crouching aiming");
        s.lowCoverHide = new[] { crouch, crouch, crouch };
        s.lowCoverFire = new[] { crouchAim, crouchAim, crouchAim };
        s.highCoverHideLeft = new[] { idle, idle, idle };
        s.highCoverHideRight = new[] { idle, idle, idle };
        s.highCoverShootLeft = s.highCoverShootRight = default;
        s.shoot = s.shootLeanLeft = s.shootLeanRight = s.reload = default;
        return s;
    }

    static float Forward(AnimClip c) => c.IsSet ? RifleLegsBuilder.Speed(c.clip).y : 0f;

    static WeaponAnimationSet BuildPackSet(WeaponAnimationSet s, AnimatorController c, int set, Dictionary<AnimationClip, AnimationClip> map)
    {
        var b = c.layers[0].stateMachine;
        s.packSet = set; s.oneHanded = set == 1;
        s.locomotion = Linear(Child(Motion(b, "locomotion"), set), map, Speed(b, "locomotion"));
        s.aimMove = Directional(Child(Motion(b, "Aim Locomotion"), set), map, Speed(b, "Aim Locomotion"));
        s.lowCoverHide = Variants(Motion(b, "Cover Low"), map, Speed(b, "Cover Low"), set);
        s.lowCoverFire = Variants(Motion(b, "Cover Low Fire"), map, Speed(b, "Cover Low Fire"), set);
        s.highCoverHideLeft = Variants(Motion(b, "Stand Corner Hide L"), map, Speed(b, "Stand Corner Hide L"), set);
        s.highCoverHideRight = Variants(Motion(b, "Stand Corner Hide R"), map, Speed(b, "Stand Corner Hide R"), set);
        s.highCoverShootLeft = ClipAt(Motion(b, "Corner Shoot L"), map, Speed(b, "Corner Shoot L"), set);
        s.highCoverShootRight = ClipAt(Motion(b, "Corner Shoot R"), map, Speed(b, "Corner Shoot R"), set);
        var upper = Layer(c, "Pack Upper");
        if (upper != null)
        {
            s.shoot = ClipAt(Motion(upper, "Pack Shoot"), map, Speed(upper, "Pack Shoot"), 0, set);
            s.shootLeanRight = ClipAt(Motion(upper, "Pack Shoot"), map, Speed(upper, "Pack Shoot"), 1, set);
            s.shootLeanLeft = ClipAt(Motion(upper, "Pack Shoot"), map, Speed(upper, "Pack Shoot"), 2, set);
            s.reload = ClipAt(Motion(upper, "Pack Reload"), map, Speed(upper, "Pack Reload"), set);
        }
        return s;
    }

    static WeaponAnimationSet BuildOwnSet(WeaponAnimationSet s, AnimatorController c, bool pistol, Dictionary<AnimationClip, AnimationClip> map)
    {
        var b = c.layers[0].stateMachine;
        float p = pistol ? 1f : 0f;
        s.packSet = 0; s.oneHanded = pistol;
        s.locomotion = new LinearMix(); s.aimMove = new DirectionalMix(); //The character's own walk and unarmed aim
        s.lowCoverHide = Variants(Motion(b, "Cover Low"), map, Speed(b, "Cover Low"), 0, -1, p);
        s.lowCoverFire = Variants(Motion(b, "Cover Low Fire"), map, Speed(b, "Cover Low Fire"), 0);
        s.highCoverHideLeft = Variants(Motion(b, "Stand Corner Hide L"), map, Speed(b, "Stand Corner Hide L"), 0, -1, p);
        s.highCoverHideRight = Variants(Motion(b, "Stand Corner Hide R"), map, Speed(b, "Stand Corner Hide R"), 0, -1, p);
        s.highCoverShootLeft = ClipAt(Motion(b, "Corner Shoot L"), map, Speed(b, "Corner Shoot L"), 0, p);
        s.highCoverShootRight = ClipAt(Motion(b, "Corner Shoot R"), map, Speed(b, "Corner Shoot R"), 0, p);
        s.shoot = s.shootLeanLeft = s.shootLeanRight = s.reload = default; //No pack overlays for own clips
        return s;
    }

    //Three cover variants: path with -1 where the variant goes
    static AnimClip[] Variants(Motion m, Dictionary<AnimationClip, AnimationClip> map, float speed, float first, float variantSlot = -1, float after = float.NaN)
    {
        var a = new AnimClip[3];
        for (int v = 0; v < 3; v++)
            a[v] = float.IsNaN(after) ? ClipAt(m, map, speed, first, v) : ClipAt(m, map, speed, first, v, after);
        return a;
    }

    // ---------- profiles ----------

    //Blade in hand: the unarmed idle and walk, then a one-handed combat run (AllStar 1HCombatRunF, 5.28 m/s) in place of the
    //unarmed sprint (3.26 m/s), which slid at running pace. Its threshold is its own speed, so Mover can match it.
    const string MeleeRunPath = "Assets/AllStarCharacterLibray/RootAnimsMale/BaseMale@1HCombatRunF.fbx";
    static LinearMix MeleeMix(LinearMix unarmed)
    {
        AnimationClip run = null;
        foreach (var a in AssetDatabase.LoadAllAssetsAtPath(MeleeRunPath))
            if (a is AnimationClip c && !c.name.StartsWith("__preview")) run = c;
        if (run == null || unarmed == null || unarmed.clips.Length < 2) return new LinearMix();
        return new LinearMix
        {
            clips = new[] { unarmed.clips[0], unarmed.clips[1], AnimClip.Of(run) },
            thresholds = new[] { unarmed.thresholds[0], unarmed.thresholds[1], Mathf.Round(run.averageSpeed.magnitude * 100f) / 100f }
        };
    }

    static void BuildProfile(CharacterAnimationProfile p, AnimatorController c, Dictionary<AnimationClip, AnimationClip> map, Dictionary<string, WeaponAnimationSet> sets)
    {
        var b = c.layers[0].stateMachine;
        var unarmed = Child(Motion(b, "locomotion"), 0);
        var ubt = unarmed as BlendTree;
        float locoSpeed = Speed(b, "locomotion");
        if (ubt != null && ubt.blendParameter == "WeaponPose")
        {
            p.unarmed = Linear(Child(unarmed, 0), map, locoSpeed);
            p.ownPistol = Linear(Child(unarmed, 1), map, locoSpeed);
            p.ownRifle = Linear(Child(unarmed, 2), map, locoSpeed);
        }
        else
        {
            p.unarmed = Linear(unarmed, map, locoSpeed);
            p.ownPistol = new LinearMix(); p.ownRifle = new LinearMix();
        }
        p.meleeLocomotion = MeleeMix(p.unarmed);
        var aim0 = Child(Motion(b, "Aim Locomotion"), 0);
        if (aim0 is BlendTree) p.unarmedAim = Directional(aim0, map, Speed(b, "Aim Locomotion"));
        else p.unarmedAim = new DirectionalMix { clips = new[] { Resolve(aim0 as AnimationClip, map, 1f, false) }, positions = new[] { Vector2.zero } };
        p.locomotionFootIK = State(b, "locomotion")?.iKOnFeet ?? false;
        p.aimFootIK = State(b, "Aim Locomotion")?.iKOnFeet ?? true;

        //Not the controller's "Pack Upper" mask: it has every humanoid part on (legs too), so the overlays drove the whole body
        p.upperBodyMask = UpperBodyMask();
        p.ownRifleSet = sets["Own Rifle"]; p.ownPistolSet = sets["Own Pistol"];
        p.pistolSet = sets["Pistol"]; p.smgSet = sets["SMG"]; p.shotgunSet = sets["Shotgun"]; p.rifleSet = sets["Rifle"];

        p.aimFadeIn = TransitionTime(State(b, "locomotion"), "Aim Locomotion", 0.2f);
        p.aimFadeOut = TransitionTime(State(b, "Aim Locomotion"), "locomotion", 0.2f);
        p.coverFadeIn = AnyTime(b, "Cover Low", 0.25f);
        p.coverFadeOut = TransitionTime(State(b, "Cover Low"), "locomotion", 0.25f);
        p.cornerShootFadeIn = AnyTime(b, "Corner Shoot R", 0.2f);
        p.cornerShootFadeOut = TransitionTime(State(b, "Corner Shoot R"), "locomotion", 0.2f);
        p.lowFireFadeIn = AnyTime(b, "Cover Low Fire", 0.2f);
        p.lowFireFadeOut = TransitionTime(State(b, "Cover Low Fire"), "locomotion", 0.2f);
        p.socialFade = AnyTime(b, "Social Talk", 0.35f);
        p.sprintBreakOut = 1000f;
        foreach (var t in b.anyStateTransitions)
            if (t.destinationState != null && t.destinationState.name == "locomotion")
                foreach (var cond in t.conditions) if (cond.parameter == "forwardSpeed" && cond.mode == AnimatorConditionMode.Greater) p.sprintBreakOut = cond.threshold;

        p.melee = Action(b, map, "Attack", fadeInFrom: "locomotion");
        p.hit = Action(b, map, "Melee_Hit_Fullbody_A", "Melee_Hit_Fullbody_C");
        p.hitAlt = State(b, "Melee_Hit_Fullbody_A") != null ? Action(b, map, "Melee_Hit_Fullbody_C") : new ActionClip();
        p.deaths = new[] { Action(b, map, "Death 1"), Action(b, map, "Death 2"), Action(b, map, "Death 3") };
        p.use = Action(b, map, "Use");
        p.shield = Action(b, map, "Shield");
        p.pickUp = Action(b, map, "PickUp");
        p.pickUpHead = Action(b, map, "PickUpHead");
        p.roll = Action(b, map, "Sprinting Forward Roll");
        p.throwGrenade = Action(b, map, "Throw Grenade", "ThrowGrenade");
        p.empAttack = Action(b, map, "EMP Attack");
        p.launchDrone = Action(b, map, "LaunchDrone");
        p.kneelDown = Action(b, map, "Kneel", "Pistol Stand To Kneel");
        p.kneelIdle = Action(b, map, "Crouching");
        p.standUp = Action(b, map, "StandUp");
        p.socialTalk = Action(b, map, "Social Talk");
        p.socialListen = Action(b, map, "Social Listen");
        p.socialSmoke = Action(b, map, "Social Smoke");

        //Draws (Mixamo, Humanoid): times measured on the clips (right hand at the holster, gun up and still)
        p.drawLong = Draw(DrawLongClip, 1.6f, start: 0.25f, grab: 0.7f, ready: 1.85f);
        p.drawShort = Draw(DrawShortClip, 1.6f, start: 0.1f, grab: 0.5f, ready: 1.45f);

        //Blade cuts, played in this order: times measured on the clips (wind-up, the right hand's fastest point, settled).
        //The combo clip holds three cuts back to back, so they follow straight on from each other.
        var slash = AssetDatabase.LoadAssetAtPath<AnimationClip>(SwordSlashClip);
        var outward = FbxClip(SwordOutwardClip);
        var combo = FbxClip(SwordComboClip);
        p.bladeSwings = new[]
        {
            Swing(slash, SwingSpeed, start: 0.35f, hit: 1.0f, end: 1.5f),
            Swing(outward, SwingSpeed, start: 0.25f, hit: 0.88f, end: 1.35f),
            Swing(combo, SwingSpeed, start: 0.35f, hit: 1.0f, end: 1.4f),
            Swing(combo, SwingSpeed, start: 1.4f, hit: 2.0f, end: 2.4f),
            Swing(combo, SwingSpeed, start: 2.4f, hit: 3.0f, end: 3.45f),
        };
        p.bladeSwings = System.Array.FindAll(p.bladeSwings, s => s.IsSet);
        if (p.bladeSwings.Length == 0) Debug.LogWarning("[AnimSets] no blade swing clips found");

        //Sneaking (ThirdPersonCoverShooter crouch clips): crouched idle, then the crouch walk at its own forward speed
        p.sneakUnarmed = Sneak("Crouch_Idle", "Crouch_Forward");
        p.sneakPistol = Sneak("Pistol_Crouch_Idle_001", "Pistol_Crouch_Forward");
        p.sneakRifle = Sneak("Rifle_Crouch_Idle", "Rifle_Crouch_Forward_002");
    }

    const string CrouchFolder = "Assets/ThirdPersonCoverShooter/Animations/";

    static LinearMix Sneak(string idle, string walk)
    {
        var i = FbxClip(CrouchFolder + idle + ".fbx");
        var w = FbxClip(CrouchFolder + walk + ".fbx");
        if (i == null || w == null) return new LinearMix();
        var clips = new[] { AnimClip.Of(i), AnimClip.Of(w) };
        //The clip's own average root speed (Unity's figure): with it the planted foot slid 0.45 m/s, as on a normal walk;
        //the rifle-legs measure (1.52-1.76) made it 0.66 (tested on Rambler, 13 Dec 2026)
        return new LinearMix { clips = clips, thresholds = new[] { 0f, w.apparentSpeed } };
    }

    const string DrawLongClip = "Assets/_Animations/Misc/miner3@Grab Rifle From The Side.fbx";
    const string DrawShortClip = "Assets/_Animations/Misc/SecTeamLead@Drawing Gun.fbx";
    const string SwordSlashClip = "Assets/_Animations/Melee/Sword Slash.anim";
    const string SwordOutwardClip = "Assets/_Animations/Rambler/Rambler Anims/Rambler Custom/Stable Sword Outward Slash.fbx";
    const string SwordComboClip = "Assets/_Animations/Rambler/Rambler Anims/Rambler Custom/One Hand Sword Combo.fbx";
    const float SwingSpeed = 1.8f; //Each cut strikes about a third of a second after it starts

    static AnimationClip FbxClip(string fbx)
    {
        foreach (var o in AssetDatabase.LoadAllAssetsAtPath(fbx))
            if (o is AnimationClip c && !c.name.StartsWith("__preview")) return c;
        Debug.LogWarning("[AnimSets] clip missing: " + fbx);
        return null;
    }

    static SwingClip Swing(AnimationClip clip, float speed, float start, float hit, float end) =>
        clip == null ? new SwingClip() : new SwingClip { anim = AnimClip.Of(clip, speed), start = start, hit = hit, end = end };

    static DrawClip Draw(string fbx, float speed, float start, float grab, float ready)
    {
        AnimationClip clip = null;
        foreach (var o in AssetDatabase.LoadAllAssetsAtPath(fbx))
            if (o is AnimationClip c && !c.name.StartsWith("__preview")) clip = c;
        if (clip == null) { Debug.LogWarning("[AnimSets] draw clip missing: " + fbx); return new DrawClip(); }
        return new DrawClip { anim = AnimClip.Of(clip, speed), start = start, grab = grab, ready = ready };
    }

    //A one-off state: its clip and speed, the Any State fade into it, and when / how it hands back
    static ActionClip Action(AnimatorStateMachine b, Dictionary<AnimationClip, AnimationClip> map, string name, string alt = null, string fadeInFrom = null)
    {
        var st = State(b, name) ?? (alt != null ? State(b, alt) : null);
        var a = new ActionClip();
        if (st == null) return a;
        var clip = st.motion as AnimationClip;
        a.anim = clip != null ? Resolve(clip, map, st.speed, st.mirror) : default;
        a.footIK = st.iKOnFeet;
        a.fadeIn = fadeInFrom != null ? TransitionTime(State(b, fadeInFrom), st.name, 0.25f) : AnyTime(b, st.name, 0.25f);
        a.exitTime = 0f; a.fadeOut = 0.25f;
        foreach (var t in st.transitions)
        {
            if (t.conditions.Length > 0 || !t.hasExitTime) continue;
            a.exitTime = t.exitTime; a.fadeOut = Seconds(t, clip, st.speed);
            break;
        }
        return a;
    }

    // ---------- reading the controller ----------

    static AnimatorStateMachine Layer(AnimatorController c, string name)
    {
        foreach (var l in c.layers) if (l.name == name) return l.stateMachine;
        return null;
    }

    static AnimatorState State(AnimatorStateMachine sm, string name)
    {
        foreach (var s in sm.states) if (s.state.name == name) return s.state;
        foreach (var ch in sm.stateMachines) { var f = State(ch.stateMachine, name); if (f != null) return f; }
        return null;
    }

    static Motion Motion(AnimatorStateMachine sm, string state) => State(sm, state)?.motion;
    static float Speed(AnimatorStateMachine sm, string state) => State(sm, state)?.speed ?? 1f;

    //The child of a 1D blend tree at this threshold (a plain clip answers for every threshold)
    static Motion Child(Motion m, float threshold)
    {
        var bt = m as BlendTree;
        if (bt == null) return m;
        foreach (var c in bt.children) if (Mathf.Abs(c.threshold - threshold) < 0.01f) return c.motion;
        return null;
    }

    //Down nested 1D trees by thresholds to one clip; a clip reached early answers for the rest of the path
    static AnimClip ClipAt(Motion m, Dictionary<AnimationClip, AnimationClip> map, float stateSpeed, params float[] path)
    {
        float timeScale = 1f; bool mirror = false;
        foreach (float t in path)
        {
            var bt = m as BlendTree;
            if (bt == null) break;
            Motion next = null;
            foreach (var c in bt.children)
                if (Mathf.Abs(c.threshold - t) < 0.01f) { next = c.motion; timeScale = c.timeScale; mirror = c.mirror; break; }
            m = next;
        }
        return Resolve(m as AnimationClip, map, stateSpeed * timeScale, mirror);
    }

    static LinearMix Linear(Motion m, Dictionary<AnimationClip, AnimationClip> map, float stateSpeed)
    {
        var mix = new LinearMix();
        var bt = m as BlendTree;
        if (bt == null) return mix;
        var clips = new List<AnimClip>(); var th = new List<float>();
        foreach (var c in bt.children)
        {
            if (!(c.motion is AnimationClip clip)) continue;
            clips.Add(Resolve(clip, map, stateSpeed * c.timeScale, c.mirror)); th.Add(c.threshold);
        }
        mix.clips = clips.ToArray(); mix.thresholds = th.ToArray();
        return mix;
    }

    static DirectionalMix Directional(Motion m, Dictionary<AnimationClip, AnimationClip> map, float stateSpeed)
    {
        var mix = new DirectionalMix();
        var bt = m as BlendTree;
        if (bt == null) return mix;
        var clips = new List<AnimClip>(); var pos = new List<Vector2>();
        foreach (var c in bt.children)
        {
            if (!(c.motion is AnimationClip clip)) continue;
            clips.Add(Resolve(clip, map, stateSpeed * c.timeScale, c.mirror)); pos.Add(c.position);
        }
        mix.clips = clips.ToArray(); mix.positions = pos.ToArray();
        return mix;
    }

    static AnimClip Resolve(AnimationClip clip, Dictionary<AnimationClip, AnimationClip> map, float speed, bool mirror)
    {
        if (clip == null) return default;
        if (map.TryGetValue(clip, out var o)) clip = o;
        return AnimClip.Of(clip, speed, mirror);
    }

    //Any State -> state fade, in seconds
    static float AnyTime(AnimatorStateMachine sm, string state, float fallback)
    {
        foreach (var t in sm.anyStateTransitions)
            if (t.destinationState != null && t.destinationState.name == state)
                return Seconds(t, t.destinationState.motion as AnimationClip, t.destinationState.speed);
        return fallback;
    }

    static float TransitionTime(AnimatorState from, string to, float fallback)
    {
        if (from == null) return fallback;
        foreach (var t in from.transitions)
            if (t.destinationState != null && t.destinationState.name == to) return Seconds(t, from.motion as AnimationClip, from.speed);
        return fallback;
    }

    //Transition durations are seconds when fixed, else a share of the source clip's length
    static float Seconds(AnimatorStateTransition t, AnimationClip sourceClip, float sourceSpeed)
    {
        if (t.hasFixedDuration || sourceClip == null) return t.duration;
        return t.duration * sourceClip.length / Mathf.Max(0.01f, Mathf.Abs(sourceSpeed));
    }

    // ---------- assets and reports ----------

    static void Folder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        int i = path.LastIndexOf('/');
        AssetDatabase.CreateFolder(path.Substring(0, i), path.Substring(i + 1));
    }

    static T Asset<T>(string name) where T : ScriptableObject
    {
        string path = Root + "/" + name + ".asset";
        var a = AssetDatabase.LoadAssetAtPath<T>(path);
        if (a != null) return a;
        a = ScriptableObject.CreateInstance<T>();
        AssetDatabase.CreateAsset(a, path);
        return a;
    }

    static int Count(AnimClip[] a) { int n = 0; if (a != null) foreach (var c in a) if (c.IsSet) n++; return n; }

    static string Describe(WeaponAnimationSet s) =>
        "walk " + s.locomotion.clips.Length + ", aim-move " + s.aimMove.clips.Length +
        ", low cover " + Count(s.lowCoverHide) + "/" + Count(s.lowCoverFire) +
        ", tall cover " + Count(s.highCoverHideLeft) + "+" + Count(s.highCoverHideRight) +
        ", lean shots " + (s.highCoverShootLeft.IsSet ? 1 : 0) + "+" + (s.highCoverShootRight.IsSet ? 1 : 0) +
        ", overlays " + (s.shoot.IsSet ? "shoot " : "") + (s.shootLeanRight.IsSet ? "leanR " : "") + (s.shootLeanLeft.IsSet ? "leanL " : "") + (s.reload.IsSet ? "reload" : "");

    static string Describe(CharacterAnimationProfile p)
    {
        int actions = 0; var missing = new List<string>();
        foreach (var (n, a) in new[] { ("melee", p.melee), ("hit", p.hit), ("use", p.use), ("shield", p.shield), ("pickUp", p.pickUp), ("pickUpHead", p.pickUpHead),
                                       ("roll", p.roll), ("throw", p.throwGrenade), ("emp", p.empAttack), ("drone", p.launchDrone), ("kneel", p.kneelDown),
                                       ("talk", p.socialTalk), ("listen", p.socialListen), ("smoke", p.socialSmoke) })
            if (a != null && a.IsSet) actions++; else missing.Add(n);
        int deaths = 0; foreach (var d in p.deaths) if (d != null && d.IsSet) deaths++;
        return "unarmed " + p.unarmed.clips.Length + (p.ownPistol.IsSet ? ", own pistol walk " + p.ownPistol.clips.Length : "") +
               (p.ownRifle.IsSet ? ", own rifle walk " + p.ownRifle.clips.Length : "") + ", unarmed aim " + p.unarmedAim.clips.Length +
               ", deaths " + deaths + ", actions " + actions + (missing.Count > 0 ? " (none for: " + string.Join(", ", missing) + ")" : "");
    }

    static string Compare(WeaponAnimationSet a, WeaponAnimationSet b)
    {
        var d = new StringBuilder();
        void Clip(string n, AnimClip x, AnimClip y) { if (x.clip != y.clip || !Mathf.Approximately(x.speed, y.speed) || x.mirror != y.mirror) d.Append(n + " "); }
        void Arr(string n, AnimClip[] x, AnimClip[] y) { for (int i = 0; i < Mathf.Max(x.Length, y.Length); i++) Clip(n + i, i < x.Length ? x[i] : default, i < y.Length ? y[i] : default); }
        Arr("walk", a.locomotion.clips, b.locomotion.clips); Arr("aim", a.aimMove.clips, b.aimMove.clips);
        Arr("lowHide", a.lowCoverHide, b.lowCoverHide); Arr("lowFire", a.lowCoverFire, b.lowCoverFire);
        Arr("hideL", a.highCoverHideLeft, b.highCoverHideLeft); Arr("hideR", a.highCoverHideRight, b.highCoverHideRight);
        Clip("shootL", a.highCoverShootLeft, b.highCoverShootLeft); Clip("shootR", a.highCoverShootRight, b.highCoverShootRight);
        Clip("shoot", a.shoot, b.shoot); Clip("leanR", a.shootLeanRight, b.shootLeanRight); Clip("leanL", a.shootLeanLeft, b.shootLeanLeft); Clip("reload", a.reload, b.reload);
        return d.ToString();
    }
}
