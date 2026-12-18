using System;
using System.Collections;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Fondu au noir plein ecran, utilise entre chaque phase de jeu.
///
/// Deroulement d'une transition (LancerTransition) :
/// 1. l'ecran passe au noir (dureeFonduNoir) ;
/// 2. une fois tout noir, l'action "auNoir" est appelee (changement de scenario, teleportation...) ;
/// 3. l'ecran reste noir un court instant (maintienNoir) ;
/// 4. l'image revient (dureeRetourImage).
///
/// Casque : Canvas "Screen Space - Camera" colle devant la camera du joueur (rendu dans les deux yeux).
/// Simulateur : Canvas "Screen Space - Overlay" par-dessus toute l'UI.
///
/// Le composant se cree tout seul s'il n'est pas dans la scene.
/// On peut aussi le poser sur un GameObject vide pour regler les durees dans l'inspecteur.
/// </summary>
public class ScreenFader : MonoBehaviour
{
    [Header("Durees (secondes)")]
    [Tooltip("Passage de l'image au noir")]
    public float dureeFonduNoir = 0.6f;
    [Tooltip("Temps passe dans le noir apres le changement de phase")]
    public float maintienNoir = 0.5f;
    [Tooltip("Retour du noir a l'image")]
    public float dureeRetourImage = 0.9f;

    [Header("Apparence")]
    public Color couleur = Color.black;

    [Header("Camera")]
    [Tooltip("Camera du joueur (casque). Vide : Camera.main.")]
    public Camera cameraCible;

    // ---------------------------------------------------------------- Etat

    private static ScreenFader instance;

    public static ScreenFader Instance
    {
        get
        {
            if (instance == null)
            {
                instance = FindFirstObjectByType<ScreenFader>(FindObjectsInactive.Include);
                if (instance == null)
                {
                    instance = new GameObject("ScreenFader").AddComponent<ScreenFader>();
                }
            }
            return instance;
        }
    }

    /// <summary>
    /// Vrai tant que l'action "auNoir" de la transition en cours n'a pas ete appelee :
    /// les changements de phase suivants doivent attendre.
    /// </summary>
    public bool AttendNoir { get; private set; }

    /// <summary>Vrai pendant toute la transition (aller, maintien et retour).</summary>
    public bool EnTransition => transitionRoutine != null;

    private Canvas canvas;
    private CanvasGroup groupe;
    private Image image;
    private Coroutine transitionRoutine;
    private Action actionEnAttente;

    private void Awake()
    {
        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }
        instance = this;
        ConstruireOverlay();
    }

    private void OnDestroy()
    {
        if (instance == this) instance = null;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        instance = null;
    }

    // ================================================================= API publique

    /// <summary>
    /// Fondu au noir, appel de auNoir quand l'ecran est noir, puis retour a l'image.
    /// Si une transition est deja en cours de retour, on repart vers le noir depuis l'opacite actuelle.
    /// Si une transition attend deja le noir, l'action est ajoutee et appelee au meme moment.
    /// </summary>
    public void LancerTransition(Action auNoir)
    {
        if (AttendNoir)
        {
            actionEnAttente += auNoir;
            return;
        }

        if (transitionRoutine != null) StopCoroutine(transitionRoutine);
        actionEnAttente = auNoir;
        AttendNoir = true;
        transitionRoutine = StartCoroutine(Transition());
    }

    /// <summary>Met l'ecran noir immediatement (sans action).</summary>
    public void NoirImmediat()
    {
        PreparerCanvas();
        groupe.alpha = 1f;
        canvas.enabled = true;
    }

    // ================================================================= Interne

    private IEnumerator Transition()
    {
        PreparerCanvas();

        // 1. vers le noir
        yield return Fondu(1f, dureeFonduNoir);

        // 2. changement de phase dans le noir
        Action action = actionEnAttente;
        actionEnAttente = null;
        AttendNoir = false;
        try
        {
            action?.Invoke();
        }
        catch (Exception e)
        {
            // le fondu doit toujours revenir a l'image, meme si le changement de phase plante
            Debug.LogException(e);
        }

        // 3. maintien (au moins une frame pour que la scene se mette a jour)
        yield return null;
        if (maintienNoir > 0f) yield return new WaitForSecondsRealtime(maintienNoir);

        // 4. retour a l'image
        yield return Fondu(0f, dureeRetourImage);

        canvas.enabled = false;
        transitionRoutine = null;
    }

    private IEnumerator Fondu(float cible, float duree)
    {
        float depart = groupe.alpha;
        if (duree <= 0f || Mathf.Approximately(depart, cible))
        {
            groupe.alpha = cible;
            yield break;
        }

        // la duree est proportionnelle au chemin restant (reprise d'un fondu interrompu)
        float dureeReelle = duree * Mathf.Abs(cible - depart);
        float t = 0f;
        while (t < dureeReelle)
        {
            t += Time.unscaledDeltaTime;
            float k = Mathf.Clamp01(t / dureeReelle);
            k = k * k * (3f - 2f * k); // smoothstep : debut et fin en douceur
            groupe.alpha = Mathf.Lerp(depart, cible, k);
            yield return null;
        }
        groupe.alpha = cible;
    }

    private void ConstruireOverlay()
    {
        canvas = gameObject.AddComponent<Canvas>();
        canvas.sortingOrder = short.MaxValue;
        canvas.overrideSorting = true;

        groupe = gameObject.AddComponent<CanvasGroup>();
        groupe.alpha = 0f;
        groupe.interactable = false;
        groupe.blocksRaycasts = false; // ne bloque jamais les rayons des manettes

        GameObject fond = new GameObject("Noir", typeof(RectTransform));
        fond.transform.SetParent(transform, false);
        RectTransform rt = (RectTransform)fond.transform;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        // marge large : couvre tout le champ de vision du casque, meme sur les bords
        rt.offsetMin = new Vector2(-2000f, -2000f);
        rt.offsetMax = new Vector2(2000f, 2000f);

        image = fond.AddComponent<Image>();
        image.color = couleur;
        image.raycastTarget = false;

        canvas.enabled = false;
    }

    // Choisit le mode du Canvas selon la plateforme et le colle a la camera courante
    private void PreparerCanvas()
    {
        if (canvas == null) ConstruireOverlay();
        image.color = couleur;

        Camera cam = cameraCible != null && cameraCible.isActiveAndEnabled ? cameraCible : Camera.main;

        if (PlatformModeSwitcher.IsSimulatorMode || cam == null)
        {
            // Simulateur : par-dessus l'UI Screen Space Overlay
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        }
        else
        {
            // Casque : juste devant la camera, dans les deux yeux
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = cam;
            canvas.planeDistance = cam.nearClipPlane + 0.01f;
            int couche = CoucheVisible(cam);
            gameObject.layer = couche;
            image.gameObject.layer = couche;
        }

        canvas.sortingOrder = short.MaxValue;
        canvas.enabled = true;
    }

    // Couche UI si la camera la rend, sinon la premiere couche rendue par la camera
    private static int CoucheVisible(Camera cam)
    {
        int ui = LayerMask.NameToLayer("UI");
        if (ui >= 0 && (cam.cullingMask & (1 << ui)) != 0) return ui;
        for (int i = 0; i < 32; i++)
        {
            if ((cam.cullingMask & (1 << i)) != 0) return i;
        }
        return 0;
    }
}
