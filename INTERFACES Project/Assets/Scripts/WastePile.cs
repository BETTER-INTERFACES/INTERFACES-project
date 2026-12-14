using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

/// <summary>
/// Tas d'objets a ramasser pose a la main dans la scene (scenario 1) : dechets ET herbes envahissantes.
/// Remplace les agents trash / weeds que GAMA envoyait au bout de la noue 0.
///
/// Mise en place :
/// 1. Creer un GameObject vide sous l'objet Scenario1 et y ajouter ce composant
///    (un seul tas, ou deux : un "Dechets" et un "Herbes", avec le meme swaleId).
/// 2. Placer les objets en enfants. Chaque enfant qui a un Collider devient ramassable.
/// 3. Un XRSimpleInteractable est ajoute automatiquement a ceux qui n'en ont pas.
///
/// Comportement (comme avant avec GAMA) :
/// - Les objets sont visibles des le lancement du scenario 1 (ils reapparaissent a chaque relancement)
///   et disparaissent avec l'objet Scenario1 quand on quitte le scenario.
/// - Tous les tas qui partagent le meme swaleId forment un seul nettoyage : le premier ramassage
///   appelle "maintenance_remove" dans GAMA (sante, niveau d'eau, message) et compte pour UNE action.
/// - ramasserToutDUnCoup coche : ce premier clic fait disparaitre tous les objets de la noue (trash + weeds),
///   exactement comme avant. Decoche : les objets se ramassent un par un, les suivants sont gratuits.
/// </summary>
public class WastePile : MonoBehaviour
{
    [Tooltip("Noue concernee, transmise a GAMA (action maintenance_remove). Les tas avec le meme swaleId sont nettoyes ensemble.")]
    public string swaleId = "nbss_area0";

    [Tooltip("Coche : le premier clic fait disparaitre tous les objets des tas de cette noue (comportement d'origine).\nDecoche : les objets se ramassent un par un. Seul le premier ramassage compte comme une action et informe GAMA.")]
    public bool ramasserToutDUnCoup = true;

    [Tooltip("Ajoute un XRSimpleInteractable aux objets qui n'en ont pas (l'objet doit avoir un Collider).")]
    public bool ajouterInteractableAuto = true;

    [Header("Survol")]
    [Tooltip("Message affiche au survol (vide = aucun message).")]
    [TextArea] public string messageSurvol = "Des dechets bouchent la sortie de la noue...";
    [Tooltip("Nom (Reference) du booleen du Shader Graph passe a 1 au survol, comme pour les noues et RemoveObjects (ex: _Hover).")]
    public string hoverBoolProperty = "_Hover";
    [Tooltip("Coche : au survol, tous les objets qui partiront au clic s'allument (tout le tas si 'ramasserToutDUnCoup'). Decoche : seulement l'objet vise.")]
    public bool surlignerToutLeTas = true;
    [Tooltip("Si le materiau n'a pas le booleen ci-dessus : coloration de secours (ancien comportement).")]
    public bool couleurDeSecours = true;
    public Color couleurSurvol = new Color(0.4f, 0.7f, 1f);
    [SerializeField] private AudioClip hoverSfx;
    [SerializeField, Range(0f, 1f)] private float hoverSfxVolume = 1f;

    [Header("Ramassage")]
    [Tooltip("Prefab (ou objet de scene) joue a l'emplacement de chaque objet ramasse.")]
    [SerializeField] private GameObject destroyFx;
    [SerializeField] private float destroyFxLifetime = 3f;
    [SerializeField] private AudioClip destroySfx;
    [SerializeField, Range(0f, 1f)] private float destroySfxVolume = 1f;

    // Tous les tas de la scene, pour traiter ensemble ceux d'une meme noue
    private static readonly List<WastePile> tousLesTas = new List<WastePile>();

    private bool nettoyageCompte;

    /// <summary>True une fois que le nettoyage de cette noue a ete compte (GAMA informe, action decomptee).</summary>
    public bool NettoyageCompte
    {
        get
        {
            foreach (WastePile p in tousLesTas)
                if (p != null && p.nettoyageCompte && p.MemeNoue(this)) return true;
            return nettoyageCompte;
        }
    }

    private readonly List<GameObject> objets = new List<GameObject>();
    private readonly List<XRBaseInteractable> interactables = new List<XRBaseInteractable>();
    private bool initialise;

    public IReadOnlyList<XRBaseInteractable> Interactables
    {
        get { Initialiser(); return interactables; }
    }

    private bool MemeNoue(WastePile autre) => autre != null && string.Equals(swaleId, autre.swaleId);

    /// <summary>
    /// Recense les objets enfants. Fonctionne aussi quand le tas est desactive
    /// (l'objet Scenario1 est inactif au lancement).
    /// </summary>
    public void Initialiser()
    {
        if (initialise) return;
        initialise = true;
        if (!tousLesTas.Contains(this)) tousLesTas.Add(this);

        foreach (Collider col in GetComponentsInChildren<Collider>(true))
        {
            // Un objet = celui qui porte l'interactable, sinon celui qui porte le collider
            XRBaseInteractable existant = col.GetComponentInParent<XRBaseInteractable>(true);
            GameObject obj = (existant != null && existant.transform.IsChildOf(transform)) ? existant.gameObject : col.gameObject;

            // Le tas lui-meme n'est pas un objet a ramasser (s'il a un collider, on l'ignore)
            if (obj == gameObject) continue;
            if (objets.Contains(obj)) continue;
            objets.Add(obj);

            XRBaseInteractable interactable = obj.GetComponent<XRBaseInteractable>();
            if (interactable == null && ajouterInteractableAuto)
                interactable = obj.AddComponent<XRSimpleInteractable>();

            if (interactable != null && !interactables.Contains(interactable))
                interactables.Add(interactable);
        }

        if (objets.Count == 0)
            Debug.LogWarning($"[WastePile] '{name}' : aucun objet trouve. Chaque objet doit etre un enfant avec un Collider.");
        else
            Debug.Log($"[WastePile] '{name}' ({swaleId}) : {objets.Count} objet(s), {interactables.Count} interactable(s).");
    }

    private void OnDestroy()
    {
        tousLesTas.Remove(this);
    }

    /// <summary>
    /// Ramasse un objet du tas. Renvoie true si c'est le premier ramassage de la noue
    /// (l'appelant doit alors informer GAMA et compter l'action).
    /// </summary>
    public bool Ramasser(GameObject objetTouche)
    {
        Initialiser();
        bool premier = !NettoyageCompte;

        Survol(objetTouche, false);

        List<GameObject> aCacher = ObjetsConcernes(objetTouche);
        bool sonJoue = false;
        foreach (GameObject o in aCacher)
        {
            if (o == null || !o.activeInHierarchy) continue;
            Vector3 centre = Centre(o);
            JouerFx(centre);
            if (!sonJoue && destroySfx != null)
            {
                AudioSource.PlayClipAtPoint(destroySfx, centre, destroySfxVolume);
                sonJoue = true;
            }
            o.SetActive(false);
        }

        nettoyageCompte = true;
        return premier;
    }

    /// <summary>
    /// Feedback de survol (appele par SimulationManagerInteraction) : booleen du materiau, ou couleur de secours, et son.
    /// </summary>
    public void Survol(GameObject objetTouche, bool on)
    {
        Initialiser();
        if (on && NettoyageCompte && ramasserToutDUnCoup) return; // plus rien a ramasser

        List<GameObject> cibles = surlignerToutLeTas ? ObjetsConcernes(objetTouche) : new List<GameObject> { TrouverObjet(objetTouche) };
        foreach (GameObject o in cibles)
        {
            if (o == null) continue;
            foreach (Renderer r in o.GetComponentsInChildren<Renderer>(true))
                AppliquerSurvol(r, on);
        }

        if (on && hoverSfx != null)
            AudioSource.PlayClipAtPoint(hoverSfx, Centre(TrouverObjet(objetTouche)), hoverSfxVolume);
    }

    // Objets qui partent au clic : tout ce qui est au bout de la noue (tous les tas de la noue), ou l'objet vise seul
    private List<GameObject> ObjetsConcernes(GameObject objetTouche)
    {
        List<GameObject> liste = new List<GameObject>();
        if (ramasserToutDUnCoup)
        {
            foreach (WastePile p in tousLesTas)
                if (p != null && MemeNoue(p)) { p.Initialiser(); liste.AddRange(p.objets); }
            if (!tousLesTas.Contains(this)) liste.AddRange(objets);
        }
        else
        {
            liste.Add(TrouverObjet(objetTouche));
        }
        return liste;
    }

    private static MaterialPropertyBlock bloc;

    private void AppliquerSurvol(Renderer r, bool on)
    {
        if (r == null) return;

        bool aLeBooleen = false;
        if (!string.IsNullOrEmpty(hoverBoolProperty))
            foreach (Material m in r.sharedMaterials)
                if (m != null && m.HasProperty(hoverBoolProperty)) { aLeBooleen = true; break; }

        if (aLeBooleen)
        {
            HoverMaterialFeedback.Set(r, hoverBoolProperty, on);
            return;
        }
        if (!couleurDeSecours) return;

        // Coloration de secours via MaterialPropertyBlock : aucun materiau duplique
        if (bloc == null) bloc = new MaterialPropertyBlock();
        r.GetPropertyBlock(bloc);
        if (on)
        {
            bloc.SetColor("_BaseColor", couleurSurvol); // URP
            bloc.SetColor("_Color", couleurSurvol);     // Built-in
            r.SetPropertyBlock(bloc);
        }
        else
        {
            r.SetPropertyBlock(null); // retour aux couleurs du materiau
        }
    }

    private void JouerFx(Vector3 position)
    {
        if (destroyFx == null) return;
        GameObject fx = Instantiate(destroyFx, position, destroyFx.transform.rotation);
        fx.SetActive(true);
        foreach (ParticleSystem ps in fx.GetComponentsInChildren<ParticleSystem>(true))
            ps.Play();
        Destroy(fx, destroyFxLifetime);
    }

    private static Vector3 Centre(GameObject o)
    {
        if (o == null) return Vector3.zero;
        Renderer r = o.GetComponentInChildren<Renderer>();
        return r != null ? r.bounds.center : o.transform.position;
    }

    /// <summary>Fait reapparaitre tous les objets (au relancement du scenario 1).</summary>
    public void Reinitialiser()
    {
        Initialiser();
        nettoyageCompte = false;
        foreach (GameObject o in objets)
            if (o != null) o.SetActive(true);
    }

    // Retrouve l'objet du tas qui contient celui touche par le rayon
    private GameObject TrouverObjet(GameObject touche)
    {
        for (Transform t = touche.transform; t != null && t != transform; t = t.parent)
        {
            if (objets.Contains(t.gameObject)) return t.gameObject;
        }
        return touche;
    }
}
