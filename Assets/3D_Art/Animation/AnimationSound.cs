using FMODUnity;
using UnityEngine;

public class AnimationSound : MonoBehaviour
{
    public void PlaySoundEffect(string path)
    {
        EventReference audio = FMODUnity.RuntimeManager.PathToEventReference(path);
        if (!audio.IsNull) AudioManager.PlayOneShot(audio, transform.position);
    }
}
