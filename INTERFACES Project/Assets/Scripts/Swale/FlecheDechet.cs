using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

/// <summary>
/// Affiche un sprite de fleche au-dessus d'un dechet, tourne vers la camera, qui monte et descend doucement.
/// La fleche disparait quand le collider du dechet est touche par le rayon (ou au clic, selon le declencheur).
///
/// Mise en place :
/// 1. Ajouter ce script sur le dechet (objet RemoveObjects, objet d'un WastePile, ou le WastePile entier).
/// 2. Glisser le sprite de la fleche (pointe vers le bas) dans "Sprite".
///    Le SpriteRenderer est cree au lancement : rien d'autre a placer dans la scene.
///
/// La fleche reapparait a chaque lancement d'un scenario coche, si le dechet est toujours la.
/// </summary>
public class FlecheDechet : MonoBehaviour
{
    public enum Declencheur { SurvolRayon, Selection }
    public enum Orientation { FaceCamera, AxeVertical }

    [Header("Sprite")]
    [Tooltip("Sprite de la fleche, pointe vers le bas.")]
    public Sprite sprite;

    [Tooltip("Teinte du sprite (blanc = couleurs d'origine).")]
    public Color couleur = Color.white;

    [Tooltip("Optionnel : materiau du SpriteRenderer. Vide = materiau par defaut des sprites.")]
    public Material materiau;

    [Tooltip("Hauteur du sprite dans le monde (m). La largeur suit les proportions du sprite.")]
    [Min(0.01f)] public float taille = 0.3f;

    [Tooltip("FaceCamera : toujours a plat face a la camera.\nAxeVertical : reste vertical et tourne seulement autour de l'axe Y.")]
    public Orientation orientation = Orientation.FaceCamera;

    [Tooltip("Ordre d'affichage du SpriteRenderer.")]
    public int sortingOrder = 0;

    [Header("Mouvement")]
    [Tooltip("Ecart (m) entre le haut du dechet et le bas du sprite, en bas de la course.")]
    [Min(0f)] public float hauteur = 0.15f;

    [Tooltip("Course verticale (m) du mouvement de bas en haut.")]
    [Min(0f)] public float amplitude = 0.15f;

    [Tooltip("Allers-retours par seconde.")]
    [Min(0f)] public float vitesse = 1f;

    [Tooltip("Laisser vide pour utiliser Camera.main.")]
    public Camera cameraJoueur;

    [Header("Disparition")]
    public Declencheur declencheur = Declencheur.SurvolRayon;

    [Header("Scenarios ou la fleche s'affiche")]
    public bool scenario0 = false;
    public bool scenario1 = true;
    public bool scenario2 = true;

    /// <summary>Vrai une fois le dechet touche (jusqu'au prochain lancement de scenario).</summary>
    public bool Touche { get; private set; }

    private SpriteRenderer rendu;
    private readonly List<XRBaseInteractable> interactables = new List<XRBaseInteractable>();
    private bool abonne;
    private int dernierScenario = int.MinValue;
    private bool dernierEnCours;

    private void Start()
    {
        // Les interactables sont cherches ici : WastePile et SimulationManagerInteraction peuvent les ajouter au lancement
        XRBaseInteractable parent = GetComponentInParent<XRBaseInteractable>(true);
        if (parent != null) interactables.Add(parent);
        foreach (XRBaseInteractable i in GetComponentsInChildren<XRBaseInteractable>(true))
            if (!interactables.Contains(i)) interactables.Add(i);

        if (interactables.Count == 0)
            Debug.LogWarning($"[FlecheDechet] '{name}' : aucun XRBaseInteractable trouve, la fleche ne disparaitra pas au contact.", this);
        if (sprite == null)
            Debug.LogWarning($"[FlecheDechet] '{name}' : aucun sprite renseigne, pas de fleche.", this);

        Abonner();
    }

    private void OnEnable() { Abonner(); }

    private void OnDisable()
    {
        Desabonner();
        if (rendu != null) rendu.gameObject.SetActive(false);
    }

    private void OnDestroy()
    {
        if (rendu != null) Destroy(rendu.gameObject);
    }

    private void LateUpdate()
    {
        SuivreScenario();

        Bounds bornes;
        bool visible = !Touche && sprite != null && ScenarioConcerne() && Bornes(out bornes);
        if (!visible)
        {
            if (rendu != null) rendu.gameObject.SetActive(false);
            return;
        }

        if (rendu == null) CreerRendu();
        rendu.gameObject.SetActive(true);
        rendu.sprite = sprite;
        rendu.color = couleur;
        rendu.sortingOrder = sortingOrder;

        Bornes(out bornes);

        // Echelle : le sprite fait "taille" metres de haut
        float hauteurSprite = Mathf.Max(0.0001f, sprite.bounds.size.y);
        float echelle = taille / hauteurSprite;

        // Centre du sprite : au-dessus du dechet, avec le mouvement de bas en haut
        float t = 0.5f + 0.5f * Mathf.Sin(Time.time * vitesse * 2f * Mathf.PI);
        Vector3 centre = new Vector3(
            bornes.center.x,
            bornes.max.y + hauteur + t * amplitude + taille * 0.5f,
            bornes.center.z);

        Quaternion rot = rendu.transform.rotation;
        Camera cam = cameraJoueur != null ? cameraJoueur : Camera.main;
        if (cam != null)
        {
            if (orientation == Orientation.FaceCamera)
            {
                rot = cam.transform.rotation;
            }
            else
            {
                Vector3 depuisCam = centre - cam.transform.position;
                depuisCam.y = 0f;
                if (depuisCam.sqrMagnitude > 0.0001f) rot = Quaternion.LookRotation(depuisCam);
            }
        }

        // Le pivot du sprite peut etre n'importe ou : on decale pour que son centre tombe sur "centre"
        Vector3 decalagePivot = rot * (sprite.bounds.center * echelle);
        rendu.transform.SetPositionAndRotation(centre - decalagePivot, rot);
        rendu.transform.localScale = Vector3.one * echelle;
    }

    /// <summary>Cache la fleche (appele automatiquement au contact).</summary>
    public void MarquerTouche()
    {
        Touche = true;
        if (rendu != null) rendu.gameObject.SetActive(false);
    }

    /// <summary>La fleche s'affiche de nouveau.</summary>
    public void Reinitialiser()
    {
        Touche = false;
    }

    private void CreerRendu()
    {
        // Sans parent : le sprite n'herite pas de l'echelle ni de la rotation du dechet
        GameObject go = new GameObject("Fleche (" + name + ")");
        go.layer = gameObject.layer;
        rendu = go.AddComponent<SpriteRenderer>();
        if (materiau != null) rendu.sharedMaterial = materiau;
        rendu.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        rendu.receiveShadows = false;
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

    // Bornes des renderers visibles du dechet. Faux si plus rien n'est visible (dechet ramasse).
    private bool Bornes(out Bounds bornes)
    {
        bornes = new Bounds(transform.position, Vector3.zero);
        bool trouve = false;
        foreach (Renderer r in GetComponentsInChildren<Renderer>(false))
        {
            if (!r.enabled || r == rendu) continue;
            if (!trouve) { bornes = r.bounds; trouve = true; }
            else bornes.Encapsulate(r.bounds);
        }
        return trouve;
    }

    private void SurSurvol(HoverEnterEventArgs args)
    {
        if (declencheur == Declencheur.SurvolRayon && ScenarioConcerne()) MarquerTouche();
    }

    private void SurSelection(SelectEnterEventArgs args)
    {
        if (ScenarioConcerne()) MarquerTouche(); // un clic vaut toujours contact
    }

    private void Abonner()
    {
        if (abonne || interactables.Count == 0) return;
        foreach (XRBaseInteractable i in interactables)
        {
            if (i == null) continue;
            i.hoverEntered.AddListener(SurSurvol);
            i.selectEntered.AddListener(SurSelection);
        }
        abonne = true;
    }

    private void Desabonner()
    {
        if (!abonne) return;
        foreach (XRBaseInteractable i in interactables)
        {
            if (i == null) continue;
            i.hoverEntered.RemoveListener(SurSurvol);
            i.selectEntered.RemoveListener(SurSelection);
        }
        abonne = false;
    }
}
