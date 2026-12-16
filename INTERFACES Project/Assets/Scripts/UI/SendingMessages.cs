using UnityEngine;
using TMPro;
using System.Collections;

public class SendingMessages : MonoBehaviour
{
    public static SendingMessages Instance;

    [Header("Message UI")]
    public TextMeshProUGUI text;
    public CanvasGroup messageCanvasGroup;

    [Header("Fade Settings")]
    [Min(0f)]
    public float fadeDuration = 0.25f;

    private int prioriteActuelle = -1;

    // Vrai tant qu'un message est affiche (fondu d'entree, attente ou fondu de sortie en cours)
    private bool messageAffiche;

    /// <summary>Priorite du message affiche, ou null si aucun message n'est affiche.</summary>
    public static int? PrioriteAffichee =>
        Instance != null && Instance.messageAffiche ? Instance.prioriteActuelle : (int?)null;

    private void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
        }
        else
        {
            Destroy(gameObject);
            return;
        }

        // Automatically find or create the CanvasGroup
        if (messageCanvasGroup == null && text != null)
        {
            Canvas canvas = text.GetComponentInParent<Canvas>();

            if (canvas != null)
            {
                messageCanvasGroup = canvas.GetComponent<CanvasGroup>();

                if (messageCanvasGroup == null)
                {
                    messageCanvasGroup = canvas.gameObject.AddComponent<CanvasGroup>();
                }
            }
        }

        // Keep the canvas active, but invisible at startup
        if (messageCanvasGroup != null)
        {
            messageCanvasGroup.alpha = 0f;
            messageCanvasGroup.interactable = false;
            messageCanvasGroup.blocksRaycasts = false;
        }

        if (text != null) text.text = "";
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    public static void Show(
        string msg,
        float duree = 7f,
        Color? couleur = null,
        int priorite = 0)
    {
        if (Instance == null || Instance.text == null)
            return;

        // Message vide : on ne montre jamais le canvas sans texte.
        // (Avant, la fin d'un survol appelait Show("") : le fond du canvas restait affiche 7 s sans message.)
        if (string.IsNullOrWhiteSpace(msg))
        {
            Masquer(priorite);
            return;
        }

        // Ignore messages with lower priority
        if (Instance.messageAffiche && priorite < Instance.prioriteActuelle)
        {
            return;
        }

        Instance.prioriteActuelle = priorite;
        Instance.messageAffiche = true;

        // Stop previous message and fade routines
        Instance.StopAllCoroutines();

        Instance.StartCoroutine(
            Instance.ShowForDuration(
                msg,
                duree,
                couleur ?? Color.white // Couleur par défaut : blanc
            )
        );
    }

    /// <summary>
    /// Fait disparaitre le message affiche (fondu de sortie), seulement si sa priorite est
    /// inferieure ou egale a prioriteMax. Ex : Masquer(-1) retire un message de survol
    /// sans jamais couper un message de scenario (priorite 0 ou plus).
    /// </summary>
    public static void Masquer(int prioriteMax = int.MaxValue)
    {
        if (Instance == null || !Instance.messageAffiche) return;
        if (Instance.prioriteActuelle > prioriteMax) return;
        if (!Instance.isActiveAndEnabled) return;

        Instance.StopAllCoroutines();
        Instance.StartCoroutine(Instance.HideRoutine());
    }

    // Handles message display, duration and disappearance
    private IEnumerator ShowForDuration(
        string msg,
        float duree,
        Color couleur)
    {
        // Update message content
        text.text = msg;
        text.color = couleur;

        // Fade in
        if (messageCanvasGroup != null)
        {
            yield return StartCoroutine(
                Fade(messageCanvasGroup.alpha, 1f)
            );
        }

        // Wait for display duration
        yield return new WaitForSeconds(duree);

        yield return HideRoutine();
    }

    // Fondu de sortie, puis remise a zero (texte vide, priorite)
    private IEnumerator HideRoutine()
    {
        if (messageCanvasGroup != null)
        {
            yield return StartCoroutine(
                Fade(messageCanvasGroup.alpha, 0f)
            );
        }

        if (text != null) text.text = "";

        // Reset message priority
        prioriteActuelle = -1;
        messageAffiche = false;
    }

    // Smoothly changes the canvas alpha
    private IEnumerator Fade(float startAlpha, float endAlpha)
    {
        float elapsed = 0f;

        if (fadeDuration <= 0f)
        {
            messageCanvasGroup.alpha = endAlpha;
            yield break;
        }

        while (elapsed < fadeDuration)
        {
            elapsed += Time.unscaledDeltaTime;

            float t = Mathf.Clamp01(elapsed / fadeDuration);

            messageCanvasGroup.alpha = Mathf.Lerp(
                startAlpha,
                endAlpha,
                t
            );

            yield return null;
        }

        messageCanvasGroup.alpha = endAlpha;
    }
}
