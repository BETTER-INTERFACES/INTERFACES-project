using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Filtering;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

/// <summary>
/// Priorité du rayon pour les objets posés DANS une noue (déchets, herbes, sédiments, déchet du tutoriel...).
///
/// Problème :
/// - Le collider du média filtrant (Filter_Media) n'est plus un trigger, pour que le rayon puisse le survoler.
/// - Mais ce collider est une grande boîte qui englobe le fond de la noue : le rayon la touche en premier
///   et le NearFarInteractor s'arrête au premier objet touché. Les déchets à l'intérieur deviennent inatteignables.
///
/// Solution (sans toucher à la scène) :
/// - Un filtre de cibles XRI (IXRTargetFilter) est posé automatiquement sur chaque NearFarInteractor.
/// - Rayon lointain : on reprend exactement la règle de XRI (le premier objet touché gagne, un collider
///   non interactable bloque le rayon), avec une seule exception : si le premier objet touché est une noue
///   (média filtrant ou zone), un objet interactable situé À L'INTÉRIEUR de son collider passe devant.
/// - Interaction proche (main au contact) : tri par distance, comme le réglage par défaut de XRI.
///
/// Mise en place : rien à faire. Le script s'installe tout seul au lancement de la scène et retrouve aussi
/// les rigs activés plus tard (XR Simulator / casque). Un NearFarInteractor qui a déjà un Target Filter
/// renseigné dans l'inspector est laissé tel quel.
/// </summary>
public class RayTargetPriority : MonoBehaviour
{
    [Tooltip("Délai (secondes) entre deux recherches de nouveaux NearFarInteractor dans la scène.")]
    [SerializeField, Min(0.1f)] private float refreshInterval = 1f;

    [Tooltip("Affiche dans la console les objets promus devant une noue.")]
    [SerializeField] private bool debug = false;

    private static RayTargetPriority instance;
    private readonly NoueContentFilter filter = new NoueContentFilter();
    private readonly HashSet<NearFarInteractor> handled = new HashSet<NearFarInteractor>();
    private float nextRefreshTime;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (instance != null) return;

        RayTargetPriority existing = FindFirstObjectByType<RayTargetPriority>(FindObjectsInactive.Include);
        if (existing != null) return; // déjà posé à la main dans la scène

        GameObject go = new GameObject("RayTargetPriority (auto)");
        DontDestroyOnLoad(go);
        go.AddComponent<RayTargetPriority>();
    }

    private void Awake()
    {
        if (instance != null && instance != this)
        {
            enabled = false;
            return;
        }
        instance = this;
    }

    private void OnDestroy()
    {
        if (instance != this) return;
        instance = null;

        foreach (NearFarInteractor interactor in handled)
        {
            if (interactor != null && ReferenceEquals(interactor.targetFilter, filter))
                interactor.targetFilter = null;
        }
        handled.Clear();
    }

    private void Update()
    {
        filter.debug = debug;

        if (Time.unscaledTime < nextRefreshTime) return;
        nextRefreshTime = Time.unscaledTime + refreshInterval;

        NearFarInteractor[] interactors = FindObjectsByType<NearFarInteractor>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        foreach (NearFarInteractor interactor in interactors)
        {
            if (interactor == null || handled.Contains(interactor)) continue;

            if (interactor.targetFilter != null && !ReferenceEquals(interactor.targetFilter, filter))
            {
                Debug.LogWarning($"[RayTargetPriority] '{interactor.name}' a déjà un Target Filter, il est conservé : les déchets dans les noues peuvent rester bloqués pour cette main.", interactor);
                handled.Add(interactor);
                continue;
            }

            interactor.targetFilter = filter;
            handled.Add(interactor);
            if (debug) Debug.Log($"[RayTargetPriority] filtre posé sur '{interactor.name}'.", interactor);
        }
    }

    // ------------------------------------------------------------------
    // Filtre de cibles
    // ------------------------------------------------------------------
    private class NoueContentFilter : IXRTargetFilter
    {
        public bool debug;

        // Liste privée de XRI remplie juste avant l'appel du filtre pour le rayon lointain
        // (vidée en début de frame, donc vide pendant l'appel pour l'interaction proche).
        private static readonly FieldInfo farHitsField =
            typeof(NearFarInteractor).GetField("m_FarRayCastHits", BindingFlags.NonPublic | BindingFlags.Instance);
        private static bool warnedMissingField;

        private readonly List<IXRInteractable> sortBuffer = new List<IXRInteractable>();
        private IXRInteractor sortInteractor;

        public bool canProcess => true;

        public void Link(IXRInteractor interactor) { }

        public void Unlink(IXRInteractor interactor) { }

        public void Process(IXRInteractor interactor, List<IXRInteractable> targets, List<IXRInteractable> results)
        {
            results.Clear();
            if (targets == null || targets.Count == 0) return;

            List<RaycastHit> farHits = GetFarHits(interactor);
            XRBaseInteractor baseInteractor = interactor as XRBaseInteractor;
            XRInteractionManager manager = baseInteractor != null ? baseInteractor.interactionManager : null;

            if (farHits == null || farHits.Count == 0 || manager == null)
            {
                // Interaction proche (ou champ XRI introuvable) : tri par distance, comme XRI sans filtre
                SortByDistance(interactor, targets, results);
                return;
            }

            ProcessFar(manager, farHits, targets, results);
        }

        private void ProcessFar(XRInteractionManager manager, List<RaycastHit> hits, List<IXRInteractable> targets, List<IXRInteractable> results)
        {
            // 1. Même règle que XRI : premier objet touché. Un collider sans interactable bloque le rayon.
            IXRInteractable chosen = null;
            int chosenIndex = -1;

            for (int i = 0; i < hits.Count; i++)
            {
                Collider col = hits[i].collider;
                if (col == null) continue;

                bool hasInteractable = manager.TryGetInteractableForCollider(col, out IXRInteractable interactable, out XRInteractableSnapVolume snapVolume);
                if (hasInteractable && targets.Contains(interactable))
                {
                    chosen = interactable;
                    chosenIndex = i;
                    break;
                }

                // XRI ne passe au suivant que pour un snap volume non survolable
                if (snapVolume == null) break;
            }

            if (chosen == null) return;

            // 2. Exception : le premier objet est une noue, un objet interactable à l'intérieur de son collider passe devant
            if (IsNoue(chosen))
            {
                Collider container = hits[chosenIndex].collider;

                for (int i = chosenIndex + 1; i < hits.Count; i++)
                {
                    Collider col = hits[i].collider;
                    if (col == null) continue;

                    // Collider sans interactable (sol, mur...) : il bloque, on s'arrête
                    if (!manager.TryGetInteractableForCollider(col, out IXRInteractable interactable)) break;

                    if (interactable == chosen || IsNoue(interactable)) continue;
                    if (!targets.Contains(interactable)) continue;
                    if (!IsInside(container, hits[i].point)) continue;

                    if (debug)
                        Debug.Log($"[RayTargetPriority] '{interactable.transform.name}' passe devant '{chosen.transform.name}' (dans son collider).");

                    chosen = interactable;
                    break;
                }
            }

            results.Add(chosen);
        }

        private void SortByDistance(IXRInteractor interactor, List<IXRInteractable> targets, List<IXRInteractable> results)
        {
            results.AddRange(targets);
            if (results.Count < 2 || interactor == null) return;

            sortInteractor = interactor;
            results.Sort(CompareDistance);
            sortInteractor = null;
        }

        private int CompareDistance(IXRInteractable a, IXRInteractable b)
        {
            float da = a != null && (a as Object) != null ? a.GetDistanceSqrToInteractor(sortInteractor) : float.MaxValue;
            float db = b != null && (b as Object) != null ? b.GetDistanceSqrToInteractor(sortInteractor) : float.MaxValue;
            return da.CompareTo(db);
        }

        private static List<RaycastHit> GetFarHits(IXRInteractor interactor)
        {
            NearFarInteractor nearFar = interactor as NearFarInteractor;
            if (nearFar == null) return null;

            if (farHitsField == null)
            {
                if (!warnedMissingField)
                {
                    warnedMissingField = true;
                    Debug.LogWarning("[RayTargetPriority] Champ XRI 'm_FarRayCastHits' introuvable (version d'XR Interaction Toolkit différente ?). Les objets dans les noues ne sont plus prioritaires.");
                }
                return null;
            }

            return farHitsField.GetValue(nearFar) as List<RaycastHit>;
        }

        /// <summary>Noue : média filtrant ou zone (mêmes règles que SimulationManagerInteraction), hors objets posés dedans.</summary>
        private static bool IsNoue(IXRInteractable interactable)
        {
            if (interactable == null || (interactable as Object) == null) return false;
            GameObject go = interactable.transform.gameObject;

            if (go.GetComponentInParent<SedimentPile>(true) != null) return false;
            if (go.GetComponentInParent<WastePile>(true) != null) return false;
            if (go.GetComponentInParent<RemoveObjects>(true) != null) return false;
            if (go.CompareTag("trash") || go.CompareTag("weeds")) return false;

            if (go.CompareTag("filter_media") || go.CompareTag("nbss_area")) return true;
            return go.GetComponentInParent<SwaleController>() != null;
        }

        /// <summary>Le point est-il dans le volume du collider ?</summary>
        private static bool IsInside(Collider container, Vector3 point)
        {
            if (container == null) return false;

            bool exact = container is BoxCollider || container is SphereCollider || container is CapsuleCollider
                         || (container is MeshCollider mc && mc.convex);

            if (exact)
                return (container.ClosestPoint(point) - point).sqrMagnitude < 1e-6f;

            return container.bounds.Contains(point);
        }
    }
}
