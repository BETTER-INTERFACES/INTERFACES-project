using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors.Casters;

/// <summary>
/// Script de DIAGNOSTIC (a retirer ensuite). A poser sur n'importe quel objet de la scene.
/// Affiche dans la Console le premier collider touche par la courbe du rayon de chaque
/// CurveInteractionCaster, uniquement quand ce collider change.
/// Les triggers sont ignores, comme avec Raycast Trigger Interaction = Ignore.
/// </summary>
public class RayHitLogger : MonoBehaviour
{
    [SerializeField] private float casterRefreshInterval = 1f;

    private CurveInteractionCaster[] casters = new CurveInteractionCaster[0];
    private readonly Dictionary<CurveInteractionCaster, Collider> lastHits = new Dictionary<CurveInteractionCaster, Collider>();
    private float nextRefresh;

    private void Update()
    {
        if (Time.unscaledTime >= nextRefresh)
        {
            casters = FindObjectsByType<CurveInteractionCaster>(FindObjectsSortMode.None);
            nextRefresh = Time.unscaledTime + casterRefreshInterval;
        }

        foreach (CurveInteractionCaster caster in casters)
        {
            if (caster == null || !caster.isActiveAndEnabled) continue;

            NativeArray<Vector3> points = caster.samplePoints;
            if (!points.IsCreated || points.Length < 2) continue;

            Collider hitCollider = null;
            for (int i = 0; i < points.Length - 1; i++)
            {
                Vector3 start = points[i];
                Vector3 delta = points[i + 1] - start;
                float length = delta.magnitude;
                if (length < 1e-5f) continue;

                if (Physics.Raycast(start, delta / length, out RaycastHit hit, length, ~0, QueryTriggerInteraction.Ignore))
                {
                    hitCollider = hit.collider;
                    break;
                }
            }

            lastHits.TryGetValue(caster, out Collider previous);
            if (hitCollider == previous) continue;
            lastHits[caster] = hitCollider;

            if (hitCollider == null)
            {
                Debug.Log($"[Ray] {caster.name} -> rien");
                continue;
            }

            XRBaseInteractable interactable = hitCollider.GetComponentInParent<XRBaseInteractable>();
            string interactableInfo = interactable != null
                ? $"interactable '{interactable.name}' (interactionLayers={interactable.interactionLayers.value})"
                : "aucun interactable";

            Debug.Log($"[Ray] {caster.name} -> {GetPath(hitCollider.transform)} | calque={LayerMask.LayerToName(hitCollider.gameObject.layer)} | {interactableInfo}");
        }
    }

    private static string GetPath(Transform t)
    {
        string path = t.name;
        for (Transform p = t.parent; p != null; p = p.parent)
            path = p.name + "/" + path;
        return path;
    }
}
