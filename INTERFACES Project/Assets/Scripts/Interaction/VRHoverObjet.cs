using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

/// <summary>
/// Affiche le tooltip principal (nom + barre de vie) d'une noue quand un controleur survole
/// N'IMPORTE QUELLE partie de cette noue : la zone de hover transparente (PassThroughHoverZone, nbss_area)
/// ET les autres interactables de la meme noue (ex: Filter_Media).
///
/// Pourquoi : la zone nbss_area se desactive volontairement quand le Filter_Media de la meme noue est survole
/// (une seule surbrillance a la fois). Avant, seul le survol de la zone affichait le tooltip, donc viser le
/// filtre le faisait disparaitre. Ici l'etat de survol est la somme de toutes les parties de la noue,
/// et un court delai avant masquage evite le clignotement au passage d'un collider a l'autre.
///
/// Le tooltip reste ancre sur la meme cible (Tooltip Target, sinon cet objet) quelle que soit la partie visee,
/// et la sante est lue sur le SwaleController de la noue (swaleId "nbss_areaN" ou "filter_mediaN").
/// </summary>
public class VRHoverObjet : MonoBehaviour
{
    [Header("Configuration du texte")]
    public string messageAAfficher;

    [Header("Swale Health")]
    [Tooltip("Valeur de secours, utilisee seulement si aucune sante n'est trouvee pour cette noue.")]
    public float health = 0.5f;

    [Header("Identifiant unique")]
    public int idGama;

    [Header("Objets references (vide = cet objet)")]
    [Tooltip("PassThroughHoverZone qui detecte le survol. Si vide, celle de cet objet est utilisee.")]
    public PassThroughHoverZone hoverZone;

    [Tooltip("XRSimpleInteractable qui detecte le survol. Si vide, celui de Hover Collider ou de cet objet est utilise.")]
    public XRSimpleInteractable hoverInteractable;

    [Tooltip("Collider dont l'interactable (sur lui ou un parent) detecte le survol. Utilise si Hover Interactable est vide.")]
    public Collider hoverCollider;

    [Tooltip("Objet sur lequel le tooltip s'ancre. Son SwaleController (sur lui, un parent ou un enfant) donne la barre de vie en direct.")]
    public Transform tooltipTarget;

    [Header("Parties de la noue")]
    [Tooltip("Si coche, les interactables freres qui portent un SwaleController de la meme noue (ex: Filter_Media) affichent aussi ce tooltip.")]
    public bool inclurePartiesDeLaNoue = true;

    [Tooltip("Interactables supplementaires qui affichent ce tooltip quand ils sont survoles. S'ajoutent a la detection automatique.")]
    public XRBaseInteractable[] partiesSupplementaires = new XRBaseInteractable[0];

    [Tooltip("Delai (secondes) avant de masquer le tooltip quand plus rien n'est survole. Evite le clignotement en passant d'un collider a l'autre.")]
    [Min(0f)] public float delaiMasquage = 0.15f;

    [Header("Debug")]
    public bool debug = false;

    private PassThroughHoverZone zone;
    private readonly List<XRBaseInteractable> sources = new List<XRBaseInteractable>();
    private bool affiche;
    private float finSurvolTime = -1f;
    private float nextRefreshTime;
    private const float RefreshInterval = 1f;

    private Transform Target => tooltipTarget != null ? tooltipTarget : transform;

    void OnEnable()
    {
        ResolveSources();
        affiche = false;
        finSurvolTime = -1f;
    }

    void OnDisable()
    {
        if (affiche) HideTooltip();
        affiche = false;
    }

    // ------------------------------------------------------------------
    // Detection des sources de survol
    // ------------------------------------------------------------------
    private void ResolveSources()
    {
        zone = hoverZone != null ? hoverZone : GetComponent<PassThroughHoverZone>();

        sources.Clear();

        XRBaseInteractable principal = ResolveInteractable();
        AddSource(principal);

        if (partiesSupplementaires != null)
            foreach (XRBaseInteractable i in partiesSupplementaires) AddSource(i);

        if (inclurePartiesDeLaNoue) AddPartiesDeLaNoue();

        if (zone == null && sources.Count == 0)
            Debug.LogWarning("[VRHoverObjet] Aucun survol trouve. Assigne Hover Zone, Hover Interactable ou Hover Collider, ou ajoute un XRSimpleInteractable ou une PassThroughHoverZone sur cet objet.", this);

        Log($"Sources de survol : zone={(zone != null ? zone.name : "aucune")}, interactables=[{string.Join(", ", sources.ConvertAll(s => s.name))}]");
    }

    private XRSimpleInteractable ResolveInteractable()
    {
        if (hoverInteractable != null) return hoverInteractable;

        if (hoverCollider != null)
        {
            XRSimpleInteractable fromCollider = hoverCollider.GetComponentInParent<XRSimpleInteractable>();
            if (fromCollider != null) return fromCollider;
        }

        return GetComponent<XRSimpleInteractable>();
    }

    private void AddSource(XRBaseInteractable i)
    {
        if (i != null && !sources.Contains(i)) sources.Add(i);
    }

    // Interactables de la meme noue : sous le parent de la cible, portant leur propre SwaleController,
    // avec le meme numero de noue que la cible quand il est connu (evite d'attraper une autre noue)
    private void AddPartiesDeLaNoue()
    {
        Transform racine = Target.parent != null ? Target.parent : Target;
        int monIndex = SwaleController.IndexDe(Target);

        foreach (XRBaseInteractable candidate in racine.GetComponentsInChildren<XRBaseInteractable>(true))
        {
            if (candidate == null) continue;

            SwaleController sc = candidate.GetComponent<SwaleController>();
            if (sc == null) continue;
            if (candidate.GetComponentInParent<WastePile>(true) != null) continue;

            if (monIndex >= 0 && sc.Index >= 0 && sc.Index != monIndex) continue;

            AddSource(candidate);
        }
    }

    // ------------------------------------------------------------------
    // Survol : etat agrege de toutes les parties, verifie a chaque frame
    // ------------------------------------------------------------------
    void Update()
    {
        if (Time.unscaledTime >= nextRefreshTime)
        {
            nextRefreshTime = Time.unscaledTime + RefreshInterval;
            ResolveSources();
        }

        bool survole = EstSurvole();

        if (survole)
        {
            finSurvolTime = -1f;
            if (!affiche)
            {
                affiche = true;
                ShowTooltip();
            }
        }
        else if (affiche)
        {
            if (finSurvolTime < 0f) finSurvolTime = Time.unscaledTime;

            if (Time.unscaledTime - finSurvolTime >= delaiMasquage)
            {
                affiche = false;
                finSurvolTime = -1f;
                HideTooltip();
            }
        }
    }

    private bool EstSurvole()
    {
        if (zone != null && zone.isActiveAndEnabled && zone.IsHovered) return true;

        for (int i = 0; i < sources.Count; i++)
        {
            XRBaseInteractable s = sources[i];
            if (s != null && s.isActiveAndEnabled && s.isHovered) return true;
        }
        return false;
    }

    // ------------------------------------------------------------------
    // Tooltip
    // ------------------------------------------------------------------
    private void ShowTooltip()
    {
        if (TooltipManager.Instance == null) return;

        float currentHealth = LireSante();
        Log($"Affiche \"{messageAAfficher}\" sur {Target.name}, sante={currentHealth}");

        // La barre lit ensuite la sante en direct sur le SwaleController de la noue (TooltipManager)
        TooltipManager.Instance.AfficherTooltip(messageAAfficher, currentHealth, true, Target);
    }

    private void HideTooltip()
    {
        // Masque seulement si c'est bien cette cible qui affiche le tooltip
        if (TooltipManager.Instance != null)
            TooltipManager.Instance.MasquerTooltip(Target);
    }

    // Sante de la noue : SwaleController de la noue, sinon dictionnaire du SimulationManager, sinon champ health
    private float LireSante()
    {
        SwaleController sc = SwaleController.TrouverPour(Target);
        if (sc != null && sc.Index >= 0) return (float)sc.Health;

        int idx = SwaleController.IndexDe(Target);
        if (idx >= 0 && SimulationManager.Instance != null
            && SimulationManager.Instance.healthDic.TryGetValue("nbss_area" + idx, out float sante))
            return sante;

        if (sc != null) return (float)sc.Health;
        return health;
    }

    private void Log(string message)
    {
        if (debug) Debug.Log($"[VRHoverObjet] {name} : {message}", this);
    }
}
