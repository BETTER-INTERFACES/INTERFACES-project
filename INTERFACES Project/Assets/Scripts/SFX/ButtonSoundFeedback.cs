using System.Collections.Generic;
using DG.Tweening;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Ajoute un son, un feedback de scale et un feedback de couleur (DOTween)
/// au survol et au clic sur un element d'UI.
/// Compatible PC (souris, clavier, manette) et XR (rayon des controleurs, poke)
/// car il repose sur les evenements standards de l'EventSystem.
///
/// Le son est joue par un AudioSource independant du bouton : il n'est donc pas
/// coupe si le clic desactive ou detruit le bouton (ou son parent).
///
/// Utilisation : ajouter ce composant sur un Button (ou tout objet UI),
/// puis assigner les AudioClip et regler les feedbacks.
///
/// Pour des objets 3D XR (XRSimpleInteractable, XRGrabInteractable), brancher
/// dans les UnityEvents de l'interactable :
///   Hover Entered  -> HoverEnter()
///   Hover Exited   -> HoverExit()
///   Select Entered -> PressDown()
///   Select Exited  -> PressUp()
/// (PlayHover() et PlayClick() restent disponibles pour ne jouer que le son.)
/// </summary>
[DisallowMultipleComponent]
[AddComponentMenu("UI/Button Sound Feedback")]
public class ButtonSoundFeedback : MonoBehaviour,
    IPointerEnterHandler,
    IPointerExitHandler,
    IPointerDownHandler,
    IPointerUpHandler,
    IPointerClickHandler,
    ISelectHandler,
    IDeselectHandler
{
    public enum ClickTrigger
    {
        /// <summary>Au relachement, comme l'evenement onClick du Button.</summary>
        OnPointerClick,
        /// <summary>A l'appui, plus reactif et independant de l'onClick.</summary>
        OnPointerDown
    }

    public enum ColorMode
    {
        /// <summary>La couleur de survol / appui remplace la couleur d'origine.</summary>
        Replace,
        /// <summary>La couleur de survol / appui est multipliee par la couleur d'origine (teinte).</summary>
        Multiply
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
    [Tooltip("Ne joue aucun son ni feedback si le Selectable (Button, Toggle...) n'est pas interactable.")]
    [SerializeField] private bool respectInteractable = true;
    [Tooltip("Applique aussi les feedbacks visuels de survol quand le bouton est selectionne (navigation clavier ou manette).")]
    [SerializeField] private bool visualOnSelect = true;

    [Header("Audio")]
    [Tooltip("Optionnel. Groupe de mixage pour les sons d'UI.")]
    [SerializeField] private AudioMixerGroup outputMixerGroup;
    [Tooltip("Active la spatialisation 3D. Utile pour un Canvas en World Space en XR, sinon laisser desactive (son 2D).")]
    [SerializeField] private bool spatialSound = false;

    [Header("Feedback de scale (DOTween)")]
    [Tooltip("Active l'animation de scale au survol et au clic.")]
    [SerializeField] private bool scaleFeedback = true;
    [Tooltip("Transform a animer. Vide = ce GameObject. Conseil : cibler un enfant visuel pour ne pas deformer la zone de detection du rayon XR.")]
    [SerializeField] private Transform scaleTarget;
    [Tooltip("Multiplicateur de scale pendant le survol.")]
    [SerializeField] private float hoverScale = 1.08f;
    [Tooltip("Multiplicateur de scale pendant l'appui.")]
    [SerializeField] private float pressScale = 0.95f;

    [Header("Timing du tween de scale")]
    [SerializeField] private float hoverDuration = 0.15f;
    [SerializeField] private Ease hoverEase = Ease.OutBack;
    [SerializeField] private float exitDuration = 0.12f;
    [SerializeField] private Ease exitEase = Ease.OutQuad;
    [SerializeField] private float pressDuration = 0.06f;
    [SerializeField] private Ease pressEase = Ease.OutQuad;
    [SerializeField] private float releaseDuration = 0.18f;
    [SerializeField] private Ease releaseEase = Ease.OutBack;

    [Header("Feedback de couleur (DOTween)")]
    [Tooltip("Active l'animation de couleur au survol et au clic.")]
    [SerializeField] private bool colorFeedback = false;
    [Tooltip("Replace : la couleur remplace celle d'origine. Multiply : elle teinte la couleur d'origine (pratique si plusieurs elements de couleurs differentes).")]
    [SerializeField] private ColorMode colorMode = ColorMode.Replace;
    [SerializeField] private Color hoverColor = new Color(0.85f, 0.92f, 1f, 1f);
    [SerializeField] private Color pressedColor = new Color(0.65f, 0.75f, 0.9f, 1f);
    [Tooltip("Elements d'UI a colorer (Image, Text, TextMeshProUGUI...). Vide = Target Graphic du Selectable, sinon le Graphic de cet objet.")]
    [SerializeField] private List<Graphic> colorGraphics = new List<Graphic>();
    [Tooltip("Optionnel. Renderers 3D a colorer (objets XR). La couleur passe par un MaterialPropertyBlock, le materiau partage n'est pas modifie.")]
    [SerializeField] private List<Renderer> colorRenderers = new List<Renderer>();
    [Tooltip("Propriete de couleur du shader des Renderers. _BaseColor pour URP/HDRP Lit, _Color pour le pipeline Built-in.")]
    [SerializeField] private string rendererColorProperty = "_BaseColor";
    [SerializeField] private float colorDuration = 0.12f;
    [SerializeField] private Ease colorEase = Ease.OutQuad;

    private Selectable selectable;
    private float lastHoverTime = -999f;

    // Etat memorise a l'appui, pour ne pas dependre de l'ordre d'execution
    // entre ce script et le Button (qui peut se desactiver dans son onClick).
    private bool pressRecorded;
    private bool interactableAtPress = true;

    // Etat d'interaction
    private readonly HashSet<int> hoveringPointers = new HashSet<int>();
    private int externalHoverCount; // survols venant des UnityEvents XR (objets 3D)
    private int pressCount;         // plusieurs pointeurs peuvent appuyer en meme temps en XR
    private bool isSelected;

    private enum VisualState { Normal, Hover, Pressed }
    private VisualState currentState = VisualState.Normal;

    // Scale
    private Vector3 baseScale = Vector3.one;
    private bool baseScaleCaptured;
    private Tween scaleTween;

    // Couleur
    private Color[] graphicBaseColors;
    private Color[] rendererBaseColors;
    private Color[] rendererCurrentColors;
    private bool[] rendererHasProperty;
    private int colorPropertyId;
    private MaterialPropertyBlock propertyBlock;
    private bool baseColorsCaptured;
    private readonly List<Tween> colorTweens = new List<Tween>();

    // AudioSource partage pour les sons 2D, sur un objet qui survit aux changements de scene.
    private static AudioSource sharedSource;

    private Transform ScaleTarget => scaleTarget != null ? scaleTarget : transform;

    private bool IsHovered =>
        hoveringPointers.Count > 0 ||
        externalHoverCount > 0 ||
        (visualOnSelect && isSelected);

    private void Awake()
    {
        selectable = GetComponent<Selectable>();
        ResolveColorGraphics();
        CaptureBaseScale();
        CaptureBaseColors();
    }

    private void OnDisable()
    {
        // Un objet desactive ne recoit plus OnPointerExit / OnPointerUp :
        // on remet tout a zero pour ne pas garder un bouton "bloque" en survol.
        hoveringPointers.Clear();
        externalHoverCount = 0;
        pressCount = 0;
        pressRecorded = false;
        isSelected = false;

        ResetVisualsImmediate();
        currentState = VisualState.Normal;
    }

    private void OnDestroy()
    {
        KillScaleTween();
        KillColorTweens();
    }

    // ------------------------------------------------------------------
    // Evenements EventSystem (souris, rayon XR, touch, clavier, manette)
    // ------------------------------------------------------------------

    public void OnPointerEnter(PointerEventData eventData)
    {
        hoveringPointers.Add(eventData.pointerId);
        PlayHover();
        RefreshVisuals();
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        hoveringPointers.Remove(eventData.pointerId);
        RefreshVisuals();
    }

    public void OnPointerDown(PointerEventData eventData)
    {
        pressRecorded = true;
        interactableAtPress = IsInteractableNow();

        if (clickTrigger == ClickTrigger.OnPointerDown && interactableAtPress)
        {
            Play(clickClip, clickVolume);
        }

        if (interactableAtPress)
        {
            pressCount++;
            RefreshVisuals();
        }
    }

    public void OnPointerUp(PointerEventData eventData)
    {
        if (pressCount > 0)
        {
            pressCount--;
            RefreshVisuals();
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

    public void OnSelect(BaseEventData eventData)
    {
        isSelected = true;

        if (playHoverOnSelect)
        {
            PlayHover();
        }

        RefreshVisuals();
    }

    public void OnDeselect(BaseEventData eventData)
    {
        isSelected = false;
        RefreshVisuals();
    }

    // ------------------------------------------------------------------
    // Methodes publiques pour les UnityEvents (XR Interaction Toolkit, etc.)
    // ------------------------------------------------------------------

    /// <summary>Survol complet (son + visuel). A brancher sur XR Hover Entered.</summary>
    public void HoverEnter()
    {
        externalHoverCount++;
        PlayHover();
        RefreshVisuals();
    }

    /// <summary>Fin de survol (visuel). A brancher sur XR Hover Exited.</summary>
    public void HoverExit()
    {
        externalHoverCount = Mathf.Max(0, externalHoverCount - 1);
        RefreshVisuals();
    }

    /// <summary>Appui (son + visuel). A brancher sur XR Select Entered.</summary>
    public void PressDown()
    {
        if (!IsInteractableNow()) return;

        pressCount++;
        Play(clickClip, clickVolume);
        RefreshVisuals();
    }

    /// <summary>Relachement (visuel). A brancher sur XR Select Exited.</summary>
    public void PressUp()
    {
        pressCount = Mathf.Max(0, pressCount - 1);
        RefreshVisuals();
    }

    /// <summary>Son de survol seul. Peut etre appelee depuis un UnityEvent.</summary>
    public void PlayHover()
    {
        if (!IsInteractableNow()) return;

        // unscaledTime pour fonctionner meme quand le jeu est en pause
        if (Time.unscaledTime - lastHoverTime < hoverCooldown) return;
        lastHoverTime = Time.unscaledTime;

        Play(hoverClip, hoverVolume);
    }

    /// <summary>Son de clic seul. Peut etre appelee depuis un UnityEvent.</summary>
    public void PlayClick()
    {
        if (!IsInteractableNow()) return;
        Play(clickClip, clickVolume);
    }

    /// <summary>
    /// A appeler si la scale ou la couleur de repos du bouton est modifiee par code
    /// (ex : animation d'apparition, changement de theme) pour que les feedbacks
    /// repartent des bonnes valeurs.
    /// </summary>
    public void RecaptureBaseValues()
    {
        KillScaleTween();
        KillColorTweens();

        baseScaleCaptured = false;
        baseColorsCaptured = false;
        CaptureBaseScale();
        CaptureBaseColors();

        currentState = VisualState.Normal;
        RefreshVisuals();
    }

    /// <summary>Ancien nom, conserve pour compatibilite.</summary>
    public void RecaptureBaseScale()
    {
        RecaptureBaseValues();
    }

    // ------------------------------------------------------------------
    // Etat visuel
    // ------------------------------------------------------------------

    private void RefreshVisuals()
    {
        if (!scaleFeedback && !colorFeedback) return;

        VisualState newState;
        if (!IsInteractableNow())
        {
            newState = VisualState.Normal;
        }
        else if (pressCount > 0)
        {
            newState = VisualState.Pressed;
        }
        else if (IsHovered)
        {
            newState = VisualState.Hover;
        }
        else
        {
            newState = VisualState.Normal;
        }

        if (newState == currentState) return;

        VisualState previousState = currentState;
        currentState = newState;

        if (scaleFeedback) ApplyScale(newState, previousState);
        if (colorFeedback) ApplyColor(newState);
    }

    private void ResetVisualsImmediate()
    {
        KillScaleTween();
        KillColorTweens();

        if (baseScaleCaptured && ScaleTarget != null)
        {
            ScaleTarget.localScale = baseScale;
        }

        if (baseColorsCaptured)
        {
            for (int i = 0; i < colorGraphics.Count; i++)
            {
                if (colorGraphics[i] != null) colorGraphics[i].color = graphicBaseColors[i];
            }

            for (int i = 0; i < colorRenderers.Count; i++)
            {
                SetRendererColor(i, rendererBaseColors[i]);
            }
        }
    }

    // ------------------------------------------------------------------
    // Scale
    // ------------------------------------------------------------------

    private void CaptureBaseScale()
    {
        if (baseScaleCaptured || ScaleTarget == null) return;
        baseScale = ScaleTarget.localScale;
        baseScaleCaptured = true;
    }

    private void ApplyScale(VisualState state, VisualState previousState)
    {
        if (ScaleTarget == null) return;
        CaptureBaseScale();

        float factor;
        float duration;
        Ease ease;

        switch (state)
        {
            case VisualState.Pressed:
                factor = pressScale;
                duration = pressDuration;
                ease = pressEase;
                break;

            case VisualState.Hover:
                factor = hoverScale;
                // Retour depuis l'appui : petit rebond plus marque
                bool fromPress = previousState == VisualState.Pressed;
                duration = fromPress ? releaseDuration : hoverDuration;
                ease = fromPress ? releaseEase : hoverEase;
                break;

            default:
                factor = 1f;
                duration = exitDuration;
                ease = exitEase;
                break;
        }

        KillScaleTween();
        Vector3 target = baseScale * factor;

        if (duration <= 0f)
        {
            ScaleTarget.localScale = target;
            return;
        }

        scaleTween = ScaleTarget
            .DOScale(target, duration)
            .SetEase(ease)
            .SetUpdate(true)          // temps non scale : fonctionne en pause
            .SetLink(gameObject);     // tue le tween si l'objet est detruit
    }

    private void KillScaleTween()
    {
        if (scaleTween != null && scaleTween.IsActive())
        {
            scaleTween.Kill();
        }
        scaleTween = null;
    }

    // ------------------------------------------------------------------
    // Couleur
    // ------------------------------------------------------------------

    private void ResolveColorGraphics()
    {
        colorGraphics.RemoveAll(g => g == null);
        if (colorGraphics.Count > 0) return;

        Graphic fallback = selectable != null ? selectable.targetGraphic : null;
        if (fallback == null) fallback = GetComponent<Graphic>();
        if (fallback != null) colorGraphics.Add(fallback);
    }

    private void CaptureBaseColors()
    {
        if (baseColorsCaptured) return;

        graphicBaseColors = new Color[colorGraphics.Count];
        for (int i = 0; i < colorGraphics.Count; i++)
        {
            graphicBaseColors[i] = colorGraphics[i] != null ? colorGraphics[i].color : Color.white;
        }

        colorPropertyId = Shader.PropertyToID(rendererColorProperty);
        if (propertyBlock == null) propertyBlock = new MaterialPropertyBlock();

        rendererBaseColors = new Color[colorRenderers.Count];
        rendererCurrentColors = new Color[colorRenderers.Count];
        rendererHasProperty = new bool[colorRenderers.Count];

        for (int i = 0; i < colorRenderers.Count; i++)
        {
            Renderer r = colorRenderers[i];
            Color c = Color.white;
            bool hasProp = false;

            if (r != null && r.sharedMaterial != null && r.sharedMaterial.HasProperty(colorPropertyId))
            {
                hasProp = true;
                c = r.sharedMaterial.GetColor(colorPropertyId);

                // Si un MaterialPropertyBlock surcharge deja la couleur, on part de celle ci
                r.GetPropertyBlock(propertyBlock);
                if (!propertyBlock.isEmpty && propertyBlock.HasColor(colorPropertyId))
                {
                    c = propertyBlock.GetColor(colorPropertyId);
                }
            }
            else if (r != null)
            {
                Debug.LogWarning($"[ButtonSoundFeedback] Le materiau de '{r.name}' n'a pas de propriete '{rendererColorProperty}'. Couleur ignoree pour ce Renderer.", this);
            }

            rendererBaseColors[i] = c;
            rendererCurrentColors[i] = c;
            rendererHasProperty[i] = hasProp;
        }

        baseColorsCaptured = true;
    }

    private Color GetTargetColor(Color baseColor, VisualState state)
    {
        if (state == VisualState.Normal) return baseColor;

        Color stateColor = state == VisualState.Pressed ? pressedColor : hoverColor;
        return colorMode == ColorMode.Multiply ? baseColor * stateColor : stateColor;
    }

    private void ApplyColor(VisualState state)
    {
        CaptureBaseColors();
        KillColorTweens();

        // Elements d'UI
        for (int i = 0; i < colorGraphics.Count; i++)
        {
            Graphic g = colorGraphics[i];
            if (g == null) continue;

            Color target = GetTargetColor(graphicBaseColors[i], state);

            if (colorDuration <= 0f)
            {
                g.color = target;
                continue;
            }

            colorTweens.Add(g
                .DOColor(target, colorDuration)
                .SetEase(colorEase)
                .SetUpdate(true)
                .SetLink(gameObject));
        }

        // Renderers 3D
        for (int i = 0; i < colorRenderers.Count; i++)
        {
            if (colorRenderers[i] == null || !rendererHasProperty[i]) continue;

            Color target = GetTargetColor(rendererBaseColors[i], state);

            if (colorDuration <= 0f)
            {
                SetRendererColor(i, target);
                continue;
            }

            int index = i; // copie locale pour la closure
            colorTweens.Add(DOTween
                .To(() => rendererCurrentColors[index], c => SetRendererColor(index, c), target, colorDuration)
                .SetEase(colorEase)
                .SetUpdate(true)
                .SetLink(gameObject));
        }
    }

    private void SetRendererColor(int index, Color color)
    {
        Renderer r = colorRenderers[index];
        if (r == null || !rendererHasProperty[index]) return;

        rendererCurrentColors[index] = color;

        // On recupere le bloc existant pour ne pas ecraser d'autres proprietes
        r.GetPropertyBlock(propertyBlock);
        propertyBlock.SetColor(colorPropertyId, color);
        r.SetPropertyBlock(propertyBlock);
    }

    private void KillColorTweens()
    {
        for (int i = 0; i < colorTweens.Count; i++)
        {
            if (colorTweens[i] != null && colorTweens[i].IsActive())
            {
                colorTweens[i].Kill();
            }
        }
        colorTweens.Clear();
    }

    // ------------------------------------------------------------------
    // Audio
    // ------------------------------------------------------------------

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
