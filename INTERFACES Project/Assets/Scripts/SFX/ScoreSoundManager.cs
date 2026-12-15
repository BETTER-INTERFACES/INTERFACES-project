using UnityEngine;

/// <summary>
/// Joue un son quand le score augmente ou diminue.
/// A placer sur un GameObject de la scene (avec ou sans AudioSource, il sera ajoute si besoin).
/// Il s'abonne a UIManager.OnScoreChanged, donc aucune reference vers UIManager n'est necessaire.
/// </summary>
[RequireComponent(typeof(AudioSource))]
public class ScoreSoundManager : MonoBehaviour
{
    [Header("Sons")]
    [Tooltip("Un son est choisi au hasard dans la liste a chaque gain de score.")]
    public AudioClip[] gainClips;
    [Tooltip("Un son est choisi au hasard dans la liste a chaque perte de score.")]
    public AudioClip[] lossClips;

    [Header("Gros changements (optionnel)")]
    [Tooltip("A partir de cette valeur absolue, on joue les sons 'gros' si ils sont renseignes. 0 = desactive.")]
    public float bigChangeThreshold = 0f;
    public AudioClip bigGainClip;
    public AudioClip bigLossClip;

    [Header("Reglages")]
    [Range(0f, 1f)] public float volume = 1f;
    [Tooltip("Variation aleatoire de la hauteur du son (0 = aucune).")]
    [Range(0f, 0.3f)] public float pitchVariation = 0.05f;
    [Tooltip("Delai minimum entre deux sons, pour eviter la superposition.")]
    public float minDelay = 0.1f;

    private AudioSource source;
    private float lastPlayTime = -999f;

    private void Awake()
    {
        source = GetComponent<AudioSource>();
        source.playOnAwake = false;
        source.spatialBlend = 0f; // son 2D : audible partout, y compris au casque
    }

    private void OnEnable()
    {
        UIManager.OnScoreChanged += HandleScoreChanged;
    }

    private void OnDisable()
    {
        UIManager.OnScoreChanged -= HandleScoreChanged;
    }

    private void HandleScoreChanged(float delta)
    {
        if (Time.unscaledTime - lastPlayTime < minDelay) return;

        bool isGain = delta > 0f;
        bool isBig = bigChangeThreshold > 0f && Mathf.Abs(delta) >= bigChangeThreshold;

        AudioClip clip = null;
        if (isBig)
        {
            clip = isGain ? bigGainClip : bigLossClip;
        }
        if (clip == null)
        {
            clip = PickRandom(isGain ? gainClips : lossClips);
        }
        if (clip == null) return;

        source.pitch = 1f + Random.Range(-pitchVariation, pitchVariation);
        source.PlayOneShot(clip, volume);
        lastPlayTime = Time.unscaledTime;
    }

    private static AudioClip PickRandom(AudioClip[] clips)
    {
        if (clips == null || clips.Length == 0) return null;
        return clips[Random.Range(0, clips.Length)];
    }
}
