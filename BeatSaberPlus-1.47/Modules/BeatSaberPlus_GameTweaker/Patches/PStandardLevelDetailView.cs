using BGLib.Polyglot;
using CP_SDK.Unity.Extensions;
using CP_SDK.XUI;
using HarmonyLib;
using HMUI;
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace BeatSaberPlus_GameTweaker.Patches
{
    internal class SongBrowserDeleteAlias : MonoBehaviour
    {

    }

    /// <summary>
    /// StandardLevelDetailView patcher
    /// </summary>
    [HarmonyPatch]
    internal class PStandardLevelDetailView : StandardLevelDetailView
    {
        internal static MethodBase TargetMethod()
        {
            return typeof(StandardLevelDetailView)
                .GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .FirstOrDefault(m => m.Name == nameof(StandardLevelDetailView.SetContent)
                    && m.GetParameters().Any(p => p.ParameterType == typeof(BeatmapLevel)));
        }
        /// <summary>
        /// StandardLevelDetailView instance
        /// </summary>
        private static StandardLevelDetailView m_StandardLevelDetailView = null;
        /// <summary>
        /// Delete UI controller instance
        /// </summary>
        private static DeleteSongUI m_DeleteSongUI = null;

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        /// <summary>
        /// Postfix on StandardLevelDetailView.SetContent
        /// </summary>
        /// <param name="__instance">StandardLevelDetailView instance</param>
        /// <param name="level">Selected beatmap level</param>
        internal static void Postfix(StandardLevelDetailView __instance, BeatmapLevel level)
        {
            m_StandardLevelDetailView = __instance;

            /// Apply delete song button state
            SetDeleteSongButtonEnabled(GTConfig.Instance.Enabled && GTConfig.Instance.LevelSelection.DeleteSongButton);

            if (m_DeleteSongUI != null && m_DeleteSongUI)
                m_DeleteSongUI.UpdateForLevel(level);

            /// Optional SongBrowser trashcan hiding
            Transform l_SongBrowserButton = null;
            var l_ActionButtons = GetActionButtonsContainer(__instance);
            if (l_ActionButtons)
            {
                l_SongBrowserButton = l_ActionButtons.Find("DeleteLevelButton_hoverHintText");

                if (l_SongBrowserButton && !l_SongBrowserButton.gameObject.GetComponent<SongBrowserDeleteAlias>())
                    l_SongBrowserButton.gameObject.AddComponent<SongBrowserDeleteAlias>();
                else if (!l_SongBrowserButton)
                    l_SongBrowserButton = Resources.FindObjectsOfTypeAll<SongBrowserDeleteAlias>().FirstOrDefault()?.transform;
            }

            if (l_SongBrowserButton)
            {
                if (GTConfig.Instance.Enabled && GTConfig.Instance.LevelSelection.DeleteSongBrowserTrashcan)
                {
                    l_SongBrowserButton.transform.localScale = Vector3.zero;
                    l_SongBrowserButton.transform.SetParent(null);
                }
                else if (l_ActionButtons)
                {
                    l_SongBrowserButton.transform.localScale = Vector3.one;
                    l_SongBrowserButton.transform.SetParent(l_ActionButtons, false);
                    l_SongBrowserButton.transform.SetAsFirstSibling();
                }
            }
        }

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        /// <summary>
        /// Set if the song delete button is enabled
        /// </summary>
        /// <param name="p_Enabled">New state</param>
        internal static void SetDeleteSongButtonEnabled(bool p_Enabled)
        {
            /// Wait until StandardLevelDetailView is ready
            if (m_StandardLevelDetailView == null || !m_StandardLevelDetailView)
                return;

            /// BetterSongList already provides a delete button
            if (p_Enabled && IPA.Loader.PluginManager.GetPluginFromId("BetterSongList") != null)
                p_Enabled = false;

            if (p_Enabled)
            {
                if (m_DeleteSongUI == null || !m_DeleteSongUI || m_DeleteSongUI.standardLevelDetailView != m_StandardLevelDetailView)
                {
                    if (m_DeleteSongUI != null && m_DeleteSongUI)
                        GameObject.Destroy(m_DeleteSongUI.gameObject);

                    var l_Holder = new GameObject("BeatSaberPlus_SongDeleteUI");
                    l_Holder.transform.SetParent(m_StandardLevelDetailView.transform, false);

                    m_DeleteSongUI = l_Holder.AddComponent<DeleteSongUI>();
                    m_DeleteSongUI.Initialize(m_StandardLevelDetailView);
                }

                m_DeleteSongUI.UpdateForLevel(m_StandardLevelDetailView._beatmapLevel);
            }
            else if (m_DeleteSongUI != null)
            {
                if (m_DeleteSongUI)
                    GameObject.Destroy(m_DeleteSongUI.gameObject);

                m_DeleteSongUI = null;
            }
        }

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        /// <summary>
        /// Resolve the action buttons layout container on StandardLevelDetailView
        /// </summary>
        private static Transform GetActionButtonsContainer(StandardLevelDetailView p_View)
        {
            if (p_View == null || !p_View)
                return null;

            if (p_View._actionButton != null && p_View._actionButton.transform.parent != null)
                return p_View._actionButton.transform.parent;

            if (p_View._practiceButton != null && p_View._practiceButton.transform.parent != null)
                return p_View._practiceButton.transform.parent;

            return p_View.transform.Find("ActionButtons");
        }

        /// <summary>
        /// Validate that a BeatmapLevel is a deletable custom level and resolve its exact folder path safely.
        /// Guarantees OST, DLC, WIP, and non-custom folders can never be deleted.
        /// </summary>
        private static bool TryGetSafeCustomLevelFolder(BeatmapLevel p_Level, out string p_FolderPath)
        {
            p_FolderPath = null;
            if (p_Level == null || string.IsNullOrEmpty(p_Level.levelID))
                return false;

            /// Must carry the custom_level_ prefix
            if (!CP_SDK_BS.Game.Levels.LevelID_IsCustom(p_Level.levelID))
                return false;

            /// Custom levels use FileSystemPreviewMediaData
            if (!(p_Level.previewMediaData is FileSystemPreviewMediaData l_FSP))
                return false;

            var l_MediaPath = !string.IsNullOrEmpty(l_FSP._previewAudioClipPath)
                ? l_FSP._previewAudioClipPath
                : l_FSP._coverSpritePath;

            if (string.IsNullOrEmpty(l_MediaPath))
                return false;

            try
            {
                var l_Folder = Path.GetDirectoryName(l_MediaPath);
                if (string.IsNullOrEmpty(l_Folder) || !Directory.Exists(l_Folder))
                    return false;

                var l_FullFolder = Path.GetFullPath(l_Folder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                var l_CustomRoot = Path.GetFullPath(CustomLevelPathHelper.customLevelsDirectoryPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

                /// Never delete CustomWIPLevels
                if (l_FullFolder.IndexOf("CustomWIPLevels", StringComparison.OrdinalIgnoreCase) >= 0)
                    return false;

                /// Must be a strict subdirectory inside CustomLevels (never the root or anything outside)
                if (!l_FullFolder.StartsWith(l_CustomRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    return false;

                /// Must contain Beat Saber's Info.dat / info.dat level descriptor
                var l_HasInfoDat = File.Exists(Path.Combine(l_FullFolder, CustomLevelPathHelper.kStandardLevelInfoFilename))
                                || File.Exists(Path.Combine(l_FullFolder, "info.dat"))
                                || File.Exists(Path.Combine(l_FullFolder, "Info.dat"));
                if (!l_HasInfoDat)
                    return false;

                p_FolderPath = l_FullFolder;
                return true;
            }
            catch (Exception l_Exception)
            {
                Logger.Instance.Error("[GameTweaker][PStandardLevelDetailView.TryGetSafeCustomLevelFolder] Failed to validate path:");
                Logger.Instance.Error(l_Exception);
                return false;
            }
        }

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        /// <summary>
        /// Manages the Delete Song button and confirmation overlay modal on StandardLevelDetailView
        /// </summary>
        internal class DeleteSongUI : MonoBehaviour
        {
            public StandardLevelDetailView standardLevelDetailView { get; private set; }

            private Button      m_DeleteButton;
            private GameObject  m_ConfirmModalRoot;
            private XUIText     m_ConfirmText;
            private BeatmapLevel m_PendingDeleteLevel;

            private static Sprite m_DeleteSprite;

            ////////////////////////////////////////////////////////////////////////////
            ////////////////////////////////////////////////////////////////////////////

            /// <summary>
            /// Build delete button and confirmation modal
            /// </summary>
            internal void Initialize(StandardLevelDetailView p_DetailView)
            {
                standardLevelDetailView = p_DetailView;

                CreateDeleteButton();
                CreateConfirmationModal();
            }

            /// <summary>
            /// Update button visibility for the currently selected level
            /// </summary>
            internal void UpdateForLevel(BeatmapLevel p_Level)
            {
                HideConfirmationModal();

                if (m_DeleteButton == null || !m_DeleteButton)
                    return;

                bool l_CanDelete = GTConfig.Instance.Enabled
                                && GTConfig.Instance.LevelSelection.DeleteSongButton
                                && TryGetSafeCustomLevelFolder(p_Level, out _);

                m_DeleteButton.gameObject.SetActive(l_CanDelete);
            }

            private void OnDisable()
            {
                HideConfirmationModal();
            }

            private void OnDestroy()
            {
                if (m_DeleteButton != null && m_DeleteButton)
                    GameObject.Destroy(m_DeleteButton.gameObject);

                if (m_ConfirmModalRoot != null && m_ConfirmModalRoot)
                    GameObject.Destroy(m_ConfirmModalRoot);

                m_DeleteButton      = null;
                m_ConfirmModalRoot  = null;
                m_PendingDeleteLevel = null;
            }

            ////////////////////////////////////////////////////////////////////////////
            ////////////////////////////////////////////////////////////////////////////

            private void CreateDeleteButton()
            {
                var l_ActionButtons = GetActionButtonsContainer(standardLevelDetailView);
                if (l_ActionButtons == null)
                    return;

                var l_Template = standardLevelDetailView._practiceButton != null
                    ? standardLevelDetailView._practiceButton
                    : standardLevelDetailView._actionButton;

                if (l_Template == null)
                    return;

                var l_ButtonGO = GameObject.Instantiate(l_Template.gameObject, l_ActionButtons, false);
                l_ButtonGO.name = "BeatSaberPlus_SongDeleteButton";
                l_ButtonGO.transform.SetAsFirstSibling();

                /// Strip any localization components so Polyglot doesn't overwrite text
                foreach (var l_Localized in l_ButtonGO.GetComponentsInChildren<LocalizedTextMeshProUGUI>(true))
                    GameObject.DestroyImmediate(l_Localized);

                m_DeleteButton = l_ButtonGO.GetComponent<Button>();
                m_DeleteButton.onClick = new Button.ButtonClickedEvent();
                m_DeleteButton.onClick.AddListener(OnDeleteButtonClicked);
                m_DeleteButton.interactable = true;

                if (m_DeleteSprite == null)
                {
                    var l_Raw = CP_SDK.Misc.Resources.FromRelPath(Assembly.GetExecutingAssembly(), "BeatSaberPlus_GameTweaker.Resources.Delete.png");
                    if (l_Raw != null && l_Raw.Length > 0)
                        m_DeleteSprite = CP_SDK.Unity.SpriteU.CreateFromRaw(l_Raw);
                }

                /// Hide any cloned text labels when we have the trashcan icon
                var l_Texts = l_ButtonGO.GetComponentsInChildren<TextMeshProUGUI>(true);
                if (m_DeleteSprite != null)
                {
                    foreach (var l_Text in l_Texts)
                        l_Text.gameObject.SetActive(false);

                    /// Reuse existing Icon image on cloned practice button, or create one
                    var l_IconTransform = l_ButtonGO.transform.Find("Content/Icon") ?? l_ButtonGO.transform.Find("Icon");
                    Image l_IconImage = l_IconTransform != null ? l_IconTransform.GetComponent<Image>() : null;

                    if (l_IconImage == null)
                    {
                        var l_ContentParent = l_ButtonGO.transform.Find("Content") ?? l_ButtonGO.transform;
                        var l_IconGO = new GameObject("Icon", CP_SDK.UI.UISystem.Override_UnityComponent_Image);
                        l_IconGO.layer = l_ButtonGO.layer;
                        l_IconGO.transform.SetParent(l_ContentParent, false);

                        var l_IconRect = l_IconGO.GetComponent<RectTransform>();
                        l_IconRect.anchorMin        = new Vector2(0.5f, 0.5f);
                        l_IconRect.anchorMax        = new Vector2(0.5f, 0.5f);
                        l_IconRect.anchoredPosition = Vector2.zero;
                        l_IconRect.sizeDelta        = new Vector2(4.2f, 4.2f);

                        l_IconImage = l_IconGO.GetComponent<Image>();
                        l_IconImage.material = CP_SDK.UI.UISystem.Override_GetUIMaterial();
                    }

                    l_IconImage.gameObject.SetActive(true);
                    l_IconImage.sprite          = m_DeleteSprite;
                    l_IconImage.preserveAspect  = true;
                    l_IconImage.raycastTarget   = false;
                    l_IconImage.color           = new Color(1.0f, 0.45f, 0.45f, 1.0f);
                }
                else if (l_Texts.Length > 0)
                {
                    l_Texts[0].text = "Del";
                }

                l_ButtonGO.SetActive(false);
            }

            private void CreateConfirmationModal()
            {
                m_ConfirmModalRoot = new GameObject("BeatSaberPlus_DeleteConfirmModal", typeof(RectTransform), CP_SDK.UI.UISystem.Override_UnityComponent_Image);
                m_ConfirmModalRoot.layer = CP_SDK.UI.UISystem.UILayer;
                m_ConfirmModalRoot.transform.SetParent(standardLevelDetailView.transform, false);

                var l_Rect = m_ConfirmModalRoot.GetComponent<RectTransform>();
                l_Rect.anchorMin        = Vector2.zero;
                l_Rect.anchorMax        = Vector2.one;
                l_Rect.pivot            = new Vector2(0.5f, 0.5f);
                l_Rect.anchoredPosition = Vector2.zero;
                l_Rect.sizeDelta        = Vector2.zero;

                var l_Backdrop = m_ConfirmModalRoot.GetComponent(CP_SDK.UI.UISystem.Override_UnityComponent_Image) as Image;
                if (l_Backdrop != null)
                {
                    l_Backdrop.material                 = CP_SDK.UI.UISystem.Override_GetUIMaterial();
                    l_Backdrop.raycastTarget            = true;
                    l_Backdrop.pixelsPerUnitMultiplier  = 1;
                    l_Backdrop.type                     = Image.Type.Sliced;
                    l_Backdrop.sprite                   = CP_SDK.UI.UISystem.GetUIRoundBGSprite();
                    l_Backdrop.color                    = ColorU.WithAlpha(Color.black, 0.88f);
                }

                Templates.ModalRectLayout(
                    XUIHLayout.Make(
                        XUIText.Make("Delete song?")
                            .SetAlign(TextAlignmentOptions.Center)
                            .SetColor(Color.white)
                            .SetFontSize(3.6f)
                            .SetWrapping(true)
                            .Bind(ref m_ConfirmText)
                    )
                    .OnReady(x =>
                    {
                        x.HOrVLayoutGroup.childForceExpandWidth = true;
                        x.CSizeFitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
                    }),

                    XUIHLayout.Make(
                        XUIPrimaryButton.Make("Delete", OnConfirmDeleteClicked).SetWidth(24.0f),
                        XUISecondaryButton.Make("Cancel", HideConfirmationModal).SetWidth(24.0f)
                    )
                    .SetPadding(0)
                    .SetSpacing(4.0f)
                )
                .BuildUI(m_ConfirmModalRoot.transform);

                m_ConfirmModalRoot.SetActive(false);
            }

            ////////////////////////////////////////////////////////////////////////////
            ////////////////////////////////////////////////////////////////////////////

            private void OnDeleteButtonClicked()
            {
                var l_Level = standardLevelDetailView != null ? standardLevelDetailView._beatmapLevel : null;
                if (!TryGetSafeCustomLevelFolder(l_Level, out _))
                    return;

                m_PendingDeleteLevel = l_Level;

                var l_SongName  = CP_SDK.Unity.TextMeshProU.EscapeString(l_Level.songName ?? "Unknown");
                var l_Mapper    = CP_SDK.Unity.TextMeshProU.EscapeString(l_Level.allMappers?.FirstOrDefault() ?? l_Level.songAuthorName ?? "Unknown");
                var l_Message   = $"Are you sure you want to delete\n<color=#FFFFCC>{l_SongName}</color>\nby {l_Mapper}?";

                m_ConfirmText?.SetText(l_Message);

                if (m_ConfirmModalRoot != null && m_ConfirmModalRoot)
                {
                    m_ConfirmModalRoot.transform.SetAsLastSibling();
                    m_ConfirmModalRoot.SetActive(true);
                }
            }

            private void HideConfirmationModal()
            {
                m_PendingDeleteLevel = null;

                if (m_ConfirmModalRoot != null && m_ConfirmModalRoot)
                    m_ConfirmModalRoot.SetActive(false);
            }

            private void OnConfirmDeleteClicked()
            {
                var l_Level = m_PendingDeleteLevel ?? (standardLevelDetailView != null ? standardLevelDetailView._beatmapLevel : null);
                HideConfirmationModal();

                if (!TryGetSafeCustomLevelFolder(l_Level, out var l_FolderPath))
                    return;

                try
                {
                    var l_LevelCollectionVC = Resources.FindObjectsOfTypeAll<LevelCollectionViewController>().FirstOrDefault();
                    var l_TableView         = l_LevelCollectionVC != null ? l_LevelCollectionVC.GetComponentInChildren<TableView>() : null;

                    int l_IndexOfTopCell = 0;
                    if (l_TableView != null && l_TableView.visibleCells != null && l_TableView.visibleCells.Any())
                        l_IndexOfTopCell = l_TableView.visibleCells.Min(x => x.idx);

                    /// Unload preview media handles before deleting files
                    try
                    {
                        l_Level.previewMediaData?.UnloadPreviewAudioClip();
                        l_Level.previewMediaData?.UnloadCoverSprite();
                    }
                    catch { }

                    /// Use SongCore.Loader.Instance.DeleteSong if SongCore is installed, else delete folder directly
                    if (!TryDeleteViaSongCore(l_FolderPath))
                    {
                        Directory.Delete(l_FolderPath, true);
                        Logger.Instance.Info($"[GameTweaker] Deleted custom level folder: {l_FolderPath}");

                        CP_SDK_BS.Game.Levels.ReloadSongs(false, () =>
                        {
                            try
                            {
                                var l_FilteringNav = Resources.FindObjectsOfTypeAll<LevelFilteringNavigationController>().FirstOrDefault();
                                l_FilteringNav?.UpdateCustomSongs();

                                if (l_TableView != null && l_TableView)
                                    l_TableView.ScrollToCellWithIdx(Mathf.Max(0, l_IndexOfTopCell), TableView.ScrollPositionType.Beginning, false);
                            }
                            catch (Exception l_RefreshEx)
                            {
                                Logger.Instance.Error("[GameTweaker] Failed to refresh level list after deletion:");
                                Logger.Instance.Error(l_RefreshEx);
                            }
                        });
                    }
                    else
                    {
                        Logger.Instance.Info($"[GameTweaker] Deleted custom level via SongCore: {l_FolderPath}");

                        if (l_TableView != null && l_TableView)
                            l_TableView.ScrollToCellWithIdx(Mathf.Max(0, l_IndexOfTopCell), TableView.ScrollPositionType.Beginning, false);
                    }
                }
                catch (Exception l_Exception)
                {
                    Logger.Instance.Error($"[GameTweaker] Failed to delete custom level '{l_FolderPath}':");
                    Logger.Instance.Error(l_Exception);
                }
            }

            private static bool TryDeleteViaSongCore(string p_FolderPath)
            {
                try
                {
                    var l_LoaderType = Type.GetType("SongCore.Loader, SongCore");
                    if (l_LoaderType == null)
                        return false;

                    var l_InstanceField = l_LoaderType.GetField("Instance", BindingFlags.Public | BindingFlags.Static);
                    var l_Instance = l_InstanceField != null
                        ? l_InstanceField.GetValue(null)
                        : l_LoaderType.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
                    if (l_Instance == null)
                        return false;

                    var l_DeleteMethod = l_LoaderType.GetMethod("DeleteSong", new[] { typeof(string), typeof(bool) });
                    if (l_DeleteMethod != null)
                    {
                        l_DeleteMethod.Invoke(l_Instance, new object[] { p_FolderPath, true });
                        return true;
                    }

                    var l_DeleteMethod1 = l_LoaderType.GetMethod("DeleteSong", new[] { typeof(string) });
                    if (l_DeleteMethod1 != null)
                    {
                        l_DeleteMethod1.Invoke(l_Instance, new object[] { p_FolderPath });
                        return true;
                    }
                }
                catch (Exception l_Exception)
                {
                    Logger.Instance.Warning($"[GameTweaker] SongCore DeleteSong fallback triggered: {l_Exception.Message}");
                }

                return false;
            }
        }
    }
}
