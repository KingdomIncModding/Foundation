using System;
using System.Collections.Generic;
using System.Linq;
using Assets.Behaviour.UI;
using Assets.Behaviour.UI.MainMenu;
using Assets.Behaviour.Util;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace KingdomFoundation
{
    /// <summary>
    /// Integrates a native-styled "Mods" button and Mod Manager window into the Main Menu,
    /// allowing players to enable/disable installed mod DLLs with restart confirmation.
    /// </summary>
    public sealed class MainMenuModManagerUI : MonoBehaviour
    {
        private const string ButtonRestartNow = "Restart Now";
        private const string ButtonRestartLater = "Restart Later";
        private const string ButtonCancel = "Cancel";

        private MainMenuUI mainMenu;
        private RectTransform mainMenuContent;
        private RectTransform loadGameContent;
        private RectTransform optionsContent;
        private RectTransform keybindContent;

        private Button modsMenuButton;
        private TMP_Text modsMenuButtonLabel;

        private GameObject panelRoot;
        private RectTransform panelRect;
        private Image panelImage;
        private TMP_Text headerText;
        private RectTransform summaryRect;
        private TMP_Text summaryText;
        private TMP_InputField searchInput;
        private Button openFolderButton;
        private Button restartNowTopButton;
        private Button applyButton;
        private TMP_Text applyButtonLabel;
        private Button cancelButton;
        private TMP_Text cancelButtonLabel;
        private Button closeButton;

        private RectTransform listContent;
        private ScrollRect listScroll;
        private TMP_Text emptyNoticeText;

        private Button buttonTemplate;
        private Toggle toggleTemplate;
        private TMP_Text fontTemplate;

        private readonly List<ManagedModEntry> discoveredMods = new List<ManagedModEntry>();
        private readonly Dictionary<string, bool> stagedEnabled = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        private readonly List<GameObject> rowObjects = new List<GameObject>();

        private readonly List<(Image image, bool originalEnabled)> logoImages = new List<(Image, bool)>();
        private RectTransform panelLogo;
        private bool logoHiddenForPanel;

        private string searchFilter = "";
        private bool built;

        internal static bool WidenedAlertActive;
        internal static float SavedAlertBodyWidth = 400f;

        public bool IsOpen => panelRoot != null && panelRoot.activeSelf;
        public Button ModsMenuButton => modsMenuButton;
        public Button ApplyButton => applyButton;
        public Button CancelButton => cancelButton;
        public GameObject PanelRoot => panelRoot;
        public IReadOnlyList<ManagedModEntry> DiscoveredMods => discoveredMods;

        public static MainMenuModManagerUI Attach(MainMenuUI menu)
        {
            if (menu == null)
                return null;
            var ui = menu.GetComponent<MainMenuModManagerUI>() ?? menu.gameObject.AddComponent<MainMenuModManagerUI>();
            ui.Initialize(menu);
            return ui;
        }

        private void Initialize(MainMenuUI menu)
        {
            if (built)
                return;

            mainMenu = menu;
            mainMenuContent = AccessTools.Field(typeof(MainMenuUI), "_mainMenuContent")?.GetValue(menu) as RectTransform;
            loadGameContent = AccessTools.Field(typeof(MainMenuUI), "_loadGameContent")?.GetValue(menu) as RectTransform;
            optionsContent = AccessTools.Field(typeof(MainMenuUI), "_optionsContent")?.GetValue(menu) as RectTransform;
            keybindContent = AccessTools.Field(typeof(MainMenuUI), "_keybindContent")?.GetValue(menu) as RectTransform;

            if (mainMenuContent == null || optionsContent == null)
                return;

            CaptureTemplates();
            CreateMainMenuButton();
            BuildModManagerPanel();
            ModManagerService.StateChanged += OnModManagerStateChanged;
            built = true;
            UpdateMainMenuButtonText();
        }

        private void OnDestroy()
        {
            ModManagerService.StateChanged -= OnModManagerStateChanged;
            RestoreLogos();
            if (modsMenuButton != null)
                Destroy(modsMenuButton.gameObject);
            if (panelRoot != null)
                Destroy(panelRoot);
        }

        private void CaptureTemplates()
        {
            var optionsUi = optionsContent.GetComponent<OptionsUI>();
            if (optionsUi != null)
            {
                toggleTemplate = AccessTools.Field(typeof(OptionsUI), "_windowModeToggle")?.GetValue(optionsUi) as Toggle;
            }
            if (toggleTemplate == null)
                toggleTemplate = optionsContent.GetComponentInChildren<Toggle>(true);

            buttonTemplate = optionsContent.GetComponentsInChildren<Button>(true)
                .FirstOrDefault(b => b != null && (b.name == "Apply" || b.name == "Cancel"))
                ?? mainMenuContent.GetComponentInChildren<Button>(true);

            fontTemplate = optionsContent.GetComponentsInChildren<TMP_Text>(true)
                .FirstOrDefault(t => t != null && (t.name == "Text" || t.name == "Label"))
                ?? mainMenuContent.GetComponentInChildren<TMP_Text>(true);
        }

        private void CreateMainMenuButton()
        {
            if (mainMenuContent == null)
                return;

            var existing = mainMenuContent.Find("ModsMenuButton");
            if (existing != null)
            {
                modsMenuButton = existing.GetComponent<Button>();
                modsMenuButtonLabel = existing.GetComponentInChildren<TMP_Text>(true);
                return;
            }

            // Pick a clean native MenuButton (prefer Options / 4th button) to clone exact visual style.
            Transform templateTransform = null;
            int exitSiblingIndex = mainMenuContent.childCount;
            for (int i = 0; i < mainMenuContent.childCount; i++)
            {
                var child = mainMenuContent.GetChild(i);
                var btn = child.GetComponent<Button>();
                if (btn == null)
                    continue;
                if (templateTransform == null)
                    templateTransform = child;

                var translatable = child.GetComponentInChildren<Translatable>(true);
                var key = translatable != null ? AccessTools.Field(typeof(Translatable), "_translateKey")?.GetValue(translatable) as string : null;
                if (string.Equals(key, "@MMOptions", StringComparison.OrdinalIgnoreCase) || string.Equals(key, "MMOptions", StringComparison.OrdinalIgnoreCase))
                    templateTransform = child;
                if (string.Equals(key, "@MMExit", StringComparison.OrdinalIgnoreCase) || string.Equals(key, "MMExit", StringComparison.OrdinalIgnoreCase))
                    exitSiblingIndex = i;
            }

            if (templateTransform == null)
                return;

            var cloned = Instantiate(templateTransform.gameObject, mainMenuContent);
            cloned.name = "ModsMenuButton";
            // Place directly above Exit (after Options).
            cloned.transform.SetSiblingIndex(Mathf.Clamp(exitSiblingIndex, 0, mainMenuContent.childCount - 1));

            // Remove Translatable so it never overwrites "Mods" with the cloned button's translation key.
            foreach (var tr in cloned.GetComponentsInChildren<Translatable>(true))
                DestroyImmediate(tr);

            modsMenuButton = cloned.GetComponent<Button>();
            modsMenuButton.interactable = true;
            var btnImg = cloned.GetComponent<Image>();
            if (btnImg != null)
                btnImg.color = Color.white;

            modsMenuButton.onClick = new Button.ButtonClickedEvent();
            modsMenuButton.onClick.AddListener(Open);

            modsMenuButtonLabel = cloned.GetComponentInChildren<TMP_Text>(true);
            if (modsMenuButtonLabel != null)
                modsMenuButtonLabel.text = "Mods";

            LayoutRebuilder.ForceRebuildLayoutImmediate(mainMenuContent);
        }

        private void BuildModManagerPanel()
        {
            Transform panelParent = optionsContent.parent;
            panelRoot = new GameObject("FoundationModManagerPanel", typeof(RectTransform), typeof(Image));
            panelRoot.transform.SetParent(panelParent, false);
            panelRect = (RectTransform)panelRoot.transform;

            panelImage = panelRoot.GetComponent<Image>();
            var sourceImg = optionsContent.GetComponent<Image>();
            if (sourceImg != null)
            {
                panelImage.sprite = sourceImg.sprite;
                panelImage.type = Image.Type.Sliced;
                panelImage.color = sourceImg.color;
                panelImage.pixelsPerUnitMultiplier = sourceImg.pixelsPerUnitMultiplier;
            }
            else
            {
                FoundationGameTheme.ApplyPanel(panelImage);
                FoundationGameTheme.AddPanelBorder(panelRect);
            }

            AdjustPanelTransform();
            BuildLogoDecoration();
            BuildHeaderAndClose(panelRoot.transform);
            BuildTopBar(panelRoot.transform);
            BuildModListArea(panelRoot.transform);
            BuildBottomBar(panelRoot.transform);

            panelRoot.SetActive(false);
        }

        private void AdjustPanelTransform()
        {
            if (panelRect == null)
                return;

            var canvas = GetComponentInParent<Canvas>() ?? mainMenu.GetComponentInChildren<Canvas>(true);
            float canvasW = canvas != null ? canvas.pixelRect.width / canvas.scaleFactor : Screen.width;
            float canvasH = canvas != null ? canvas.pixelRect.height / canvas.scaleFactor : Screen.height;
            float targetW = Mathf.Min(1000f, canvasW - 40f);
            float targetH = Mathf.Min(650f, canvasH - 40f);

            panelRect.sizeDelta = new Vector2(targetW, targetH);
            panelRect.anchorMin = panelRect.anchorMax = panelRect.pivot = new Vector2(0.5f, 0.5f);

            var parentRect = panelRect.parent as RectTransform;
            if (parentRect != null && parentRect.anchorMax.y < 0.9f)
            {
                float yOffset = (0.5f - parentRect.anchorMax.y * 0.5f) * canvasH;
                panelRect.anchoredPosition = new Vector2(0f, yOffset);
            }
            else
            {
                panelRect.anchoredPosition = Vector2.zero;
            }
        }

        private void BuildLogoDecoration()
        {
            logoImages.Clear();
            var logos = mainMenu.GetComponentsInChildren<Image>(true)
                .Where(i => i != null && i.sprite != null && i.sprite.name == "KingdomIncLogo_3x" && i.transform.IsChildOf(mainMenu.transform))
                .ToArray();

            if (logos.Length == 0)
                return;

            foreach (var img in logos)
                logoImages.Add((img, img.enabled));

            var logoObj = new GameObject("ModsPanelLogo", typeof(RectTransform), typeof(Image));
            logoObj.transform.SetParent(panelRoot.transform, false);
            panelLogo = (RectTransform)logoObj.transform;
            panelLogo.SetAsFirstSibling();
            panelLogo.anchorMin = panelLogo.anchorMax = new Vector2(0.5f, 1f);
            panelLogo.pivot = new Vector2(0.5f, 0f);
            panelLogo.anchoredPosition = new Vector2(0f, -4f);

            var sprite = logos[0].sprite;
            panelLogo.sizeDelta = new Vector2(360f, 360f * sprite.rect.height / sprite.rect.width);
            var imgComp = logoObj.GetComponent<Image>();
            imgComp.sprite = sprite;
            imgComp.preserveAspect = true;
            imgComp.raycastTarget = false;
            logoObj.SetActive(false);
        }

        private void ShowPanelLogo()
        {
            if (panelLogo == null || logoHiddenForPanel)
                return;
            logoHiddenForPanel = true;
            for (int i = 0; i < logoImages.Count; i++)
            {
                if (logoImages[i].image != null)
                    logoImages[i].image.enabled = false;
            }
            panelLogo.gameObject.SetActive(true);
        }

        private void RestoreLogos()
        {
            if (!logoHiddenForPanel)
                return;
            logoHiddenForPanel = false;
            for (int i = 0; i < logoImages.Count; i++)
            {
                if (logoImages[i].image != null)
                    logoImages[i].image.enabled = logoImages[i].originalEnabled;
            }
            if (panelLogo != null)
                panelLogo.gameObject.SetActive(false);
        }

        private void BuildHeaderAndClose(Transform parent)
        {
            // Clone native Header from OptionsUI
            var sourceHeader = optionsContent.Find("Header");
            if (sourceHeader != null)
            {
                var headerObj = Instantiate(sourceHeader.gameObject, parent);
                headerObj.name = "Header";
                foreach (var tr in headerObj.GetComponentsInChildren<Translatable>(true))
                    DestroyImmediate(tr);
                foreach (var tc in headerObj.GetComponentsInChildren<TextContainer>(true))
                    DestroyImmediate(tc);

                var hr = (RectTransform)headerObj.transform;
                hr.anchorMin = hr.anchorMax = new Vector2(0.5f, 1f);
                hr.pivot = new Vector2(0.5f, 0.5f);
                hr.anchoredPosition = Vector2.zero;
                hr.sizeDelta = new Vector2(210f, 44f);

                headerText = headerObj.GetComponentInChildren<TMP_Text>(true);
                if (headerText != null)
                {
                    headerText.text = "Mods";
                    headerText.alignment = TextAlignmentOptions.Center;
                    headerText.fontSize = 20f;
                    headerText.enableAutoSizing = true;
                    headerText.fontSizeMin = 14f;
                    headerText.fontSizeMax = 22f;
                    var htr = headerText.rectTransform;
                    htr.anchorMin = Vector2.zero;
                    htr.anchorMax = Vector2.one;
                    htr.offsetMin = new Vector2(16f, 0f);
                    htr.offsetMax = new Vector2(-16f, 0f);
                }
            }

            // Clone native CloseButton from OptionsUI
            var sourceClose = optionsContent.Find("CloseButton");
            if (sourceClose != null)
            {
                var closeObj = Instantiate(sourceClose.gameObject, parent);
                closeObj.name = "CloseButton";
                closeButton = closeObj.GetComponent<Button>();
                closeButton.onClick = new Button.ButtonClickedEvent();
                closeButton.onClick.AddListener(CancelAndClose);

                var cr = (RectTransform)closeObj.transform;
                cr.anchorMin = cr.anchorMax = new Vector2(1f, 1f);
                cr.pivot = new Vector2(1f, 1f);
                cr.anchoredPosition = new Vector2(-16f, -12f);
            }
        }

        private void BuildTopBar(Transform parent)
        {
            var topBar = new GameObject("TopBar", typeof(RectTransform));
            topBar.transform.SetParent(parent, false);
            var tbRect = (RectTransform)topBar.transform;
            tbRect.anchorMin = new Vector2(0f, 1f);
            tbRect.anchorMax = new Vector2(1f, 1f);
            tbRect.pivot = new Vector2(0.5f, 1f);
            tbRect.offsetMin = new Vector2(30f, -84f);
            tbRect.offsetMax = new Vector2(-30f, -34f);

            // Summary text on left
            var sumObj = new GameObject("SummaryText", typeof(RectTransform), typeof(TextMeshProUGUI));
            sumObj.transform.SetParent(topBar.transform, false);
            summaryRect = (RectTransform)sumObj.transform;
            summaryRect.anchorMin = new Vector2(0f, 0f);
            summaryRect.anchorMax = new Vector2(1f, 1f);
            summaryRect.offsetMin = new Vector2(4f, 0f);
            summaryRect.offsetMax = new Vector2(-398f, 0f);

            summaryText = sumObj.GetComponent<TextMeshProUGUI>();
            ApplyFont(summaryText);
            summaryText.fontSize = 16f;
            summaryText.enableAutoSizing = true;
            summaryText.fontSizeMin = 11f;
            summaryText.fontSizeMax = 16f;
            summaryText.textWrappingMode = TextWrappingModes.NoWrap;
            summaryText.overflowMode = TextOverflowModes.Ellipsis;
            summaryText.alignment = TextAlignmentOptions.MidlineLeft;
            summaryText.color = FoundationGameTheme.Ink;
            summaryText.text = "Loading mods...";

            // Search box
            var searchObj = new GameObject("SearchInput", typeof(RectTransform), typeof(Image), typeof(TMP_InputField));
            searchObj.transform.SetParent(topBar.transform, false);
            var searchRect = (RectTransform)searchObj.transform;
            searchRect.anchorMin = new Vector2(1f, 0.5f);
            searchRect.anchorMax = new Vector2(1f, 0.5f);
            searchRect.pivot = new Vector2(1f, 0.5f);
            searchRect.anchoredPosition = new Vector2(-188f, 0f);
            searchRect.sizeDelta = new Vector2(198f, 36f);

            var searchBg = searchObj.GetComponent<Image>();
            FoundationGameTheme.ApplyWell(searchBg);

            var viewportObj = new GameObject("TextViewport", typeof(RectTransform), typeof(RectMask2D));
            viewportObj.transform.SetParent(searchObj.transform, false);
            var vpRect = (RectTransform)viewportObj.transform;
            vpRect.anchorMin = Vector2.zero;
            vpRect.anchorMax = Vector2.one;
            vpRect.offsetMin = new Vector2(14f, 4f);
            vpRect.offsetMax = new Vector2(-14f, -4f);

            var phObj = new GameObject("Placeholder", typeof(RectTransform), typeof(TextMeshProUGUI));
            phObj.transform.SetParent(viewportObj.transform, false);
            var phRect = (RectTransform)phObj.transform;
            phRect.anchorMin = Vector2.zero;
            phRect.anchorMax = Vector2.one;
            phRect.offsetMin = phRect.offsetMax = Vector2.zero;
            var phText = phObj.GetComponent<TextMeshProUGUI>();
            ApplyFont(phText);
            phText.text = "Filter mods...";
            phText.fontSize = 14f;
            phText.color = new Color(0.75f, 0.70f, 0.62f, 0.55f);
            phText.alignment = TextAlignmentOptions.MidlineLeft;
            phText.raycastTarget = false;

            var txtObj = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
            txtObj.transform.SetParent(viewportObj.transform, false);
            var txtRect = (RectTransform)txtObj.transform;
            txtRect.anchorMin = Vector2.zero;
            txtRect.anchorMax = Vector2.one;
            txtRect.offsetMin = txtRect.offsetMax = Vector2.zero;
            var inputText = txtObj.GetComponent<TextMeshProUGUI>();
            ApplyFont(inputText);
            inputText.fontSize = 14f;
            inputText.color = FoundationGameTheme.Ink;
            inputText.alignment = TextAlignmentOptions.MidlineLeft;
            inputText.textWrappingMode = TextWrappingModes.NoWrap;
            inputText.overflowMode = TextOverflowModes.Overflow;
            inputText.raycastTarget = false;

            searchInput = searchObj.GetComponent<TMP_InputField>();
            searchInput.targetGraphic = searchBg;
            searchInput.textViewport = vpRect;
            searchInput.textComponent = inputText;
            searchInput.placeholder = phText;
            searchInput.lineType = TMP_InputField.LineType.SingleLine;
            searchInput.characterLimit = 64;
            searchInput.caretWidth = 2;
            searchInput.navigation = new Navigation { mode = Navigation.Mode.None };
            searchInput.onValueChanged.AddListener(val =>
            {
                searchFilter = val ?? "";
                RebuildRows();
            });

            // Conditional Restart Game button (shown whenever disk/exit changes await restart)
            restartNowTopButton = CreateActionButton(topBar.transform, "RestartGameButton", "Restart Now", new Vector2(150f, 38f), () =>
            {
                UISounds.Button();
                PromptRestartOnly();
            }, out _);
            var rr = (RectTransform)restartNowTopButton.transform;
            rr.anchorMin = rr.anchorMax = rr.pivot = new Vector2(1f, 0.5f);
            rr.anchoredPosition = new Vector2(-396f, 0f);
            var rrTxt = restartNowTopButton.GetComponentInChildren<TMP_Text>(true);
            if (rrTxt != null)
            {
                rrTxt.color = new Color(1f, 0.88f, 0.45f, 1f);
                rrTxt.fontStyle = FontStyles.Bold;
            }
            restartNowTopButton.gameObject.SetActive(false);

            // Open Plugins Folder button on right
            openFolderButton = CreateActionButton(topBar.transform, "OpenFolderButton", "Open Folder", new Vector2(178f, 38f), () =>
            {
                UISounds.Button();
                Application.OpenURL("file://" + ModManagerService.PluginRootPath);
            }, out _);
            var fr = (RectTransform)openFolderButton.transform;
            fr.anchorMin = fr.anchorMax = fr.pivot = new Vector2(1f, 0.5f);
            fr.anchoredPosition = new Vector2(0f, 0f);
        }

        private void BuildModListArea(Transform parent)
        {
            var listPanel = new GameObject("ModListPanel", typeof(RectTransform), typeof(Image));
            listPanel.transform.SetParent(parent, false);
            var lpRect = (RectTransform)listPanel.transform;
            lpRect.anchorMin = Vector2.zero;
            lpRect.anchorMax = Vector2.one;
            lpRect.offsetMin = new Vector2(30f, 84f);
            lpRect.offsetMax = new Vector2(-30f, -90f);

            var lpImg = listPanel.GetComponent<Image>();
            if (panelImage != null && panelImage.sprite != null)
            {
                lpImg.sprite = panelImage.sprite;
                lpImg.type = Image.Type.Sliced;
                lpImg.color = new Color(0.85f, 0.85f, 0.85f, 0.95f);
                lpImg.pixelsPerUnitMultiplier = panelImage.pixelsPerUnitMultiplier;
            }
            else
            {
                FoundationGameTheme.ApplyWell(lpImg);
            }

            // Viewport
            var viewport = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D), typeof(Image));
            viewport.transform.SetParent(listPanel.transform, false);
            var vpRect = (RectTransform)viewport.transform;
            vpRect.anchorMin = Vector2.zero;
            vpRect.anchorMax = Vector2.one;
            vpRect.offsetMin = new Vector2(12f, 12f);
            vpRect.offsetMax = new Vector2(-38f, -12f);
            viewport.GetComponent<Image>().color = Color.clear;

            // Content
            var content = new GameObject("Content", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            content.transform.SetParent(viewport.transform, false);
            listContent = (RectTransform)content.transform;
            listContent.anchorMin = new Vector2(0f, 1f);
            listContent.anchorMax = new Vector2(1f, 1f);
            listContent.pivot = new Vector2(0.5f, 1f);
            listContent.sizeDelta = Vector2.zero;

            var vlg = content.GetComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(8, 8, 8, 8);
            vlg.spacing = 8f;
            vlg.childControlWidth = true;
            vlg.childControlHeight = false;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            var csf = content.GetComponent<ContentSizeFitter>();
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            listScroll = viewport.AddComponent<ScrollRect>();
            listScroll.content = listContent;
            listScroll.viewport = vpRect;
            listScroll.horizontal = false;
            listScroll.vertical = true;
            listScroll.movementType = ScrollRect.MovementType.Clamped;
            listScroll.scrollSensitivity = 32f;

            // Vertical Scrollbar
            var sbarObj = new GameObject("ScrollbarVertical", typeof(RectTransform), typeof(Image), typeof(Scrollbar));
            sbarObj.transform.SetParent(listPanel.transform, false);
            var sbRect = (RectTransform)sbarObj.transform;
            sbRect.anchorMin = new Vector2(1f, 0f);
            sbRect.anchorMax = new Vector2(1f, 1f);
            sbRect.pivot = new Vector2(1f, 0.5f);
            sbRect.offsetMin = new Vector2(-28f, 14f);
            sbRect.offsetMax = new Vector2(-10f, -14f);

            var sbBg = sbarObj.GetComponent<Image>();
            if (panelImage != null && panelImage.sprite != null)
            {
                sbBg.sprite = panelImage.sprite;
                sbBg.type = Image.Type.Sliced;
            }
            sbBg.color = new Color(0.12f, 0.12f, 0.15f, 0.90f);

            var slideArea = new GameObject("SlidingArea", typeof(RectTransform));
            slideArea.transform.SetParent(sbarObj.transform, false);
            var saRect = (RectTransform)slideArea.transform;
            saRect.anchorMin = Vector2.zero;
            saRect.anchorMax = Vector2.one;
            saRect.offsetMin = new Vector2(2f, 2f);
            saRect.offsetMax = new Vector2(-2f, -2f);

            var handleObj = new GameObject("Handle", typeof(RectTransform), typeof(Image));
            handleObj.transform.SetParent(slideArea.transform, false);
            var hRect = (RectTransform)handleObj.transform;
            hRect.anchorMin = Vector2.zero;
            hRect.anchorMax = Vector2.one;
            hRect.offsetMin = hRect.offsetMax = Vector2.zero;

            var hImg = handleObj.GetComponent<Image>();
            var btnSrcImg = buttonTemplate != null ? buttonTemplate.GetComponent<Image>() : null;
            if (btnSrcImg != null && btnSrcImg.sprite != null)
            {
                hImg.sprite = btnSrcImg.sprite;
                hImg.type = Image.Type.Sliced;
            }
            hImg.color = new Color(0.78f, 0.68f, 0.45f, 1f);

            var scrollbar = sbarObj.GetComponent<Scrollbar>();
            scrollbar.direction = Scrollbar.Direction.BottomToTop;
            scrollbar.targetGraphic = hImg;
            scrollbar.handleRect = hRect;
            var sc = scrollbar.colors;
            sc.normalColor = new Color(0.78f, 0.68f, 0.45f, 1f);
            sc.highlightedColor = new Color(0.95f, 0.85f, 0.60f, 1f);
            sc.pressedColor = new Color(1f, 0.95f, 0.75f, 1f);
            scrollbar.colors = sc;

            listScroll.verticalScrollbar = scrollbar;
            listScroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;

            // Empty notice
            var emptyObj = new GameObject("EmptyNotice", typeof(RectTransform), typeof(TextMeshProUGUI));
            emptyObj.transform.SetParent(viewport.transform, false);
            var er = (RectTransform)emptyObj.transform;
            er.anchorMin = Vector2.zero;
            er.anchorMax = Vector2.one;
            er.offsetMin = er.offsetMax = Vector2.zero;
            emptyNoticeText = emptyObj.GetComponent<TextMeshProUGUI>();
            ApplyFont(emptyNoticeText);
            emptyNoticeText.fontSize = 16f;
            emptyNoticeText.alignment = TextAlignmentOptions.Center;
            emptyNoticeText.color = FoundationGameTheme.SecondaryInk;
            emptyNoticeText.text = "No mods found in BepInEx/plugins.";
            emptyNoticeText.raycastTarget = false;
            emptyObj.SetActive(false);
        }

        private void BuildBottomBar(Transform parent)
        {
            var hintObj = new GameObject("FooterHint", typeof(RectTransform), typeof(TextMeshProUGUI));
            hintObj.transform.SetParent(parent, false);
            var hr = (RectTransform)hintObj.transform;
            hr.anchorMin = new Vector2(0f, 0f);
            hr.anchorMax = new Vector2(1f, 0f);
            hr.pivot = new Vector2(0f, 0f);
            hr.offsetMin = new Vector2(36f, 20f);
            hr.offsetMax = new Vector2(-430f, 64f);

            var hintText = hintObj.GetComponent<TextMeshProUGUI>();
            ApplyFont(hintText);
            hintText.fontSize = 13f;
            hintText.enableAutoSizing = true;
            hintText.fontSizeMin = 11f;
            hintText.fontSizeMax = 13f;
            hintText.alignment = TextAlignmentOptions.MidlineLeft;
            hintText.color = FoundationGameTheme.SecondaryInk;
            hintText.text = "Enabling/disabling renames .dll / .dll.disabled and requires a game restart.";
            hintText.raycastTarget = false;

            // Apply button (rightmost)
            applyButton = CreateActionButton(parent, "ApplyModsButton", "Apply", new Vector2(180f, 44f), OnApplyClicked, out applyButtonLabel);
            var ar = (RectTransform)applyButton.transform;
            ar.anchorMin = ar.anchorMax = ar.pivot = new Vector2(1f, 0f);
            ar.anchoredPosition = new Vector2(-40f, 20f);

            // Cancel button (left of Apply)
            cancelButton = CreateActionButton(parent, "CancelModsButton", "Back", new Vector2(180f, 44f), CancelAndClose, out cancelButtonLabel);
            var cr = (RectTransform)cancelButton.transform;
            cr.anchorMin = cr.anchorMax = cr.pivot = new Vector2(1f, 0f);
            cr.anchoredPosition = new Vector2(-236f, 20f);
        }

        private Button CreateActionButton(Transform parent, string objectName, string label, Vector2 size, Action onClick, out TMP_Text textComp)
        {
            GameObject btnObj;
            if (buttonTemplate != null)
            {
                btnObj = Instantiate(buttonTemplate.gameObject, parent);
                foreach (var tr in btnObj.GetComponentsInChildren<Translatable>(true))
                    DestroyImmediate(tr);
            }
            else
            {
                btnObj = new GameObject(objectName, typeof(RectTransform), typeof(Image), typeof(Button));
                btnObj.transform.SetParent(parent, false);
                FoundationGameTheme.ApplyButton(btnObj.GetComponent<Image>());
                var txtGo = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
                txtGo.transform.SetParent(btnObj.transform, false);
                ApplyFont(txtGo.GetComponent<TextMeshProUGUI>());
            }

            btnObj.name = objectName;
            var rect = (RectTransform)btnObj.transform;
            rect.sizeDelta = size;

            var btn = btnObj.GetComponent<Button>();
            btn.onClick = new Button.ButtonClickedEvent();
            btn.onClick.AddListener(() => onClick?.Invoke());
            btn.interactable = true;

            var img = btnObj.GetComponent<Image>();
            if (img != null)
                img.color = Color.white;

            textComp = btnObj.GetComponentInChildren<TMP_Text>(true);
            if (textComp != null)
            {
                textComp.text = label;
                textComp.fontSize = 15f;
                textComp.enableAutoSizing = true;
                textComp.fontSizeMin = 11f;
                textComp.fontSizeMax = 16f;
                textComp.alignment = TextAlignmentOptions.Center;
                textComp.color = Color.white;
                var tr = textComp.rectTransform;
                tr.anchorMin = Vector2.zero;
                tr.anchorMax = Vector2.one;
                tr.offsetMin = new Vector2(22f, 0f);
                tr.offsetMax = new Vector2(-22f, 0f);
            }

            return btn;
        }

        public void Open()
        {
            if (!built)
                return;

            UISounds.WindowOpen();
            if (optionsContent != null) optionsContent.gameObject.SetActive(false);
            if (keybindContent != null) keybindContent.gameObject.SetActive(false);
            if (loadGameContent != null) loadGameContent.gameObject.SetActive(false);
            if (mainMenuContent != null) mainMenuContent.gameObject.SetActive(false);

            AdjustPanelTransform();
            panelRoot.SetActive(true);
            ShowPanelLogo();

            searchFilter = "";
            if (searchInput != null)
                searchInput.SetTextWithoutNotify("");

            ReloadModsAndResetStaged();
        }

        public void HideImmediate()
        {
            if (panelRoot != null && panelRoot.activeSelf)
                panelRoot.SetActive(false);
            RestoreLogos();
            stagedEnabled.Clear();
            UpdateMainMenuButtonText();
        }

        public void CancelAndClose()
        {
            stagedEnabled.Clear();
            if (mainMenu != null)
                mainMenu.ShowMainMenu();
            else
                HideImmediate();
        }

        public void ReloadModsAndResetStaged()
        {
            discoveredMods.Clear();
            discoveredMods.AddRange(ModManagerService.DiscoverMods());
            stagedEnabled.Clear();
            foreach (var mod in discoveredMods)
                stagedEnabled[mod.BaseDllPath] = mod.EffectiveEnabled;

            RebuildRows();
            UpdateSummaryAndButtons();
            if (listScroll != null)
            {
                listScroll.StopMovement();
                listScroll.verticalNormalizedPosition = 1f;
            }
        }

        private void OnModManagerStateChanged()
        {
            UpdateMainMenuButtonText();
            if (IsOpen)
                ReloadModsAndResetStaged();
        }

        private void UpdateMainMenuButtonText()
        {
            if (modsMenuButtonLabel == null)
                return;

            bool pendingRestart = ModManagerService.HasPendingRestart;
            modsMenuButtonLabel.text = pendingRestart ? "Mods (Restart)" : "Mods";
        }

        private int CountStagedChanges(out int toEnable, out int toDisable)
        {
            toEnable = 0;
            toDisable = 0;
            foreach (var mod in discoveredMods)
            {
                if (mod.IsCoreFramework)
                    continue;
                if (stagedEnabled.TryGetValue(mod.BaseDllPath, out bool desired) && desired != mod.EffectiveEnabled)
                {
                    if (desired) toEnable++;
                    else toDisable++;
                }
            }
            return toEnable + toDisable;
        }

        private void SetModStagedState(ManagedModEntry mod, bool desiredEnabled)
        {
            if (mod == null || mod.IsCoreFramework)
                return;

            stagedEnabled[mod.BaseDllPath] = desiredEnabled;
            RebuildRows();
            UpdateSummaryAndButtons();
        }

        private void UpdateSummaryAndButtons()
        {
            int total = discoveredMods.Count;
            int enabledCount = discoveredMods.Count(m => stagedEnabled.TryGetValue(m.BaseDllPath, out bool v) ? v : m.EffectiveEnabled);
            int disabledCount = total - enabledCount;
            int changed = CountStagedChanges(out _, out _);
            bool anyPendingRestart = discoveredMods.Any(m => m.RequiresRestart);

            if (summaryText != null)
            {
                string extra = "";
                if (changed > 0)
                    extra = $"  |  <color=#FFD100><b>{changed} Pending Change{(changed == 1 ? "" : "s")}</b></color>";
                else if (anyPendingRestart)
                    extra = "  |  <color=#FFAA55><b>Restart Required</b></color>";

                summaryText.text = $"<b>{total} Mod{(total == 1 ? "" : "s")}</b>  |  <color=#77DD77>{enabledCount} Enabled</color>  |  <color=#CC8888>{disabledCount} Disabled</color>{extra}";
            }

            bool showRestartBtn = anyPendingRestart && changed == 0;
            if (restartNowTopButton != null)
                restartNowTopButton.gameObject.SetActive(showRestartBtn);
            if (summaryRect != null)
                summaryRect.offsetMax = new Vector2(showRestartBtn ? -554f : -398f, 0f);

            if (applyButton != null)
            {
                applyButton.interactable = changed > 0;
                var img = applyButton.GetComponent<Image>();
                if (img != null)
                    img.color = changed > 0 ? Color.white : new Color(0.55f, 0.55f, 0.55f, 0.65f);
            }

            if (applyButtonLabel != null)
            {
                applyButtonLabel.text = changed > 0 ? $"Apply ({changed})" : "Apply";
                applyButtonLabel.color = changed > 0 ? new Color(1f, 0.90f, 0.45f, 1f) : new Color(0.85f, 0.85f, 0.85f, 0.70f);
                applyButtonLabel.fontStyle = changed > 0 ? FontStyles.Bold : FontStyles.Normal;
            }

            if (cancelButtonLabel != null)
                cancelButtonLabel.text = changed > 0 ? "Cancel" : "Back";
        }

        private void RebuildRows()
        {
            if (listContent == null)
                return;

            for (int i = 0; i < rowObjects.Count; i++)
            {
                if (rowObjects[i] != null)
                {
                    rowObjects[i].SetActive(false);
                    rowObjects[i].transform.SetParent(null, false);
                    Destroy(rowObjects[i]);
                }
            }
            rowObjects.Clear();

            string filter = (searchFilter ?? "").Trim();
            var visible = discoveredMods.Where(m =>
                string.IsNullOrEmpty(filter)
                || (m.Name != null && m.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                || (m.Guid != null && m.Guid.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                || (m.FileName != null && m.FileName.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)).ToList();

            if (emptyNoticeText != null)
            {
                emptyNoticeText.gameObject.SetActive(visible.Count == 0);
                emptyNoticeText.text = string.IsNullOrEmpty(filter)
                    ? "No mods found in BepInEx/plugins."
                    : $"No mods matching \"{filter}\".";
            }

            for (int i = 0; i < visible.Count; i++)
            {
                var mod = visible[i];
                bool desired = stagedEnabled.TryGetValue(mod.BaseDllPath, out bool val) ? val : mod.EffectiveEnabled;
                bool isDirty = !mod.IsCoreFramework && desired != mod.EffectiveEnabled;

                var rowObj = new GameObject("ModManagerRow_" + mod.Guid, typeof(RectTransform), typeof(Image), typeof(LayoutElement));
                rowObj.transform.SetParent(listContent, false);
                rowObjects.Add(rowObj);

                var rRect = (RectTransform)rowObj.transform;
                rRect.sizeDelta = new Vector2(0f, 58f);
                var le = rowObj.GetComponent<LayoutElement>();
                le.preferredHeight = 58f;
                le.minHeight = 58f;
                le.flexibleWidth = 1f;

                var rImg = rowObj.GetComponent<Image>();
                if (panelImage != null && panelImage.sprite != null)
                {
                    rImg.sprite = panelImage.sprite;
                    rImg.type = Image.Type.Sliced;
                }

                if (isDirty)
                    rImg.color = new Color(0.28f, 0.22f, 0.12f, 0.92f);
                else if (!desired)
                    rImg.color = new Color(0.16f, 0.13f, 0.15f, 0.80f);
                else
                    rImg.color = new Color(0.14f, 0.15f, 0.19f, 0.88f);

                // Checkbox on left
                Toggle rowToggle = CreateRowCheckbox(rowObj.transform, desired, !mod.IsCoreFramework, next =>
                {
                    UISounds.CraftStep();
                    SetModStagedState(mod, next);
                });

                // Make clicking the row body also toggle non-core mods for ergonomic UX
                if (!mod.IsCoreFramework)
                {
                    var rowBtn = rowObj.AddComponent<Button>();
                    rowBtn.transition = Selectable.Transition.None;
                    rowBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                    rowBtn.onClick.AddListener(() =>
                    {
                        if (rowToggle != null)
                            rowToggle.isOn = !rowToggle.isOn;
                    });
                }

                // Name + Version
                var nameObj = new GameObject("Name", typeof(RectTransform), typeof(TextMeshProUGUI));
                nameObj.transform.SetParent(rowObj.transform, false);
                var nr = (RectTransform)nameObj.transform;
                nr.anchorMin = new Vector2(0f, 0.46f);
                nr.anchorMax = new Vector2(0.70f, 1f);
                nr.offsetMin = new Vector2(58f, 0f);
                nr.offsetMax = new Vector2(-8f, -6f);
                var nameText = nameObj.GetComponent<TextMeshProUGUI>();
                ApplyFont(nameText);
                nameText.fontSize = 17f;
                nameText.enableAutoSizing = true;
                nameText.fontSizeMin = 13f;
                nameText.fontSizeMax = 17f;
                nameText.alignment = TextAlignmentOptions.MidlineLeft;
                nameText.overflowMode = TextOverflowModes.Ellipsis;
                nameText.raycastTarget = false;

                string verSuffix = !string.IsNullOrEmpty(mod.Version) ? $"  <size=13><color=#C8B896>v{mod.Version}</color></size>" : "";
                string nameColor = desired ? "#EAE0CB" : "#9E9489";
                nameText.text = $"<color={nameColor}><b>{mod.Name}</b></color>{verSuffix}";

                // Filename + GUID subtitle
                var subObj = new GameObject("Details", typeof(RectTransform), typeof(TextMeshProUGUI));
                subObj.transform.SetParent(rowObj.transform, false);
                var subRect = (RectTransform)subObj.transform;
                subRect.anchorMin = new Vector2(0f, 0f);
                subRect.anchorMax = new Vector2(0.70f, 0.46f);
                subRect.offsetMin = new Vector2(58f, 6f);
                subRect.offsetMax = new Vector2(-8f, 0f);
                var subText = subObj.GetComponent<TextMeshProUGUI>();
                ApplyFont(subText);
                subText.fontSize = 12f;
                subText.alignment = TextAlignmentOptions.MidlineLeft;
                subText.overflowMode = TextOverflowModes.Ellipsis;
                subText.color = new Color(0.66f, 0.64f, 0.68f, 0.90f);
                subText.raycastTarget = false;

                string displayFile = mod.GetDisplayFileName(desired);
                string guidPart = !string.IsNullOrEmpty(mod.Guid) && !string.Equals(mod.Guid, mod.Name, StringComparison.OrdinalIgnoreCase)
                    ? mod.Guid + "  |  "
                    : "";
                subText.text = guidPart + displayFile;

                // Right-side status badge
                var statusObj = new GameObject("StatusBadge", typeof(RectTransform), typeof(TextMeshProUGUI));
                statusObj.transform.SetParent(rowObj.transform, false);
                var stRect = (RectTransform)statusObj.transform;
                stRect.anchorMin = new Vector2(0.70f, 0f);
                stRect.anchorMax = new Vector2(1f, 1f);
                stRect.offsetMin = new Vector2(8f, 6f);
                stRect.offsetMax = new Vector2(-18f, -6f);

                var statusText = statusObj.GetComponent<TextMeshProUGUI>();
                ApplyFont(statusText);
                statusText.fontSize = 14f;
                statusText.enableAutoSizing = true;
                statusText.fontSizeMin = 11f;
                statusText.fontSizeMax = 14f;
                statusText.alignment = TextAlignmentOptions.MidlineRight;
                statusText.raycastTarget = false;

                if (mod.IsCoreFramework)
                    statusText.text = "<color=#D4AF37><b>Required (Core)</b></color>";
                else if (isDirty)
                    statusText.text = desired
                        ? "<color=#FFD100><b>Will Enable</b></color>"
                        : "<color=#FF9944><b>Will Disable</b></color>";
                else if (mod.RequiresRestart)
                    statusText.text = mod.EffectiveEnabled
                        ? "<color=#FFBB55><b>Enabled (Restart)</b></color>"
                        : "<color=#FF8855><b>Disabled (Restart)</b></color>";
                else if (desired)
                    statusText.text = "<color=#77DD77>Enabled</color>";
                else
                    statusText.text = "<color=#CC7777>Disabled</color>";
            }

            LayoutRebuilder.ForceRebuildLayoutImmediate(listContent);
            Canvas.ForceUpdateCanvases();
        }

        private Toggle CreateRowCheckbox(Transform parent, bool isOn, bool interactable, Action<bool> onChanged)
        {
            Toggle toggle;
            if (toggleTemplate != null)
            {
                var obj = Instantiate(toggleTemplate.gameObject, parent);
                obj.name = "ModToggle";
                foreach (var t in obj.GetComponentsInChildren<TMP_Text>(true))
                    Destroy(t.gameObject);
                foreach (var tr in obj.GetComponentsInChildren<Translatable>(true))
                    Destroy(tr);

                toggle = obj.GetComponent<Toggle>();
                toggle.group = null;
                toggle.onValueChanged = new Toggle.ToggleEvent();
                toggle.navigation = new Navigation { mode = Navigation.Mode.None };

                var rect = (RectTransform)obj.transform;
                rect.anchorMin = rect.anchorMax = new Vector2(0f, 0.5f);
                rect.pivot = new Vector2(0.5f, 0.5f);
                rect.anchoredPosition = new Vector2(28f, 0f);
                rect.sizeDelta = new Vector2(32f, 32f);

                var checkbox = toggle.targetGraphic != null ? toggle.targetGraphic.rectTransform : null;
                if (checkbox != null && checkbox != rect)
                {
                    checkbox.anchorMin = checkbox.anchorMax = new Vector2(0.5f, 0.5f);
                    checkbox.pivot = new Vector2(0.5f, 0.5f);
                    checkbox.anchoredPosition = Vector2.zero;
                    checkbox.sizeDelta = new Vector2(26f, 26f);
                }

                var checkmark = toggle.graphic != null ? toggle.graphic.rectTransform : null;
                if (checkmark != null && checkmark != rect && checkmark != checkbox)
                {
                    checkmark.anchorMin = checkmark.anchorMax = new Vector2(0.5f, 0.5f);
                    checkmark.pivot = new Vector2(0.5f, 0.5f);
                    checkmark.anchoredPosition = Vector2.zero;
                    checkmark.sizeDelta = new Vector2(20f, 20f);
                }
            }
            else
            {
                var obj = new GameObject("ModToggle", typeof(RectTransform), typeof(Image), typeof(Toggle));
                obj.transform.SetParent(parent, false);
                var rect = (RectTransform)obj.transform;
                rect.anchorMin = rect.anchorMax = new Vector2(0f, 0.5f);
                rect.pivot = new Vector2(0.5f, 0.5f);
                rect.anchoredPosition = new Vector2(28f, 0f);
                rect.sizeDelta = new Vector2(26f, 26f);

                var bg = obj.GetComponent<Image>();
                bg.color = FoundationGameTheme.Well;

                var checkObj = new GameObject("Checkmark", typeof(RectTransform), typeof(Image));
                checkObj.transform.SetParent(obj.transform, false);
                var cr = (RectTransform)checkObj.transform;
                cr.anchorMin = Vector2.zero;
                cr.anchorMax = Vector2.one;
                cr.offsetMin = new Vector2(4f, 4f);
                cr.offsetMax = new Vector2(-4f, -4f);
                var checkImg = checkObj.GetComponent<Image>();
                checkImg.color = FoundationGameTheme.Brass;

                toggle = obj.GetComponent<Toggle>();
                toggle.targetGraphic = bg;
                toggle.graphic = checkImg;
            }

            toggle.interactable = interactable;
            if (!interactable && toggle.targetGraphic != null)
                toggle.targetGraphic.color = new Color(0.65f, 0.65f, 0.65f, 0.7f);

            toggle.SetIsOnWithoutNotify(isOn);
            toggle.onValueChanged.AddListener(val => onChanged?.Invoke(val));
            return toggle;
        }

        private void OnApplyClicked()
        {
            int changed = CountStagedChanges(out int toEnable, out int toDisable);
            if (changed <= 0)
                return;

            UISounds.Button();

            var lines = new List<string>
            {
                "Changing enabled mods requires restarting Kingdom Inc to take effect."
            };

            if (toEnable > 0)
                lines.Add($"• #{toEnable}# mod{(toEnable == 1 ? "" : "s")} will be enabled (.dll)");
            if (toDisable > 0)
                lines.Add($"• #{toDisable}# mod{(toDisable == 1 ? "" : "s")} will be disabled (.dll.disabled)");

            lines.Add("");
            lines.Add("Would you like to restart the game now?");

            ShowThreeButtonWarning(
                "Restart Required",
                string.Join("\n", lines),
                choice =>
                {
                    if (choice == ButtonCancel)
                        return;

                    var applyResult = ModManagerService.ApplyChanges(stagedEnabled);
                    if (!applyResult.Succeeded)
                    {
                        string errBody = "Some mod files could not be updated:\n\n" + string.Join("\n", applyResult.Errors);
                        ReloadModsAndResetStaged();
                        StartCoroutine(ShowAlertNextFrame("Mod Manager Error", errBody));
                        return;
                    }

                    if (choice == ButtonRestartNow)
                    {
                        ModManagerService.RestartGame();
                        return;
                    }

                    // Restart Later: changes are saved/queued, return cleanly to Main Menu.
                    if (mainMenu != null)
                        mainMenu.ShowMainMenu();
                    else
                        HideImmediate();
                });
        }

        private void PromptRestartOnly()
        {
            ShowThreeButtonWarning(
                "Restart Required",
                "You have mod changes waiting for a game restart to take effect.\n\nWould you like to restart Kingdom Inc now?",
                choice =>
                {
                    if (choice == ButtonRestartNow)
                        ModManagerService.RestartGame();
                    else if (choice == ButtonRestartLater && mainMenu != null)
                        mainMenu.ShowMainMenu();
                });
        }

        internal static void ShowThreeButtonWarning(string title, string message, Action<string> onChoice)
        {
            string[] buttons = new[] { ButtonRestartNow, ButtonRestartLater, ButtonCancel };
            UIAlertWindow.Show(title, message, buttons, onChoice);
            FitAlertWindowForThreeButtons();
        }

        private static void FitAlertWindowForThreeButtons()
        {
            var alert = AccessTools.Field(typeof(UIAlertWindow), "_instance")?.GetValue(null) as UIAlertWindow;
            if (alert == null)
                return;

            var bodyText = AccessTools.Field(typeof(UIAlertWindow), "_body")?.GetValue(alert) as TMP_Text;
            var buttonsParent = AccessTools.Field(typeof(UIAlertWindow), "_buttonsParent")?.GetValue(alert) as RectTransform;
            if (bodyText == null || buttonsParent == null)
                return;

            var windowBody = bodyText.transform.parent as RectTransform;
            if (windowBody == null)
                return;

            if (!WidenedAlertActive)
            {
                SavedAlertBodyWidth = windowBody.sizeDelta.x;
                WidenedAlertActive = true;
            }

            // Compute total width required by all instantiated buttons + gaps
            float totalButtonWidth = 0f;
            int count = buttonsParent.childCount;
            for (int i = 0; i < count; i++)
            {
                var rt = buttonsParent.GetChild(i) as RectTransform;
                if (rt == null)
                    continue;
                var lbl = rt.GetComponentInChildren<TMP_Text>(true);
                if (lbl != null)
                {
                    lbl.ForceMeshUpdate();
                    rt.sizeDelta = new Vector2(Mathf.Max(110f, lbl.preferredWidth + 36f), rt.sizeDelta.y);
                }
                totalButtonWidth += rt.sizeDelta.x;
                if (i > 0)
                    totalButtonWidth += 20f;
            }

            float targetWidth = Mathf.Max(SavedAlertBodyWidth, totalButtonWidth + 72f);
            windowBody.sizeDelta = new Vector2(targetWidth, windowBody.sizeDelta.y);

            bodyText.ForceMeshUpdate();
            Vector2 preferred = bodyText.GetPreferredValues(targetWidth - 48f, 9999f);
            windowBody.sizeDelta = new Vector2(targetWidth, Mathf.Max(220f, preferred.y + 112f));

            // Center buttons horizontally inside buttonsParent while preserving left-to-right order:
            // UIAlertWindow creates children in reverse order (last button first at x=0, then leftward).
            // Re-layout them cleanly centered so Restart Now | Restart Later | Cancel sit symmetrically.
            float containerWidth = targetWidth - 32f; // Buttons parent has sizeDelta.x = -32
            float startRightX = -(containerWidth - totalButtonWidth) * 0.5f;
            float cursorX = startRightX;
            for (int i = 0; i < count; i++)
            {
                var rt = buttonsParent.GetChild(i) as RectTransform;
                if (rt == null)
                    continue;
                rt.anchoredPosition = new Vector2(cursorX, 0f);
                cursorX -= rt.sizeDelta.x + 20f;
            }
        }

        internal static void RestoreAlertWindowWidth()
        {
            if (!WidenedAlertActive)
                return;
            WidenedAlertActive = false;

            var alert = AccessTools.Field(typeof(UIAlertWindow), "_instance")?.GetValue(null) as UIAlertWindow;
            if (alert == null)
                return;
            var bodyText = AccessTools.Field(typeof(UIAlertWindow), "_body")?.GetValue(alert) as TMP_Text;
            var windowBody = bodyText != null ? bodyText.transform.parent as RectTransform : null;
            if (windowBody != null && SavedAlertBodyWidth > 0f)
                windowBody.sizeDelta = new Vector2(SavedAlertBodyWidth, windowBody.sizeDelta.y);
        }

        private System.Collections.IEnumerator ShowAlertNextFrame(string title, string body)
        {
            yield return null;
            UIAlertWindow.Show(title, body);
        }

        private void ApplyFont(TMP_Text target)
        {
            if (target == null || fontTemplate == null)
                return;
            target.font = fontTemplate.font;
            target.fontSharedMaterial = fontTemplate.fontSharedMaterial;
        }
    }
}
