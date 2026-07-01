using UnityEngine;
using UnityEngine.UI;
using System.Collections.Generic;

namespace Microverse.UI
{
    [RequireComponent(typeof(RawImage))]
    public class WebCamCameraBackground : MonoBehaviour
    {
        private struct CameraAttempt
        {
            public string deviceName;
            public int width;
            public int height;
            public int fps;
            public bool useDefaultConstructor;
            
            public CameraAttempt(string deviceName, int width, int height, int fps)
            {
                this.deviceName = deviceName;
                this.width = width;
                this.height = height;
                this.fps = fps;
                this.useDefaultConstructor = false;
            }
            
            public CameraAttempt(string deviceName)
            {
                this.deviceName = deviceName;
                this.width = 0;
                this.height = 0;
                this.fps = 0;
                this.useDefaultConstructor = true;
            }
        }

        private RawImage rawImage;
        private WebCamTexture webcamTexture;
        private AspectRatioFitter fitter;
        private bool isInitialized = false;

        private float playStartTime = 0f;
        private bool hasDetectedFrame = false;
        private bool hasFailed = false;

        private List<CameraAttempt> attempts = new List<CameraAttempt>();
        private int currentAttemptIndex = 0;

        private void Awake()
        {
            rawImage = GetComponent<RawImage>();
            
            // Remove AspectRatioFitter to avoid conflicts with manual scaling
            fitter = GetComponent<AspectRatioFitter>();
            if (fitter != null)
            {
                Destroy(fitter);
                fitter = null;
            }
        }

        private void OnEnable()
        {
            StartCamera();
        }

        private void OnDisable()
        {
            StopCamera();
        }

        private void StartCamera()
        {
            if (webcamTexture != null) return;

            // Request camera permission if on mobile
            #if UNITY_ANDROID || UNITY_IOS
            if (!Application.HasUserAuthorization(UserAuthorization.WebCam))
            {
                Application.RequestUserAuthorization(UserAuthorization.WebCam);
            }
            #endif

            // Reset state flags
            hasFailed = false;
            hasDetectedFrame = false;

            // Find and list all devices
            var webCamDevices = WebCamTexture.devices;
            attempts.Clear();

            if (webCamDevices == null || webCamDevices.Length == 0)
            {
                Debug.LogWarning("No camera device found or accessible.");
                ShowFallbackBackground();
                return;
            }

            // Group devices into primary candidate list (e.g. back facing or video0/even) and fallback list
            List<WebCamDevice> primaryDevices = new List<WebCamDevice>();
            List<WebCamDevice> secondaryDevices = new List<WebCamDevice>();

            foreach (var dev in webCamDevices)
            {
                // Check if name contains /dev/video followed by an odd number, which is typically metadata node on Linux
                bool isMetadataNode = false;
                if (dev.name.Contains("/dev/video"))
                {
                    int index = dev.name.IndexOf("/dev/video") + "/dev/video".Length;
                    if (index < dev.name.Length)
                    {
                        char numChar = dev.name[index];
                        if (char.IsDigit(numChar))
                        {
                            int num = numChar - '0';
                            if (num % 2 != 0) // odd video nodes (video1, video3, etc) are often metadata
                            {
                                isMetadataNode = true;
                            }
                        }
                    }
                }

                if (dev.isFrontFacing || isMetadataNode)
                {
                    secondaryDevices.Add(dev);
                }
                else
                {
                    primaryDevices.Add(dev);
                }
            }

            // Build attempts: primary first, then secondary
            AddAttemptsForDevices(primaryDevices);
            AddAttemptsForDevices(secondaryDevices);

            if (attempts.Count == 0)
            {
                Debug.LogWarning("No suitable camera devices configured for attempts.");
                ShowFallbackBackground();
                return;
            }

            currentAttemptIndex = 0;
            TryNextAttempt();
        }

        private void AddAttemptsForDevices(List<WebCamDevice> deviceList)
        {
            int screenW = Screen.width;
            int screenH = Screen.height;
            // WebCamTexture requests are sensor-native (usually landscape), so use Max as width and Min as height.
            int targetW = Mathf.Max(screenW, screenH);
            int targetH = Mathf.Min(screenW, screenH);

            foreach (var dev in deviceList)
            {
                // First try to match the screen's aspect ratio / resolution
                attempts.Add(new CameraAttempt(dev.name, targetW, targetH, 30));
                // Prefer camera quality that fills a portrait AR view cleanly, then fall back to safer profiles.
                attempts.Add(new CameraAttempt(dev.name, 1920, 1080, 30));
                attempts.Add(new CameraAttempt(dev.name, 1280, 720, 30));
                attempts.Add(new CameraAttempt(dev.name));
                attempts.Add(new CameraAttempt(dev.name, 640, 480, 30));
            }
        }

        private void TryNextAttempt()
        {
            StopCameraOnly();

            if (currentAttemptIndex >= attempts.Count)
            {
                Debug.LogWarning("All camera initialization attempts failed.");
                ShowFallbackBackground();
                return;
            }

            CameraAttempt attempt = attempts[currentAttemptIndex];
            Debug.Log($"Trying camera attempt {currentAttemptIndex + 1}/{attempts.Count}: Device='{attempt.deviceName}', Res={(attempt.useDefaultConstructor ? "Default" : $"{attempt.width}x{attempt.height}@{attempt.fps}fps")}");

            playStartTime = Time.time;
            hasDetectedFrame = false;
            hasFailed = false;

            try
            {
                if (attempt.useDefaultConstructor)
                {
                    webcamTexture = new WebCamTexture(attempt.deviceName);
                }
                else
                {
                    webcamTexture = new WebCamTexture(attempt.deviceName, attempt.width, attempt.height, attempt.fps);
                }

                rawImage.texture = webcamTexture;
                rawImage.uvRect = new Rect(0f, 0f, 1f, 1f);
                webcamTexture.Play();
                isInitialized = true;
            }
            catch (System.Exception ex)
            {
                Debug.LogWarning($"Failed attempt {currentAttemptIndex + 1}: {ex.Message}");
                currentAttemptIndex++;
                TryNextAttempt();
            }
        }

        private void ShowFallbackBackground()
        {
            hasFailed = true;
            rawImage.texture = null;
            // Set a beautiful dark tech theme color
            rawImage.color = new Color(0.01f, 0.05f, 0.12f, 1f); 

            if (fitter != null)
            {
                fitter.aspectMode = AspectRatioFitter.AspectMode.None;
            }

            // Create instructions/mock-indicator in overlay if not already created
            if (transform.Find("ARFallbackText") == null)
            {
                GameObject textGo = new GameObject("ARFallbackText", typeof(RectTransform), typeof(TMPro.TextMeshProUGUI));
                textGo.transform.SetParent(transform, false);
                TMPro.TextMeshProUGUI text = textGo.GetComponent<TMPro.TextMeshProUGUI>();
                text.text = "CÁMARA NO INICIALIZADA (MODO DE SIMULACIÓN 3D)\nCAMERA NOT INITIALIZED (3D SIMULATION MODE)";
                text.fontSize = 20;
                text.fontStyle = TMPro.FontStyles.Bold;
                text.color = new Color(0.0f, 0.62f, 0.96f, 0.5f);
                text.alignment = TMPro.TextAlignmentOptions.Center;

                RectTransform rect = text.rectTransform;
                rect.anchorMin = new Vector2(0f, 0.5f);
                rect.anchorMax = new Vector2(1f, 0.5f);
                rect.pivot = new Vector2(0.5f, 0.5f);
                rect.anchoredPosition = new Vector2(0f, 0f);
                rect.sizeDelta = new Vector2(800f, 120f);
            }
        }

        private void StopCameraOnly()
        {
            if (webcamTexture != null)
            {
                try
                {
                    if (webcamTexture.isPlaying)
                    {
                        webcamTexture.Stop();
                    }
                }
                catch (System.Exception ex)
                {
                    Debug.LogWarning("Error stopping WebCamTexture: " + ex.Message);
                }
                Destroy(webcamTexture);
                webcamTexture = null;
            }
            isInitialized = false;
        }

        private void StopCamera()
        {
            StopCameraOnly();
            attempts.Clear();
            currentAttemptIndex = 0;
            hasDetectedFrame = false;
            hasFailed = false;
        }

        private void Update()
        {
            if (hasFailed) return;
            if (!isInitialized || webcamTexture == null) return;

            // Wait until the camera has valid width and height and is actually playing
            if (!hasDetectedFrame)
            {
                if (webcamTexture.isPlaying && webcamTexture.width > 16 && webcamTexture.height > 16)
                {
                    hasDetectedFrame = true;
                    // Destroy fallback text if it exists
                    Transform fallbackText = transform.Find("ARFallbackText");
                    if (fallbackText != null)
                    {
                        Destroy(fallbackText.gameObject);
                    }
                    // Reset rawImage color to white so camera is fully visible
                    rawImage.color = Color.white;
                }
                else if (Time.time - playStartTime > 1.5f)
                {
                    Debug.LogWarning($"WebCamTexture timeout on attempt {currentAttemptIndex + 1}: no valid frames received (isPlaying={webcamTexture.isPlaying}, size={webcamTexture.width}x{webcamTexture.height}). Trying next configuration.");
                    currentAttemptIndex++;
                    TryNextAttempt();
                    return;
                }
                else
                {
                    return; // Wait for next frame
                }
            }

            // Handle camera rotation on mobile device
            int rotationAngle = webcamTexture.videoRotationAngle;
            rawImage.rectTransform.localEulerAngles = new Vector3(0f, 0f, -rotationAngle);

            // Manual aspect ratio fitting to cover the parent container (EnvelopeParent behavior),
            // correctly handling rotated RectTransforms which Unity's AspectRatioFitter does not do.
            RectTransform parentRect = rawImage.rectTransform.parent as RectTransform;
            if (parentRect != null)
            {
                float w_p = parentRect.rect.width;
                float h_p = parentRect.rect.height;
                float w_c = webcamTexture.width;
                float h_c = webcamTexture.height;

                if (w_p > 0 && h_p > 0 && w_c > 0 && h_c > 0)
                {
                    rawImage.rectTransform.anchorMin = new Vector2(0.5f, 0.5f);
                    rawImage.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
                    rawImage.rectTransform.pivot = new Vector2(0.5f, 0.5f);

                    bool isSideways = Mathf.Abs(rotationAngle) == 90 || Mathf.Abs(rotationAngle) == 270;
                    float parentRatio = w_p / h_p;
                    float visualRatio = isSideways ? h_c / w_c : w_c / h_c;

                    float scale = 1f;
                    if (visualRatio > parentRatio)
                    {
                        // Visual is wider than parent, match height
                        scale = h_p / (isSideways ? w_c : h_c);
                    }
                    else
                    {
                        // Visual is taller than parent, match width
                        scale = w_p / (isSideways ? h_c : w_c);
                    }

                    rawImage.rectTransform.sizeDelta = new Vector2(w_c * scale, h_c * scale);
                }
            }

            // Handle vertical mirror (common with front cameras, but good to check)
            float scaleY = webcamTexture.videoVerticallyMirrored ? -1f : 1f;
            rawImage.rectTransform.localScale = new Vector3(1f, scaleY, 1f);
        }
    }
}
