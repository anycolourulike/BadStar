using System.Collections;
using System.Collections.Generic;
using UnityEngine;


namespace Rambler.Core 
{
  public static class AudioManager
  {
    public enum WeaponSound
    {
        pistolShoot, 
        SMGShoot, 
        RifleShoot, 
        ShotgunShoot, 
        outOfAmmo,
        shieldHit,
        humanImpact,
        robotImpact,
        weaponReload,
        ShieldUp,
        DeathScreen,
    }
    
    public enum EnvironmentSound
    {       
          
        ObjectiveRecevived,    
        ObjectiveComplete,
        RadioMessageStart,
        RadioMessageFinish,
        RadioTalk1,
        RadioTalk2,
        RadioTalk3,
        DoorOpen,
        DoorClosed,
        Explosion1,
        Explosion2,
        alarm,        
    }

    public enum HumanSound
    {
        Death1,
        Death2,
        Death3,
        Death4,

        Hit1,
        Hit2,
        Hit3,
        Hit4,

        HumanHitSFX1,
        HumanHitSFX2,
        HumanAlert1,
        HumanAlert2,
        HumanHitGroundDeath,
    }

    public enum RockerSound
    {
        Flex,
        Jump,
        JumpLand,
        BoulderDust,
        BoulderLand,
        BoulderThrow,
        BoulderHit,
        SandFall
    }

    public enum TimbertoesSound
    {
        droneTarget,
        droneLaunch,
        droneExplosion,   
        timbertoesWins,
    }

    public enum AmbientSound
    {
        ambientMusic,
        SpaceShipBackground,
        RigBackground,
        CaveBackground,
        SurfaceBackground,
        SuspenseMusic,
        DeathScreen
    }

    //One-shot sounds play on pooled AudioSources (each used to be a new GameObject, most never removed)
    static GameObject oneShotTemplate;
    const int MaxOneShots = 32; //Most playing at once; the oldest is cut off past this

    static void PlayOneShot(AudioClip clip, Vector3 position, float spatialBlend)
    {
        if (clip == null) return;
        if (oneShotTemplate == null)
        {
            oneShotTemplate = new GameObject("OneShotSFX");
            oneShotTemplate.hideFlags = HideFlags.HideAndDontSave; //A template only: never in a scene, kept across loads
            oneShotTemplate.SetActive(false);
            var t = oneShotTemplate.AddComponent<AudioSource>();
            t.playOnAwake = false;
            t.maxDistance = 100f;
            t.rolloffMode = AudioRolloffMode.Linear;
            t.dopplerLevel = 0f;
        }
        var go = Pool.Spawn(oneShotTemplate, position, Quaternion.identity, null, clip.length + 0.1f, MaxOneShots);
        var source = go.GetComponent<AudioSource>();
        source.clip = clip;
        source.spatialBlend = spatialBlend;
        source.Play();
    }

    public static void PlayAmbientSound(AmbientSound ambientSFX)
    {
        GameObject soundGameObject = new GameObject("AmbientSFX"); 
        AudioSource audioSource = soundGameObject.AddComponent<AudioSource>();
        audioSource.clip = GetAmbientClip(ambientSFX);
        audioSource.spatialBlend = 0.0f;
        audioSource.volume = 0.1f;
        audioSource.loop = true;
        audioSource.Play();
    } 

    private static AudioClip GetAmbientClip(AmbientSound ambientSound)
    {
        foreach(GameAssets.AmbientAudioClip ambientClip in GameAssets.i.ambientAudioClipArray)
        {
            if(ambientClip.ambientSFX == ambientSound)
            {
                return ambientClip.ambientClip;
            }
        }
        Debug.Log(ambientSound + " not found!");
        return null;
    }

    public static void PlayRockerSound(RockerSound rockerSFX, Vector3 position)
    {
        PlayOneShot(GetRockerClip(rockerSFX), position, 1f);
    }

    private static AudioClip GetRockerClip(RockerSound rockerSound)
    {
        foreach (GameAssets.RockerAudioClip rockerClip in GameAssets.i.rockerAudioClipArray)
        {
            if (rockerClip.rockerSFX == rockerSound)
            {
                return rockerClip.rockerClip;
            }
        }
        Debug.Log(rockerSound + " not found!");
        return null;
    }

        public static void PlayTimbertoesSound(TimbertoesSound timbertoesSFX, Vector3 position)
        {
            PlayOneShot(GetTimbertoesClip(timbertoesSFX), position, 1f);
        }

        private static AudioClip GetTimbertoesClip(TimbertoesSound timbertoesSound)
        {
            foreach (GameAssets.TimbertoesAudioClip timbertoesClip in GameAssets.i.timbertoesAudioClipArray)
            {
                if (timbertoesClip.timbertoesSFX == timbertoesSound)
                {
                    return timbertoesClip.timbertoesClip;
                }
            }
            Debug.Log(timbertoesSound + " not found!");
            return null;
        }


        public static void PlayWeaponSound(WeaponSound weaponSFX, Vector3 position)
    {
        PlayOneShot(GetWeaponClip(weaponSFX), position, 1f);
    }  

    private static AudioClip GetWeaponClip(WeaponSound weaponSound)
    {
        foreach(GameAssets.WeaponAudioClip weaponClip in GameAssets.i.weaponAudioClipArray)
        {
            if(weaponClip.weaponSFX == weaponSound)
            {
                return weaponClip.weaponClip;
            }
        }
        Debug.Log(weaponSound + " not found!");
        return null;
    }

    public static void PlayEnvironmentSound(EnvironmentSound environmentSFX, Vector3 position)
    {
        PlayOneShot(GetEnvironmentClip(environmentSFX), position, 0.5f);
    } 

    private static AudioClip GetEnvironmentClip(EnvironmentSound environmentSound)
    {
        foreach(GameAssets.EnviromentAudioClip environmentClip in GameAssets.i.enviromentAudioClipArray)
        {
            if(environmentClip.enviromentSFX == environmentSound)
            {
                return environmentClip.enviromentClip;
            }
        }
        Debug.Log(environmentSound + " not found!");
        return null;
    }     

     public static void PlayHumanSound(HumanSound humanSound, Vector3 position)
    {
        PlayOneShot(GetHumanClip(humanSound), position, 1f);
    } 

    private static AudioClip GetHumanClip(HumanSound humanSound)
    {
        foreach(GameAssets.HumanAudioClip humanClip in GameAssets.i.humanAudioClipArray)
        {
            if(humanClip.humanSFX == humanSound)
            {
                return humanClip.humanClip;
            }
        }
        Debug.Log(humanSound + " not found!");
        return null;
    }
  }
} 