using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.InputSystem;
using System.Linq;
using Unity.XR.CoreUtils;

public class SimulationManagerInteraction : SimulationManager
{
    public static bool interactionsAutorisees = true;
    public static int scenario;
    // Vrai entre le lancement d'un scenario (0, 1 ou 2) et le retour au menu. Faux au demarrage (scenario vaut 0 par defaut).
    public static bool scenarioEnCours = false;

    /// <summary>Feedback de survol (materiau, messages, indicateur) actif : pendant les scenarios 0 (tutoriel), 1 et 2.</summary>
    public static bool SurvolActif => scenarioEnCours && scenario >= 0 && scenario <= 2;
    public static int actionCount = 0;
    public static int actionLimit;

    [Header("Références Scène")]
    public XROrigin xrOrigin;
    [Tooltip("Point de respawn au retour au menu. Par defaut : position des pieds (XR Origin), comme le spawn GAMA.")]
    public Vector3 initPosition = new Vector3(100f, 1.8f, 0f);
    [Tooltip("Coche : initPosition.y est la hauteur des pieds (sol). Decoche : initPosition est la position de la tete (ancien comportement).")]
    public bool initPositionEstLesPieds = true;
    public GameObject Scenario0;
    public GameObject Scenario1;
    public GameObject Scenario2;
    public GameObject scenario2Fail;


    public List<GameObject> NBSS_list;

    [Header("Managers Dédiés")]
    public LightingManager lightingManager;
    public RainManager rainManager;

    [Header("Feedback de survol")]
    [Tooltip("Nom (Reference) de la propriete Boolean du shader des noues (filter_media), passee a 1 au survol et a 0 ensuite. Pour la zone nbss_area, le nom est regle sur son PassThroughHoverZone.")]
    public string hoverBoolProperty = "_Hover";

    [Header("Transitions")]
    [Tooltip("Fondu au noir a chaque changement de phase ou de scenario envoye par GAMA (ScreenFader).")]
    public bool fonduChangementPhase = true;

    [Header("Debug")]
    public bool debugMode = false;
    [Range(0f, 1f)] public float rainIntentisty = 0.0f;
    private float currentRainIntentisty = 0.0f;

    public static event Action<GAMAMessage2> OnGAMAMessageReceived;
    // File d'attente : chaque message GAMA est traite dans l'ordre, aucun n'est ecrase
    private readonly Queue<GAMAMessage2> pendingMessages = new Queue<GAMAMessage2>();
    private readonly object messageLock = new object();
    private List<string> tagsToIgnore = new List<string> { "building" };
    private bool rainManagerWarned = false;
    private bool rainHeadAssigned = false;


    
    
    private GAMARainMessage RainMessage = null;

    private GAMANBSSMessage NBSSMessage = null;

    // --- INTERACTIONS XR ---

    protected override void HoverEnterInteraction(HoverEnterEventArgs ev)
    {
        Debug.Log($"[XR] Hover sur '{ev.interactableObject.transform.name}' (tag '{ev.interactableObject.transform.tag}'), scenario={scenario}, survolActif={SurvolActif}");
        if (!SurvolActif) return;

        GameObject obj = ev.interactableObject.transform.gameObject;
        SetHoverFeedback(obj, true);
        ShowHoverMessage(obj);
    }

    protected override void HoverExitInteraction(HoverExitEventArgs ev)
    {
        GameObject obj = ev.interactableObject.transform.gameObject;
        SetHoverFeedback(obj, false); // toujours retire, meme si le scenario a change entre temps

        if (!SurvolActif) return;
        ClearHoverMessage(obj);
    }

    // Objet qui affiche actuellement le message de survol : evite qu'un objet qui perd le survol
    // (ex: la zone, quand le filtre prend le relais) efface le message d'un autre
    private GameObject hoverMessageOwner;

    private void ClearHoverMessage(GameObject obj)
    {
        // Cet objet n'affiche pas le message de survol : rien a effacer.
        // (Avant, toute fin de survol appelait SendingMessages.Show("") : le canvas s'affichait vide pendant 7 s.)
        if (hoverMessageOwner == null || hoverMessageOwner != obj) return;
        hoverMessageOwner = null;
        SendingMessages.Masquer(-1); // retire seulement un message de survol, jamais un message de scenario
    }

    // Noues (filter_media / nbss_area) : booleen du materiau. Autres objets (dechets...) : ancienne coloration.
    private void SetHoverFeedback(GameObject obj, bool on)
    {
        // Sediments vises directement (seulement s'ils ont un collider) : ils gerent leur propre feedback
        SedimentPile sediments = obj.GetComponentInParent<SedimentPile>(true);
        if (sediments != null)
        {
            sediments.Survol(on);
            return;
        }

        // Dechets poses a la main : le tas gere son propre feedback (booleen du materiau + son)
        WastePile tas = obj.GetComponentInParent<WastePile>(true);
        if (tas != null)
        {
            tas.Survol(obj, on);
            return;
        }

        Debug.Log($"[Hover] feedback {(on ? "ON" : "OFF")} sur '{obj.name}' : type={GetTypeObjet(obj) ?? "inconnu (ancienne coloration)"}, propriete='{hoverBoolProperty}'");
        // Toute noue (filter_media / nbss_area), meme sans tag ni swaleId renseigne, utilise le booleen du materiau
        bool estNoue = GetTypeObjet(obj) != null || obj.GetComponentInParent<SwaleController>() != null;
        if (estNoue)
        {
            HoverMaterialFeedback.Set(ResolveHoverRenderers(obj), hoverBoolProperty, on, obj);

            // Filtre recouvert de sediments : le filtre est cache sous les sediments, son surlignage ne se voit pas.
            // On surligne donc aussi les sediments (a l'entree seulement s'ils sont visibles, toujours a la sortie).
            SedimentPile sedFiltre = SedimentsDuFiltre(obj, !on);
            if (sedFiltre != null) sedFiltre.Survol(on);
        }
        else
            SimulationManagerSolo.ChangeColor(obj, on ? Color.blue : Color.white);
    }

    // Lecture du composant de message sur l'objet s'il existe
    private void ShowHoverMessage(GameObject obj)
    {
        // Sediments (vises directement, ou filtre survole alors que ses sediments sont visibles) :
        // quantite recue de GAMA, etat du filtre, et ce que le joueur peut faire
        SedimentPile sediments = obj.GetComponentInParent<SedimentPile>(true);
        if (sediments == null) sediments = SedimentsDuFiltre(obj, false);
        if (sediments != null)
        {
            hoverMessageOwner = obj;
            SendingMessages.Show(sediments.MessageSurvol(), priorite: -1);
            return;
        }

        // Dechets poses a la main : message renseigne sur le WastePile (pas de message une fois ramasses)
        WastePile tas = obj.GetComponentInParent<WastePile>(true);
        if (tas != null && !tas.NettoyageCompte && !string.IsNullOrEmpty(tas.messageSurvol))
        {
            hoverMessageOwner = obj;
            SendingMessages.Show(tas.messageSurvol, priorite: -1);
            return;
        }

        if (obj.TryGetComponent<HoverFeedback>(out var feedback))
        {
            // Pas de message de survol dedie au tutoriel (scenario 0) : seuls les scenarios 1 et 2 en ont
            string msg = scenario == 1 ? feedback.messageScenario1 : scenario == 2 ? feedback.messageScenario2 : null;
            if (!string.IsNullOrEmpty(msg))
            {
                hoverMessageOwner = obj;
                SendingMessages.Show(msg, priorite: -1);
            }
        }
    }

    // Sediments du filtre (filter_media) survole. inclureCaches = false : seulement s'ils sont affiches.
    // Null si l'objet n'est pas un filtre ou si sa noue n'a pas de visuel de sediments.
    private static SedimentPile SedimentsDuFiltre(GameObject obj, bool inclureCaches)
    {
        if (obj == null || GetTypeObjet(obj) != "filter_media") return null;

        SwaleController sc = obj.GetComponentInParent<SwaleController>();
        if (sc == null) return null;

        GameObject sed = sc.ResoudreSediments();
        if (sed == null) return null;
        if (!inclureCaches && !sed.activeInHierarchy) return null;

        return SedimentPile.Preparer(sed, sc.Index);
    }

    // Renderers du survol deja calcules, par objet survole
    private static readonly Dictionary<GameObject, Renderer[]> hoverRenderersCache = new Dictionary<GameObject, Renderer[]>();

    // Renderers a faire reagir au survol.
    // Filtre (filter_media) : on retire le mesh de la zone (TargetRenderer de la PassThroughHoverZone de la meme noue).
    // Sinon, survoler le filtre allumait le mesh de la zone, puis la zone (qui s'efface quand le filtre est survole)
    // l'eteignait aussitot : aucune surbrillance. C'etait le cas de la NBSS1 (et NBSS3), dont le filtre a encore
    // swaleRenderers = NBSS_0x (valeur du prefab) au lieu de Filter_Media_0x.
    private static Renderer[] ResolveHoverRenderers(GameObject obj)
    {
        if (obj == null) return new Renderer[0];
        if (hoverRenderersCache.TryGetValue(obj, out Renderer[] cached) && cached != null) return cached;

        Renderer[] renderers = ResolveHoverRenderersBruts(obj);
        if (GetTypeObjet(obj) == "filter_media")
            renderers = RenderersDuFiltre(obj, renderers);

        hoverRenderersCache[obj] = renderers;
        return renderers;
    }

    // Filtre : renderers sans le mesh de la zone. S'il ne reste rien, mesh du filtre trouve par son nom ("Filter_Media_01").
    private static Renderer[] RenderersDuFiltre(GameObject filtre, Renderer[] renderers)
    {
        Transform racine = filtre.transform.parent != null ? filtre.transform.parent : filtre.transform;

        var meshesZone = new HashSet<Renderer>();
        foreach (PassThroughHoverZone zone in racine.GetComponentsInChildren<PassThroughHoverZone>(true))
            if (zone.TargetRenderer != null) meshesZone.Add(zone.TargetRenderer);
        if (meshesZone.Count == 0) return renderers;

        var garde = new List<Renderer>();
        foreach (Renderer r in renderers)
            if (r != null && !meshesZone.Contains(r)) garde.Add(r);
        if (garde.Count == renderers.Length) return renderers;

        if (garde.Count == 0)
        {
            foreach (Renderer r in racine.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null || meshesZone.Contains(r)) continue;
                if (r.GetComponentInParent<SedimentPile>(true) != null) continue;
                if (r.name.ToLowerInvariant().Contains("filter")) garde.Add(r);
            }
        }

        Debug.LogWarning($"[Hover] '{filtre.name}' : ses swaleRenderers contiennent le mesh de la zone ({string.Join(", ", meshesZone.Select(m => m.name))}). " +
                         $"Surbrillance du filtre appliquee a : {(garde.Count > 0 ? string.Join(", ", garde.Select(g => g.name)) : "AUCUN")}. " +
                         "Correction conseillee dans l'inspector : SwaleController du filtre > Swale Renderers = mesh Filter_Media_0x.", filtre);
        return garde.ToArray();
    }

    // Ordre de priorite :
    // 1. swaleRenderers du SwaleController place sur l'objet lui-meme
    // 2. Renderers de l'objet et de ses enfants
    // 3. swaleRenderers du premier SwaleController parent qui en renseigne
    private static Renderer[] ResolveHoverRenderersBruts(GameObject obj)
    {
        SwaleController own = obj.GetComponent<SwaleController>();
        if (own != null && own.swaleRenderers != null && own.swaleRenderers.Length > 0)
            return own.swaleRenderers;

        Renderer[] children = obj.GetComponentsInChildren<Renderer>(true);
        if (children.Length > 0)
            return children;

        foreach (SwaleController sc in obj.GetComponentsInParent<SwaleController>(true))
        {
            if (sc.swaleRenderers != null && sc.swaleRenderers.Length > 0)
                return sc.swaleRenderers;
        }

        return children;
    }

    // Zones nbss_area (PassThroughHoverZone) branchees, et celles dont la surbrillance est allumee
    private readonly List<PassThroughHoverZone> zonesBranchees = new List<PassThroughHoverZone>();
    private readonly HashSet<PassThroughHoverZone> zonesSurlignees = new HashSet<PassThroughHoverZone>();
    // Interactables XR branches (noues, sediments, dechets), pour reappliquer le survol au lancement d'un scenario
    private readonly List<UnityEngine.XR.Interaction.Toolkit.Interactables.XRBaseInteractable> interactablesBranches = new List<UnityEngine.XR.Interaction.Toolkit.Interactables.XRBaseInteractable>();
    private bool survolActifPrecedent;

    // Zone nbss_area (PassThroughHoverZone) : le rayon la traverse, ses evenements ne viennent pas du XR Toolkit.
    // L'etat est recalcule a chaque frame (SynchroniserSurvol) : avant, une zone deja traversee par le rayon
    // au lancement du scenario (evenement ignore car le survol etait inactif) ne s'allumait plus.
    private void OnZoneHover(PassThroughHoverZone zone, bool on)
    {
        SynchroniserZone(zone);
    }

    private void SynchroniserZone(PassThroughHoverZone zone)
    {
        if (zone == null) return;

        bool voulu = SurvolActif && zone.isActiveAndEnabled && zone.IsHovered;
        bool actuel = zonesSurlignees.Contains(zone);
        if (voulu == actuel) return;

        if (voulu) zonesSurlignees.Add(zone);
        else zonesSurlignees.Remove(zone);

        HoverMaterialFeedback.Set(zone.TargetRenderer, zone.hoverBoolProperty, voulu);

        if (voulu) ShowHoverMessage(zone.gameObject);
        else ClearHoverMessage(zone.gameObject);
    }

    // Appelee a chaque frame : zones, et objets XR deja survoles quand le survol devient actif (lancement d'un scenario)
    private void SynchroniserSurvol()
    {
        bool actif = SurvolActif;

        if (actif && !survolActifPrecedent)
        {
            foreach (var interactable in interactablesBranches)
            {
                if (interactable == null || !interactable.isActiveAndEnabled || !interactable.isHovered) continue;
                SetHoverFeedback(interactable.gameObject, true);
                ShowHoverMessage(interactable.gameObject);
            }
        }
        else if (!actif && survolActifPrecedent && hoverMessageOwner != null)
        {
            // Retour au menu : le message de survol en cours disparait
            ClearHoverMessage(hoverMessageOwner);
        }
        survolActifPrecedent = actif;

        for (int i = 0; i < zonesBranchees.Count; i++)
            SynchroniserZone(zonesBranchees[i]);
    }

    // Le menu de la zone n'existe qu'en scenario 2 (en scenario 1, seul le curage direct est prevu)
    // Un clic sur une zone ferme ou remplace le menu radial deja ouvert (ex : menu du media filtrant -> menu de la noue).
    // Les clics sur les boutons du menu sont filtres par PassThroughHoverZone (rayon sur un element UI).
    private void OnZoneSelected(PassThroughHoverZone zone)
    {
        if (scenario != 2)
        {
            // Pas de menu pour la zone : le clic referme simplement le menu ouvert
            if (UIManager.Instance != null && UIManager.Instance.IsRadialMenuOpen) UIManager.Instance.FermerMenuRadial();
            return;
        }

        TraiterSelection(zone.gameObject);
    }

    protected override void SelectInteraction(SelectEnterEventArgs ev)
    {
        TraiterSelection(ev.interactableObject.transform.gameObject);
    }

    // Selection d'un objet, par evenement XR ou par une PassThroughHoverZone
    private void TraiterSelection(GameObject grabbedObject)
    {
        Debug.Log($"[XR] Select sur '{grabbedObject.name}' (tag '{grabbedObject.tag}'), scenario={scenario}, autorisees={interactionsAutorisees}, actions={actionCount}/{actionLimit}, remainingTime={remainingTime}");

        // Dechet pose a la main dont le nettoyage a deja ete compte : ramassage visuel gratuit,
        // possible meme si le quota d'actions est atteint (pendant le scenario 1 uniquement)
        WastePile tasDejaCompte = grabbedObject.GetComponentInParent<WastePile>(true);
        if (tasDejaCompte != null && tasDejaCompte.NettoyageCompte)
        {
            if (scenario == 1) tasDejaCompte.Ramasser(grabbedObject);
            return;
        }

        if (actionCount >= actionLimit) interactionsAutorisees = false;
        if (!interactionsAutorisees || remainingTime > 0.0)
        {
            Debug.Log($"[XR] Select REJETE : interactionsAutorisees={interactionsAutorisees}, actions={actionCount}/{actionLimit}, remainingTime={remainingTime}");
            PhaseIndicator.Instance.SignalerActionRefusee(); // rappelle au joueur la phase en cours
            return;
        }

        // Sediments : viser les sediments revient a viser le filtre de la meme noue (curage en scenario 1).
        // A tester avant GetTypeObjet : leur SwaleController parent est celui de la zone (nbss_area), pas du filtre.
        SedimentPile sediments = grabbedObject.GetComponentInParent<SedimentPile>(true);
        if (sediments != null)
        {
            SwaleController filtre = sediments.TrouverSwaleFiltre();
            if (filtre != null)
                GameplayManager.Instance.SelectionnerNoue(filtre, "filter_media", grabbedObject.transform);
            else if (scenario == 1)
                GameplayManager.Instance.CurerFiltre("filter_media" + sediments.IndexNoue);
            else
                Debug.LogWarning($"[XR] Sediments '{grabbedObject.name}' : aucun SwaleController 'filter_media{sediments.IndexNoue}' trouve.");
            return;
        }

        // Délégation complète au GameplayManager
        if (grabbedObject.CompareTag("weeds") || grabbedObject.CompareTag("trash") || grabbedObject.GetComponentInParent<WastePile>(true) != null)
        {
            GameplayManager.Instance.NettoyerDechet(grabbedObject);
        }
        else if (GetTypeObjet(grabbedObject) != null)
        {
            SwaleController swale = grabbedObject.GetComponentInParent<SwaleController>();
            if (swale == null) Debug.LogWarning($"[XR] Aucun SwaleController sur '{grabbedObject.name}' ni sur ses parents.");
            GameplayManager.Instance.SelectionnerNoue(swale, GetTypeObjet(grabbedObject), grabbedObject.transform);
        }
        else
        {
            Debug.Log($"[XR] Tag '{grabbedObject.tag}' non gere par SelectInteraction.");
        }
    }

    // Type de l'objet : tag Unity, ou a defaut prefixe du swaleId ("filter_media0", "nbss_area2"...)
    private static string GetTypeObjet(GameObject go)
    {
        if (go.CompareTag("filter_media")) return "filter_media";
        if (go.CompareTag("nbss_area")) return "nbss_area";

        SwaleController sc = go.GetComponentInParent<SwaleController>();
        if (sc != null && !string.IsNullOrEmpty(sc.swaleId))
        {
            string id = sc.swaleId.ToLowerInvariant();
            if (id.StartsWith("filter_media")) return "filter_media";
            if (id.StartsWith("nbss_area")) return "nbss_area";
        }
        return null;
    }

    // Les noues pre-placees dans la scene ne passent pas par instantiateGO (SimulationManager),
    // donc leurs evenements XR ne sont reliees a rien. On les branche ici, une seule fois.
    private bool sceneInteractablesWired = false;

    private void WireSceneInteractables()
    {
        sceneInteractablesWired = true;

        var wired = new HashSet<UnityEngine.XR.Interaction.Toolkit.Interactables.XRBaseInteractable>();
        SwaleController[] swales = FindObjectsByType<SwaleController>(FindObjectsInactive.Include, FindObjectsSortMode.None);

        // Sediments : leur collider bloquait le rayon sans rien faire. On les rend interactables
        // (survol + clic = filtre de la meme noue) avant de brancher les evenements ci-dessous.
        var piles = new List<SedimentPile>();
        foreach (SwaleController sc in swales)
        {
            GameObject sedObj = sc.ResoudreSediments();
            if (sedObj == null) continue;
            SedimentPile pile = SedimentPile.Preparer(sedObj, sc.Index);
            if (pile != null && !piles.Contains(pile)) piles.Add(pile);
        }
        foreach (SedimentPile pile in FindObjectsByType<SedimentPile>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            pile.Initialiser();
            if (!piles.Contains(pile)) piles.Add(pile);
        }
        foreach (SedimentPile pile in piles)
        {
            var interactable = pile.Interactable;
            if (interactable == null || !wired.Add(interactable)) continue;
            interactablesBranches.Add(interactable);
            interactable.selectEntered.AddListener(SelectInteraction);
            interactable.firstHoverEntered.AddListener(HoverEnterInteraction);
            interactable.lastHoverExited.AddListener(HoverExitInteraction);
        }

        foreach (SwaleController sc in swales)
        {
            var interactables = sc.GetComponentsInChildren<UnityEngine.XR.Interaction.Toolkit.Interactables.XRBaseInteractable>(true);
            if (interactables.Length == 0)
            {
                var parentInteractable = sc.GetComponentInParent<UnityEngine.XR.Interaction.Toolkit.Interactables.XRBaseInteractable>(true);
                if (parentInteractable != null) interactables = new[] { parentInteractable };
            }

            foreach (var interactable in interactables)
            {
                if (!wired.Add(interactable)) continue;
                interactablesBranches.Add(interactable);
                LogInteractable(interactable);
                interactable.selectEntered.AddListener(SelectInteraction);
                interactable.firstHoverEntered.AddListener(HoverEnterInteraction);
                interactable.lastHoverExited.AddListener(HoverExitInteraction);
            }
        }

        // Dechets poses a la main (WastePile, scenario 1) : remplacent les agents trash / weeds envoyes par GAMA
        WastePile[] tas = FindObjectsByType<WastePile>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        foreach (WastePile pile in tas)
        {
            foreach (var interactable in pile.Interactables)
            {
                if (interactable == null || !wired.Add(interactable)) continue;
                interactablesBranches.Add(interactable);
                interactable.selectEntered.AddListener(SelectInteraction);
                interactable.firstHoverEntered.AddListener(HoverEnterInteraction);
                interactable.lastHoverExited.AddListener(HoverExitInteraction);
            }
        }

        // Zones pass-through (nbss_area) : hover et selection calcules par la zone elle-meme
        PassThroughHoverZone[] zones = FindObjectsByType<PassThroughHoverZone>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        foreach (PassThroughHoverZone zone in zones)
        {
            Debug.Log($"[XR] zone pass-through : {zone.transform.name} (parent {(zone.transform.parent != null ? zone.transform.parent.name : "aucun")}) | actif={zone.gameObject.activeInHierarchy} | tag={zone.tag} | targetRenderer={(zone.TargetRenderer != null ? zone.TargetRenderer.name : "VIDE")} | propriete='{zone.hoverBoolProperty}'");
            PassThroughHoverZone z = zone;
            if (!zonesBranchees.Contains(z)) zonesBranchees.Add(z);
            z.onHoverStarted.AddListener(() => OnZoneHover(z, true));
            z.onHoverEnded.AddListener(() => OnZoneHover(z, false));
            z.onSelected.AddListener(() => OnZoneSelected(z));
        }

        Debug.Log($"[XR] {wired.Count} interactable(s) de la scene branches ({swales.Length} SwaleController trouves, {piles.Count} visuel(s) de sediments, {tas.Length} tas de dechets), {zones.Length} zone(s) pass-through.");
    }

    // Diagnostic : decrit un interactable branche (chemin, tag, swaleId, colliders, zone pass-through)
    private static void LogInteractable(UnityEngine.XR.Interaction.Toolkit.Interactables.XRBaseInteractable interactable)
    {
        string path = interactable.transform.name;
        for (Transform t = interactable.transform.parent; t != null; t = t.parent)
            path = t.name + "/" + path;

        int triggers = 0;
        foreach (Collider c in interactable.colliders)
            if (c != null && c.isTrigger) triggers++;

        SwaleController sc = interactable.GetComponentInParent<SwaleController>();
        bool underZone = interactable.GetComponentInParent<PassThroughHoverZone>() != null;

        SwaleController own = interactable.GetComponent<SwaleController>();
        int nbRenderers = own != null && own.swaleRenderers != null ? own.swaleRenderers.Length : 0;
        int childRenderers = interactable.GetComponentsInChildren<Renderer>(true).Length;

        Debug.Log($"[XR] branche : {path} | actif={interactable.gameObject.activeInHierarchy} | tag={interactable.tag} | swaleId={(sc != null ? sc.swaleId : "AUCUN")} | SwaleController propre={(own != null ? "oui" : "NON")} (swaleRenderers={nbRenderers}) | renderers enfants={childRenderers} | colliders={interactable.colliders.Count} (triggers={triggers}) | sous PassThroughHoverZone={underZone}");
    }

    // --- RECEPTION DES MESSAGES GAMA ---

    protected override void ManageOtherMessages(string content)
    {
        if (content.Contains("intensity"))
        {
            RainMessage = GAMARainMessage.CreateFromJSON(content);
        }
        else if (content.Contains("water_level"))
        {
            NBSSMessage = GAMANBSSMessage.CreateFromJSON(content);
        }
        else
        {
            GAMAMessage2 received = GAMAMessage2.CreateFromJSON(content);
            lock (messageLock)
            {
                pendingMessages.Enqueue(received);
            }
            OnGAMAMessageReceived?.Invoke(received);
        }
    }

    protected override void OtherUpdate()
    {
        if (!sceneInteractablesWired) WireSceneInteractables();
        SynchroniserSurvol();

        if (debugMode && !Mathf.Approximately(rainIntentisty, currentRainIntentisty))
        {
            currentRainIntentisty = rainIntentisty;
            ApplyRain(rainIntentisty);
        }

        if (RainMessage != null)
        {
            ApplyRain((float) RainMessage.intensity);
            RainMessage = null;
        }
        if (NBSSMessage != null)
        {
            update_NBSS(NBSSMessage);
            NBSSMessage = null;
        }

        // Traite tous les messages recus depuis la derniere frame, dans l'ordre.
        // Un changement de phase passe par un fondu au noir : le message est traite une fois l'ecran noir,
        // et les messages suivants attendent ce moment pour garder l'ordre.
        while (true)
        {
            if (fonduChangementPhase && ScreenFader.Instance.AttendNoir) break;

            GAMAMessage2 next = null;
            lock (messageLock)
            {
                if (pendingMessages.Count > 0) next = pendingMessages.Dequeue();
            }
            if (next == null) break;

            if (fonduChangementPhase && EstChangementDePhase(next))
            {
                ScreenFader.Instance.cameraCible = xrOrigin != null ? xrOrigin.Camera : null;
                ScreenFader.Instance.LancerTransition(() => ProcessMessage(next));
                break;
            }
            ProcessMessage(next);
        }
    }

    // Dernier scenario et derniere phase vus, pour reperer un changement (fondu au noir)
    private string scenarioPrecedent = "";
    private string phasePrecedente = "";

    // Vrai si le message change de scenario (0, 1, 2, 2a, menu...) ou de phase (passive, active, bilan)
    private bool EstChangementDePhase(GAMAMessage2 message)
    {
        bool change = false;

        if (!string.IsNullOrEmpty(message.scenario) && message.scenario != scenarioPrecedent)
        {
            scenarioPrecedent = message.scenario;
            if (message.scenario == "menu") phasePrecedente = "";
            change = true;
        }

        if (!string.IsNullOrEmpty(message.phase) && message.phase != phasePrecedente)
        {
            phasePrecedente = message.phase;
            change = true;
        }

        return change;
    }

    private void ProcessMessage(GAMAMessage2 message)
    {
        if (message == null) return;
        Debug.Log($"[GAMA] message recu : scenario='{message.scenario}', phase='{message.phase}', action_limit='{message.action_limit}', timer='{message.timer_start}'");

        // Gestion du timer UI
        if (!string.IsNullOrWhiteSpace(message.timer_start))
        {
            UIManager.Instance.DemarrerTimer(int.Parse(message.timer_start));
        }

        // Messages contextuels
        if (!string.IsNullOrEmpty(message.message_))
        {
            SendingMessages.Show(message.message_);
            PhaseIndicator.Instance.NoterMessageScenario(); // le message de phase s'affichera apres celui-ci
        }

        // Changement de phase
        if (message.phase == "active")
        {
            interactionsAutorisees = true;
            UIManager.Instance.SetHUDActif(true);
        }
        else if (message.phase == "passive")
        {
            interactionsAutorisees = false;
            UIManager.Instance.FermerMenuRadial();
            UIManager.Instance.SetHUDActif(false);
        }
        else if (message.phase == "bilan")
        {
            // Fin de scenario : plus d'action, mais le score final et les actions utilisees restent affiches
            interactionsAutorisees = false;
            UIManager.Instance.FermerMenuRadial();
            UIManager.Instance.SetHUDActif(true);
        }

        // Limite d'actions
        if (!string.IsNullOrWhiteSpace(message.action_limit))
        {
            actionLimit = int.Parse(message.action_limit);
            UIManager.Instance.UpdateActionCount(actionCount, actionLimit);
        }

        // Gestion des scénarios et transitions météo
        TraiterScenario(message.scenario);

        // Phase en cours : texte du HUD + message apres ceux du scenario
        PhaseIndicator.Instance.Appliquer(message.scenario, message.phase);
    }

    private void TraiterScenario(string codeScenario)
    {
        if (string.IsNullOrEmpty(codeScenario)) return;

        switch (codeScenario)
        {
            case "0":
                scenario = 0;
                scenarioEnCours = true;
                Scenario0.SetActive(true);
                Scenario1.SetActive(false);
                Scenario2.SetActive(false);
                UIManager.Instance.ReinitialiserScore();
                UIManager.Instance.SetDate("5 mai\n16:08");
                ReinitialiserScene(); // la scene repart de son etat d'origine
                UIManager.Instance.FermerMenuRadial();
                interactionsAutorisees = false;
                break;

            case "1":
                scenario = 1;
                scenarioEnCours = true;
                Scenario0.SetActive(false);
                Scenario1.SetActive(true);
                Scenario2.SetActive(false);
                UIManager.Instance.ReinitialiserScore();
                UIManager.Instance.SetDate("12 avril\n11:37");
                ReinitialiserDechets(); // les dechets poses a la main reapparaissent a chaque lancement du scenario 1
                ReinitialiserScene(); // la scene repart de son etat d'origine
                SedimentPile.ReinitialiserAlertes(); // l'alerte "filtre colmate" pourra de nouveau s'afficher
                // Appel LightingManager au lieu de modifier RenderSettings
                lightingManager?.AppliquerMeteo("Autumn_Fail"); // ambiance pluvieuse (Lighting_Rainy) : pluie torrentielle du scenario 1
                break;

            case "2":
                scenario = 2;
                scenarioEnCours = true;
                Scenario0.SetActive(false);
                Scenario1.SetActive(false);
                Scenario2.SetActive(true);
                UIManager.Instance.ReinitialiserScore();
                UIManager.Instance.SetDate("3 août\n13:04");
                ReinitialiserScene(); // les actions de la partie precedente (barrieres, paillage, fleurs, herbe...) sont effacees
                lightingManager?.AppliquerMeteo("Summer");
                break;

            case "2a":
                if (scenario2Fail != null) scenario2Fail.SetActive(true);
                UIManager.Instance.SetDate("23 septembre\n9h40");
                lightingManager?.AppliquerMeteo("Autumn_Fail");
                break;

            case "2b":
            case "2c":
                UIManager.Instance.SetDate("23 septembre\n9h40");
                lightingManager?.AppliquerMeteo("Autumn_Success");
                break;

            case "menu":
                scenarioEnCours = false; // plus de feedback de survol dans le menu
                Scenario0.SetActive(false);
                Scenario1.SetActive(false);
                Scenario2.SetActive(false);
                UIManager.Instance.AfficherMenuPrincipal();
                actionCount = 0;
                actionLimit = 0;
                ReplacerJoueur();
                break;
        }
    }

    // Remet la scene dans son etat d'origine au lancement d'un scenario :
    // objets poses par les actions du joueur (SwaleController), materiaux de l'herbe et des noues,
    // et decor de la fin "echec" du scenario 2, qui restait affiche apres le retour au menu.
    private void ReinitialiserScene()
    {
        SwaleController.ReinitialiserTous();
        if (scenario2Fail != null) scenario2Fail.SetActive(false);
        if (GameplayManager.Instance != null) GameplayManager.Instance.activeSwale = null;
    }

    // Fait reapparaitre tous les tas de dechets poses a la main (WastePile)
    private static void ReinitialiserDechets()
    {
        foreach (WastePile pile in FindObjectsByType<WastePile>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            pile.Reinitialiser();
    }

    // Replace le joueur au point de depart (retour au menu entre deux scenarios).
    // initPosition est la position des PIEDS (XR Origin), comme le spawn initial envoye par GAMA :
    // x/z placent la tete au-dessus de ce point, y place le sol du XR Origin.
    // (Avant : MoveCameraToWorldLocation placait la CAMERA a initPosition.y, soit ~-0.1 dans la scene,
    // d'ou la tete dans le sol au respawn.)
    private void ReplacerJoueur()
    {
        if (xrOrigin == null) return;

        Transform origin = xrOrigin.Origin != null ? xrOrigin.Origin.transform : xrOrigin.transform;
        Transform cam = xrOrigin.Camera != null ? xrOrigin.Camera.transform : null;

        CharacterController cc = origin.GetComponent<CharacterController>();
        if (cc == null) cc = xrOrigin.GetComponent<CharacterController>();
        bool ccWasEnabled = cc != null && cc.enabled;
        if (ccWasEnabled) cc.enabled = false;

        if (initPositionEstLesPieds)
        {
            // Decalage horizontal de la tete dans le XR Origin (le XR Simulator deplace la camera, pas l'origine)
            Vector3 decalage = cam != null ? cam.position - origin.position : Vector3.zero;
            origin.position = new Vector3(initPosition.x - decalage.x, initPosition.y, initPosition.z - decalage.z);
        }
        else
        {
            xrOrigin.MoveCameraToWorldLocation(initPosition);
        }

        if (ccWasEnabled) cc.enabled = true;

        // Le limiteur de zone ne doit pas interpreter ce saut comme un deplacement a bloquer
        PlayerZoneLimiter limiter = origin.GetComponentInParent<PlayerZoneLimiter>();
        if (limiter == null) limiter = xrOrigin.GetComponentInChildren<PlayerZoneLimiter>();
        if (limiter != null) limiter.ResetTracking();

        Debug.Log($"[Respawn] Joueur replace : pieds en {origin.position}, tete en {(cam != null ? cam.position : Vector3.zero)}");
    }


    protected void update_NBSS(GAMANBSSMessage nbssMess) 
    {
        if (nbssMess == null || NBSS_list == null) return;

        if (nbssMess.health == null || nbssMess.health.Count == 0)
            Debug.LogWarning("[NBSS] Message GAMA recu sans liste 'health' : la sante des noues ne peut pas etre mise a jour.");

        // Détermine le nombre d'éléments qu'on peut mettre à jour en toute sécurité
        int count = NBSS_list.Count;

        if (nbssMess.water_level != null) count = Mathf.Min(count, nbssMess.water_level.Count);
        if (nbssMess.health != null) count = Mathf.Min(count, nbssMess.health.Count);
        if (nbssMess.fm_sediments != null) count = Mathf.Min(count, nbssMess.fm_sediments.Count);
        if (nbssMess.fqt_fm != null) count = Mathf.Min(count, nbssMess.fqt_fm.Count);

        for (int i = 0; i < count; i++)
        {
            GameObject nbssGo = NBSS_list[i];
            SwaleController swale = null;

            if (nbssGo != null && nbssGo.TryGetComponent<SwaleController>(out swale))
            {
                if (nbssMess.water_level != null) swale.WaterLevel  = nbssMess.water_level[i];
                if (nbssMess.health != null)      swale.Health      = nbssMess.health[i];
                if (nbssMess.fm_sediments != null) swale.SedimentsFM = nbssMess.fm_sediments[i];
                if (nbssMess.fqt_fm != null)      swale.FQTFM       = nbssMess.fqt_fm[i];
                swale.MettreAJourSediments();
            }

            // Sante : le tooltip lit la valeur Health du SwaleController de l'objet survole
            // (filter_media<i> / nbss_area<i>), qui n'est pas forcement celui de NBSS_list[i].
            // On la recopie donc sur tous les SwaleController de la noue, et dans le dictionnaire du SimulationManager.
            if (nbssMess.health != null)
                MettreAJourSanteNoue(i, nbssMess.health[i], swale);

            // Visuel des sediments : il peut etre renseigne sur un autre SwaleController de la meme noue
            // (ex: celui du filtre "filter_media0" plutot que celui de NBSS_list[0])
            if (nbssMess.fm_sediments != null)
                MettreAJourSedimentsNoue(i, nbssMess.fm_sediments[i]);
        }

        if (!santeDiagnostiquee && nbssMess.health != null && nbssMess.health.Count > 0)
        {
            santeDiagnostiquee = true;
            Debug.Log($"[NBSS] Sante recue de GAMA : [{string.Join(", ", nbssMess.health)}] ({count} noue(s) mises a jour, NBSS_list = {NBSS_list.Count})");
        }
    }

    private SwaleController[] tousLesSwales;
    private bool santeDiagnostiquee;

    // Liste de tous les SwaleController de la scene (actifs ou non). Recalculee si un element a ete detruit.
    private SwaleController[] GetTousLesSwales()
    {
        bool aRafraichir = tousLesSwales == null;
        if (!aRafraichir)
        {
            foreach (SwaleController sc in tousLesSwales)
                if (sc == null) { aRafraichir = true; break; }
        }
        if (aRafraichir)
            tousLesSwales = FindObjectsByType<SwaleController>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        return tousLesSwales;
    }

    // Vrai si le SwaleController appartient a la noue n° index (swaleId "filter_media<index>" ou "nbss_area<index>")
    private static bool EstDeLaNoue(SwaleController sc, int index)
    {
        if (sc == null || string.IsNullOrEmpty(sc.swaleId)) return false;
        string id = sc.swaleId.Trim();
        return id == "filter_media" + index || id == "nbss_area" + index;
    }

    // Applique la sante de la noue n° index a tous ses SwaleController, et au dictionnaire healthDic
    // (utilise par VRHoverObject quand la cible n'a pas de SwaleController)
    private void MettreAJourSanteNoue(int index, double sante, SwaleController dejaMisAJour)
    {
        healthDic["nbss_area" + index] = (float)sante;

        foreach (SwaleController sc in GetTousLesSwales())
        {
            if (sc == dejaMisAJour || !EstDeLaNoue(sc, index)) continue;
            sc.Health = sante;
        }
    }

    // Applique la quantite de sediments a tous les SwaleController de la noue n° index
    // (swaleId "filter_media<index>" ou "nbss_area<index>") qui ont un visuel de sediments
    // (sedimentObject renseigne, ou enfant "Sediment..." trouve automatiquement)
    private void MettreAJourSedimentsNoue(int index, double sediments)
    {
        foreach (SwaleController sc in GetTousLesSwales())
        {
            if (sc == null || !EstDeLaNoue(sc, index) || sc.ResoudreSediments() == null) continue;
            sc.SedimentsFM = sediments;
            sc.MettreAJourSediments();
        }
    }
    
    // Retrouve le RainManager de la scene et lui donne la camera du joueur a suivre.
    // Le script RainManager n'est pas modifie : on utilise uniquement son API publique (SetHead).
    private bool ResolveRainManager()
    {
        // Reference invalide : elle pointe vers un prefab (asset) et non vers l'objet de la scene
        if (rainManager != null && !rainManager.gameObject.scene.IsValid())
        {
            rainManager = null;
            rainHeadAssigned = false;
        }

        if (rainManager == null)
        {
            // Include : trouve aussi le RainManager s'il est sur un objet desactive (rainRoot, scenario...)
            rainManager = FindFirstObjectByType<RainManager>(FindObjectsInactive.Include);
            rainHeadAssigned = false;

            if (rainManager == null)
            {
                if (!rainManagerWarned)
                {
                    Debug.LogWarning("Aucun RainManager trouve dans la scene.");
                    rainManagerWarned = true;
                }
                return false;
            }
        }

        // La pluie suit la camera du XR Origin (et non Camera.main, qui peut etre null ou une autre camera)
        if (!rainHeadAssigned && xrOrigin != null && xrOrigin.Camera != null)
        {
            rainManager.SetHead(xrOrigin.Camera.transform);
            rainHeadAssigned = true;
        }

        return true;
    }

    protected void ApplyRain(float intensity01)
    {
        if (!ResolveRainManager()) return;

        intensity01 = Mathf.Clamp01(intensity01);
        rainManager.SetRainActive(intensity01 > 0f);
        if (intensity01 > 0f) rainManager.SetIntensity(intensity01);
    }
}



[System.Serializable]
public class GAMARainMessage
{
    public double intensity;
    //public string season;

    public static GAMARainMessage CreateFromJSON(string jsonString)
    {
        return JsonUtility.FromJson<GAMARainMessage>(jsonString);
    }

}




[System.Serializable]
public class GAMANBSSMessage
{

    public List<double> water_level;  
    public List<double> health;
    public List<double> fm_sediments;
    public List<int> fqt_fm;


    public static GAMANBSSMessage CreateFromJSON(string jsonString)
    {
        return JsonUtility.FromJson<GAMANBSSMessage>(jsonString);
    }

}
