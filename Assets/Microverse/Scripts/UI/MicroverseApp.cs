/**
 * MicroverseApp.cs
 *
 * Controla el flujo principal de Microverse, desde la pantalla inicial hasta catalogo, traducciones, creditos y modo AR.
 *
 * Main responsibilities:
 * - Construir el canvas raiz y coordinar navegacion entre pantallas.
 * - Cargar catalogos locales/remotos y aplicar traducciones de interfaz y contenido.
 * - Entrar y salir del visor AR/3D con camara, modelos, overlays y advertencia de seguridad.
 *
 * Related elements:
 * - CompositeModelCatalogService
 * - HomeScreenView
 * - WebCamCameraBackground
 */
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using GLTFast;
using Microverse.Data;
using Microverse.Services;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Microverse.UI
{
    public class MicroverseApp : MonoBehaviour
    {
        private const MicroverseLanguage SourceLanguage = MicroverseLanguage.English;
        private const string TranslationModelsPreparedKey = "microverse.translation_models_prepared.v1";
        private const string ProceduralFallbackName = "LoadingFallbackModel";

        private IModelCatalogService catalogService;
        private ITranslationService translationService;
        private UiTextCatalog uiTextCatalog;
        private IReadOnlyList<BiologicalModel> models;
        private readonly HashSet<MicroverseLanguage> translatedLanguages = new HashSet<MicroverseLanguage>();
        private readonly HashSet<MicroverseLanguage> pendingTranslationLanguages = new HashSet<MicroverseLanguage>();
        private MicroverseLanguage language = MicroverseLanguage.English;
        private RectTransform screenRoot;
        private GameObject mainCanvasGo;
        private BottomNavigationBar navigationBar;
        private Button homeButton;
        private GameObject activeScreen;
        private BiologicalModel selectedModel;
        private string activeTab = "home";
        private GameObject translationPreparationDialog;
        private bool preparingTranslationModels;
        private bool catalogLoading;

        // AR state variables
        private GameObject arBackgroundCanvas;
        private GameObject arOverlayCanvas;
        private GameObject arModelInstance;
        private GameObject arLight;
        private Color originalCameraBgColor;
        private CameraClearFlags originalCameraClearFlags;
        private bool arSafetyWarningShownThisSession;

        private void Awake()
        {
            translationService = new AndroidMlKitTranslationService();
            uiTextCatalog = new UiTextCatalog();
            
            BuildCanvas();
            catalogService = new CompositeModelCatalogService(new LocalModelCatalogService(), new SupabaseModelCatalogService());
            ShowStartScreen();
        }

        private void ShowLoadingScreen()
        {
            ClearScreen();
            SetHomeButtonVisible(false);
            
            GameObject loadingGo = new GameObject("LoadingScreen", typeof(RectTransform));
            loadingGo.transform.SetParent(screenRoot, false);
            UiFactory.Stretch(loadingGo.GetComponent<RectTransform>());
            activeScreen = loadingGo;

            // 1. Background
            Image bg = UiFactory.Image("Background", loadingGo.transform, BiologyVisualFactory.CreateBackground(), Color.white);
            UiFactory.Stretch(bg.rectTransform);
            bg.type = Image.Type.Simple;
            bg.preserveAspect = false;

            // 2. Loading Panel
            GameObject card = UiFactory.Panel("LoadingCard", loadingGo.transform, new Color(0.02f, 0.06f, 0.14f, 0.90f), 28);
            RectTransform cardRect = card.GetComponent<RectTransform>();
            cardRect.anchorMin = new Vector2(0.1f, 0.25f);
            cardRect.anchorMax = new Vector2(0.9f, 0.75f);
            cardRect.offsetMin = Vector2.zero;
            cardRect.offsetMax = Vector2.zero;

            // 3. App Logo
            Texture2D logoTex = Resources.Load<Texture2D>("AppLogo/microverse-logo-foreground");
            if (logoTex != null)
            {
                Sprite logoSprite = Sprite.Create(logoTex, new Rect(0, 0, logoTex.width, logoTex.height), new Vector2(0.5f, 0.5f));
                Image logo = UiFactory.Image("AppLogo", card.transform, logoSprite, Color.white);
                RectTransform logoRect = logo.rectTransform;
                logoRect.anchorMin = new Vector2(0.5f, 0.6f);
                logoRect.anchorMax = new Vector2(0.5f, 0.6f);
                logoRect.pivot = new Vector2(0.5f, 0.5f);
                logoRect.anchoredPosition = new Vector2(0f, 40f);
                logoRect.sizeDelta = new Vector2(300f, 300f);
            }

            // 4. Loading Text
            TextMeshProUGUI loadingText = UiFactory.Text("LoadingText", card.transform, "MICROVERSE\nCargando catálogo...", 26, FontStyles.Bold, MicroverseTheme.Cyan, TextAlignmentOptions.Center);
            RectTransform textRect = loadingText.rectTransform;
            textRect.anchorMin = new Vector2(0f, 0.15f);
            textRect.anchorMax = new Vector2(1f, 0.35f);
            textRect.pivot = new Vector2(0.5f, 0.5f);
            textRect.anchoredPosition = Vector2.zero;
            textRect.sizeDelta = new Vector2(0f, 80f);
        }

        private void OnDestroy()
        {
            IDisposable disposable = translationService as IDisposable;
            if (disposable != null)
            {
                disposable.Dispose();
            }
        }

        private void Update()
        {
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                HandleNativeBack();
            }
        }

        private void HandleNativeBack()
        {
            if (CloseActiveOverlay())
            {
                return;
            }

            if (arOverlayCanvas != null || arBackgroundCanvas != null || arModelInstance != null)
            {
                ExitARMode();
                return;
            }

            if (activeTab == "start")
            {
                Application.Quit();
                return;
            }

            if (activeTab == "scan")
            {
                ShowHome();
                return;
            }

            if (activeTab == "visualization" ||
                activeTab == "library" ||
                activeTab == "favorites" ||
                activeTab == "categories" ||
                activeTab == "profile")
            {
                ShowStartScreen();
                return;
            }

            ShowStartScreen();
        }

        private bool CloseActiveOverlay()
        {
            if (translationPreparationDialog != null)
            {
                CancelTranslationModelPreparation();
                return true;
            }

            if (TryDestroyChild(mainCanvasGo != null ? mainCanvasGo.transform : null, "ARSafetyWarningModal"))
            {
                return true;
            }

            if (TryDestroyChild(activeScreen != null ? activeScreen.transform : null, "ARSafetyWarningModal") ||
                TryDestroyChild(activeScreen != null ? activeScreen.transform : null, "InstructionsOverlay") ||
                TryDestroyChild(activeScreen != null ? activeScreen.transform : null, "SideMenuOverlay"))
            {
                return true;
            }

            return false;
        }

        private bool TryDestroyChild(Transform parent, string childName)
        {
            if (parent == null)
            {
                return false;
            }

            Transform child = parent.Find(childName);
            if (child == null)
            {
                return false;
            }

            Destroy(child.gameObject);
            return true;
        }

        private void ShowStartScreen()
        {
            activeTab = "start";
            ClearScreen();
            
            if (navigationBar != null && navigationBar.Root != null)
            {
                navigationBar.Root.SetActive(false);
            }
            SetHomeButtonVisible(false);

            GameObject startRoot = new GameObject("StartScreen", typeof(RectTransform));
            startRoot.transform.SetParent(screenRoot, false);
            UiFactory.Stretch(startRoot.GetComponent<RectTransform>());
            activeScreen = startRoot;

            // 1. Add Background
            Texture2D bgTex = Resources.Load<Texture2D>("AppLogo/start-bg");
            Sprite bgSprite = null;
            if (bgTex != null)
            {
                bgSprite = Sprite.Create(bgTex, new Rect(0, 0, bgTex.width, bgTex.height), new Vector2(0.5f, 0.5f));
            }
            Image bg = UiFactory.Image("Background", startRoot.transform, bgSprite != null ? bgSprite : BiologyVisualFactory.CreateBackground(), Color.white);
            UiFactory.Stretch(bg.rectTransform);
            bg.type = Image.Type.Simple;
            bg.preserveAspect = false;

            Color themeBlue = new Color(0.015f, 0.415f, 0.678f); // ULS Blue #046AAD

            // 2. Add Circular Menu Button (Top-Left)
            GameObject menuBtnGo = new GameObject("MenuButton", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
            menuBtnGo.transform.SetParent(startRoot.transform, false);
            RectTransform menuRect = menuBtnGo.GetComponent<RectTransform>();
            menuRect.anchorMin = new Vector2(0f, 1f);
            menuRect.anchorMax = new Vector2(0f, 1f);
            menuRect.pivot = new Vector2(0f, 1f);
            menuRect.anchoredPosition = new Vector2(54f, -54f);
            menuRect.sizeDelta = new Vector2(88f, 88f);

            Image menuImg = menuBtnGo.GetComponent<Image>();
            menuImg.sprite = RoundedSpriteFactory.RoundedRectBorder(themeBlue, Color.white, 3.5f, 44, 88, 88);

            Button menuBtn = menuBtnGo.GetComponent<Button>();
            menuBtn.onClick.AddListener(ShowSideMenu);

            // Draw 3 horizontal lines (hamburger) inside the button
            for (int i = 0; i < 3; i++)
            {
                GameObject line = new GameObject($"Line_{i}", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                line.transform.SetParent(menuBtnGo.transform, false);
                RectTransform lineRect = line.GetComponent<RectTransform>();
                lineRect.anchorMin = new Vector2(0.5f, 0.5f);
                lineRect.anchorMax = new Vector2(0.5f, 0.5f);
                lineRect.pivot = new Vector2(0.5f, 0.5f);
                lineRect.anchoredPosition = new Vector2(0f, 12f - (i * 12f));
                lineRect.sizeDelta = new Vector2(36f, 5f);
                line.GetComponent<Image>().color = themeBlue;
            }
            // 3. Add App Logo (centered and large)
            Texture2D logoTex = Resources.Load<Texture2D>("AppLogo/microverse-logo-foreground");
            if (logoTex != null)
            {
                Sprite logoSprite = Sprite.Create(logoTex, new Rect(0, 0, logoTex.width, logoTex.height), new Vector2(0.5f, 0.5f));
                Image logo = UiFactory.Image("AppLogo", startRoot.transform, logoSprite, Color.white);
                RectTransform logoRect = logo.rectTransform;
                logoRect.anchorMin = new Vector2(0.5f, 0.66f);
                logoRect.anchorMax = new Vector2(0.5f, 0.66f);
                logoRect.pivot = new Vector2(0.5f, 0.5f);
                logoRect.anchoredPosition = Vector2.zero;
                logoRect.sizeDelta = new Vector2(380f, 380f);
            }

            // 4. Add App Name and Subtitle
            string appNameStr = "MICROVERSE";
            string subtitleStr = language == MicroverseLanguage.Spanish ? "EXPLORACIÓN BIOLÓGICA EN REALIDAD AUMENTADA" :
                                 (language == MicroverseLanguage.Portuguese ? "EXPLORAÇÃO BIOLÓGICA EM REALIDADE AUMENTADA" :
                                 "BIOLOGICAL EXPLORATION IN AUGMENTED REALITY");

            TextMeshProUGUI appNameText = UiFactory.Text("AppName", startRoot.transform, appNameStr, 50, FontStyles.Bold, themeBlue, TextAlignmentOptions.Center);
            RectTransform appNameRect = appNameText.rectTransform;
            appNameRect.anchorMin = new Vector2(0f, 0.44f);
            appNameRect.anchorMax = new Vector2(1f, 0.44f);
            appNameRect.pivot = new Vector2(0.5f, 0.5f);
            appNameRect.anchoredPosition = Vector2.zero;
            appNameRect.sizeDelta = new Vector2(0f, 60f);

            TextMeshProUGUI subtitleText = UiFactory.Text("AppSubtitle", startRoot.transform, subtitleStr, 20, FontStyles.Normal, new Color(0.42f, 0.46f, 0.56f), TextAlignmentOptions.Center);
            RectTransform subRect = subtitleText.rectTransform;
            subRect.anchorMin = new Vector2(0f, 0.38f);
            subRect.anchorMax = new Vector2(1f, 0.38f);
            subRect.pivot = new Vector2(0.5f, 0.5f);
            subRect.anchoredPosition = Vector2.zero;
            subRect.sizeDelta = new Vector2(0f, 40f);

            // 5. Center-Bottom Pill-Shaped Buttons
            string instrLabel = language == MicroverseLanguage.Spanish ? "Instrucciones" :
                                (language == MicroverseLanguage.Portuguese ? "Instruções" : "Instructions");
            string startLabel = language == MicroverseLanguage.Spanish ? "Comenzar" :
                                (language == MicroverseLanguage.Portuguese ? "Começar" : "Start");

            // Left Button: INSTRUCCIONES (White fill, blue border, blue text)
            GameObject instrGo = new GameObject("InstructionsButton", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
            instrGo.transform.SetParent(startRoot.transform, false);
            RectTransform instrRect = instrGo.GetComponent<RectTransform>();
            instrRect.anchorMin = new Vector2(0.5f, 0.22f);
            instrRect.anchorMax = new Vector2(0.5f, 0.22f);
            instrRect.pivot = new Vector2(0.5f, 0.5f);
            instrRect.anchoredPosition = new Vector2(-190f, 0f);
            instrRect.sizeDelta = new Vector2(340f, 75f);
            
            instrGo.GetComponent<Image>().sprite = RoundedSpriteFactory.RoundedRectBorder(themeBlue, Color.white, 3.5f, 37, 340, 75);
            Button instrBtn = instrGo.GetComponent<Button>();
            instrBtn.onClick.AddListener(ShowInstructionsOverlay);

            TextMeshProUGUI instrText = UiFactory.Text("Label", instrGo.transform, instrLabel.ToUpper(), 22, FontStyles.Bold, themeBlue, TextAlignmentOptions.Center);
            UiFactory.ConfigureButtonLabel(instrText, 22);
            UiFactory.Stretch(instrText.rectTransform, 1, 1);

            // Right Button: COMENZAR (Solid ULS Blue fill, white text)
            GameObject startGo = new GameObject("StartButton", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
            startGo.transform.SetParent(startRoot.transform, false);
            RectTransform startBtnRect = startGo.GetComponent<RectTransform>();
            startBtnRect.anchorMin = new Vector2(0.5f, 0.22f);
            startBtnRect.anchorMax = new Vector2(0.5f, 0.22f);
            startBtnRect.pivot = new Vector2(0.5f, 0.5f);
            startBtnRect.anchoredPosition = new Vector2(190f, 0f);
            startBtnRect.sizeDelta = new Vector2(340f, 75f);

            startGo.GetComponent<Image>().sprite = RoundedSpriteFactory.RoundedRectBorder(themeBlue, themeBlue, 0f, 37, 340, 75);
            Button startBtn = startGo.GetComponent<Button>();
            startBtn.onClick.AddListener(() => EnsureCatalogLoaded(() => ShowHome(HomeScreenView.CatalogMode.Ar, "visualization")));

            TextMeshProUGUI startText = UiFactory.Text("Label", startGo.transform, startLabel.ToUpper(), 22, FontStyles.Bold, Color.white, TextAlignmentOptions.Center);
            UiFactory.ConfigureButtonLabel(startText, 22);
            UiFactory.Stretch(startText.rectTransform, 1, 1);

            // 6. Footer copyright text
            TextMeshProUGUI footerText = UiFactory.Text("FooterText", startRoot.transform, "© 2026 UNIVERSIDAD DE LA SERENA", 18, FontStyles.Normal, new Color(0.45f, 0.50f, 0.60f), TextAlignmentOptions.Center);
            RectTransform footerRect = footerText.rectTransform;
            footerRect.anchorMin = new Vector2(0f, 0.08f);
            footerRect.anchorMax = new Vector2(1f, 0.08f);
            footerRect.pivot = new Vector2(0.5f, 0.5f);
            footerRect.anchoredPosition = Vector2.zero;
            footerRect.sizeDelta = new Vector2(0f, 40f);
        }

        private void EnsureCatalogLoaded(Action onLoaded)
        {
            if (models != null)
            {
                onLoaded?.Invoke();
                return;
            }

            if (catalogLoading)
            {
                return;
            }

            catalogLoading = true;
            ShowLoadingScreen();
            catalogService.LoadModels(
                loadedModels =>
                {
                    catalogLoading = false;
                    models = loadedModels;
                    selectedModel = models != null && models.Count > 0 ? models[0] : null;
                    if (AreTranslationModelsPrepared())
                    {
                        TranslateLanguageIfNeeded(language, null, false);
                    }

                    onLoaded?.Invoke();
                },
                error =>
                {
                    catalogLoading = false;
                    Debug.LogError("Critical: Model catalog failed to load. " + error);
                    ShowCatalogLoadError();
                });
        }

        private void ShowCatalogLoadError()
        {
            ClearScreen();
            SetHomeButtonVisible(true);

            GameObject root = new GameObject("CatalogLoadError", typeof(RectTransform));
            root.transform.SetParent(screenRoot, false);
            UiFactory.Stretch(root.GetComponent<RectTransform>());
            activeScreen = root;

            Image bg = UiFactory.Image("Background", root.transform, BiologyVisualFactory.CreateBackground(), Color.white);
            UiFactory.Stretch(bg.rectTransform);
            bg.type = Image.Type.Simple;

            GameObject card = UiFactory.Panel("ErrorCard", root.transform, new Color(0.02f, 0.06f, 0.14f, 0.92f), 28);
            RectTransform cardRect = card.GetComponent<RectTransform>();
            cardRect.anchorMin = new Vector2(0.1f, 0.33f);
            cardRect.anchorMax = new Vector2(0.9f, 0.62f);
            cardRect.offsetMin = Vector2.zero;
            cardRect.offsetMax = Vector2.zero;

            TextMeshProUGUI message = UiFactory.Text("Message", card.transform, "No se pudo preparar el catalogo.", 25, FontStyles.Bold, MicroverseTheme.Text, TextAlignmentOptions.Center);
            RectTransform messageRect = message.rectTransform;
            messageRect.anchorMin = new Vector2(0f, 0.42f);
            messageRect.anchorMax = new Vector2(1f, 0.86f);
            messageRect.offsetMin = new Vector2(34f, 0f);
            messageRect.offsetMax = new Vector2(-34f, 0f);

            Button retry = UiFactory.Button("Retry", card.transform, "Reintentar", () => EnsureCatalogLoaded(() => ShowHome(HomeScreenView.CatalogMode.Ar, "visualization")), MicroverseTheme.Cyan, Color.white, 22);
            RectTransform retryRect = retry.GetComponent<RectTransform>();
            retryRect.anchorMin = new Vector2(0.22f, 0.16f);
            retryRect.anchorMax = new Vector2(0.78f, 0.16f);
            retryRect.pivot = new Vector2(0.5f, 0.5f);
            retryRect.sizeDelta = new Vector2(0f, 64f);
        }

        private void ShowInstructionsOverlay()
        {
            GameObject overlay = UiFactory.Panel("InstructionsOverlay", activeScreen.transform, new Color(0.01f, 0.03f, 0.08f, 0.96f), 0);
            RectTransform overlayRect = overlay.GetComponent<RectTransform>();
            UiFactory.Stretch(overlayRect);
            
            CanvasGroup cg = overlay.AddComponent<CanvasGroup>();
            cg.blocksRaycasts = true;

            // Title
            string instrTitle = language == MicroverseLanguage.Spanish ? "Cómo funciona la app" :
                                (language == MicroverseLanguage.Portuguese ? "Como funciona o app" : "How the app works");
            TextMeshProUGUI titleText = UiFactory.Text("OverlayTitle", overlay.transform, instrTitle, 40, FontStyles.Bold, MicroverseTheme.Cyan, TextAlignmentOptions.Center);
            RectTransform titleRect = titleText.rectTransform;
            titleRect.anchorMin = new Vector2(0f, 1f);
            titleRect.anchorMax = new Vector2(1f, 1f);
            titleRect.pivot = new Vector2(0.5f, 1f);
            titleRect.offsetMin = new Vector2(56f, -140f);
            titleRect.offsetMax = new Vector2(-56f, -50f);

            string[] descList = language == MicroverseLanguage.Spanish ? new string[] {
                "1. Explora y selecciona microorganismos de nuestro catálogo científico.",
                "2. Descarga el modelo 3D para tener acceso sin conexión a internet.",
                "3. ¡Míralo en 3D interactivo o proyéctalo en tu entorno usando AR!"
            } : (language == MicroverseLanguage.Portuguese ? new string[] {
                "1. Explore e selecione microorganismos do nosso catálogo científico.",
                "2. Baixe o modelo 3D para ter acesso off-line.",
                "3. Veja em 3D interativo ou projete no seu ambiente usando AR!"
            } : new string[] {
                "1. Explore and select microorganisms from our scientific catalog.",
                "2. Download the 3D model for offline access.",
                "3. View it in interactive 3D or project it in your environment using AR!"
            });

            string[] imagePaths = new string[] {
                "Instructions/step1_explore",
                "Instructions/step2_download",
                "Instructions/step3_view3d"
            };

            for (int i = 0; i < 3; i++)
            {
                GameObject stepPanel = new GameObject($"Step_{i + 1}", typeof(RectTransform));
                stepPanel.transform.SetParent(overlay.transform, false);
                RectTransform stepRect = stepPanel.GetComponent<RectTransform>();
                
                float minAnchorY = 0.68f - (i * 0.25f);
                float maxAnchorY = 0.90f - (i * 0.25f);
                stepRect.anchorMin = new Vector2(0.08f, minAnchorY);
                stepRect.anchorMax = new Vector2(0.92f, maxAnchorY);
                stepRect.offsetMin = Vector2.zero;
                stepRect.offsetMax = Vector2.zero;

                // Load Step Image
                Sprite stepSprite = Resources.Load<Sprite>(imagePaths[i]);
                if (stepSprite != null)
                {
                    Image stepImg = UiFactory.Image("Image", stepPanel.transform, stepSprite, Color.white);
                    RectTransform imgRect = stepImg.rectTransform;
                    imgRect.anchorMin = new Vector2(0f, 0.5f);
                    imgRect.anchorMax = new Vector2(0f, 0.5f);
                    imgRect.pivot = new Vector2(0f, 0.5f);
                    imgRect.anchoredPosition = new Vector2(10f, 0f);
                    imgRect.sizeDelta = new Vector2(200f, 200f);
                }

                // Add Step Text (next to the image)
                TextMeshProUGUI stepText = UiFactory.Text("Text", stepPanel.transform, descList[i], 22, FontStyles.Normal, MicroverseTheme.Text, TextAlignmentOptions.Left);
                RectTransform textRect = stepText.rectTransform;
                textRect.anchorMin = new Vector2(0f, 0f);
                textRect.anchorMax = new Vector2(1f, 1f);
                textRect.offsetMin = new Vector2(230f, 10f);
                textRect.offsetMax = new Vector2(-10f, -10f);
                
                stepText.enableAutoSizing = true;
                stepText.fontSizeMax = 22;
                stepText.fontSizeMin = 14;
            }

            // Close Button
            string closeLabel = language == MicroverseLanguage.Spanish ? "Entendido" :
                                (language == MicroverseLanguage.Portuguese ? "Entendi" : "Got it");
            Button closeBtn = UiFactory.Button("GotItButton", overlay.transform, closeLabel, () => {
                UnityEngine.Object.Destroy(overlay);
            }, new Color(0.0f, 0.42f, 0.68f, 0.95f), MicroverseTheme.Text, 24);
            RectTransform closeRect = closeBtn.GetComponent<RectTransform>();
            closeRect.anchorMin = new Vector2(0.5f, 0.05f);
            closeRect.anchorMax = new Vector2(0.5f, 0.05f);
            closeRect.pivot = new Vector2(0.5f, 0.5f);
            closeRect.anchoredPosition = Vector2.zero;
            closeRect.sizeDelta = new Vector2(380f, 75f);
        }

        private void ShowSideMenu()
        {
            GameObject overlay = UiFactory.Panel("SideMenuOverlay", activeScreen.transform, new Color(0f, 0f, 0f, 0.5f), 0);
            RectTransform overlayRect = overlay.GetComponent<RectTransform>();
            UiFactory.Stretch(overlayRect);
            
            CanvasGroup cg = overlay.AddComponent<CanvasGroup>();
            cg.blocksRaycasts = true;

            Button closeArea = overlay.AddComponent<Button>();
            closeArea.onClick.AddListener(() =>
            {
                if (preparingTranslationModels)
                {
                    return;
                }

                UnityEngine.Object.Destroy(overlay);
            });

            Color themeBlue = new Color(0.015f, 0.415f, 0.678f); // ULS Blue #046AAD

            GameObject sidePanel = UiFactory.Panel("SidePanel", overlay.transform, Color.white, 0);
            RectTransform sideRect = sidePanel.GetComponent<RectTransform>();
            // Left-aligned menu panel (width: 440px)
            sideRect.anchorMin = new Vector2(0f, 0f);
            sideRect.anchorMax = new Vector2(0f, 1f);
            sideRect.pivot = new Vector2(0f, 0.5f);
            sideRect.anchoredPosition = Vector2.zero;
            sideRect.sizeDelta = new Vector2(440f, 0f);

            CanvasGroup panelCg = sidePanel.AddComponent<CanvasGroup>();
            panelCg.blocksRaycasts = true;

            // Draw Menu Title
            string menuTitle = language == MicroverseLanguage.Spanish ? "MENÚ" :
                               (language == MicroverseLanguage.Portuguese ? "MENU" : "MENU");
            TextMeshProUGUI title = UiFactory.Text("MenuTitle", sidePanel.transform, menuTitle, 36, FontStyles.Bold, themeBlue, TextAlignmentOptions.Center);
            RectTransform titleRect = title.rectTransform;
            titleRect.anchorMin = new Vector2(0f, 1f);
            titleRect.anchorMax = new Vector2(1f, 1f);
            titleRect.pivot = new Vector2(0.5f, 1f);
            titleRect.anchoredPosition = new Vector2(0f, -120f);
            titleRect.sizeDelta = new Vector2(300f, 60f);

            // Option 1: IDIOMA
            string langLabel = language == MicroverseLanguage.Spanish ? "Idioma" :
                               (language == MicroverseLanguage.Portuguese ? "Idioma" : "Language");
            Button langBtn = UiFactory.Button("LanguageBtn", sidePanel.transform, langLabel.ToUpper(), () => PrepareTranslationModelsThenShowLanguagePanel(overlay.transform, sidePanel.transform), Color.white, themeBlue, 22);
            RectTransform langRect = langBtn.GetComponent<RectTransform>();
            langRect.anchorMin = new Vector2(0.1f, 0.70f);
            langRect.anchorMax = new Vector2(0.9f, 0.70f);
            langRect.pivot = new Vector2(0.5f, 0.5f);
            langRect.anchoredPosition = Vector2.zero;
            langRect.sizeDelta = new Vector2(0f, 75f);

            // Option 2: ACERCA DE
            string aboutLabel = language == MicroverseLanguage.Spanish ? "Acerca de" :
                                (language == MicroverseLanguage.Portuguese ? "Sobre" : "About");
            Button aboutBtn = UiFactory.Button("AboutBtn", sidePanel.transform, aboutLabel.ToUpper(), () => ShowCreditsOverlay(overlay.transform), Color.white, themeBlue, 22);
            RectTransform aboutRect = aboutBtn.GetComponent<RectTransform>();
            aboutRect.anchorMin = new Vector2(0.1f, 0.55f);
            aboutRect.anchorMax = new Vector2(0.9f, 0.55f);
            aboutRect.pivot = new Vector2(0.5f, 0.5f);
            aboutRect.anchoredPosition = Vector2.zero;
            aboutRect.sizeDelta = new Vector2(0f, 75f);

            // Option 3: PRIVACIDAD
            string privacyLabel = language == MicroverseLanguage.Spanish ? "Políticas de Privacidad" :
                                  (language == MicroverseLanguage.Portuguese ? "Políticas de Privacidade" : "Privacy Policy");
            Button privacyBtn = UiFactory.Button("PrivacyBtn", sidePanel.transform, privacyLabel.ToUpper(), () => Application.OpenURL("https://liitec.userena.cl/politicas-de-privacidad/"), Color.white, themeBlue, 22);
            RectTransform privacyRect = privacyBtn.GetComponent<RectTransform>();
            privacyRect.anchorMin = new Vector2(0.1f, 0.40f);
            privacyRect.anchorMax = new Vector2(0.9f, 0.40f);
            privacyRect.pivot = new Vector2(0.5f, 0.5f);
            privacyRect.anchoredPosition = Vector2.zero;
            privacyRect.sizeDelta = new Vector2(0f, 75f);
        }

        private void ShowLanguageSubPanel(Transform overlayTransform, Transform sidePanelTransform)
        {
            Transform existingLang = overlayTransform.Find("LanguageSubPanel");
            if (existingLang != null)
            {
                UnityEngine.Object.Destroy(existingLang.gameObject);
                return;
            }
            Transform existingCred = overlayTransform.Find("CreditsSubPanel");
            if (existingCred != null)
            {
                UnityEngine.Object.Destroy(existingCred.gameObject);
            }

            Color themeBlue = new Color(0.015f, 0.415f, 0.678f); // ULS Blue #046AAD

            GameObject subPanel = UiFactory.Panel("LanguageSubPanel", overlayTransform, Color.white, 0);
            RectTransform subRect = subPanel.GetComponent<RectTransform>();
            // Left-aligned subpanel, positioned next to the menu panel (440px to 880px width)
            subRect.anchorMin = new Vector2(0f, 0f);
            subRect.anchorMax = new Vector2(0f, 1f);
            subRect.pivot = new Vector2(0f, 0.5f);
            subRect.anchoredPosition = new Vector2(440f, 0f);
            subRect.sizeDelta = new Vector2(440f, 0f);

            CanvasGroup subCg = subPanel.AddComponent<CanvasGroup>();
            subCg.blocksRaycasts = true;

            string esLabel = language == MicroverseLanguage.Spanish ? "ESPAÑOL" : "ESPAÑOL";
            string enLabel = language == MicroverseLanguage.Spanish ? "ENGLISH" : "ENGLISH";
            string ptLabel = language == MicroverseLanguage.Spanish ? "PORTUGUÊS" : "PORTUGUÊS";

            // Button Español
            GameObject esGo = new GameObject("EsBtn", typeof(RectTransform), typeof(Button));
            esGo.transform.SetParent(subPanel.transform, false);
            RectTransform esRect = esGo.GetComponent<RectTransform>();
            esRect.anchorMin = new Vector2(0f, 0.70f);
            esRect.anchorMax = new Vector2(1f, 0.70f);
            esRect.pivot = new Vector2(0.5f, 0.5f);
            esRect.anchoredPosition = Vector2.zero;
            esRect.sizeDelta = new Vector2(0f, 88f);
            Button esBtn = esGo.GetComponent<Button>();
            esBtn.onClick.AddListener(() => SetAppLanguage(MicroverseLanguage.Spanish, overlayTransform));
            TextMeshProUGUI esText = UiFactory.Text("Text", esGo.transform, esLabel, 26, FontStyles.Bold, language == MicroverseLanguage.Spanish ? themeBlue : new Color(0.5f, 0.5f, 0.5f), TextAlignmentOptions.Center);
            UiFactory.Stretch(esText.rectTransform);

            // Button English
            GameObject enGo = new GameObject("EnBtn", typeof(RectTransform), typeof(Button));
            enGo.transform.SetParent(subPanel.transform, false);
            RectTransform enRect = enGo.GetComponent<RectTransform>();
            enRect.anchorMin = new Vector2(0f, 0.55f);
            enRect.anchorMax = new Vector2(1f, 0.55f);
            enRect.pivot = new Vector2(0.5f, 0.5f);
            enRect.anchoredPosition = Vector2.zero;
            enRect.sizeDelta = new Vector2(0f, 88f);
            Button enBtn = enGo.GetComponent<Button>();
            enBtn.onClick.AddListener(() => SetAppLanguage(MicroverseLanguage.English, overlayTransform));
            TextMeshProUGUI enText = UiFactory.Text("Text", enGo.transform, enLabel, 26, FontStyles.Bold, language == MicroverseLanguage.English ? themeBlue : new Color(0.5f, 0.5f, 0.5f), TextAlignmentOptions.Center);
            UiFactory.Stretch(enText.rectTransform);

            // Button Português
            GameObject ptGo = new GameObject("PtBtn", typeof(RectTransform), typeof(Button));
            ptGo.transform.SetParent(subPanel.transform, false);
            RectTransform ptRect = ptGo.GetComponent<RectTransform>();
            ptRect.anchorMin = new Vector2(0f, 0.40f);
            ptRect.anchorMax = new Vector2(1f, 0.40f);
            ptRect.pivot = new Vector2(0.5f, 0.5f);
            ptRect.anchoredPosition = Vector2.zero;
            ptRect.sizeDelta = new Vector2(0f, 88f);
            Button ptBtn = ptGo.GetComponent<Button>();
            ptBtn.onClick.AddListener(() => SetAppLanguage(MicroverseLanguage.Portuguese, overlayTransform));
            TextMeshProUGUI ptText = UiFactory.Text("Text", ptGo.transform, ptLabel, 26, FontStyles.Bold, language == MicroverseLanguage.Portuguese ? themeBlue : new Color(0.5f, 0.5f, 0.5f), TextAlignmentOptions.Center);
            UiFactory.Stretch(ptText.rectTransform);
        }

        private void PrepareTranslationModelsThenShowLanguagePanel(Transform overlayTransform, Transform sidePanelTransform)
        {
            if (translationService == null || !translationService.IsAutomaticTranslationAvailable || AreTranslationModelsPrepared())
            {
                TranslateLanguageIfNeeded(language, null, false);
                ShowLanguageSubPanel(overlayTransform, sidePanelTransform);
                return;
            }

            if (preparingTranslationModels)
            {
                return;
            }

            Transform existingLang = overlayTransform.Find("LanguageSubPanel");
            if (existingLang != null)
            {
                UnityEngine.Object.Destroy(existingLang.gameObject);
            }

            Transform existingCred = overlayTransform.Find("CreditsSubPanel");
            if (existingCred != null)
            {
                UnityEngine.Object.Destroy(existingCred.gameObject);
            }

            Color themeBlue = new Color(0.015f, 0.415f, 0.678f);
            translationPreparationDialog = UiFactory.Panel("TranslationModelDialog", overlayTransform, new Color(0f, 0f, 0f, 0.44f), 0);
            UiFactory.Stretch(translationPreparationDialog.GetComponent<RectTransform>());

            GameObject card = UiFactory.Panel("Content", translationPreparationDialog.transform, Color.white, 26);
            RectTransform cardRect = card.GetComponent<RectTransform>();
            cardRect.anchorMin = new Vector2(0.18f, 0.34f);
            cardRect.anchorMax = new Vector2(0.82f, 0.66f);
            cardRect.offsetMin = Vector2.zero;
            cardRect.offsetMax = Vector2.zero;

            TextMeshProUGUI title = UiFactory.Text("Title", card.transform, "Preparar traduccion offline", 28, FontStyles.Bold, themeBlue, TextAlignmentOptions.Center);
            RectTransform titleRect = title.rectTransform;
            titleRect.anchorMin = new Vector2(0f, 1f);
            titleRect.anchorMax = new Vector2(1f, 1f);
            titleRect.offsetMin = new Vector2(34f, -74f);
            titleRect.offsetMax = new Vector2(-34f, -22f);

            TextMeshProUGUI status = UiFactory.Text("Status", card.transform, "Descargando modelos de traduccion...", 20, FontStyles.Normal, new Color(0.18f, 0.22f, 0.28f), TextAlignmentOptions.Center);
            RectTransform statusRect = status.rectTransform;
            statusRect.anchorMin = new Vector2(0f, 1f);
            statusRect.anchorMax = new Vector2(1f, 1f);
            statusRect.offsetMin = new Vector2(38f, -144f);
            statusRect.offsetMax = new Vector2(-38f, -84f);

            GameObject progressTrack = UiFactory.Panel("ProgressTrack", card.transform, new Color(0.82f, 0.88f, 0.94f), 12);
            RectTransform trackRect = progressTrack.GetComponent<RectTransform>();
            trackRect.anchorMin = new Vector2(0.08f, 0.42f);
            trackRect.anchorMax = new Vector2(0.92f, 0.42f);
            trackRect.pivot = new Vector2(0.5f, 0.5f);
            trackRect.sizeDelta = new Vector2(0f, 24f);

            GameObject progressFill = UiFactory.Panel("ProgressFill", progressTrack.transform, themeBlue, 12);
            RectTransform fillRect = progressFill.GetComponent<RectTransform>();
            fillRect.anchorMin = new Vector2(0f, 0f);
            fillRect.anchorMax = new Vector2(0f, 1f);
            fillRect.pivot = new Vector2(0f, 0.5f);
            fillRect.offsetMin = Vector2.zero;
            fillRect.offsetMax = Vector2.zero;

            Button cancelButton = UiFactory.Button("Cancel", card.transform, "Cancelar", CancelTranslationModelPreparation, new Color(0.92f, 0.94f, 0.97f), themeBlue, 19);
            RectTransform cancelRect = cancelButton.GetComponent<RectTransform>();
            cancelRect.anchorMin = new Vector2(0.24f, 0.12f);
            cancelRect.anchorMax = new Vector2(0.76f, 0.12f);
            cancelRect.pivot = new Vector2(0.5f, 0.5f);
            cancelRect.sizeDelta = new Vector2(0f, 58f);

            Action<float, string> updateProgress = (progress, languageCode) =>
            {
                float clamped = Mathf.Clamp01(progress);
                fillRect.anchorMax = new Vector2(clamped, 1f);
                string languageName = TranslationLanguageName(languageCode);
                status.text = string.IsNullOrWhiteSpace(languageName)
                    ? "Preparando modelos de traduccion..."
                    : "Preparando " + languageName + " para uso sin internet...";
            };

            Action<string> showError = error =>
            {
                preparingTranslationModels = false;
                fillRect.anchorMax = new Vector2(0f, 1f);
                status.text = "Falta conexion a internet para descargar los modelos de traduccion.";
                TextMeshProUGUI label = cancelButton.GetComponentInChildren<TextMeshProUGUI>();
                if (label != null)
                {
                    label.text = "Cerrar";
                }
            };

            if (Application.internetReachability == NetworkReachability.NotReachable)
            {
                showError("offline");
                return;
            }

            preparingTranslationModels = true;
            string source = SourceLanguage.ToLanguageCode();
            List<string> targets = new List<string>
            {
                MicroverseLanguage.Spanish.ToLanguageCode(),
                MicroverseLanguage.Portuguese.ToLanguageCode()
            };

            translationService.PrepareOfflineModels(
                source,
                targets,
                updateProgress,
                () =>
                {
                    preparingTranslationModels = false;
                    PlayerPrefs.SetInt(TranslationModelsPreparedKey, 1);
                    PlayerPrefs.Save();
                    status.text = "Modelos listos para traducir sin internet.";
                    fillRect.anchorMax = new Vector2(1f, 1f);
                    CloseTranslationPreparationDialog();
                    ShowLanguageSubPanel(overlayTransform, sidePanelTransform);
                    TranslateLanguageIfNeeded(language, null, false);
                },
                showError,
                () =>
                {
                    preparingTranslationModels = false;
                    CloseTranslationPreparationDialog();
                });
        }

        private void CancelTranslationModelPreparation()
        {
            if (preparingTranslationModels && translationService != null)
            {
                translationService.CancelOfflineModelPreparation();
            }

            preparingTranslationModels = false;
            CloseTranslationPreparationDialog();
        }

        private void CloseTranslationPreparationDialog()
        {
            if (translationPreparationDialog != null)
            {
                UnityEngine.Object.Destroy(translationPreparationDialog);
                translationPreparationDialog = null;
            }
        }

        private bool AreTranslationModelsPrepared()
        {
            return PlayerPrefs.GetInt(TranslationModelsPreparedKey, 0) == 1;
        }

        private string TranslationLanguageName(string languageCode)
        {
            switch (languageCode)
            {
                case "es":
                    return "espanol";
                case "pt":
                    return "portugues";
                default:
                    return string.Empty;
            }
        }

        private void SetAppLanguage(MicroverseLanguage lang, Transform overlayTransform)
        {
            language = lang;
            if (AreTranslationModelsPrepared())
            {
                TranslateLanguageIfNeeded(language, null, false);
            }

            if (overlayTransform != null)
            {
                UnityEngine.Object.Destroy(overlayTransform.gameObject);
            }
            ShowStartScreen();
        }

        private void ShowCreditsOverlay(Transform overlayTransform)
        {
            Transform existingLang = overlayTransform.Find("LanguageSubPanel");
            if (existingLang != null)
            {
                UnityEngine.Object.Destroy(existingLang.gameObject);
            }
            Transform existingSidePanel = overlayTransform.Find("SidePanel");
            if (existingSidePanel != null)
            {
                UnityEngine.Object.Destroy(existingSidePanel.gameObject);
            }
            Transform existingCred = overlayTransform.Find("CreditsSubPanel");
            if (existingCred != null)
            {
                UnityEngine.Object.Destroy(existingCred.gameObject);
                return;
            }

            Color themeBlue = new Color(0.015f, 0.415f, 0.678f); // ULS Blue #046AAD

            GameObject subPanel = UiFactory.Panel("CreditsSubPanel", overlayTransform, Color.white, 30);
            RectTransform subRect = subPanel.GetComponent<RectTransform>();
            // Centered panel. Its final height is adjusted after content layout is calculated.
            subRect.anchorMin = new Vector2(0.5f, 0.5f);
            subRect.anchorMax = new Vector2(0.5f, 0.5f);
            subRect.pivot = new Vector2(0.5f, 0.5f);
            subRect.anchoredPosition = Vector2.zero;
            subRect.sizeDelta = new Vector2(820f, 900f);

            CanvasGroup subCg = subPanel.AddComponent<CanvasGroup>();
            subCg.alpha = 0f;
            subCg.blocksRaycasts = true;

            string aboutTitle = language == MicroverseLanguage.Spanish ? "ACERCA DE" :
                                (language == MicroverseLanguage.Portuguese ? "SOBRE" : "ABOUT");
            TextMeshProUGUI title = UiFactory.Text("CreditsTitle", subPanel.transform, aboutTitle, 36, FontStyles.Bold, themeBlue, TextAlignmentOptions.Center);
            RectTransform titleRect = title.rectTransform;
            titleRect.anchorMin = new Vector2(0f, 1f);
            titleRect.anchorMax = new Vector2(1f, 1f);
            titleRect.pivot = new Vector2(0.5f, 1f);
            titleRect.offsetMin = new Vector2(20f, -120f);
            titleRect.offsetMax = new Vector2(-20f, -40f);

            // Add ScrollRect component to enable scrolling in the credits overlay
            ScrollRect scroll = subPanel.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;

            // Create Viewport with RectMask2D for clipping text
            GameObject viewport = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D));
            viewport.transform.SetParent(subPanel.transform, false);
            RectTransform viewportRect = viewport.GetComponent<RectTransform>();
            viewportRect.anchorMin = new Vector2(0f, 0f);
            viewportRect.anchorMax = new Vector2(1f, 1f);
            viewportRect.pivot = new Vector2(0.5f, 0.5f);
            viewportRect.offsetMin = new Vector2(40f, 40f);
            viewportRect.offsetMax = new Vector2(-60f, -140f); // 60px margin on right for scrollbar, 140px on top for title

            // Create Scrollbar for visual scrolling feedback
            GameObject scrollbarGo = new GameObject("Scrollbar", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Scrollbar));
            scrollbarGo.transform.SetParent(subPanel.transform, false);
            RectTransform scrollbarRect = scrollbarGo.GetComponent<RectTransform>();
            scrollbarRect.anchorMin = new Vector2(1f, 0f);
            scrollbarRect.anchorMax = new Vector2(1f, 1f);
            scrollbarRect.pivot = new Vector2(1f, 0.5f);
            scrollbarRect.anchoredPosition = new Vector2(-12f, 0f);
            scrollbarRect.sizeDelta = new Vector2(8f, -220f); // vertical height matching viewport

            Image scrollbarBg = scrollbarGo.GetComponent<Image>();
            scrollbarBg.sprite = RoundedSpriteFactory.RoundedRect(new Color(0.9f, 0.9f, 0.9f, 0.3f), 4);
            scrollbarBg.type = Image.Type.Sliced;

            GameObject slidingArea = new GameObject("SlidingArea", typeof(RectTransform));
            slidingArea.transform.SetParent(scrollbarGo.transform, false);
            UiFactory.Stretch(slidingArea.GetComponent<RectTransform>());

            GameObject handleGo = new GameObject("Handle", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            handleGo.transform.SetParent(slidingArea.transform, false);
            UiFactory.Stretch(handleGo.GetComponent<RectTransform>());

            Image handleImage = handleGo.GetComponent<Image>();
            handleImage.sprite = RoundedSpriteFactory.RoundedRect(themeBlue, 4);
            handleImage.type = Image.Type.Sliced;

            Scrollbar scrollbar = scrollbarGo.GetComponent<Scrollbar>();
            scrollbar.direction = Scrollbar.Direction.BottomToTop;
            scrollbar.handleRect = handleGo.GetComponent<RectTransform>();

            scroll.verticalScrollbar = scrollbar;
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            scroll.verticalScrollbarSpacing = 6f;

            // Create a content container for text and logos
            GameObject contentGo = new GameObject("CreditsContent", typeof(RectTransform));
            contentGo.transform.SetParent(viewport.transform, false);
            RectTransform contentRect = contentGo.GetComponent<RectTransform>();
            contentRect.anchorMin = new Vector2(0f, 1f);
            contentRect.anchorMax = new Vector2(1f, 1f);
            contentRect.pivot = new Vector2(0.5f, 1f);
            contentRect.anchoredPosition = Vector2.zero;
            contentRect.sizeDelta = new Vector2(0f, 0f);

            // Add VerticalLayoutGroup to arrange text and logos sequentially
            VerticalLayoutGroup layout = contentGo.AddComponent<VerticalLayoutGroup>();
            layout.childAlignment = TextAnchor.UpperCenter;
            layout.childControlHeight = true;
            layout.childControlWidth = true;
            layout.childForceExpandHeight = false;
            layout.childForceExpandWidth = false;
            layout.spacing = 30f;
            layout.padding = new RectOffset(0, 0, 10, 40);

            // Add ContentSizeFitter to dynamically adjust height of content container
            ContentSizeFitter contentFitter = contentGo.AddComponent<ContentSizeFitter>();
            contentFitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            contentFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            // Transcribe the full credit string
            string creditsStr = language == MicroverseLanguage.Spanish ?
                "Obra propiedad intelectual de la Universidad de La Serena.\n\n" +
                "Desarrollado por LIITEC-ULS (Laboratorio de Investigación e Innovación Tecnológica para la Educación en Ciencias), Universidad de La Serena, Chile.\n\n" +
                "liitec@userena.cl\n\n\n" +
                "EQUIPO DE LIITEC-ULS\n\n" +
                "Desarrollo\n" +
                "Brandon Muñoz\n" +
                "Cristhian Montenegro\n\n" +
                "Colaboradores\n" +
                "Profa. Dra. Cassia Fernanda Yano" :
                (language == MicroverseLanguage.Portuguese ?
                "Obra de propriedade intelectual da Universidade de La Serena.\n\n" +
                "Desenvolvido por LIITEC-ULS (Laboratório de Investigação e Inovação Tecnológica para a Educação em Ciências), Universidade de La Serena, Chile.\n\n" +
                "liitec@userena.cl\n\n\n" +
                "EQUIPE DO LIITEC-ULS\n\n" +
                "Desenvolvimento\n" +
                "Brandon Muñoz\n" +
                "Cristhian Montenegro\n\n" +
                "Colaboradores\n" +
                "Profa. Dra. Cassia Fernanda Yano" :
                "Work intellectual property of the University of La Serena.\n\n" +
                "Developed by LIITEC-ULS (Research and Technological Innovation Laboratory for Science Education), University of La Serena, Chile.\n\n" +
                "liitec@userena.cl\n\n\n" +
                "LIITEC-ULS TEAM\n\n" +
                "Development\n" +
                "Brandon Muñoz\n" +
                "Cristhian Montenegro\n\n" +
                "Collaborators\n" +
                "Prof. Dr. Cassia Fernanda Yano");

            creditsStr = BuildCreditsText(language);
            TextMeshProUGUI bodyText = UiFactory.Text("CreditsBody", contentGo.transform, creditsStr, 22, FontStyles.Normal, new Color(0.3f, 0.35f, 0.4f), TextAlignmentOptions.Center);
            bodyText.richText = true;
            
            // Create horizontal container for logos
            GameObject logosGo = new GameObject("LogosContainer", typeof(RectTransform));
            logosGo.transform.SetParent(contentGo.transform, false);

            HorizontalLayoutGroup horizontalLayout = logosGo.AddComponent<HorizontalLayoutGroup>();
            horizontalLayout.childAlignment = TextAnchor.MiddleCenter;
            horizontalLayout.childControlHeight = false;
            horizontalLayout.childControlWidth = true;
            horizontalLayout.childForceExpandHeight = false;
            horizontalLayout.childForceExpandWidth = true;
            horizontalLayout.spacing = 24f;

            LayoutElement logosLayout = logosGo.AddComponent<LayoutElement>();
            logosLayout.preferredHeight = 135f;
            logosLayout.flexibleWidth = 1f;

            // Load ULS Logo
            Texture2D ulsTex = Resources.Load<Texture2D>("AppLogo/logo-uls");
            if (ulsTex != null)
            {
                Sprite ulsSprite = Sprite.Create(ulsTex, new Rect(0, 0, ulsTex.width, ulsTex.height), new Vector2(0.5f, 0.5f));
                Image ulsImg = UiFactory.Image("UlsLogo", logosGo.transform, ulsSprite, themeBlue);
                ulsImg.rectTransform.sizeDelta = new Vector2(120f, 120f);
                LayoutElement ulsLayout = ulsImg.gameObject.AddComponent<LayoutElement>();
                ulsLayout.preferredWidth = 120f;
                ulsLayout.preferredHeight = 120f;
                ulsLayout.flexibleWidth = 1f;
            }

            // Load LIITEC Logo
            Texture2D liitecTex = Resources.Load<Texture2D>("AppLogo/logo-liitec");
            if (liitecTex != null)
            {
                Sprite liitecSprite = Sprite.Create(liitecTex, new Rect(0, 0, liitecTex.width, liitecTex.height), new Vector2(0.5f, 0.5f));
                Image liitecImg = UiFactory.Image("LiitecLogo", logosGo.transform, liitecSprite, Color.white);
                liitecImg.rectTransform.sizeDelta = new Vector2(213f, 120f); // Keep aspect ratio (213:120 is roughly 16:9)
                LayoutElement liitecLayout = liitecImg.gameObject.AddComponent<LayoutElement>();
                liitecLayout.preferredWidth = 190f;
                liitecLayout.preferredHeight = 120f;
                liitecLayout.flexibleWidth = 1f;
            }

            // Load IFPR Parana Logo
            Texture2D ifprTex = Resources.Load<Texture2D>("AppLogo/logo-ifpr-parana");
            if (ifprTex != null)
            {
                Sprite ifprSprite = Sprite.Create(ifprTex, new Rect(0, 0, ifprTex.width, ifprTex.height), new Vector2(0.5f, 0.5f));
                Image ifprImg = UiFactory.Image("IfprParanaLogo", logosGo.transform, ifprSprite, Color.white);
                ifprImg.preserveAspect = false;
                ifprImg.rectTransform.sizeDelta = new Vector2(140f, 125f);
                LayoutElement ifprLayout = ifprImg.gameObject.AddComponent<LayoutElement>();
                ifprLayout.preferredWidth = 140f;
                ifprLayout.preferredHeight = 125f;
                ifprLayout.flexibleWidth = 1f;
            }

            // Load Projeto Vida Microscopica Logo
            Texture2D vidaTex = Resources.Load<Texture2D>("AppLogo/logo-vida-microscopica");
            if (vidaTex != null)
            {
                Sprite vidaSprite = Sprite.Create(vidaTex, new Rect(0, 0, vidaTex.width, vidaTex.height), new Vector2(0.5f, 0.5f));
                Image vidaImg = UiFactory.Image("VidaMicroscopicaLogo", logosGo.transform, vidaSprite, Color.white);
                vidaImg.rectTransform.sizeDelta = new Vector2(140f, 140f);
                LayoutElement vidaLayout = vidaImg.gameObject.AddComponent<LayoutElement>();
                vidaLayout.preferredWidth = 140f;
                vidaLayout.preferredHeight = 125f;
                vidaLayout.flexibleWidth = 1f;
            }

            scroll.viewport = viewportRect;
            scroll.content = contentRect;
            StartCoroutine(ResizeCreditsPanelToContent(subRect, viewportRect, scrollbarRect, contentRect, scroll, subCg));
        }

        private IEnumerator ResizeCreditsPanelToContent(RectTransform panelRect, RectTransform viewportRect, RectTransform scrollbarRect, RectTransform contentRect, ScrollRect scroll, CanvasGroup panelCanvasGroup)
        {
            yield return null;
            Canvas.ForceUpdateCanvases();

            RectTransform parentRect = panelRect.parent as RectTransform;
            float availableWidth = parentRect != null ? parentRect.rect.width : 1080f;
            float availableHeight = parentRect != null ? parentRect.rect.height : 1920f;
            float maxPanelWidth = Mathf.Min(900f, availableWidth * 0.92f);
            float minPanelWidth = Mathf.Min(620f, maxPanelWidth);
            float panelWidth = Mathf.Clamp(availableWidth * 0.76f, minPanelWidth, maxPanelWidth);
            float maxPanelHeight = Mathf.Max(420f, availableHeight * 0.84f);
            const float panelVerticalChrome = 180f;

            panelRect.sizeDelta = new Vector2(panelWidth, maxPanelHeight);
            Canvas.ForceUpdateCanvases();
            LayoutRebuilder.ForceRebuildLayoutImmediate(contentRect);

            float contentHeight = LayoutUtility.GetPreferredHeight(contentRect);
            float desiredPanelHeight = Mathf.Clamp(contentHeight + panelVerticalChrome, 420f, maxPanelHeight);
            panelRect.sizeDelta = new Vector2(panelWidth, desiredPanelHeight);

            Canvas.ForceUpdateCanvases();
            LayoutRebuilder.ForceRebuildLayoutImmediate(contentRect);

            float viewportHeight = Mathf.Max(0f, desiredPanelHeight - panelVerticalChrome);
            bool needsScroll = contentHeight > viewportHeight + 8f;
            scroll.vertical = needsScroll;
            scroll.verticalNormalizedPosition = 1f;
            if (scrollbarRect != null)
            {
                scrollbarRect.gameObject.SetActive(needsScroll);
            }

            if (panelCanvasGroup != null)
            {
                panelCanvasGroup.alpha = 1f;
            }
        }

        private string BuildCreditsText(MicroverseLanguage language)
        {
            if (language == MicroverseLanguage.Spanish)
            {
                return "Obra propiedad intelectual de la Universidad de La Serena.\n\n" +
                       "Desarrollado por LIITEC-ULS (Laboratorio de Investigaci\u00f3n e Innovaci\u00f3n Tecnol\u00f3gica para la Educaci\u00f3n en Ciencias), Universidad de La Serena, Chile.\n\n" +
                       "liitec@userena.cl\n\n" +
                       "<b><color=#046AAD>CR\u00c9DITOS</color></b>\n\n" +
                       "<b><color=#046AAD>VALIDACI\u00d3N DE CONTENIDO</color></b>\n" +
                       "Dra. Cassia Fernanda Yano (3)\n" +
                       "Francisco L\u00f3pez Cort\u00e9s (1, 2)\n\n" +
                       "<b><color=#046AAD>EQUIPO DE DESARROLLO</color></b>\n" +
                       "Brandon Mu\u00f1oz Bugue\u00f1o (2)\n" +
                       "Cristhian Montenegro G\u00e1lvez (2)\n" +
                       "Tom\u00e1s Carvajal Rojas (1, 2)\n\n" +
                       "<b><color=#046AAD>MODELADO Y VALIDACI\u00d3N 3D</color></b>\n" +
                       "Isabella Chueiri de Almeida (3) - Modeladora 3D\n" +
                       "Valentina Basulto Alcayaga (2) - Validaci\u00f3n de modelos 3D\n\n" +
                       "<b><color=#046AAD>AFILIACIONES</color></b>\n" +
                       "1. Laboratorio de Investigaci\u00f3n e Innovaci\u00f3n Tecnol\u00f3gica para la Educaci\u00f3n en Ciencias\n" +
                       "2. Universidad de La Serena\n" +
                       "3. Instituto Federal de Paran\u00e1, Brasil";
            }

            if (language == MicroverseLanguage.Portuguese)
            {
                return "Obra de propriedade intelectual da Universidade de La Serena.\n\n" +
                       "Desenvolvido por LIITEC-ULS (Laborat\u00f3rio de Investiga\u00e7\u00e3o e Inova\u00e7\u00e3o Tecnol\u00f3gica para a Educa\u00e7\u00e3o em Ci\u00eancias), Universidade de La Serena, Chile.\n\n" +
                       "liitec@userena.cl\n\n" +
                       "<b><color=#046AAD>CR\u00c9DITOS</color></b>\n\n" +
                       "<b><color=#046AAD>VALIDA\u00c7\u00c3O DE CONTE\u00daDO</color></b>\n" +
                       "Dra. Cassia Fernanda Yano (3)\n" +
                       "Francisco L\u00f3pez Cort\u00e9s (1, 2)\n\n" +
                       "<b><color=#046AAD>EQUIPE DE DESENVOLVIMENTO</color></b>\n" +
                       "Brandon Mu\u00f1oz Bugue\u00f1o (2)\n" +
                       "Cristhian Montenegro G\u00e1lvez (2)\n" +
                       "Tom\u00e1s Carvajal Rojas (1, 2)\n\n" +
                       "<b><color=#046AAD>MODELAGEM E VALIDA\u00c7\u00c3O 3D</color></b>\n" +
                       "Isabella Chueiri de Almeida (3) - Modeladora 3D\n" +
                       "Valentina Basulto Alcayaga (2) - Valida\u00e7\u00e3o de modelos 3D\n\n" +
                       "<b><color=#046AAD>AFILIA\u00c7\u00d5ES</color></b>\n" +
                       "1. Laboratorio de Investigaci\u00f3n e Innovaci\u00f3n Tecnol\u00f3gica para la Educaci\u00f3n en Ciencias\n" +
                       "2. Universidade de La Serena\n" +
                       "3. Instituto Federal do Paran\u00e1, Brasil";
            }

            return "Work intellectual property of the University of La Serena.\n\n" +
                   "Developed by LIITEC-ULS (Research and Technological Innovation Laboratory for Science Education), University of La Serena, Chile.\n\n" +
                   "liitec@userena.cl\n\n" +
                   "<b><color=#046AAD>CREDITS</color></b>\n\n" +
                   "<b><color=#046AAD>CONTENT VALIDATION</color></b>\n" +
                   "Dr. Cassia Fernanda Yano (3)\n" +
                   "Francisco L\u00f3pez Cort\u00e9s (1, 2)\n\n" +
                   "<b><color=#046AAD>DEVELOPMENT TEAM</color></b>\n" +
                   "Brandon Mu\u00f1oz Bugue\u00f1o (2)\n" +
                   "Cristhian Montenegro G\u00e1lvez (2)\n" +
                   "Tom\u00e1s Carvajal Rojas (1, 2)\n\n" +
                   "<b><color=#046AAD>3D MODELING AND VALIDATION</color></b>\n" +
                   "Isabella Chueiri de Almeida (3) - 3D Modeler\n" +
                   "Valentina Basulto Alcayaga (2) - 3D model validation\n\n" +
                   "<b><color=#046AAD>AFFILIATIONS</color></b>\n" +
                   "1. Research and Technological Innovation Laboratory for Science Education\n" +
                   "2. University of La Serena\n" +
                   "3. Federal Institute of Paran\u00e1, Brazil";
        }

        private void BuildCanvas()
        {
            if (Camera.main != null)
            {
                Camera.main.backgroundColor = MicroverseTheme.Background;
            }

            mainCanvasGo = new GameObject("MicroverseCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            mainCanvasGo.transform.SetParent(transform, false);

            Canvas canvas = mainCanvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 10;

            CanvasScaler scaler = mainCanvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1080f, 1920f);
            scaler.matchWidthOrHeight = 0.55f;

            RectTransform canvasRect = mainCanvasGo.GetComponent<RectTransform>();
            UiFactory.Stretch(canvasRect);

            Image background = UiFactory.Image("Background", mainCanvasGo.transform, BiologyVisualFactory.CreateBackground(), Color.white);
            UiFactory.Stretch(background.rectTransform);
            background.type = Image.Type.Simple;
            background.preserveAspect = false;

            GameObject safeFrame = UiFactory.Panel("AppFrame", mainCanvasGo.transform, new Color(0.01f, 0.03f, 0.08f, 0.62f), 30);
            RectTransform frameRect = safeFrame.GetComponent<RectTransform>();
            frameRect.anchorMin = Vector2.zero;
            frameRect.anchorMax = Vector2.one;
            frameRect.offsetMin = new Vector2(24f, 26f);
            frameRect.offsetMax = new Vector2(-24f, -26f);

            GameObject screenRootGo = new GameObject("ScreenRoot", typeof(RectTransform));
            screenRootGo.transform.SetParent(mainCanvasGo.transform, false);
            screenRoot = screenRootGo.GetComponent<RectTransform>();
            UiFactory.Stretch(screenRoot);

            navigationBar = new BottomNavigationBar(mainCanvasGo.transform, HandleNavigation, GetUiText);
            navigationBar.SetSelected("visualization");
            homeButton = CreateHomeButton(mainCanvasGo.transform);
            SetHomeButtonVisible(false);
        }

        private Button CreateHomeButton(Transform parent)
        {
            GameObject buttonGo = new GameObject("HomeButton", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
            buttonGo.transform.SetParent(parent, false);

            RectTransform rect = buttonGo.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(1f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(1f, 1f);
            rect.anchoredPosition = new Vector2(-54f, -54f);
            rect.sizeDelta = new Vector2(88f, 88f);

            Image background = buttonGo.GetComponent<Image>();
            background.sprite = RoundedSpriteFactory.RoundedRectBorder(MicroverseTheme.Cyan, new Color(0.01f, 0.04f, 0.10f, 0.96f), 3f, 26, 88, 88);
            background.type = Image.Type.Simple;

            Button button = buttonGo.GetComponent<Button>();
            button.targetGraphic = background;
            button.colors = UiFactory.ButtonColors(background.color);
            button.onClick.AddListener(ShowStartScreen);

            Image icon = UiFactory.Image("Icon", buttonGo.transform, CreateHomeIconSprite(MicroverseTheme.Text), MicroverseTheme.Text);
            RectTransform iconRect = icon.rectTransform;
            iconRect.anchorMin = new Vector2(0.5f, 0.5f);
            iconRect.anchorMax = new Vector2(0.5f, 0.5f);
            iconRect.pivot = new Vector2(0.5f, 0.5f);
            iconRect.anchoredPosition = Vector2.zero;
            iconRect.sizeDelta = new Vector2(52f, 52f);

            return button;
        }

        private void SetHomeButtonVisible(bool visible)
        {
            if (homeButton != null)
            {
                homeButton.gameObject.SetActive(visible);
            }
        }

        private static Sprite CreateHomeIconSprite(Color color)
        {
            const int size = 96;
            Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
            texture.wrapMode = TextureWrapMode.Clamp;

            Color clear = new Color(0f, 0f, 0f, 0f);
            Color[] pixels = new Color[size * size];
            for (int i = 0; i < pixels.Length; i++)
            {
                pixels[i] = clear;
            }
            texture.SetPixels(pixels);

            DrawLine(texture, new Vector2(18f, 52f), new Vector2(48f, 78f), color, 8);
            DrawLine(texture, new Vector2(48f, 78f), new Vector2(78f, 52f), color, 8);
            DrawLine(texture, new Vector2(27f, 50f), new Vector2(27f, 17f), color, 8);
            DrawLine(texture, new Vector2(69f, 50f), new Vector2(69f, 17f), color, 8);
            DrawLine(texture, new Vector2(27f, 17f), new Vector2(69f, 17f), color, 8);
            DrawLine(texture, new Vector2(39f, 17f), new Vector2(39f, 35f), color, 7);
            DrawLine(texture, new Vector2(57f, 17f), new Vector2(57f, 35f), color, 7);
            DrawLine(texture, new Vector2(39f, 35f), new Vector2(57f, 35f), color, 7);

            texture.Apply();
            return Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
        }

        private static void DrawLine(Texture2D texture, Vector2 start, Vector2 end, Color color, int thickness)
        {
            int steps = Mathf.CeilToInt(Vector2.Distance(start, end) * 2f);
            for (int i = 0; i <= steps; i++)
            {
                Vector2 point = Vector2.Lerp(start, end, steps == 0 ? 0f : i / (float)steps);
                DrawCircle(texture, Mathf.RoundToInt(point.x), Mathf.RoundToInt(point.y), thickness, color);
            }
        }

        private static void DrawCircle(Texture2D texture, int centerX, int centerY, int radius, Color color)
        {
            for (int y = -radius; y <= radius; y++)
            {
                for (int x = -radius; x <= radius; x++)
                {
                    if (x * x + y * y > radius * radius)
                    {
                        continue;
                    }

                    int px = centerX + x;
                    int py = centerY + y;
                    if (px >= 0 && px < texture.width && py >= 0 && py < texture.height)
                    {
                        texture.SetPixel(px, py, color);
                    }
                }
            }
        }

        private void HandleNavigation(string tab)
        {
            if (tab == "home")
            {
                ShowStartScreen();
                return;
            }

            if (tab == "visualization")
            {
                EnsureCatalogLoaded(() => ShowHome(HomeScreenView.CatalogMode.Ar, "visualization"));
                return;
            }

            if (tab == "library")
            {
                EnsureCatalogLoaded(() => ShowHome(HomeScreenView.CatalogMode.Library, "library"));
                return;
            }

            if (tab == "favorites")
            {
                EnsureCatalogLoaded(() => ShowHome(HomeScreenView.CatalogMode.Favorites, "favorites"));
                return;
            }

            activeTab = tab;
            if (tab == "categories")
            {
                EnsureCatalogLoaded(ShowCategories);
                return;
            }

            if (tab == "scan")
            {
                return;
            }

            if (tab == "profile")
            {
                ShowCredits();
                return;
            }

            ShowPlaceholder(tab);
        }

        private void ShowHome()
        {
            ShowHome(HomeScreenView.CatalogMode.Ar, "visualization");
        }

        private void ShowHome(HomeScreenView.CatalogMode mode, string selectedTab)
        {
            activeTab = selectedTab;
            ClearScreen();
            SetHomeButtonVisible(true);
            HomeScreenView home = new HomeScreenView(screenRoot, models, catalogService.GetCategories(), language, HandleModelSelected, CycleLanguage, GetUiText, mode);
            activeScreen = home.Root;
            if (navigationBar != null && navigationBar.Root != null)
            {
                navigationBar.Root.SetActive(true);
                navigationBar.RefreshLabels();
                navigationBar.SetSelected(selectedTab);
            }
        }

        private void ShowCategories()
        {
            activeTab = "categories";
            ClearScreen();
            SetHomeButtonVisible(true);
            CategoriesScreenView categoriesView = new CategoriesScreenView(screenRoot, models, catalogService.GetCategories(), language, HandleModelSelected, GetUiText);
            activeScreen = categoriesView.Root;
            if (navigationBar != null && navigationBar.Root != null)
            {
                navigationBar.Root.SetActive(true);
                navigationBar.RefreshLabels();
                navigationBar.SetSelected("categories");
            }
        }

        private void ShowDetail(BiologicalModel model)
        {
            selectedModel = model;
            activeTab = "scan";
            ClearScreen();
            SetHomeButtonVisible(true);
            DetailScreenView detail = new DetailScreenView(screenRoot, models, model, language, ShowHome, EnterARMode, GetUiText);
            activeScreen = detail.Root;
            if (navigationBar != null && navigationBar.Root != null)
            {
                navigationBar.Root.SetActive(true);
                navigationBar.RefreshLabels();
                navigationBar.SetSelected("scan");
            }
        }

        private void HandleModelSelected(BiologicalModel model)
        {
            if (model == null)
            {
                return;
            }

            selectedModel = model;
            EnterARMode(model);
        }

        private void ShowPlaceholder(string tab)
        {
            ClearScreen();
            SetHomeButtonVisible(true);
            GameObject root = new GameObject("Placeholder-" + tab, typeof(RectTransform));
            root.transform.SetParent(screenRoot, false);
            UiFactory.Stretch(root.GetComponent<RectTransform>());
            activeScreen = root;

            string title = PlaceholderTitle(tab);
            string body = PlaceholderBody(tab);

            GameObject card = UiFactory.Panel("Content", root.transform, MicroverseTheme.Panel, 28);
            RectTransform cardRect = card.GetComponent<RectTransform>();
            cardRect.anchorMin = new Vector2(0.08f, 0.28f);
            cardRect.anchorMax = new Vector2(0.92f, 0.72f);
            cardRect.offsetMin = Vector2.zero;
            cardRect.offsetMax = Vector2.zero;

            TextMeshProUGUI titleText = UiFactory.Text("Title", card.transform, title, 42, FontStyles.Bold, MicroverseTheme.Text, TextAlignmentOptions.Center);
            RectTransform titleRect = titleText.rectTransform;
            titleRect.anchorMin = new Vector2(0f, 1f);
            titleRect.anchorMax = new Vector2(1f, 1f);
            titleRect.offsetMin = new Vector2(44f, -148f);
            titleRect.offsetMax = new Vector2(-44f, -54f);

            TextMeshProUGUI bodyText = UiFactory.Text("Body", card.transform, body, 25, FontStyles.Normal, MicroverseTheme.MutedText, TextAlignmentOptions.Center);
            RectTransform bodyRect = bodyText.rectTransform;
            bodyRect.anchorMin = new Vector2(0f, 0f);
            bodyRect.anchorMax = new Vector2(1f, 1f);
            bodyRect.offsetMin = new Vector2(56f, 86f);
            bodyRect.offsetMax = new Vector2(-56f, -170f);

            navigationBar.RefreshLabels();
        }

        private void ShowCredits()
        {
            activeTab = "profile";
            ClearScreen();
            SetHomeButtonVisible(true);
            GameObject root = new GameObject("CreditsScreen", typeof(RectTransform));
            root.transform.SetParent(screenRoot, false);
            UiFactory.Stretch(root.GetComponent<RectTransform>());
            activeScreen = root;

            TextMeshProUGUI title = UiFactory.Text("CreditsTitle", root.transform, GetUiText("placeholder.profile.title"), 44, FontStyles.Bold, MicroverseTheme.Text, TextAlignmentOptions.Center);
            RectTransform titleRect = title.rectTransform;
            titleRect.anchorMin = new Vector2(0f, 1f);
            titleRect.anchorMax = new Vector2(1f, 1f);
            titleRect.offsetMin = new Vector2(56f, -185f);
            titleRect.offsetMax = new Vector2(-56f, -105f);

            AddCreditSection(root.transform, "DevelopersPanel", GetUiText("credits.developers"), "Cristhian Montenegro\nBrandon Muñoz", new Vector2(0.08f, 0.61f), new Vector2(0.92f, 0.78f), MicroverseTheme.Cyan);
            AddCreditSection(root.transform, "AcademicPanel", GetUiText("credits.academic_collaboration"), "Dra. Cassia Yano", new Vector2(0.08f, 0.42f), new Vector2(0.92f, 0.57f), new Color(0.54f, 0.82f, 1f));
            AddCreditSection(root.transform, "InstitutionsPanel", GetUiText("credits.institutions"), "ULS\nLIITEC", new Vector2(0.08f, 0.20f), new Vector2(0.92f, 0.38f), new Color(0.90f, 0.74f, 0.22f));

            if (navigationBar != null && navigationBar.Root != null)
            {
                navigationBar.Root.SetActive(true);
                navigationBar.RefreshLabels();
                navigationBar.SetSelected("profile");
            }
        }

        private void AddCreditSection(Transform parent, string name, string heading, string content, Vector2 anchorMin, Vector2 anchorMax, Color accent)
        {
            GameObject panel = UiFactory.Panel(name, parent, new Color(0.02f, 0.06f, 0.14f, 0.96f), 24);
            RectTransform panelRect = panel.GetComponent<RectTransform>();
            panelRect.anchorMin = anchorMin;
            panelRect.anchorMax = anchorMax;
            panelRect.offsetMin = Vector2.zero;
            panelRect.offsetMax = Vector2.zero;

            GameObject accentBar = UiFactory.Panel("Accent", panel.transform, accent, 8);
            RectTransform accentRect = accentBar.GetComponent<RectTransform>();
            accentRect.anchorMin = new Vector2(0f, 0f);
            accentRect.anchorMax = new Vector2(0f, 1f);
            accentRect.offsetMin = new Vector2(0f, 0f);
            accentRect.offsetMax = new Vector2(10f, 0f);

            TextMeshProUGUI label = UiFactory.Text("Heading", panel.transform, heading, 23, FontStyles.Bold, accent, TextAlignmentOptions.Left);
            label.enableAutoSizing = true;
            label.fontSizeMax = 23;
            label.fontSizeMin = 14;
            RectTransform labelRect = label.rectTransform;
            labelRect.anchorMin = new Vector2(0f, 1f);
            labelRect.anchorMax = new Vector2(1f, 1f);
            labelRect.offsetMin = new Vector2(34f, -58f);
            labelRect.offsetMax = new Vector2(-34f, -16f);

            TextMeshProUGUI names = UiFactory.Text("Content", panel.transform, content, 29, FontStyles.Bold, MicroverseTheme.Text, TextAlignmentOptions.Left);
            names.enableAutoSizing = true;
            names.fontSizeMax = 29;
            names.fontSizeMin = 16;
            RectTransform namesRect = names.rectTransform;
            namesRect.anchorMin = new Vector2(0f, 0f);
            namesRect.anchorMax = new Vector2(1f, 1f);
            namesRect.offsetMin = new Vector2(34f, 18f);
            namesRect.offsetMax = new Vector2(-34f, -62f);
        }

        private void CycleLanguage()
        {
            switch (language)
            {
                case MicroverseLanguage.Spanish:
                    language = MicroverseLanguage.English;
                    break;
                case MicroverseLanguage.English:
                    language = MicroverseLanguage.Portuguese;
                    break;
                default:
                    language = MicroverseLanguage.Spanish;
                    break;
            }

            if (activeTab == "scan" && selectedModel != null)
            {
                ShowDetail(selectedModel);
            }
            else if (IsCatalogTab(activeTab))
            {
                ShowCatalogTab(activeTab);
            }
            else if (activeTab == "profile")
            {
                ShowCredits();
            }
            else
            {
                ShowPlaceholder(activeTab);
            }

            TranslateLanguageIfNeeded(language);
        }

        private void TranslateLanguageIfNeeded(MicroverseLanguage targetLanguage, Action onComplete = null, bool refreshAfterSuccess = true)
        {
            if (targetLanguage == SourceLanguage ||
                translatedLanguages.Contains(targetLanguage) ||
                pendingTranslationLanguages.Contains(targetLanguage))
            {
                onComplete?.Invoke();
                return;
            }

            if (translationService == null || !translationService.IsAutomaticTranslationAvailable)
            {
                onComplete?.Invoke();
                return;
            }

            if (!AreTranslationModelsPrepared())
            {
                onComplete?.Invoke();
                return;
            }

            if (models == null)
            {
                onComplete?.Invoke();
                return;
            }

            pendingTranslationLanguages.Add(targetLanguage);
            List<TranslationRequest> requests = new List<TranslationRequest>();
            List<Action<string>> applyTranslatedText = new List<Action<string>>();
            string source = SourceLanguage.ToLanguageCode();
            string target = targetLanguage.ToLanguageCode();

            foreach (BiologicalModel model in models)
            {
                AddTranslationRequest(model.Name, targetLanguage, source, target, requests, applyTranslatedText);
                AddTranslationRequest(model.Subtitle, targetLanguage, source, target, requests, applyTranslatedText);
                AddTranslationRequest(model.Category, targetLanguage, source, target, requests, applyTranslatedText);
                AddTranslationRequest(model.Description, targetLanguage, source, target, requests, applyTranslatedText);
            }

            translationService.TranslateBatch(
                requests,
                translations =>
                {
                    for (int i = 0; i < translations.Count; i++)
                    {
                        applyTranslatedText[i](translations[i]);
                    }

                    pendingTranslationLanguages.Remove(targetLanguage);
                    translatedLanguages.Add(targetLanguage);
                    if (refreshAfterSuccess && language == targetLanguage)
                    {
                        RefreshCurrentScreen();
                    }

                    onComplete?.Invoke();
                },
                error =>
                {
                    pendingTranslationLanguages.Remove(targetLanguage);
                    Debug.LogWarning("Automatic translation unavailable. Keeping local text. " + error);
                    onComplete?.Invoke();
                });
        }

        private void AddTranslationRequest(
            LocalizedText text,
            MicroverseLanguage targetLanguage,
            string source,
            string target,
            List<TranslationRequest> requests,
            List<Action<string>> applyTranslatedText)
        {
            if (text == null)
            {
                return;
            }

            string sourceText = text.GetSource(SourceLanguage);
            if (string.IsNullOrWhiteSpace(sourceText))
            {
                return;
            }

            string currentTargetText = text.Get(targetLanguage);
            if (!string.IsNullOrWhiteSpace(currentTargetText) &&
                !string.Equals(currentTargetText, sourceText, StringComparison.Ordinal))
            {
                return;
            }

            requests.Add(new TranslationRequest(sourceText, source, target));
            applyTranslatedText.Add(translated => text.Set(targetLanguage, translated));
        }

        private void RefreshCurrentScreen()
        {
            navigationBar.RefreshLabels();

            if (activeTab == "scan" && selectedModel != null)
            {
                ShowDetail(selectedModel);
            }
            else if (IsCatalogTab(activeTab))
            {
                ShowCatalogTab(activeTab);
            }
            else if (activeTab == "profile")
            {
                ShowCredits();
            }
            else
            {
                ShowPlaceholder(activeTab);
            }
        }

        private bool IsCatalogTab(string tab)
        {
            return tab == "visualization" || tab == "library" || tab == "favorites";
        }

        private void ShowCatalogTab(string tab)
        {
            switch (tab)
            {
                case "library":
                    ShowHome(HomeScreenView.CatalogMode.Library, "library");
                    break;
                case "favorites":
                    ShowHome(HomeScreenView.CatalogMode.Favorites, "favorites");
                    break;
                default:
                    ShowHome(HomeScreenView.CatalogMode.Ar, "visualization");
                    break;
            }
        }

        private string GetUiText(string key)
        {
            return uiTextCatalog.Get(key, language);
        }

        private void ClearScreen()
        {
            if (activeScreen != null)
            {
                Destroy(activeScreen);
            }
        }

        private string PlaceholderTitle(string tab)
        {
            if (tab == "categories")
            {
                return GetUiText("placeholder.categories.title");
            }

            if (tab == "learn")
            {
                return GetUiText("placeholder.learn.title");
            }

            if (tab == "profile")
            {
                return GetUiText("placeholder.profile.title");
            }

            return GetUiText("placeholder.ar.title");
        }

        private string PlaceholderBody(string tab)
        {
            if (tab == "categories")
            {
                return GetUiText("placeholder.categories.body");
            }

            if (tab == "learn")
            {
                return GetUiText("placeholder.learn.body");
            }

            if (tab == "profile")
            {
                return GetUiText("placeholder.profile.body");
            }

            return GetUiText("placeholder.ar.body");
        }

        private void EnterARMode(BiologicalModel model)
        {
            if (!arSafetyWarningShownThisSession)
            {
                arSafetyWarningShownThisSession = true;
                ShowARSafetyWarning(model);
                return;
            }

            // 1. Hide the main app UI and navigation bar
            if (screenRoot != null) screenRoot.gameObject.SetActive(false);
            if (navigationBar != null && navigationBar.Root != null) navigationBar.Root.SetActive(false);
            SetHomeButtonVisible(false);
            if (mainCanvasGo != null) mainCanvasGo.SetActive(false);

            // 2. Configure Main Camera
            if (Camera.main != null)
            {
                originalCameraBgColor = Camera.main.backgroundColor;
                originalCameraClearFlags = Camera.main.clearFlags;
                
                Camera.main.clearFlags = CameraClearFlags.Color;
                Camera.main.backgroundColor = Color.black;
            }

            // 3. Create AR Background Canvas (for WebCamTexture)
            arBackgroundCanvas = new GameObject("ARBackgroundCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            Canvas bgCanvas = arBackgroundCanvas.GetComponent<Canvas>();
            bgCanvas.renderMode = RenderMode.ScreenSpaceCamera;
            bgCanvas.worldCamera = Camera.main;
            bgCanvas.planeDistance = 15f;
            bgCanvas.sortingOrder = -1;

            CanvasScaler bgScaler = arBackgroundCanvas.GetComponent<CanvasScaler>();
            bgScaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            bgScaler.referenceResolution = new Vector2(1080f, 1920f);
            bgScaler.matchWidthOrHeight = 0.55f;

            GameObject rawImageGo = new GameObject("CameraFeed", typeof(RectTransform), typeof(CanvasRenderer), typeof(RawImage));
            rawImageGo.transform.SetParent(arBackgroundCanvas.transform, false);
            RawImage rawImage = rawImageGo.GetComponent<RawImage>();
            UiFactory.Stretch(rawImage.rectTransform);
            
            rawImageGo.AddComponent<WebCamCameraBackground>();

            // 4. Create 3D Cell Model
            arModelInstance = LoadRealOrProcedural3DModel(model);
            if (Camera.main != null)
            {
                arModelInstance.transform.position = Camera.main.transform.position + Camera.main.transform.forward * 4f;
                arModelInstance.transform.LookAt(Camera.main.transform);
                arModelInstance.transform.Rotate(0f, 180f, 0f);
            }
            else
            {
                arModelInstance.transform.position = new Vector3(0f, 0f, 4f);
            }

            arModelInstance.AddComponent<ModelManipulator>();

            // 5. Create Directional Light for 3D Shading
            arLight = new GameObject("ARDirectionalLight", typeof(Light));
            Light light = arLight.GetComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.3f;
            light.color = new Color(0.95f, 0.98f, 1f);
            arLight.transform.rotation = Quaternion.Euler(45f, -30f, 0f);

            // 6. Create AROverlayCanvas
            arOverlayCanvas = new GameObject("AROverlayCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            Canvas overlayCanvas = arOverlayCanvas.GetComponent<Canvas>();
            overlayCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            overlayCanvas.sortingOrder = 20;

            CanvasScaler overlayScaler = arOverlayCanvas.GetComponent<CanvasScaler>();
            overlayScaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            overlayScaler.referenceResolution = new Vector2(1080f, 1920f);
            overlayScaler.matchWidthOrHeight = 0.55f;

            GameObject safeFrame = UiFactory.Panel("ARFrame", arOverlayCanvas.transform, new Color(0.01f, 0.03f, 0.08f, 0.4f), 30);
            RectTransform frameRect = safeFrame.GetComponent<RectTransform>();
            frameRect.anchorMin = Vector2.zero;
            frameRect.anchorMax = Vector2.one;
            frameRect.offsetMin = new Vector2(24f, 26f);
            frameRect.offsetMax = new Vector2(-24f, -26f);

            string backLabel = "<";
            Button backButton = UiFactory.Button("ARBackButton", safeFrame.transform, backLabel, ExitARMode, new Color(0.05f, 0.12f, 0.28f, 0.85f), MicroverseTheme.Text, 25);
            RectTransform backRect = backButton.GetComponent<RectTransform>();
            backRect.anchorMin = new Vector2(0f, 1f);
            backRect.anchorMax = new Vector2(0f, 1f);
            backRect.pivot = new Vector2(0f, 1f);
            backRect.anchoredPosition = new Vector2(38f, -38f);
            backRect.sizeDelta = new Vector2(75f, 75f);

            string instruction = GetUiText("ar.instruction_model");

            GameObject helpPanel = UiFactory.Panel("ARHelpPanel", safeFrame.transform, new Color(0.02f, 0.06f, 0.14f, 0.92f), 20);
            RectTransform helpPanelRect = helpPanel.GetComponent<RectTransform>();
            helpPanelRect.anchorMin = new Vector2(1f, 1f);
            helpPanelRect.anchorMax = new Vector2(1f, 1f);
            helpPanelRect.pivot = new Vector2(1f, 1f);
            helpPanelRect.anchoredPosition = new Vector2(-38f, -126f);
            helpPanelRect.sizeDelta = new Vector2(500f, 130f);

            TextMeshProUGUI instructionText = UiFactory.Text("ARInstructions", helpPanel.transform, instruction, 22, FontStyles.Normal, MicroverseTheme.Text, TextAlignmentOptions.Center);
            RectTransform instructionRect = instructionText.rectTransform;
            instructionText.enableAutoSizing = true;
            instructionText.fontSizeMax = 22;
            instructionText.fontSizeMin = 14;
            UiFactory.Stretch(instructionRect, 24f, 16f);
            helpPanel.SetActive(false);

            Button helpButton = UiFactory.Button("ARHelpButton", safeFrame.transform, "!", () => helpPanel.SetActive(!helpPanel.activeSelf), new Color(0.05f, 0.12f, 0.28f, 0.85f), MicroverseTheme.Cyan, 34);
            RectTransform helpRect = helpButton.GetComponent<RectTransform>();
            helpRect.anchorMin = new Vector2(1f, 1f);
            helpRect.anchorMax = new Vector2(1f, 1f);
            helpRect.pivot = new Vector2(1f, 1f);
            helpRect.anchoredPosition = new Vector2(-38f, -38f);
            helpRect.sizeDelta = new Vector2(75f, 75f);

            GameObject descriptionPanel = UiFactory.Panel("ARDescriptionPanel", safeFrame.transform, new Color(0.02f, 0.06f, 0.14f, 0.86f), 22);
            RectTransform descriptionPanelRect = descriptionPanel.GetComponent<RectTransform>();
            descriptionPanelRect.anchorMin = new Vector2(0f, 0f);
            descriptionPanelRect.anchorMax = new Vector2(1f, 0f);
            descriptionPanelRect.pivot = new Vector2(0.5f, 0f);
            descriptionPanelRect.offsetMin = new Vector2(56f, 42f);
            descriptionPanelRect.offsetMax = new Vector2(-56f, 242f);

            // Add ScrollRect component to enable scrolling
            ScrollRect scroll = descriptionPanel.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;

            // Create Viewport with RectMask2D for clipping text
            GameObject viewport = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D));
            viewport.transform.SetParent(descriptionPanel.transform, false);
            RectTransform viewportRect = viewport.GetComponent<RectTransform>();
            UiFactory.Stretch(viewportRect, 28f, 18f);

            // Create Scrollbar for visual scrolling feedback
            GameObject scrollbarGo = new GameObject("Scrollbar", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Scrollbar));
            scrollbarGo.transform.SetParent(descriptionPanel.transform, false);
            RectTransform scrollbarRect = scrollbarGo.GetComponent<RectTransform>();
            scrollbarRect.anchorMin = new Vector2(1f, 0f);
            scrollbarRect.anchorMax = new Vector2(1f, 1f);
            scrollbarRect.pivot = new Vector2(1f, 0.5f);
            scrollbarRect.anchoredPosition = new Vector2(-12f, 0f);
            scrollbarRect.sizeDelta = new Vector2(8f, -24f);

            Image scrollbarBg = scrollbarGo.GetComponent<Image>();
            scrollbarBg.sprite = RoundedSpriteFactory.RoundedRect(new Color(1f, 1f, 1f, 0.05f), 4);
            scrollbarBg.type = Image.Type.Sliced;

            GameObject slidingArea = new GameObject("SlidingArea", typeof(RectTransform));
            slidingArea.transform.SetParent(scrollbarGo.transform, false);
            UiFactory.Stretch(slidingArea.GetComponent<RectTransform>());

            GameObject handleGo = new GameObject("Handle", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            handleGo.transform.SetParent(slidingArea.transform, false);
            UiFactory.Stretch(handleGo.GetComponent<RectTransform>());

            Image handleImage = handleGo.GetComponent<Image>();
            handleImage.sprite = RoundedSpriteFactory.RoundedRect(MicroverseTheme.Cyan, 4);
            handleImage.type = Image.Type.Sliced;

            Scrollbar scrollbar = scrollbarGo.GetComponent<Scrollbar>();
            scrollbar.direction = Scrollbar.Direction.BottomToTop;
            scrollbar.handleRect = handleGo.GetComponent<RectTransform>();

            scroll.verticalScrollbar = scrollbar;
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            scroll.verticalScrollbarSpacing = 6f;

            // Create Description Text inside the Viewport
            TextMeshProUGUI descriptionText = UiFactory.Text("ARDescription", viewport.transform, model.Description.Get(language), 28, FontStyles.Normal, MicroverseTheme.Text, TextAlignmentOptions.Center);
            RectTransform textRect = descriptionText.rectTransform;
            textRect.anchorMin = new Vector2(0f, 1f);
            textRect.anchorMax = new Vector2(1f, 1f);
            textRect.pivot = new Vector2(0.5f, 1f);
            textRect.anchoredPosition = Vector2.zero;
            textRect.sizeDelta = new Vector2(0f, 0f);

            // Add ContentSizeFitter to dynamically resize text rect based on content length
            ContentSizeFitter fitter = descriptionText.gameObject.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            scroll.viewport = viewportRect;
            scroll.content = textRect;

            TextMeshProUGUI cellLabel = UiFactory.Text("ARCellLabel", safeFrame.transform, model.Name.Get(language), 36, FontStyles.Bold, MicroverseTheme.Cyan, TextAlignmentOptions.Center);
            RectTransform labelRect = cellLabel.rectTransform;
            labelRect.anchorMin = new Vector2(0.5f, 0f);
            labelRect.anchorMax = new Vector2(0.5f, 0f);
            labelRect.pivot = new Vector2(0.5f, 0f);
            labelRect.anchoredPosition = new Vector2(0f, 254f);
            labelRect.sizeDelta = new Vector2(800f, 64f);
        }

        private void ShowARSafetyWarning(BiologicalModel model)
        {
            Transform parent = mainCanvasGo != null ? mainCanvasGo.transform : (activeScreen != null ? activeScreen.transform : transform);
            GameObject modalBg = UiFactory.Panel("ARSafetyWarningModal", parent, new Color(0.01f, 0.03f, 0.08f, 0.88f), 0);
            modalBg.transform.SetAsLastSibling();
            RectTransform bgRect = modalBg.GetComponent<RectTransform>();
            UiFactory.Stretch(bgRect);

            CanvasGroup bgGroup = modalBg.AddComponent<CanvasGroup>();
            bgGroup.blocksRaycasts = true;

            GameObject dialogPanel = UiFactory.Panel("DialogPanel", modalBg.transform, new Color(0.03f, 0.10f, 0.22f, 0.98f), 24);
            RectTransform dialogRect = dialogPanel.GetComponent<RectTransform>();
            dialogRect.anchorMin = new Vector2(0.5f, 0.5f);
            dialogRect.anchorMax = new Vector2(0.5f, 0.5f);
            dialogRect.pivot = new Vector2(0.5f, 0.5f);
            dialogRect.anchoredPosition = Vector2.zero;
            dialogRect.sizeDelta = new Vector2(720f, 420f);

            TextMeshProUGUI titleText = UiFactory.Text("DialogTitle", dialogPanel.transform, GetUiText("ar.safety.title"), 34, FontStyles.Bold, MicroverseTheme.Cyan, TextAlignmentOptions.Center);
            RectTransform titleRect = titleText.rectTransform;
            titleRect.anchorMin = new Vector2(0f, 1f);
            titleRect.anchorMax = new Vector2(1f, 1f);
            titleRect.pivot = new Vector2(0.5f, 1f);
            titleRect.offsetMin = new Vector2(34f, -92f);
            titleRect.offsetMax = new Vector2(-34f, -28f);

            TextMeshProUGUI bodyText = UiFactory.Text("DialogBody", dialogPanel.transform, GetUiText("ar.safety.body"), 25, FontStyles.Normal, MicroverseTheme.Text, TextAlignmentOptions.Center);
            RectTransform bodyRect = bodyText.rectTransform;
            bodyRect.anchorMin = new Vector2(0f, 0f);
            bodyRect.anchorMax = new Vector2(1f, 1f);
            bodyRect.offsetMin = new Vector2(52f, 126f);
            bodyRect.offsetMax = new Vector2(-52f, -116f);
            bodyText.enableAutoSizing = true;
            bodyText.fontSizeMax = 25;
            bodyText.fontSizeMin = 16;

            Button confirmButton = UiFactory.Button("ConfirmButton", dialogPanel.transform, GetUiText("ar.safety.confirm"), () =>
            {
                Destroy(modalBg);
                EnterARMode(model);
            }, new Color(0.0f, 0.42f, 0.68f, 0.96f), MicroverseTheme.Text, 24);
            RectTransform confirmRect = confirmButton.GetComponent<RectTransform>();
            confirmRect.anchorMin = new Vector2(0.5f, 0f);
            confirmRect.anchorMax = new Vector2(0.5f, 0f);
            confirmRect.pivot = new Vector2(0.5f, 0f);
            confirmRect.anchoredPosition = new Vector2(0f, 34f);
            confirmRect.sizeDelta = new Vector2(380f, 74f);
        }

        private void ExitARMode()
        {
            if (arBackgroundCanvas != null)
            {
                Destroy(arBackgroundCanvas);
                arBackgroundCanvas = null;
            }
            if (arOverlayCanvas != null)
            {
                Destroy(arOverlayCanvas);
                arOverlayCanvas = null;
            }
            if (arModelInstance != null)
            {
                Destroy(arModelInstance);
                arModelInstance = null;
            }
            if (arLight != null)
            {
                Destroy(arLight);
                arLight = null;
            }

            if (Camera.main != null)
            {
                Camera.main.backgroundColor = originalCameraBgColor;
                Camera.main.clearFlags = originalCameraClearFlags;
            }

            if (mainCanvasGo != null) mainCanvasGo.SetActive(true);
            if (screenRoot != null) screenRoot.gameObject.SetActive(true);
            if (navigationBar != null && navigationBar.Root != null) navigationBar.Root.SetActive(true);
            SetHomeButtonVisible(true);
        }

        private GameObject CreateProcedural3DCell(BiologicalModel model)
        {
            GameObject cellParent = new GameObject("3DCell_" + model.Id);

            GameObject membrane = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            membrane.name = "Membrane";
            membrane.transform.SetParent(cellParent.transform, false);
            
            if (model.IsElongated)
            {
                membrane.transform.localScale = new Vector3(1.7f, 0.9f, 0.9f);
            }
            else
            {
                membrane.transform.localScale = new Vector3(1.2f, 1.2f, 1.2f);
            }

            Color membraneColor = new Color(model.PrimaryColor.r, model.PrimaryColor.g, model.PrimaryColor.b, 0.35f);
            membrane.GetComponent<Renderer>().material = CreateTransparentMaterial(membraneColor);

            GameObject nucleus = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            nucleus.name = "Nucleus";
            nucleus.transform.SetParent(cellParent.transform, false);
            nucleus.transform.localPosition = Vector3.zero;
            nucleus.transform.localScale = new Vector3(0.38f, 0.38f, 0.38f);

            Color nucleusColor = Color.Lerp(model.SecondaryColor, new Color(0.48f, 0.05f, 0.52f), 0.55f);
            nucleus.GetComponent<Renderer>().material = CreateSolidMaterial(nucleusColor);

            GameObject nucleolus = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            nucleolus.name = "Nucleolus";
            nucleolus.transform.SetParent(nucleus.transform, false);
            nucleolus.transform.localPosition = Vector3.zero;
            nucleolus.transform.localScale = new Vector3(0.45f, 0.45f, 0.45f);
            
            Color nucleolusColor = Color.Lerp(nucleusColor, Color.white, 0.3f);
            nucleolus.GetComponent<Renderer>().material = CreateSolidMaterial(nucleolusColor);

            UnityEngine.Random.InitState(model.VisualSeed);
            int organelleCount = model.IsElongated ? 9 : 14;
            for (int i = 0; i < organelleCount; i++)
            {
                GameObject organelle = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                organelle.name = "Organelle_" + i;
                organelle.transform.SetParent(cellParent.transform, false);

                Vector3 localPos = UnityEngine.Random.insideUnitSphere * 0.72f;
                if (model.IsElongated)
                {
                    localPos.x *= 1.5f;
                    localPos.y *= 0.8f;
                    localPos.z *= 0.8f;
                }

                if (localPos.magnitude < 0.28f)
                {
                    localPos = localPos.normalized * 0.35f;
                }

                organelle.transform.localPosition = localPos;
                
                float organelleScale = UnityEngine.Random.Range(0.12f, 0.22f);
                organelle.transform.localScale = new Vector3(organelleScale, organelleScale, organelleScale);

                Color organelleColor = Color.Lerp(model.SecondaryColor, Color.white, UnityEngine.Random.Range(0.05f, 0.45f));
                organelle.GetComponent<Renderer>().material = CreateSolidMaterial(organelleColor);
            }

            return cellParent;
        }

        private GameObject LoadRealOrProcedural3DModel(BiologicalModel model)
        {
            GameObject holder = new GameObject("3DCell_" + model.Id);

            string localPath;
            ModelDownloadStore.TryGetLocalModelPath(model, out localPath);

            if (TryLoadBundledModelInto(holder, model, localPath))
            {
                return holder;
            }

            string gltfSource = FirstRuntimeGltfSource(localPath, model.ModelFileUrl);
            if (!string.IsNullOrWhiteSpace(gltfSource))
            {
                GameObject fallback = CreateProcedural3DCell(model);
                fallback.name = ProceduralFallbackName;
                fallback.transform.SetParent(holder.transform, false);
                TryReplaceWithGltfModelAsync(holder, gltfSource, model);
                return holder;
            }

            WarnAboutUnsupportedRuntimeFormat(model, localPath);
            Destroy(holder);
            return CreateProcedural3DCell(model);
        }

        private void WarnAboutUnsupportedRuntimeFormat(BiologicalModel model, string localPath)
        {
            string reference = !string.IsNullOrWhiteSpace(localPath)
                ? localPath
                : (model != null ? model.ModelFileUrl : string.Empty);

            if (string.IsNullOrWhiteSpace(reference))
            {
                return;
            }

            string extension = Path.GetExtension(reference.Split('?')[0]).ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(extension))
            {
                return;
            }

            Debug.LogWarning("[AR Model] '" + extension + "' cannot be loaded at runtime; Unity only imports that format in the Editor. "
                + "Upload the model as .glb instead. Source: " + reference);
        }

        private bool TryLoadBundledModelInto(GameObject holder, BiologicalModel model, string localPath)
        {
            List<string> candidates = BuildModelReferenceCandidates(model, localPath);
            for (int i = 0; i < candidates.Count; i++)
            {
                string resourcePath = ResourcePathFromReference(candidates[i]);
                if (string.IsNullOrWhiteSpace(resourcePath))
                {
                    continue;
                }

                GameObject prefab = Resources.Load<GameObject>(resourcePath);
                if (prefab != null)
                {
                    InstantiateAndNormalizeModel(holder, prefab, "BundledModel");
                    Debug.Log("[AR Model] Loaded bundled model from Resources: " + resourcePath);
                    return true;
                }
            }

#if UNITY_EDITOR
            for (int i = 0; i < candidates.Count; i++)
            {
                string assetName = FileNameWithoutExtensionFromReference(candidates[i]);
                if (string.IsNullOrWhiteSpace(assetName))
                {
                    continue;
                }

                string[] guids = UnityEditor.AssetDatabase.FindAssets(assetName + " t:GameObject", new[] { "Assets/Microverse/Models" });
                for (int j = 0; j < guids.Length; j++)
                {
                    string path = UnityEditor.AssetDatabase.GUIDToAssetPath(guids[j]);
                    GameObject prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    if (prefab != null)
                    {
                        InstantiateAndNormalizeModel(holder, prefab, "EditorAssetModel");
                        Debug.Log("[AR Model] Loaded FBX model from Assets: " + path);
                        return true;
                    }
                }
            }
#endif

            return false;
        }

        private List<string> BuildModelReferenceCandidates(BiologicalModel model, string localPath)
        {
            List<string> candidates = new List<string>();
            AddCandidate(candidates, localPath);
            AddCandidate(candidates, model != null ? model.ModelFileUrl : string.Empty);

            string fileName = FileNameFromReference(model != null ? model.ModelFileUrl : string.Empty);
            AddCandidate(candidates, fileName);

            if (!string.IsNullOrWhiteSpace(fileName))
            {
                string withoutExtension = Path.GetFileNameWithoutExtension(fileName);
                AddCandidate(candidates, "Models/" + withoutExtension);
            }

            if (model != null)
            {
                string name = model.Name.Get(MicroverseLanguage.Spanish);
                if (!string.IsNullOrWhiteSpace(name) && name.ToLowerInvariant().Contains("cromossomo"))
                {
                    AddCandidate(candidates, "Models/Cromossomo");
                }

                string url = model.ModelFileUrl != null ? model.ModelFileUrl.ToLowerInvariant() : string.Empty;
                if (url.Contains("cromossomo"))
                {
                    AddCandidate(candidates, "Models/Cromossomo");
                }
            }

            return candidates;
        }

        private void AddCandidate(List<string> candidates, string candidate)
        {
            if (!string.IsNullOrWhiteSpace(candidate) && !candidates.Contains(candidate))
            {
                candidates.Add(candidate);
            }
        }

        private string ResourcePathFromReference(string reference)
        {
            if (string.IsNullOrWhiteSpace(reference))
            {
                return string.Empty;
            }

            if (reference.StartsWith("resource:", StringComparison.OrdinalIgnoreCase))
            {
                return StripExtension(reference.Substring("resource:".Length).Trim());
            }

            string clean = reference.Split('?')[0].Replace('\\', '/');
            string fileName = Path.GetFileName(clean);
            string withoutExtension = Path.GetFileNameWithoutExtension(fileName);

            if (clean.StartsWith("Models/", StringComparison.OrdinalIgnoreCase))
            {
                return StripExtension(clean);
            }

            if (clean.Contains("/Models/"))
            {
                int index = clean.LastIndexOf("/Models/", StringComparison.OrdinalIgnoreCase);
                return StripExtension(clean.Substring(index + 1));
            }

            return string.IsNullOrWhiteSpace(withoutExtension) ? string.Empty : "Models/" + withoutExtension;
        }

        private string StripExtension(string path)
        {
            string extension = Path.GetExtension(path);
            return string.IsNullOrWhiteSpace(extension) ? path : path.Substring(0, path.Length - extension.Length);
        }

        private string FileNameFromReference(string reference)
        {
            if (string.IsNullOrWhiteSpace(reference))
            {
                return string.Empty;
            }

            string clean = reference.Split('?')[0].Replace('\\', '/');
            return Path.GetFileName(clean);
        }

        private string FileNameWithoutExtensionFromReference(string reference)
        {
            string fileName = FileNameFromReference(reference);
            return string.IsNullOrWhiteSpace(fileName) ? StripExtension(reference) : Path.GetFileNameWithoutExtension(fileName);
        }

        private void InstantiateAndNormalizeModel(GameObject holder, GameObject prefab, string instanceName)
        {
            ClearChildren(holder.transform);
            GameObject inst = Instantiate(prefab);
            inst.name = instanceName;
            inst.transform.SetParent(holder.transform, false);
            NormalizeHolderContents(holder);
        }

        private void NormalizeHolderContents(GameObject holder)
        {
            Bounds bounds;
            if (!TryGetHolderLocalBounds(holder, out bounds))
            {
                Debug.LogWarning("[AR Model] Nothing to normalize: the model has no active renderers.");
                return;
            }

            float maxDimension = Mathf.Max(bounds.size.x, Mathf.Max(bounds.size.y, bounds.size.z));
            if (maxDimension <= 0.0001f)
            {
                Debug.LogWarning("[AR Model] Model bounds are degenerate: " + bounds.size.ToString("F5"));
                return;
            }

            float scaleFactor = 2.2f / maxDimension;
            Vector3 offset = -bounds.center * scaleFactor;
            for (int i = 0; i < holder.transform.childCount; i++)
            {
                Transform child = holder.transform.GetChild(i);
                child.localScale *= scaleFactor;
                child.localPosition = child.localPosition * scaleFactor + offset;
            }

            Debug.Log("[AR Model] Normalized: local size " + bounds.size.ToString("F4")
                + ", scale factor " + scaleFactor.ToString("F4"));
        }

        // Renderer.bounds es un AABB en espacio MUNDO. Usarlo tal cual solo es correcto mientras el
        // holder sigue en el origen sin rotar, que es el caso de los modelos empaquetados. La carga
        // glTF es asincrona y termina cuando EnterARMode ya movio y roto el holder frente a la
        // camara, asi que ahi el centro mundial se colaba como offset local y mandaba el modelo
        // fuera de cuadro. Estos bounds se calculan siempre en el espacio local del holder.
        private bool TryGetHolderLocalBounds(GameObject holder, out Bounds bounds)
        {
            bounds = new Bounds();
            Renderer[] renderers = holder.GetComponentsInChildren<Renderer>();
            Matrix4x4 worldToHolder = holder.transform.worldToLocalMatrix;
            bool initialized = false;

            for (int i = 0; i < renderers.Length; i++)
            {
                Matrix4x4 rendererToHolder = worldToHolder * renderers[i].transform.localToWorldMatrix;
                Bounds localBounds = renderers[i].localBounds;
                Vector3 center = localBounds.center;
                Vector3 extents = localBounds.extents;

                for (int corner = 0; corner < 8; corner++)
                {
                    Vector3 point = center + new Vector3(
                        (corner & 1) == 0 ? -extents.x : extents.x,
                        (corner & 2) == 0 ? -extents.y : extents.y,
                        (corner & 4) == 0 ? -extents.z : extents.z);

                    Vector3 inHolderSpace = rendererToHolder.MultiplyPoint3x4(point);
                    if (initialized)
                    {
                        bounds.Encapsulate(inHolderSpace);
                    }
                    else
                    {
                        bounds = new Bounds(inHolderSpace, Vector3.zero);
                        initialized = true;
                    }
                }
            }

            return initialized;
        }

        private void LogModelRendererDiagnostics(GameObject holder, string source)
        {
            Renderer[] renderers = holder.GetComponentsInChildren<Renderer>(true);
            int materialsWithoutShader = 0;
            for (int i = 0; i < renderers.Length; i++)
            {
                Material[] materials = renderers[i].sharedMaterials;
                for (int j = 0; j < materials.Length; j++)
                {
                    if (materials[j] == null || materials[j].shader == null)
                    {
                        materialsWithoutShader++;
                    }
                }
            }

            Debug.Log("[AR Model] " + source + " -> renderers: " + renderers.Length
                + ", materials without shader: " + materialsWithoutShader);

            if (materialsWithoutShader > 0)
            {
                Debug.LogError("[AR Model] The model loaded but some materials have no shader. "
                    + "Add glTF/PbrMetallicRoughness, glTF/PbrSpecularGlossiness and glTF/Unlit to "
                    + "Project Settings > Graphics > Always Included Shaders.");
            }
        }

        private void ClearChildren(Transform parent)
        {
            for (int i = parent.childCount - 1; i >= 0; i--)
            {
                Destroy(parent.GetChild(i).gameObject);
            }
        }

        private string FirstRuntimeGltfSource(string localPath, string remoteUrl)
        {
            if (IsRuntimeGltfSource(localPath))
            {
                return localPath;
            }

            if (IsRuntimeGltfSource(remoteUrl))
            {
                return remoteUrl;
            }

            return string.Empty;
        }

        private bool IsRuntimeGltfSource(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }

            string clean = value.Split('?')[0];
            string extension = Path.GetExtension(clean).ToLowerInvariant();
            return extension == ".glb" || extension == ".gltf";
        }

        private async void TryReplaceWithGltfModelAsync(GameObject holder, string source, BiologicalModel model)
        {
            bool loaded = await TryLoadGltfWithInstalledImporter(source, holder.transform);
            if (holder == null)
            {
                return;
            }

            if (!loaded)
            {
                Debug.LogWarning("[AR Model] Could not load runtime glTF model for " + model.Name.Get(language) + ". Keeping procedural fallback.");
                LogModelRendererDiagnostics(holder, "procedural fallback");
                return;
            }

            // glTFast puede reportar exito y aun asi no dejar nada dibujable (escena vacia, nodos sin
            // mesh). Si se borra el fallback en ese caso el visor queda completamente vacio, que es
            // peor que mostrar la figura procedural.
            if (!HasRenderableContentBesidesFallback(holder))
            {
                Debug.LogWarning("[AR Model] glTF loaded but produced no renderers for "
                    + model.Name.Get(language) + ". Keeping procedural fallback. Source: " + source);
                return;
            }

            ClearProceduralFallback(holder.transform);
            ReplaceGltfMaterialsWithStandard(holder);
            NormalizeHolderContents(holder);
            LogModelRendererDiagnostics(holder, "runtime glTF");
            Debug.Log("[AR Model] Loaded runtime glTF model: " + source);
        }

        // Copia los materiales glTF a Standard, el shader que ya usan los FBX empaquetados y la
        // figura procedural. Los materiales originales pertenecen al GltfImport (mueren con su
        // Dispose); con la copia el modelo queda 100% autonomo y no depende de que las variantes
        // de los shaders glTF/* esten en el build. Se traducen color base, textura base, metallic,
        // roughness y emissive; rotacion/UV secundarios de texturas no se traducen.
        private void ReplaceGltfMaterialsWithStandard(GameObject holder)
        {
            Shader standard = Shader.Find("Standard");
            if (standard == null)
            {
                Debug.LogWarning("[AR Model] Standard shader unavailable; keeping glTF materials.");
                return;
            }

            Renderer[] renderers = holder.GetComponentsInChildren<Renderer>(true);
            int converted = 0;
            for (int i = 0; i < renderers.Length; i++)
            {
                Material[] materials = renderers[i].sharedMaterials;
                bool changed = false;
                for (int j = 0; j < materials.Length; j++)
                {
                    Material sourceMaterial = materials[j];
                    if (sourceMaterial == null || sourceMaterial.shader == null
                        || !sourceMaterial.shader.name.StartsWith("glTF", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    Material replacement = new Material(standard);
                    replacement.name = sourceMaterial.name + " (Standard)";

                    if (sourceMaterial.HasProperty("baseColorFactor"))
                    {
                        replacement.color = sourceMaterial.GetColor("baseColorFactor");
                    }

                    if (sourceMaterial.HasProperty("baseColorTexture"))
                    {
                        Texture baseTexture = sourceMaterial.GetTexture("baseColorTexture");
                        if (baseTexture != null)
                        {
                            replacement.mainTexture = baseTexture;
                        }
                    }

                    float metallic = sourceMaterial.HasProperty("metallicFactor")
                        ? sourceMaterial.GetFloat("metallicFactor")
                        : 0f;
                    float roughness = sourceMaterial.HasProperty("roughnessFactor")
                        ? sourceMaterial.GetFloat("roughnessFactor")
                        : 1f;
                    replacement.SetFloat("_Metallic", Mathf.Clamp01(metallic));
                    replacement.SetFloat("_Glossiness", Mathf.Clamp01(1f - roughness));

                    if (sourceMaterial.HasProperty("emissiveFactor"))
                    {
                        Color emissive = sourceMaterial.GetColor("emissiveFactor");
                        if (emissive.maxColorComponent > 0.001f)
                        {
                            replacement.EnableKeyword("_EMISSION");
                            replacement.SetColor("_EmissionColor", emissive);
                        }
                    }

                    materials[j] = replacement;
                    changed = true;
                    converted++;
                }

                if (changed)
                {
                    renderers[i].sharedMaterials = materials;
                }
            }

            Debug.Log("[AR Model] Replaced " + converted + " glTF materials with Standard.");
        }

        private bool HasRenderableContentBesidesFallback(GameObject holder)
        {
            for (int i = 0; i < holder.transform.childCount; i++)
            {
                Transform child = holder.transform.GetChild(i);
                if (child.name == ProceduralFallbackName)
                {
                    continue;
                }

                if (child.GetComponentsInChildren<Renderer>(true).Length > 0)
                {
                    return true;
                }
            }

            return false;
        }

        private async Task<bool> TryLoadGltfWithInstalledImporter(string source, Transform parent)
        {
            GltfImport importer = new GltfImport();

            // GltfImport es dueno de las mallas y materiales que genera: su Dispose() los destruye
            // con Object.Destroy(). NO se puede liberar al terminar la carga (el modelo quedaria
            // instanciado pero sin mallas al frame siguiente); la propiedad se transfiere al
            // GameObject del modelo y GltfImportLifetime lo libera cuando este se destruye.
            bool ownershipTransferred = false;
            try
            {
                bool loaded = File.Exists(source)
                    ? await importer.LoadFile(source)
                    : await importer.Load(source);

                if (!loaded)
                {
                    Debug.LogWarning("[AR Model] glTFast could not parse the file: " + source);
                    return false;
                }

                if (parent == null)
                {
                    return false;
                }

                int existingChildCount = parent.childCount;
                bool instantiated = await importer.InstantiateMainSceneAsync(parent);
                bool success = instantiated && parent != null && parent.childCount > existingChildCount;
                if (success)
                {
                    parent.gameObject.AddComponent<GltfImportLifetime>().Attach(importer);
                    ownershipTransferred = true;
                }

                return success;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[AR Model] glTF runtime load failed: " + ex.Message);
                return false;
            }
            finally
            {
                if (!ownershipTransferred)
                {
                    importer.Dispose();
                }
            }
        }

        private void ClearProceduralFallback(Transform parent)
        {
            for (int i = parent.childCount - 1; i >= 0; i--)
            {
                Transform child = parent.GetChild(i);
                if (child.name == ProceduralFallbackName)
                {
                    child.gameObject.SetActive(false);
                    Destroy(child.gameObject);
                }
            }
        }

        private Material CreateTransparentMaterial(Color baseColor)
        {
            Material mat = new Material(Shader.Find("Standard"));
            mat.SetFloat("_Mode", 3f);
            mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            mat.SetInt("_ZWrite", 0);
            mat.DisableKeyword("_ALPHATEST_ON");
            mat.EnableKeyword("_ALPHABLEND_ON");
            mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            mat.color = baseColor;
            mat.SetFloat("_Glossiness", 0.75f);
            mat.SetFloat("_Metallic", 0.1f);
            return mat;
        }

        private Material CreateSolidMaterial(Color baseColor)
        {
            Material mat = new Material(Shader.Find("Standard"));
            mat.color = baseColor;
            mat.SetFloat("_Glossiness", 0.6f);
            mat.SetFloat("_Metallic", 0.1f);
            return mat;
        }
    }
}
