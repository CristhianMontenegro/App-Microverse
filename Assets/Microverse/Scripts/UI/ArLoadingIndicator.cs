/**
 * ArLoadingIndicator.cs
 *
 * Anima el estado "cargando modelo" del visor AR: arco giratorio y puntos suspensivos.
 *
 * Main responsibilities:
 * - Rotar el arco del spinner mientras el modelo 3D remoto se descarga/parsea.
 * - Animar los puntos del mensaje de carga.
 * - Cambiar a un mensaje estatico de error si la carga falla.
 *
 * Related elements:
 * - MicroverseApp.CreateArLoadingIndicator
 * - TMPro.TextMeshProUGUI
 */
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Microverse.UI
{
    public class ArLoadingIndicator : MonoBehaviour
    {
        private const float SpinDegreesPerSecond = 270f;
        private const float DotIntervalSeconds = 0.4f;

        private Image spinner;
        private TextMeshProUGUI label;
        private string baseText = string.Empty;
        private bool spinning;
        private float dotTimer;
        private int dotCount;

        public void Bind(Image spinnerImage, TextMeshProUGUI labelText, string loadingText)
        {
            spinner = spinnerImage;
            label = labelText;
            baseText = loadingText ?? string.Empty;
            spinning = true;
            dotTimer = 0f;
            dotCount = 0;
            ApplyLabel();
        }

        public void ShowError(string message)
        {
            spinning = false;
            baseText = message ?? string.Empty;
            if (spinner != null)
            {
                spinner.gameObject.SetActive(false);
            }

            if (label != null)
            {
                label.text = baseText;
            }
        }

        private void Update()
        {
            if (!spinning)
            {
                return;
            }

            if (spinner != null)
            {
                spinner.rectTransform.Rotate(0f, 0f, -SpinDegreesPerSecond * Time.deltaTime);
            }

            dotTimer += Time.deltaTime;
            if (dotTimer >= DotIntervalSeconds)
            {
                dotTimer = 0f;
                dotCount = (dotCount + 1) % 4;
                ApplyLabel();
            }
        }

        private void ApplyLabel()
        {
            if (label != null)
            {
                label.text = baseText + new string('.', dotCount);
            }
        }
    }
}
