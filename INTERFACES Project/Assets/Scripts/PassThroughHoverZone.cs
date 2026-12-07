using Unity.Collections;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors.Casters;

/// <summary>
/// Zone de hover "transparente" pour le NearFarInteractor (XRI 3.x).
///
/// Principe :
/// - Le collider de ce conteneur est un TRIGGER, donc le rayon physique du Near Far ne s'arrete pas dessus
///   et atteint les interactables enfants (hover + selection normaux).
/// - Le hover du conteneur est calcule ici : on teste si la courbe du rayon (samplePoints du
///   CurveInteractionCaster) traverse le collider, ou si un enfant est hover.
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
    [Tooltip("Considere aussi la zone comme hover quand un des interactables enfants est hover (utile pour le near).")]
    [SerializeField] private bool includeChildHover = true;
    [Tooltip("Delai en secondes entre deux recherches des casters dans la scene.")]
    [SerializeField] private float casterRefreshInterval = 1f;

    [Header("Feedback visuel (optionnel)")]
    [SerializeField] private Renderer targetRenderer;
    [SerializeField] private Color normalColor = Color.white;
    [SerializeField] private Color hoverColor = Color.cyan;

    [Header("Evenements")]
    public UnityEvent onHoverStarted;
    public UnityEvent onHoverEnded;

    public bool IsHovered { get; private set; }

    private CurveInteractionCaster[] casters = new CurveInteractionCaster[0];
    private XRBaseInteractable[] childInteractables = new XRBaseInteractable[0];
    private MaterialPropertyBlock propertyBlock;
    private float nextRefreshTime;

    private void Awake()
    {
        if (zoneCollider == null)
            zoneCollider = GetComponent<Collider>();

        if (!zoneCollider.isTrigger)
            Debug.LogWarning("PassThroughHoverZone : le collider doit etre en Is Trigger pour laisser passer le rayon.", this);

        if (targetRenderer == null)
            targetRenderer = GetComponentInChildren<Renderer>();

        propertyBlock = new MaterialPropertyBlock();
        ApplyColor(normalColor);
        RefreshReferences();
    }

    private void Update()
    {
        if (Time.unscaledTime >= nextRefreshTime)
        {
            RefreshReferences();
            nextRefreshTime = Time.unscaledTime + casterRefreshInterval;
        }

        bool hovered = IsRayInsideZone() || (includeChildHover && IsAnyChildHovered());
        SetHovered(hovered);
    }

    private void OnDisable()
    {
        SetHovered(false);
    }

    private void RefreshReferences()
    {
        casters = FindObjectsByType<CurveInteractionCaster>(FindObjectsSortMode.None);
        childInteractables = GetComponentsInChildren<XRBaseInteractable>(true);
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

    private bool IsRayInsideZone()
    {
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
                    return true;
            }
        }
        return false;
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
        ApplyColor(hovered ? hoverColor : normalColor);

        if (hovered)
            onHoverStarted?.Invoke();
        else
            onHoverEnded?.Invoke();
    }

    private void ApplyColor(Color color)
    {
        if (targetRenderer == null)
            return;

        targetRenderer.GetPropertyBlock(propertyBlock);
        // _BaseColor pour URP, _Color pour le pipeline built-in
        propertyBlock.SetColor("_BaseColor", color);
        propertyBlock.SetColor("_Color", color);
        targetRenderer.SetPropertyBlock(propertyBlock);
    }
}
