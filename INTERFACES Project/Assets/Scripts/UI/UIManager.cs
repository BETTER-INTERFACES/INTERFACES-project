using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using TMPro;

[DefaultExecutionOrder(-50)] // s'execute avant les autres scripts, apres PlatformModeSwitcher
public class UIManager : MonoBehaviour
{
    public static UIManager Instance;

    // Evenement declenche a chaque changement de score (valeur positive ou negative).
    // Ecoute par ScoreSoundManager, mais utilisable par n'importe quel autre script.
    public static event Action<float> OnScoreChanged;

    // Ces champs sont remplis automatiquement depuis UIRig au demarrage (voir ApplyRig).
    // Ils sont prives : plus rien n'a besoin de les renseigner dans l'inspecteur.
    private TMP_Text timerText;
    private TMP_Text dateTimeText;
    private TMP_Text actionCountText;
    private ProgressBar progressBar;
    private GameObject displayCanvas;
    private GameObject menuPanel;

    private GameObject radialMenuRoot;
    private GameObject conteneurFilterMedia;
    private GameObject conteneurNBSSArea;
    private GameObject SC1_Buttons;
    private GameObject SC2_Buttons;
    private GameObject conteneurArrosage;

    private bool radialMenuIsScreenSpace;
    private Coroutine timerCoroutine;

    // Objet et type pour lesquels le menu radial est ouvert : un nouveau clic sur le meme objet le referme
    private Transform cibleMenuOuvert;
    private string typeMenuOuvert;

    [Header("Fermeture du menu radial")]
    [Tooltip("Ferme le menu radial quand on appuie sur la gachette en visant le vide (aucune UI, aucun objet, aucune zone).")]
    [SerializeField] private bool fermerMenuAuClicDansLeVide = true;
    [Tooltip("Delai en secondes entre deux recherches des interacteurs et des zones dans la scene.")]
    [SerializeField] private float intervalleRechercheInteracteurs = 1f;

    private NearFarInteractor[] interacteurs = new NearFarInteractor[0];
    private PassThroughHoverZone[] zonesSurvol = new PassThroughHoverZone[0];
    private float prochaineRechercheInteracteurs;

    [Header("Placement du menu radial (casque)")]
    [Tooltip("Distance souhaitee entre le joueur et le menu (metres)")]
    [SerializeField] private float menuDistance = 2.2f;
    [Tooltip("Coche : le menu ne depasse jamais l'objet vise (il se rapproche du joueur si l'objet est proche). Decoche : il est toujours a Menu Distance du joueur.")]
    [SerializeField] private bool keepInFrontOfObject = false;
    [Tooltip("Distance minimale quand 'Keep In Front Of Object' est coche (metres)")]
    [SerializeField] private float menuMinDistance = 1.5f;
    [Tooltip("Decalage vertical par rapport aux yeux (negatif = plus bas)")]
    [SerializeField] private float menuHeightOffset = -0.2f;
    [Tooltip("Decalage lateral par rapport a l'axe joueur / objet (positif = vers la droite)")]
    [SerializeField] private float menuSideOffset = 0f;

    private void Awake()
    {
        Instance = this;
        ApplyRig();
    }

    // ---------------------------------------------------------------
    // Fermeture du menu radial au clic dans le vide.
    // Les clics sur un objet sont geres par OuvrirMenuRadial (autre objet : son menu s'ouvre,
    // meme objet : le menu se ferme), les clics sur les boutons par le bouton lui-meme.
    // ---------------------------------------------------------------

    private void Update()
    {
        if (!fermerMenuAuClicDansLeVide || !IsRadialMenuOpen) return;

        if (Time.unscaledTime >= prochaineRechercheInteracteurs)
        {
            interacteurs = FindObjectsByType<NearFarInteractor>(FindObjectsSortMode.None);
            zonesSurvol = FindObjectsByType<PassThroughHoverZone>(FindObjectsSortMode.None);
            prochaineRechercheInteracteurs = Time.unscaledTime + intervalleRechercheInteracteurs;
        }

        for (int i = 0; i < interacteurs.Length; i++)
        {
            NearFarInteractor interacteur = interacteurs[i];
            if (interacteur == null || !interacteur.isActiveAndEnabled) continue;
            if (!interacteur.selectInput.ReadWasPerformedThisFrame()) continue;
            if (VisePasLeVide(interacteur)) continue;

            FermerMenuRadial();
            return;
        }
    }

    // Vrai si le clic vise quelque chose qui a son propre comportement (UI, objet, zone nbss_area)
    private bool VisePasLeVide(NearFarInteractor interacteur)
    {
        if (PassThroughHoverZone.PointeUnElementUI(interacteur)) return true;
        if (interacteur.hasHover || interacteur.hasSelection) return true;

        for (int i = 0; i < zonesSurvol.Length; i++)
        {
            PassThroughHoverZone zone = zonesSurvol[i];
            if (zone != null && zone.isActiveAndEnabled && zone.IsHovered) return true;
        }
        return false;
    }

    // Copie les references de la variante d'UI active (simulateur ou casque)
    private void ApplyRig()
    {
        UIRig rig = UIRig.Active;
        if (rig == null)
        {
            Debug.LogWarning("UIManager : aucun UIRig actif, toutes les references UI sont vides (menu radial, HUD...).");
            return;
        }

        timerText = rig.timerText;
        dateTimeText = rig.dateTimeText;
        actionCountText = rig.actionCountText;
        progressBar = rig.progressBar;
        displayCanvas = rig.displayCanvas;
        menuPanel = rig.menuPanel;

        radialMenuRoot = rig.radialMenuRoot;
        conteneurFilterMedia = rig.conteneurFilterMedia;
        conteneurNBSSArea = rig.conteneurNBSSArea;
        SC1_Buttons = rig.SC1_Buttons;
        SC2_Buttons = rig.SC2_Buttons;
        conteneurArrosage = rig.conteneurArrosage;

        radialMenuIsScreenSpace = rig.radialMenuIsScreenSpace;
    }

    // Vrai si un des conteneurs du menu radial est affiche
    public bool IsRadialMenuOpen =>
        (conteneurFilterMedia != null && conteneurFilterMedia.activeSelf)
        || (conteneurNBSSArea != null && conteneurNBSSArea.activeSelf)
        || (conteneurArrosage != null && conteneurArrosage.activeSelf);

    public void UpdateActionCount(int count, int limit)
    {
        if (actionCountText == null) return;
        // Nombre d'actions UTILISEES sur le total (l'ancien libelle "restantes" affichait en fait les actions utilisees)
        actionCountText.text = $"Actions utilisées : {count} / {limit}";
    }

    public void AddScore(float value)
    {
        if (progressBar != null) progressBar.BarValue += value;

        if (value != 0f)
        {
            OnScoreChanged?.Invoke(value);
            EnvoyerScoreAGama();
        }
    }

    /// <summary>
    /// Envoie la valeur de la barre a GAMA (receive_message : un nombre seul = score).
    /// Avant, le score n'etait envoye qu'au Skip : si le temps s'ecoulait, GAMA choisissait la fin avec un score perime.
    /// </summary>
    public void EnvoyerScoreAGama()
    {
        if (progressBar == null || ConnectionManager.Instance == null) return;

        Dictionary<string, string> args = new Dictionary<string, string> {
            { "id", ConnectionManager.Instance.GetConnectionId() },
            { "mes", progressBar.BarValue.ToString(System.Globalization.CultureInfo.InvariantCulture) } };
        ConnectionManager.Instance.SendExecutableAsk("receive_message", args);
    }

    public void ShowMessage(string text, float duration, Color color, int priority = 0)
    {
        SendingMessages.Show(text, duration, color, priority);
    }

    public void OuvrirMenuRadial(Transform cible, string typeObjet, int scenario)
    {
        if (radialMenuRoot == null || conteneurFilterMedia == null || conteneurNBSSArea == null)
        {
            Debug.LogWarning("UIManager : menu radial non configure dans l'UIRig actif (radialMenuRoot ou conteneurs vides).");
            return;
        }

        // Comparaison insensible a la casse : les tags Unity sont en minuscules ("nbss_area")
        string type = string.IsNullOrEmpty(typeObjet) ? "" : typeObjet.ToLowerInvariant();

        // Nouveau clic sur l'objet dont le menu est deja ouvert : on le referme
        bool memeObjet = IsRadialMenuOpen && cible != null && cible == cibleMenuOuvert && type == typeMenuOuvert;
        FermerMenuRadial();
        if (memeObjet) return;

        // Le menu doit etre actif lui-meme : FermerMenuRadial ne desactive que les conteneurs
        radialMenuRoot.SetActive(true);
        PlacerMenuRadial(cible);

        if (type == "nbss_area" && scenario != 1)
        {
            conteneurNBSSArea.SetActive(true);
        }
        else if (type == "filter_media")
        {
            conteneurFilterMedia.SetActive(true);
            if (SC1_Buttons != null) SC1_Buttons.SetActive(scenario == 1);
            if (SC2_Buttons != null) SC2_Buttons.SetActive(scenario == 2);
        }
        else
        {
            Debug.Log($"UIManager : aucun menu pour l'objet '{typeObjet}' dans le scenario {scenario}.");
            FermerMenuRadial(); // rien a afficher : le menu ne reste pas declare ouvert aupres de RadialMenuAnchor
        }

        if (IsRadialMenuOpen)
        {
            cibleMenuOuvert = cible;
            typeMenuOuvert = type;
        }

        // Grise les actions deja realisees sur cette noue
        if (MenuRadialManager.Instance != null) MenuRadialManager.Instance.ActualiserBoutons();
    }

    // Placement du menu radial selon le type de Canvas
    private void PlacerMenuRadial(Transform cible)
    {
        Vector3 worldPos = cible.position + new Vector3(0, 0.5f, 0);

        if (radialMenuIsScreenSpace)
        {
            // Screen Space Overlay (simulateur) : la position est en pixels (Menu Distance n'a aucun effet ici)
            Debug.Log("[Menu] placement simulateur (Screen Space) : les reglages de distance ne s'appliquent pas, le menu suit la position ecran de l'objet.");
            Camera cam = Camera.main;
            if (cam == null) cam = FindFirstObjectByType<Camera>();
            if (cam == null) return;

            Vector3 screenPos = cam.WorldToScreenPoint(worldPos);
            if (screenPos.z < 0)
            {
                // Cible derriere la camera : on centre le menu
                screenPos = new Vector3(Screen.width / 2f, Screen.height / 2f, 0f);
            }
            radialMenuRoot.transform.position = new Vector3(screenPos.x, screenPos.y, 0f);
        }
        else
        {
            // World Space (casque) : le menu se place entre le joueur et l'objet vise, a distance reglable,
            // et il est declare ouvert aupres de RadialMenuAnchor (les tooltips l'evitent).
            Camera cam = Camera.main;
            if (cam == null) cam = FindFirstObjectByType<Camera>();
            if (cam == null)
            {
                radialMenuRoot.transform.position = worldPos;
                return;
            }

            Vector3 camPos = cam.transform.position;

            // Point de l'objet le plus proche du joueur : direction fiable meme pour une grande noue
            Collider col = cible.GetComponentInChildren<Collider>();
            Vector3 targetPoint = col != null ? col.bounds.ClosestPoint(camPos) : cible.position;

            Vector3 dir = targetPoint - camPos;
            dir.y = 0f;
            float distToObject = dir.magnitude;
            if (distToObject < 1e-3f)
            {
                dir = cam.transform.forward;
                dir.y = 0f;
            }
            if (dir.sqrMagnitude < 1e-4f) dir = Vector3.forward;
            dir.Normalize();

            // Par defaut : toujours a menuDistance du joueur. Option : ne jamais depasser l'objet vise
            float d = keepInFrontOfObject
                ? Mathf.Clamp(distToObject - 0.3f, menuMinDistance, menuDistance)
                : menuDistance;
            Debug.Log($"[Menu] placement casque : joueur->objet={distToObject:F2} m, distance du menu={d:F2} m (menuDistance={menuDistance:F2}, keepInFrontOfObject={keepInFrontOfObject})");

            Vector3 right = Vector3.Cross(Vector3.up, dir);
            Vector3 pos = camPos + dir * d + right * menuSideOffset;
            pos.y = camPos.y + menuHeightOffset;

            RadialMenuAnchor anchor = radialMenuRoot.GetComponent<RadialMenuAnchor>();
            if (anchor == null) anchor = radialMenuRoot.AddComponent<RadialMenuAnchor>();
            anchor.ShowAt(pos);
        }
    }

    public void OuvrirSousMenuArrosage()
    {
        // On n'arrose qu'une fois par noue
        if (MenuRadialManager.Instance != null && MenuRadialManager.Instance.ActionDejaRealisee("arrosage"))
        {
            SendingMessages.Show("Cette action a déjà été réalisée sur cette noue.", 4f, Color.yellow);
            FermerMenuRadial();
            return;
        }

        if (conteneurArrosage != null) conteneurArrosage.SetActive(true);
        if (SC1_Buttons != null) SC1_Buttons.SetActive(false);
        if (SC2_Buttons != null) SC2_Buttons.SetActive(false);
        if (MenuRadialManager.Instance != null) MenuRadialManager.Instance.ActualiserBoutons();
    }

    public void FermerMenuRadial()
    {
        cibleMenuOuvert = null;
        typeMenuOuvert = null;

        if (RadialMenuAnchor.Active != null) RadialMenuAnchor.Active.Hide();

        if (conteneurFilterMedia != null) conteneurFilterMedia.SetActive(false);
        if (conteneurNBSSArea != null) conteneurNBSSArea.SetActive(false);
        if (conteneurArrosage != null) conteneurArrosage.SetActive(false);
        if (SC1_Buttons != null) SC1_Buttons.SetActive(false);
        if (SC2_Buttons != null) SC2_Buttons.SetActive(false);
    }

    public void SetDate(string dateText)
    {
        if (dateTimeText != null)
        {
            dateTimeText.text = dateText;
        }
    }

    public void SetHUDActif(bool actif)
    {
        if (progressBar != null) progressBar.gameObject.SetActive(actif);
        if (actionCountText != null) actionCountText.gameObject.SetActive(actif);
    }

    public void AfficherMenuPrincipal()
    {
        FermerMenuRadial();
        if (displayCanvas != null) displayCanvas.SetActive(false);
        if (menuPanel != null) menuPanel.SetActive(true);
    }

    public void DemarrerTimer(int duration)
    {
        if (timerCoroutine != null)
        {
            StopCoroutine(timerCoroutine);
        }

        if (duration <= 0)
        {
            if (timerText != null) timerText.text = "";
            return;
        }

        // Le score n'est plus remis a 0 ici : un minuteur demarre aussi pendant le bilan,
        // qui doit garder le score final affiche. La remise a 0 se fait au lancement du scenario (ReinitialiserScore).
        timerCoroutine = StartCoroutine(CountDownRoutine(duration));
    }

    /// <summary>Remet la barre "potentiel de biodiversite" a 0 (lancement d'un scenario).</summary>
    public void ReinitialiserScore()
    {
        if (progressBar != null) progressBar.BarValue = 0f;

        // Nouveau scenario : toutes les actions redeviennent disponibles sur toutes les noues
        MenuRadialManager.ReinitialiserActions();
    }

    private IEnumerator CountDownRoutine(int duration)
    {
        int remaining = duration;
        while (remaining > 0)
        {
            if (timerText != null)
            {
                timerText.text = $"{remaining / 60}:{(remaining % 60 < 10 ? "0" : "")}{remaining % 60}";
            }
            yield return new WaitForSeconds(1f);
            remaining--;
        }
        if (timerText != null) timerText.text = "0:00";
    }
}
