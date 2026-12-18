using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.Interactors.Casters;

/// <summary>
/// Zone de hover "transparente" pour le NearFarInteractor (XRI 3.x).
///
/// Principe :
/// - Le collider de ce conteneur est un TRIGGER, donc le rayon physique du Near Far ne s'arrete pas dessus
///   et atteint les interactables enfants (hover + selection normaux).
/// - Le hover du conteneur est calcule ici : on teste si la courbe du rayon (samplePoints du
///   CurveInteractionCaster) traverse le collider.
/// - La selection du conteneur est detectee ici aussi : appui sur la gachette (selectInput du
///   NearFarInteractor) pendant que le rayon traverse la zone et qu'aucun enfant n'est survole.
///
/// Evenements : onHoverStarted / onHoverEnded / onSelected.
/// Le feedback visuel (booleen du materiau) est applique par SimulationManagerInteraction
/// sur targetRenderer, avec le nom de propriete hoverBoolProperty.
///
/// Mise en place :
/// 1. Mettre ce script sur le conteneur, avec un Collider (Box, Sphere, Capsule ou MeshCollider convexe) en Is Trigger.
/// 2. Verifier que Raycast Trigger Interaction du Curve Interaction Caster est sur Ignore.
/// 3. Les enfants gardent leurs propres colliders (non trigger) et leurs XRSimpleInteractable.
/// </summary>
[AddComponentMenu("XR/Pass Through Hover Zone")]
[RequireComponent(typeof(Collider))]
public class PassThroughHoverZone : MonoBehaviour
{
    [Header("Detection")]
    [SerializeField] private Collider zoneCollider;
    [Tooltip("Si coche, la zone est aussi consideree comme survolee quand un enfant l'est (les deux sont alors en surbrillance). Decoche : une seule surbrillance a la fois, celle de l'enfant.")]
    [SerializeField] private bool highlightWhenChildHovered = false;
    [Tooltip("Interactables qui, lorsqu'ils sont survoles, retirent le hover de la zone (ex: Filter_Media de la meme noue). Si vide, les freres de cet objet qui portent leur propre SwaleController sont utilises automatiquement.")]
    [SerializeField] private XRBaseInteractable[] exclusiveInteractables = new XRBaseInteractable[0];
    [Tooltip("Delai en secondes entre deux recherches des casters dans la scene.")]
    [SerializeField] private float casterRefreshInterval = 1f;

    [Header("Selection")]
    [Tooltip("Declenche onSelected quand la gachette est pressee pendant que le rayon traverse la zone (et qu'aucun enfant n'est survole).")]
    [SerializeField] private bool enableSelection = true;

    [Header("Feedback visuel")]
    [Tooltip("Renderer de la zone qui recoit le booleen. Si vide, le Renderer de ce GameObject est utilise.")]
    [SerializeField] private Renderer targetRenderer;
    [Tooltip("Nom (Reference) de la propriete Boolean du shader, passee a 1 au survol et a 0 ensuite.")]
    public string hoverBoolProperty = "_Hover";

    [Header("Evenements")]
    public UnityEvent onHoverStarted;
    public UnityEvent onHoverEnded;
    public UnityEvent onSelected;

    public bool IsHovered { get; private set; }
    public Renderer TargetRenderer => targetRenderer;

    private CurveInteractionCaster[] casters = new CurveInteractionCaster[0];
    private XRBaseInteractable[] childInteractables = new XRBaseInteractable[0];
    private XRBaseInteractable[] siblingInteractables = new XRBaseInteractable[0];
    private readonly List<CurveInteractionCaster> raysInside = new List<CurveInteractionCaster>();
    private float nextRefreshTime;

    private void Awake()
    {
        if (zoneCollider == null)
            zoneCollider = GetComponent<Collider>();

        if (!zoneCollider.isTrigger)
            Debug.LogWarning("PassThroughHoverZone : le collider doit etre en Is Trigger pour laisser passer le rayon.", this);

        if (targetRenderer == null)
            targetRenderer = GetComponent<Renderer>();

        if (targetRenderer == null)
            Debug.LogWarning("PassThroughHoverZone : aucun Renderer sur cet objet, renseigne 'Target Renderer' pour avoir le feedback de survol.", this);

        RefreshReferences();
    }

    private void Update()
    {
        if (Time.unscaledTime >= nextRefreshTime)
        {
            RefreshReferences();
            nextRefreshTime = Time.unscaledTime + casterRefreshInterval;
        }

        UpdateRaysInside();

        bool childHovered = IsAnyChildHovered();
        bool siblingHovered = IsAnySiblingHovered();
        bool hovered = siblingHovered ? false : (childHovered ? highlightWhenChildHovered : raysInside.Count > 0);
        SetHovered(hovered);

        // Si un enfant est survole, c'est lui qui recoit la selection (evenements XR normaux)
        if (enableSelection && !childHovered && !siblingHovered && raysInside.Count > 0)
            DetectSelection();
    }

    private void OnDisable()
    {
        SetHovered(false);
    }

    private void RefreshReferences()
    {
        casters = FindObjectsByType<CurveInteractionCaster>(FindObjectsSortMode.None);
        childInteractables = GetComponentsInChildren<XRBaseInteractable>(true);
        siblingInteractables = FindSiblingInteractables();
    }

    // Interactables de la meme noue (freres) qui ont leur propre SwaleController : le survol de l'un d'eux retire celui de la zone
    private XRBaseInteractable[] FindSiblingInteractables()
    {
        if (exclusiveInteractables != null && exclusiveInteractables.Length > 0)
            return exclusiveInteractables;

        if (transform.parent == null)
            return new XRBaseInteractable[0];

        var result = new List<XRBaseInteractable>();
        foreach (XRBaseInteractable candidate in transform.parent.GetComponentsInChildren<XRBaseInteractable>(true))
        {
            if (candidate == null || candidate.transform.IsChildOf(transform)) continue;
            if (candidate.GetComponent<SwaleController>() == null) continue;
            result.Add(candidate);
        }
        return result.ToArray();
    }

    private bool IsAnySiblingHovered()
    {
        for (int i = 0; i < siblingInteractables.Length; i++)
        {
            XRBaseInteractable interactable = siblingInteractables[i];
            if (interactable != null && interactable.isActiveAndEnabled && interactable.isHovered)
                return true;
        }
        return false;
    }

    private bool IsAnyChildHovered()
    {
        for (int i = 0; i < childInteractables.Length; i++)
        {
            XRBaseInteractable interactable = childInteractables[i];
            if (interactable != null && interactable.isActiveAndEnabled && interactable.isHovered)
                return true;
        }
        return false;
    }

    // Remplit raysInside avec les casters dont la courbe traverse la zone
    private void UpdateRaysInside()
    {
        raysInside.Clear();

        for (int c = 0; c < casters.Length; c++)
        {
            CurveInteractionCaster caster = casters[c];
            if (caster == null || !caster.isActiveAndEnabled)
                continue;

            NativeArray<Vector3> points = caster.samplePoints;
            if (!points.IsCreated || points.Length < 2)
                continue;

            for (int i = 0; i < points.Length - 1; i++)
            {
                if (SegmentTouchesZone(points[i], points[i + 1]))
                {
                    raysInside.Add(caster);
                    break;
                }
            }
        }
    }

    // Gachette pressee cette frame sur l'interactor dont le rayon traverse la zone
    private void DetectSelection()
    {
        for (int i = 0; i < raysInside.Count; i++)
        {
            NearFarInteractor interactor = raysInside[i].GetComponentInParent<NearFarInteractor>();
            if (interactor == null)
                continue;

            if (interactor.selectInput.ReadWasPerformedThisFrame())
            {
                // Le rayon traverse la zone mais pointe un bouton UI (menu radial, HUD) : c'est le clic du bouton,
                // pas celui de la zone. Avant, SimulationManagerInteraction bloquait tous les clics de zone
                // tant que le menu radial etait ouvert, ce qui empechait d'ouvrir le menu de la noue.
                if (PointeUnElementUI(interactor))
                    return;

                onSelected?.Invoke();
                return;
            }
        }
    }

    /// <summary>Vrai si l'interacteur (ou la souris du simulateur) pointe un element UI.</summary>
    public static bool PointeUnElementUI(NearFarInteractor interactor)
    {
        if (interactor != null && interactor.TryGetCurrentUIRaycastResult(out RaycastResult resultat) && resultat.gameObject != null)
            return true;

        EventSystem es = EventSystem.current;
        return es != null && es.IsPointerOverGameObject();
    }

    private bool SegmentTouchesZone(Vector3 start, Vector3 end)
    {
        Vector3 direction = end - start;
        float length = direction.magnitude;
        if (length < 1e-5f)
            return false;

        // Le segment entre dans le collider
        Ray ray = new Ray(start, direction / length);
        if (zoneCollider.Raycast(ray, out _, length))
            return true;

        // Le segment commence deja a l'interieur du collider
        Vector3 closest = zoneCollider.ClosestPoint(start);
        return (closest - start).sqrMagnitude < 1e-8f;
    }

    private void SetHovered(bool hovered)
    {
        if (hovered == IsHovered)
            return;

        IsHovered = hovered;

        if (hovered)
            onHoverStarted?.Invoke();
        else
            onHoverEnded?.Invoke();
    }
}
