using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using System.Collections;
using System.Linq;
using System.Collections.Generic;
using TMPro;

[RequireComponent(typeof(UnityEngine.XR.Interaction.Toolkit.Interactables.XRSimpleInteractable))]
public class RemoveObjects : MonoBehaviour
{
    private UnityEngine.XR.Interaction.Toolkit.Interactables.XRSimpleInteractable interactable;

    [Header("References")]
    [SerializeField] private ProgressBar progressBarObj;
    public TMP_Text actionCountText;

    [Header("Messages")]
    public string messageAfterSelect = "Les cendres acidifient le sol et tuent les micro-organismes.";
    public string messageHover = "";

    [Header("Materiau (hover)")]
    [Tooltip("Nom de reference (Reference) du booleen dans le shader, ex: _Hover")]
    [SerializeField] private string hoverBoolProperty = "_Hover";
    [Tooltip("Cocher si le booleen du shader est un Keyword (Shader Graph Boolean Keyword) au lieu d'une simple propriete")]
    [SerializeField] private bool hoverIsKeyword = false;

    [Header("FX")]
    [Tooltip("Prefab (ou objet de scene) active a la destruction. Il est instancie car l'objet est detruit.")]
    [SerializeField] private GameObject destroyFx;
    [Tooltip("Duree de vie du FX instancie (secondes)")]
    [SerializeField] private float destroyFxLifetime = 3f;

    [Header("SFX")]
    [SerializeField] private AudioClip hoverSfx;
    [SerializeField, Range(0f, 1f)] private float hoverSfxVolume = 1f;
    [SerializeField] private AudioClip destroySfx;
    [SerializeField, Range(0f, 1f)] private float destroySfxVolume = 1f;

    private int count;

    private Renderer objectRenderer;
    private Material materialInstance;
    private int hoverPropertyId;
    private bool alreadyRemoved;

    void Awake()
    {
        interactable = GetComponent<UnityEngine.XR.Interaction.Toolkit.Interactables.XRSimpleInteractable>();
        count = Object.FindObjectsByType<GameObject>(FindObjectsSortMode.None)
                    .Count(go => go.name.StartsWith("Cylinder"));

        objectRenderer = GetComponent<Renderer>();
        if (objectRenderer != null)
        {
            // Instance unique du materiau pour ne pas affecter les autres objets
            materialInstance = objectRenderer.material;
        }

        hoverPropertyId = Shader.PropertyToID(hoverBoolProperty);
    }

    void OnEnable()
    {
        interactable.selectEntered.AddListener(DesactiverObjet);

        // On ecoute au Hover
        interactable.hoverEntered.AddListener(OnHoverEnter);
        interactable.hoverExited.AddListener(OnHoverExit);
    }

    void OnDisable()
    {
        interactable.selectEntered.RemoveListener(DesactiverObjet);
        interactable.hoverEntered.RemoveListener(OnHoverEnter);
        interactable.hoverExited.RemoveListener(OnHoverExit);
    }

    void OnDestroy()
    {
        // Libere l'instance de materiau creee dans Awake
        if (materialInstance != null) Destroy(materialInstance);
    }

    private bool InteractionsBloquees()
    {
        return !SimulationManagerInteraction.interactionsAutorisees && SimulationManagerInteraction.scenario != 0;
    }

    private void OnHoverEnter(HoverEnterEventArgs args)
    {
        if (alreadyRemoved) return;

        // Si les interactions sont bloquees, on ne fait rien
        if (InteractionsBloquees()) return;

        SetMaterialHover(true);

        PlaySfx(hoverSfx, hoverSfxVolume, GetCenter());

        // On n'envoie le message que s'il y a du contenu
        if (!string.IsNullOrEmpty(messageHover))
        {
            SendingMessages.Show(messageHover);
        }
    }

    private void OnHoverExit(HoverExitEventArgs args)
    {
        // Le pointeur quitte l'objet, on desactive le booleen du materiau
        SetMaterialHover(false);
    }

    private void DesactiverObjet(SelectEnterEventArgs args)
    {
        if (alreadyRemoved) return;

        if (SimulationManagerInteraction.actionCount >= SimulationManagerInteraction.actionLimit) SimulationManagerInteraction.interactionsAutorisees = false;

        if (InteractionsBloquees()) return;

        alreadyRemoved = true;

        Vector3 center = GetCenter();

        SetMaterialHover(false);

        // Message affiche en premier, avant tout le reste, pour qu'il ne soit pas
        // bloque par une erreur eventuelle dans la suite de la sequence
        if (!string.IsNullOrEmpty(messageAfterSelect))
        {
            SendingMessages.Show(messageAfterSelect);
        }

        // Feedbacks
        PlaySfx(destroySfx, destroySfxVolume, center);
        PlayFx(center);

        if (objectRenderer != null) objectRenderer.enabled = false;
        Collider col = GetComponent<Collider>();
        if (col != null) col.enabled = false;

        StartCoroutine(SequenceDesactivation());
    }

    private IEnumerator SequenceDesactivation()
    {
        if (SimulationManagerInteraction.scenario == 0)
        {
            if (progressBarObj != null) progressBarObj.BarValue = 100f;
            if (SimulationManager.Instance != null)
            {
                SimulationManager.Instance.SendMessageToGama("nbss_area0" + ":" + "20");
            }

            // Tutoriel termine : passage automatique a la suite apres quelques secondes
            TutorialAutoSkip.Planifier();
        }
        if (SimulationManagerInteraction.scenario == 2 && progressBarObj != null && count > 0)
        {
            progressBarObj.BarValue = progressBarObj.BarValue + 10f / count;
        }

        if (ConnectionManager.Instance != null)
        {
            Dictionary<string, string> args = new Dictionary<string, string> {
                {"id", ConnectionManager.Instance.GetConnectionId() },
                {"mes", progressBarObj != null ? progressBarObj.BarValue.ToString() : "0" }};
            ConnectionManager.Instance.SendExecutableAsk("receive_message", args);
        }

        SimulationManagerInteraction.actionCount += 1;
        // Compteur du HUD mis a jour via UIManager : avant, seul le champ actionCountText de ce script l'etait
        // (souvent vide), d'ou un compteur en retard d'une action (9 / 10 une fois les 10 actions utilisees)
        if (UIManager.Instance != null)
            UIManager.Instance.UpdateActionCount(SimulationManagerInteraction.actionCount, SimulationManagerInteraction.actionLimit);
        else if (actionCountText != null)
            actionCountText.text = "Actions utilisées : " + SimulationManagerInteraction.actionCount + " / " + SimulationManagerInteraction.actionLimit;

        yield return null;

        Destroy(gameObject);
    }

    // ---------- Materiau ----------

    private void SetMaterialHover(bool state)
    {
        if (materialInstance == null) return;

        if (hoverIsKeyword)
        {
            if (state) materialInstance.EnableKeyword(hoverBoolProperty);
            else materialInstance.DisableKeyword(hoverBoolProperty);
        }
        else if (materialInstance.HasProperty(hoverPropertyId))
        {
            // Un Boolean Shader Graph est stocke comme un float (0 ou 1)
            materialInstance.SetFloat(hoverPropertyId, state ? 1f : 0f);
        }
    }

    // ---------- FX / SFX ----------

    private void PlayFx(Vector3 position)
    {
        if (destroyFx == null) return;

        // Instancie une copie independante, car cet objet va etre detruit
        GameObject fx = Instantiate(destroyFx, position, destroyFx.transform.rotation);
        fx.SetActive(true);

        foreach (ParticleSystem ps in fx.GetComponentsInChildren<ParticleSystem>(true))
        {
            ps.Play();
        }

        Destroy(fx, destroyFxLifetime);
    }

    private void PlaySfx(AudioClip clip, float volume, Vector3 position)
    {
        if (clip == null) return;

        // Cree un AudioSource temporaire : le son continue meme si l'objet est detruit
        AudioSource.PlayClipAtPoint(clip, position, volume);
    }

    private Vector3 GetCenter()
    {
        return objectRenderer != null ? objectRenderer.bounds.center : transform.position;
    }
}
