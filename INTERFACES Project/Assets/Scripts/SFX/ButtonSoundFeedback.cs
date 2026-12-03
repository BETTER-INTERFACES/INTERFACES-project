using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Ajoute un son au survol (hover) et au clic sur un element d'UI.
/// Compatible PC (souris, clavier, manette) et XR (rayon des controleurs, poke)
/// car il repose sur les evenements standards de l'EventSystem.
///
/// Le son est joue par un AudioSource independant du bouton : il n'est donc pas
/// coupe si le clic desactive ou detruit le bouton (ou son parent).
///
/// Utilisation : ajouter ce composant sur un Button (ou tout objet UI),
/// puis assigner les AudioClip.
///
/// Pour des objets 3D XR (XRSimpleInteractable, XRGrabInteractable), appeler
/// PlayHover() et PlayClick() depuis les UnityEvents Hover Entered / Select Entered.
/// </summary>
[DisallowMultipleComponent]
[AddComponentMenu("UI/Button Sound Feedback")]
public class ButtonSoundFeedback : MonoBehaviour,
    IPointerEnterHandler,
    IPointerDownHandler,
    IPointerClickHandler,
    ISelectHandler
{
    public enum ClickTrigger
    {
        /// <summary>Au relachement, comme l'evenement onClick du Button.</summary>
        OnPointerClick,
        /// <summary>A l'appui, plus reactif et independant de l'onClick.</summary>
        OnPointerDown
    }

    [Header("Sons")]
    [SerializeField] private AudioClip hoverClip;
    [SerializeField] private AudioClip clickClip;

    [Header("Volumes")]
    [SerializeField, Range(0f, 1f)] private float hoverVolume = 0.5f;
    [SerializeField, Range(0f, 1f)] private float clickVolume = 0.8f;

    [Header("Variation de pitch")]
    [Tooltip("Rend le son moins repetitif en variant legerement la hauteur.")]
    [SerializeField] private bool randomizePitch = true;
    [SerializeField] private Vector2 pitchRange = new Vector2(0.95f, 1.05f);

    [Header("Comportement")]
    [Tooltip("Moment ou le son de clic est joue.")]
    [SerializeField] private ClickTrigger clickTrigger = ClickTrigger.OnPointerClick;
    [Tooltip("Delai minimum entre deux sons de survol, evite le spam quand le rayon XR tremble.")]
    [SerializeField] private float hoverCooldown = 0.08f;
    [Tooltip("Joue aussi le son de survol lors d'une selection (navigation clavier ou manette). Attention : un clic souris selectionne aussi le bouton.")]
    [SerializeField] private bool playHoverOnSelect = false;
    [Tooltip("Ne joue aucun son si le Selectable (Button, Toggle...) n'est pas interactable.")]
    [SerializeField] private bool respectInteractable = true;

    [Header("Audio")]
    [Tooltip("Optionnel. Groupe de mixage pour les sons d'UI.")]
    [SerializeField] private AudioMixerGroup outputMixerGroup;
    [Tooltip("Active la spatialisation 3D. Utile pour un Canvas en World Space en XR, sinon laisser desactive (son 2D).")]
    [SerializeField] private bool spatialSound = false;

    private Selectable selectable;
    private float lastHoverTime = -999f;

    // Etat memorise a l'appui, pour ne pas dependre de l'ordre d'execution
    // entre ce script et le Button (qui peut se desactiver dans son onClick).
    private bool pressRecorded;
    private bool interactableAtPress = true;

    // AudioSource partage pour les sons 2D, sur un objet qui survit aux changements de scene.
    private static AudioSource sharedSource;

    private void Awake()
    {
        selectable = GetComponent<Selectable>();
    }

    // Souris, rayon XR, touch : tout passe par l'EventSystem
    public void OnPointerEnter(PointerEventData eventData)
    {
        PlayHover();
    }

    public void OnPointerDown(PointerEventData eventData)
    {
        pressRecorded = true;
        interactableAtPress = IsInteractableNow();

        if (clickTrigger == ClickTrigger.OnPointerDown && interactableAtPress)
        {
            Play(clickClip, clickVolume);
        }
    }

    public void OnPointerClick(PointerEventData eventData)
    {
        // Si l'appui a ete enregistre, on utilise l'etat de ce moment la.
        // Sinon (ex : clic declenche sans appui), on teste l'etat actuel.
        bool allowed = pressRecorded ? interactableAtPress : IsInteractableNow();
        pressRecorded = false;

        if (clickTrigger == ClickTrigger.OnPointerClick && allowed)
        {
            Play(clickClip, clickVolume);
        }
    }

    // Navigation clavier ou manette
    public void OnSelect(BaseEventData eventData)
    {
        if (playHoverOnSelect)
        {
            PlayHover();
        }
    }

    /// <summary>Peut etre appelee depuis un UnityEvent (ex : XR Hover Entered).</summary>
    public void PlayHover()
    {
        if (!IsInteractableNow()) return;

        // unscaledTime pour fonctionner meme quand le jeu est en pause
        if (Time.unscaledTime - lastHoverTime < hoverCooldown) return;
        lastHoverTime = Time.unscaledTime;

        Play(hoverClip, hoverVolume);
    }

    /// <summary>Peut etre appelee depuis un UnityEvent (ex : XR Select Entered).</summary>
    public void PlayClick()
    {
        if (!IsInteractableNow()) return;
        Play(clickClip, clickVolume);
    }

    private bool IsInteractableNow()
    {
        if (!respectInteractable || selectable == null) return true;
        return selectable.IsInteractable();
    }

    private void Play(AudioClip clip, float volume)
    {
        if (clip == null) return;

        float pitch = randomizePitch
            ? Random.Range(pitchRange.x, pitchRange.y)
            : 1f;

        if (spatialSound)
        {
            PlaySpatialDetached(clip, volume, pitch, transform.position);
        }
        else
        {
            PlayShared2D(clip, volume, pitch);
        }
    }

    private void PlayShared2D(AudioClip clip, float volume, float pitch)
    {
        if (sharedSource == null)
        {
            var go = new GameObject("UISoundPlayer");
            go.hideFlags = HideFlags.DontSave;
            DontDestroyOnLoad(go);

            sharedSource = go.AddComponent<AudioSource>();
            sharedSource.playOnAwake = false;
            sharedSource.loop = false;
            sharedSource.spatialBlend = 0f;
            // Les sons d'UI doivent rester audibles meme si AudioListener.pause est actif
            sharedSource.ignoreListenerPause = true;
        }

        sharedSource.outputAudioMixerGroup = outputMixerGroup;
        sharedSource.pitch = pitch;
        sharedSource.PlayOneShot(clip, volume);
    }

    private void PlaySpatialDetached(AudioClip clip, float volume, float pitch, Vector3 position)
    {
        // Objet temporaire place a la position du bouton : le son continue
        // meme si le bouton est desactive ou detruit juste apres le clic.
        var go = new GameObject("UISound3D");
        go.transform.position = position;

        var source = go.AddComponent<AudioSource>();
        source.clip = clip;
        source.volume = volume;
        source.pitch = pitch;
        source.spatialBlend = 1f;
        source.outputAudioMixerGroup = outputMixerGroup;
        source.ignoreListenerPause = true;
        source.Play();

        Destroy(go, clip.length / Mathf.Max(0.01f, Mathf.Abs(pitch)) + 0.1f);
    }
}
