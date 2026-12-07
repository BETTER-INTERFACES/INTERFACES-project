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
    }

    public static void Show(
        string msg,
        float duree = 7f,
        Color? couleur = null,
        int priorite = 0)
    {
        if (Instance == null || Instance.text == null)
            return;

        // Ignore messages with lower priority
        if (Instance.messageCanvasGroup != null &&
            Instance.messageCanvasGroup.alpha > 0f &&
            priorite < Instance.prioriteActuelle)
        {
            return;
        }

        Instance.prioriteActuelle = priorite;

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

        // Fade out
        if (messageCanvasGroup != null)
        {
            yield return StartCoroutine(
                Fade(messageCanvasGroup.alpha, 0f)
            );
        }

        // Reset message priority
        prioriteActuelle = -1;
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
