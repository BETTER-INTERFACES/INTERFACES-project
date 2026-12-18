using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

/// <summary>
/// Fait clignoter un mesh additionnel de la noue (contour, surface...) pour attirer le regard du joueur.
/// Le clignotement s'arrete quand le rayon de la manette passe sur un des colliders de la noue, puis le mesh est cache.
///
/// Mise en place :
/// 1. Ajouter ce script sur la noue.
/// 2. Glisser le ou les meshes a faire clignoter dans "Meshes Clignotants".
///    Leur materiau doit avoir une propriete Float (Shader Graph : Float, Exposed coche) dont la Reference
///    est le nom saisi dans "Propriete Alpha" (ex : _Alpha).
/// 3. Laisser "Colliders" vide pour prendre tous les colliders de la noue et de ses enfants
///    (sauf ceux des meshes clignotants), ou les renseigner a la main.
///    Chaque collider doit appartenir a un objet interactable (XRSimpleInteractable...) pour que le rayon le detecte.
///
/// Le clignotement repart a chaque lancement d'un scenario coche.
/// </summary>
public class NoueClignotement : MonoBehaviour
{
    [Header("Mesh qui clignote")]
    [Tooltip("Meshes additionnels de la noue a faire clignoter.")]
    public Renderer[] meshesClignotants;

    [Tooltip("Reference de la propriete Float du shader qui regle l'alpha (ex : _Alpha).")]
    public string proprieteAlpha = "_Alpha";

    [Range(0f, 1f)] public float alphaMin = 0f;
    [Range(0f, 1f)] public float alphaMax = 1f;

    [Tooltip("Clignotements par seconde.")]
    [Min(0.01f)] public float frequence = 1f;

    [Header("Arret du clignotement")]
    [Tooltip("Colliders de la noue que le rayon doit toucher. Vide = tous les colliders de l'objet et de ses enfants, sauf ceux des meshes clignotants.")]
    public Collider[] colliders;

    [Header("Scenarios ou la noue clignote")]
    public bool scenario0 = false;
    public bool scenario1 = true;
    public bool scenario2 = true;

    /// <summary>Vrai une fois le clignotement arrete (jusqu'au prochain lancement de scenario).</summary>
    public bool Arrete { get; private set; }

    private readonly List<XRBaseInteractable> interactables = new List<XRBaseInteractable>();
    private MaterialPropertyBlock bloc;
    private int idAlpha;
    private bool abonne;
    private int dernierScenario = int.MinValue;
    private bool dernierEnCours;

    private void Awake()
    {
        bloc = new MaterialPropertyBlock();
        idAlpha = Shader.PropertyToID(proprieteAlpha);

        if (colliders == null || colliders.Length == 0)
        {
            List<Collider> liste = new List<Collider>();
            foreach (Collider c in GetComponentsInChildren<Collider>(true))
                if (!SurMeshClignotant(c.transform)) liste.Add(c);
            colliders = liste.ToArray();
        }

        foreach (Renderer r in meshesClignotants)
        {
            if (r == null) continue;
            bool trouve = false;
            foreach (Material m in r.sharedMaterials)
                if (m != null && m.HasProperty(idAlpha)) { trouve = true; break; }
            if (!trouve)
                Debug.LogWarning($"[NoueClignotement] Le materiau de '{r.name}' n'a pas de propriete '{proprieteAlpha}' : verifie la Reference du Float dans le Shader Graph (Exposed coche).", r);
        }
    }

    private void Start()
    {
        // Les interactables sont cherches ici : SimulationManagerInteraction peut les ajouter au lancement
        foreach (Collider c in colliders)
        {
            if (c == null) continue;
            XRBaseInteractable i = c.GetComponentInParent<XRBaseInteractable>(true);
            if (i != null && !interactables.Contains(i)) interactables.Add(i);
        }

        if (interactables.Count == 0)
            Debug.LogWarning($"[NoueClignotement] '{name}' : aucun interactable sur les colliders de la noue, le rayon n'arretera pas le clignotement.", this);

        Abonner();
    }

    private void OnEnable() { Abonner(); }

    private void OnDisable()
    {
        Desabonner();
        AfficherMeshes(false);
    }

    private void Update()
    {
        SuivreScenario();

        bool clignote = !Arrete && ScenarioConcerne();
        AfficherMeshes(clignote);
        if (!clignote) return;

        float t = 0.5f + 0.5f * Mathf.Sin(Time.time * frequence * 2f * Mathf.PI);
        float alpha = Mathf.Lerp(alphaMin, alphaMax, t);
        foreach (Renderer r in meshesClignotants)
        {
            if (r == null) continue;
            r.GetPropertyBlock(bloc);
            bloc.SetFloat(idAlpha, alpha);
            r.SetPropertyBlock(bloc);
        }
    }

    /// <summary>Arrete le clignotement et cache le mesh.</summary>
    public void Arreter()
    {
        if (Arrete) return;
        Arrete = true;
        AfficherMeshes(false);
    }

    /// <summary>Le mesh clignote de nouveau.</summary>
    public void Reinitialiser()
    {
        Arrete = false;
    }

    private bool ScenarioConcerne()
    {
        if (!SimulationManagerInteraction.scenarioEnCours) return false;
        switch (SimulationManagerInteraction.scenario)
        {
            case 0: return scenario0;
            case 1: return scenario1;
            case 2: return scenario2;
            default: return false;
        }
    }

    private void SuivreScenario()
    {
        int sc = SimulationManagerInteraction.scenario;
        bool enCours = SimulationManagerInteraction.scenarioEnCours;
        if (sc == dernierScenario && enCours == dernierEnCours) return;
        dernierScenario = sc;
        dernierEnCours = enCours;
        Reinitialiser();
    }

    private void SurSurvol(HoverEnterEventArgs args)
    {
        if (ScenarioConcerne()) Arreter();
    }

    private void Abonner()
    {
        if (abonne || interactables.Count == 0) return;
        foreach (XRBaseInteractable i in interactables)
            if (i != null) i.hoverEntered.AddListener(SurSurvol);
        abonne = true;
    }

    private void Desabonner()
    {
        if (!abonne) return;
        foreach (XRBaseInteractable i in interactables)
            if (i != null) i.hoverEntered.RemoveListener(SurSurvol);
        abonne = false;
    }

    private void AfficherMeshes(bool visible)
    {
        if (meshesClignotants == null) return;
        foreach (Renderer r in meshesClignotants)
            if (r != null && r.enabled != visible) r.enabled = visible;
    }

    private bool SurMeshClignotant(Transform t)
    {
        if (meshesClignotants == null) return false;
        foreach (Renderer r in meshesClignotants)
            if (r != null && (t == r.transform || t.IsChildOf(r.transform))) return true;
        return false;
    }
}
