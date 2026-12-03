using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace ASK.Lab.AvatarOptimizer
{
    internal sealed class TextureRow
    {
        public Texture2D texture;
        public string path;
        public int currentSize;
        public int targetSize;
        public int maxAvailableSize;
        public int originalMaxSize;
        public string status;
    }

    [FilePath("ProjectSettings/ASKLabAvatarOptimizerSettings.asset", FilePathAttribute.Location.ProjectFolder)]
    internal sealed class AvatarOptimizerSettings : ScriptableSingleton<AvatarOptimizerSettings>
    {
        [SerializeField] private int bulkTargetSize = 2048;
        [SerializeField] private int languageIndex = 0;
        public int BulkTargetSize { get { return bulkTargetSize; } set { bulkTargetSize = value; Save(true); } }
        public int LanguageIndex { get { return languageIndex; } set { languageIndex = Mathf.Clamp(value, 0, 8); Save(true); } }
    }

    public sealed class AvatarOptimizerWindow : EditorWindow
    {
        private const string MenuPath = "ASK.Lab/アバター軽量化ツール";
        private static readonly int[] SizeValues = { 16384, 8192, 4096, 2048, 1024, 512, 256, 128, 64, 32 };

        [SerializeField] private GameObject avatarRoot;
        private readonly List<TextureRow> rows = new List<TextureRow>();
        private Vector2 listScroll;
        private int bulkTargetSize = 2048;
        private string scanMessage = "";
        private MessageType scanMessageType = MessageType.Info;
        private bool hasScanned;
        private int languageIndex;

        private string T(string key) { return OptimizerLocalization.Get(languageIndex, key); }

        [MenuItem(MenuPath)]
        public static void Open()
        {
            AvatarOptimizerWindow window = GetWindow<AvatarOptimizerWindow>("Avatar Optimizer");
            window.minSize = new Vector2(900, 720);
            window.Show();
        }

        private void OnEnable()
        {
            bulkTargetSize = AvatarOptimizerSettings.instance.BulkTargetSize;
            languageIndex = AvatarOptimizerSettings.instance.LanguageIndex;
            scanMessage = T("initialScan");
        }

        private void OnGUI()
        {
            DrawHeaderBanner();
            GUILayout.Space(GetHeaderBannerHeight() + 6f);
            DrawHeader();
            EditorGUILayout.Space(8);
            DrawAvatarPicker();
            EditorGUILayout.Space(8);
            DrawTextureList();
            EditorGUILayout.Space(8);
            DrawUsageGuide();
        }

        private float GetHeaderBannerHeight()
        {
            Texture2D banner = Resources.Load<Texture2D>("ASKLabOptimizerHeader");
            if (banner == null || banner.width <= 0) return 76f;
            // Match the source aspect ratio exactly so lettering and the cat are never stretched.
            return position.width * banner.height / banner.width;
        }

        private void DrawHeaderBanner()
        {
            Texture2D banner = Resources.Load<Texture2D>("ASKLabOptimizerHeader");
            if (banner == null) return;

            float height = GetHeaderBannerHeight();
            GUI.DrawTexture(new Rect(0f, 0f, position.width, height), banner, ScaleMode.ScaleToFit, true);
        }

        private void DrawHeader()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.FlexibleSpace();
                EditorGUILayout.LabelField(T("language"), GUILayout.Width(95));
                EditorGUI.BeginChangeCheck();
                int nextLanguage = EditorGUILayout.Popup(languageIndex, OptimizerLocalization.LanguageNames, GUILayout.Width(170));
                if (EditorGUI.EndChangeCheck())
                {
                    languageIndex = nextLanguage;
                    AvatarOptimizerSettings.instance.LanguageIndex = languageIndex;
                    if (!hasScanned) scanMessage = T("initialScan");
                    else if (avatarRoot != null) ScanAvatarTextures();
                    Repaint();
                }
            }
        }

        private void DrawAvatarPicker()
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUI.BeginChangeCheck();
                avatarRoot = (GameObject)EditorGUILayout.ObjectField(T("avatar"), avatarRoot, typeof(GameObject), true);
                if (EditorGUI.EndChangeCheck())
                {
                    rows.Clear();
                    hasScanned = false;
                    scanMessage = T("avatarChanged");
                    scanMessageType = MessageType.Info;
                }

                using (new EditorGUI.DisabledScope(avatarRoot == null))
                {
                    if (GUILayout.Button(T("detect"), GUILayout.Height(30))) ScanAvatarTextures();
                }
                EditorGUILayout.HelpBox(scanMessage, scanMessageType);
            }
        }

        private void DrawTextureList()
        {
            EditorGUILayout.LabelField(T("textureList"), EditorStyles.boldLabel);
            if (!hasScanned)
            {
                EditorGUILayout.HelpBox(T("scanHint"), MessageType.None);
                return;
            }

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.BeginHorizontal();
                GUILayout.Label(T("bulkTitle"), EditorStyles.boldLabel);
                GUILayout.FlexibleSpace();
                GUILayout.Label(T("bulkTarget"), GUILayout.Width(175));
                int maximum = rows.Where(r => r.currentSize > 0).Select(r => r.maxAvailableSize).DefaultIfEmpty(2048).Max();
                int[] bulkOptions = GetAllowedSizes(maximum);
                if (bulkOptions.Length == 0) bulkOptions = new[] { maximum };
                int popupIndex = Array.IndexOf(bulkOptions, bulkTargetSize);
                if (popupIndex < 0) popupIndex = Mathf.Clamp(Array.IndexOf(bulkOptions, 2048), 0, bulkOptions.Length - 1);
                popupIndex = EditorGUILayout.Popup(popupIndex, bulkOptions.Select(v => v.ToString()).ToArray(), GUILayout.Width(100));
                bulkTargetSize = bulkOptions[popupIndex];
                AvatarOptimizerSettings.instance.BulkTargetSize = bulkTargetSize;
                using (new EditorGUI.DisabledScope(!rows.Any(r => r.currentSize > 0)))
                {
                    if (GUILayout.Button(T("bulkSet"), GUILayout.Width(110))) SetAllTargetSizes(bulkTargetSize);
                }
                EditorGUILayout.EndHorizontal();

                EditorGUILayout.Space(5);
                DrawListHeader();
                listScroll = EditorGUILayout.BeginScrollView(listScroll, GUILayout.MinHeight(180), GUILayout.MaxHeight(360));
                for (int i = 0; i < rows.Count; i++) DrawTextureRow(rows[i], i);
                EditorGUILayout.EndScrollView();

                List<TextureRow> pendingRows = rows.Where(r => r.currentSize > 0 && r.targetSize != r.currentSize).ToList();
                if (pendingRows.Count > 0)
                {
                    EditorGUILayout.LabelField(string.Format(T("unappliedCount"), pendingRows.Count), GetRedLabelStyle());
                    foreach (TextureRow pending in pendingRows)
                        EditorGUILayout.LabelField("・" + pending.texture.name + "：" + pending.currentSize + " → " + pending.targetSize + "（" + T("unapplied") + "）", GetRedLabelStyle());
                }
                else
                {
                    EditorGUILayout.LabelField(T("nothingUnapplied"), EditorStyles.miniLabel);
                }

                EditorGUILayout.BeginHorizontal();
                GUILayout.FlexibleSpace();
                using (new EditorGUI.DisabledScope(pendingRows.Count == 0))
                {
                    if (GUILayout.Button(T("applyAll"), GUILayout.Height(40), GUILayout.Width(240))) ApplyPendingChanges();
                }
                EditorGUILayout.EndHorizontal();
            }
        }

        private void DrawListHeader()
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            GUILayout.Label(T("textureName"), GUILayout.MinWidth(180));
            GUILayout.Label(T("currentValue"), GUILayout.Width(100));
            GUILayout.Label(T("targetValue"), GUILayout.Width(130));
            GUILayout.Label(T("status"), GUILayout.Width(110));
            EditorGUILayout.EndHorizontal();
        }

        private void DrawTextureRow(TextureRow row, int index)
        {
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.ObjectField(row.texture, typeof(Texture2D), false, GUILayout.MinWidth(180));
            EditorGUILayout.LabelField(row.currentSize > 0 ? row.currentSize.ToString() : "—", GUILayout.Width(100));
            int[] allowedSizes = GetAllowedSizes(row.maxAvailableSize);
            if (allowedSizes.Length == 0) allowedSizes = new[] { Mathf.Max(1, row.currentSize) };
            int popupIndex = Array.IndexOf(allowedSizes, row.targetSize);
            if (popupIndex < 0) popupIndex = Array.IndexOf(allowedSizes, row.currentSize);
            if (popupIndex < 0) popupIndex = 0;
            using (new EditorGUI.DisabledScope(row.currentSize <= 0))
            {
                popupIndex = EditorGUILayout.Popup(popupIndex, allowedSizes.Select(v => v.ToString()).ToArray(), GUILayout.Width(130));
                row.targetSize = allowedSizes[Mathf.Clamp(popupIndex, 0, allowedSizes.Length - 1)];
            }

            string status = row.currentSize <= 0 ? T("unsupported") : (row.targetSize == row.currentSize ? T("unchanged") : T("pending"));
            row.status = status;
            GUIStyle style = row.targetSize != row.currentSize && row.currentSize > 0 ? GetRedLabelStyle() : EditorStyles.miniLabel;
            EditorGUILayout.LabelField(status, style, GUILayout.Width(110));
            EditorGUILayout.EndHorizontal();
        }

        private void DrawUsageGuide()
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField(T("guideTitle"), EditorStyles.boldLabel);
                EditorGUILayout.LabelField(T("guide2048"), EditorStyles.wordWrappedMiniLabel);
                EditorGUILayout.LabelField(T("guide1024"), EditorStyles.wordWrappedMiniLabel);
                EditorGUILayout.LabelField(T("guide512"), EditorStyles.wordWrappedMiniLabel);
                EditorGUILayout.LabelField(T("guideNote"), EditorStyles.wordWrappedMiniLabel);
                EditorGUILayout.Space(5);
                EditorGUILayout.LabelField(T("howTo"), EditorStyles.boldLabel);
                EditorGUILayout.LabelField(T("step1"), EditorStyles.wordWrappedMiniLabel);
                EditorGUILayout.LabelField(T("step2"), EditorStyles.wordWrappedMiniLabel);
                EditorGUILayout.LabelField(T("step3"), EditorStyles.wordWrappedMiniLabel);
            }
        }

        private void ScanAvatarTextures()
        {
            rows.Clear();
            if (avatarRoot == null) return;

            HashSet<Texture2D> found = new HashSet<Texture2D>();
            Renderer[] renderers = avatarRoot.GetComponentsInChildren<Renderer>(true);
            foreach (Renderer renderer in renderers)
            {
                if (renderer == null) continue;
                foreach (Material material in renderer.sharedMaterials)
                {
                    if (material == null) continue;
                    string[] properties;
                    try { properties = material.GetTexturePropertyNames(); }
                    catch (Exception ex) { Debug.LogWarning("[ASK.Lab Avatar Optimizer] Material scan failed: " + material.name + " / " + ex.Message); continue; }
                    foreach (string property in properties)
                    {
                        Texture2D texture = material.GetTexture(property) as Texture2D;
                        if (texture != null) found.Add(texture);
                    }
                }
            }

            foreach (Texture2D texture in found.OrderBy(t => t.name, StringComparer.OrdinalIgnoreCase))
            {
                string path = AssetDatabase.GetAssetPath(texture);
                TextureImporter importer = string.IsNullOrEmpty(path) ? null : AssetImporter.GetAtPath(path) as TextureImporter;
                if (importer == null)
                {
                    rows.Add(new TextureRow { texture = texture, path = path, currentSize = 0, targetSize = 0, status = "対象外" });
                    continue;
                }
                int current = importer.maxTextureSize;
                OriginalTextureStateStore.GetOrCreate(path, importer);
                int maxAvailable = OriginalTextureStateStore.GetMaxAvailableSize(path, importer);
                int originalMax = OriginalTextureStateStore.GetOriginalMaxSize(path, importer);
                rows.Add(new TextureRow { texture = texture, path = path, currentSize = current, targetSize = current, maxAvailableSize = maxAvailable, originalMaxSize = originalMax, status = T("unchanged") });
            }

            hasScanned = true;
            int supported = rows.Count(r => r.currentSize > 0);
            scanMessage = string.Format(T("detected"), found.Count, supported);
            scanMessageType = supported == 0 ? MessageType.Warning : MessageType.Info;
        }

        private static int[] GetAllowedSizes(int maximum)
        {
            List<int> values = SizeValues.Where(v => v <= maximum).ToList();
            // Preserve a non-standard per-texture maximum as a valid no-change option.
            if (maximum > 0 && !values.Contains(maximum)) values.Add(maximum);
            return values.OrderByDescending(v => v).ToArray();
        }

        private void SetAllTargetSizes(int requestedSize)
        {
            foreach (TextureRow row in rows)
            {
                if (row.currentSize <= 0) continue;
                // Never set a target above this texture's own source/original limit.
                row.targetSize = Mathf.Min(requestedSize, row.maxAvailableSize);
            }
        }

        private void ApplyPendingChanges()
        {
            List<TextureRow> pendingChanges = rows.Where(r => r.currentSize > 0 && r.targetSize != r.currentSize).ToList();
            if (pendingChanges.Count == 0)
            {
                EditorUtility.DisplayDialog(T("noChangeTitle"), T("noChangeBody"), T("ok"));
                return;
            }

            Dictionary<string, TextureRow> unique = new Dictionary<string, TextureRow>(StringComparer.OrdinalIgnoreCase);
            foreach (TextureRow row in pendingChanges)
            {
                if (string.IsNullOrEmpty(row.path))
                {
                    EditorUtility.DisplayDialog(T("unsupportedTitle"), string.Format(T("unsupportedBody"), row.texture.name), T("ok"));
                    return;
                }
                if (unique.ContainsKey(row.path))
                {
                    if (unique[row.path].targetSize != row.targetSize)
                    {
                        EditorUtility.DisplayDialog(T("invalidTargetTitle"), string.Format(T("invalidTargetBody"), row.texture.name), T("ok"));
                        return;
                    }
                    continue;
                }
                unique.Add(row.path, row);
            }

            foreach (TextureRow row in unique.Values)
            {
                if (!GetAllowedSizes(row.maxAvailableSize).Contains(row.targetSize))
                {
                    EditorUtility.DisplayDialog(T("invalidTargetTitle"), string.Format(T("invalidTargetBody"), row.texture.name), T("ok"));
                    return;
                }
            }

            string preview = BuildChangeSummary(unique.Values.ToList(), false);
            bool sharedRisk = unique.Values.Any(IsReferencedOutsideAvatar);
            string warning = "\n\n" + T("sharedWarning");
            if (sharedRisk) warning += "\n" + T("sharedDetected");
            if (!EditorUtility.DisplayDialog(T("confirmTitle"), preview + warning + "\n\n" + T("confirmApplyBody"), T("applyAll"), T("cancel"))) return;

            List<TextureRollbackEntry> rollbackEntries = new List<TextureRollbackEntry>();
            foreach (TextureRow row in unique.Values)
            {
                TextureImporter importer = AssetImporter.GetAtPath(row.path) as TextureImporter;
                if (importer == null) continue;
                rollbackEntries.Add(new TextureRollbackEntry { assetPath = row.path, originalMaxTextureSize = importer.maxTextureSize, optimizedMaxTextureSize = row.targetSize });
            }

            List<TextureRollbackEntry> changed = new List<TextureRollbackEntry>();
            try
            {
                foreach (TextureRollbackEntry entry in rollbackEntries)
                {
                    TextureImporter importer = AssetImporter.GetAtPath(entry.assetPath) as TextureImporter;
                    if (importer == null) throw new InvalidOperationException("TextureImporterを取得できません: " + entry.assetPath);
                    importer.maxTextureSize = entry.optimizedMaxTextureSize;
                    changed.Add(entry);
                    importer.SaveAndReimport();
                }
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                bool rollbackOk = Rollback(changed);
                EditorUtility.DisplayDialog(T("applyErrorTitle"), string.Format(T("applyErrorBody"), rollbackOk ? T("success") : T("partialFailure"), ex.Message), T("ok"));
                ScanAvatarTextures();
                return;
            }

            foreach (TextureRow row in unique.Values)
            {
                TextureImporter importer = AssetImporter.GetAtPath(row.path) as TextureImporter;
                if (importer != null) row.currentSize = importer.maxTextureSize;
                row.targetSize = row.currentSize;
                row.status = T("unchanged");
            }
            EditorUtility.DisplayDialog(T("applyCompleteTitle"), T("applyCompleteBody"), T("ok"));
        }

        private bool IsReferencedOutsideAvatar(TextureRow row)
        {
            // Conservative project-wide check: if any material outside the selected avatar references the same texture,
            // the import setting is shared. This scan is advisory and does not block the user.
            string[] materialGuids = AssetDatabase.FindAssets("t:Material");
            HashSet<Material> avatarMaterials = new HashSet<Material>();
            foreach (Renderer renderer in avatarRoot.GetComponentsInChildren<Renderer>(true))
                foreach (Material material in renderer.sharedMaterials) if (material != null) avatarMaterials.Add(material);

            foreach (string guid in materialGuids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (material == null || avatarMaterials.Contains(material)) continue;
                try
                {
                    foreach (string property in material.GetTexturePropertyNames())
                    {
                        Texture texture = material.GetTexture(property);
                        if (texture != null && AssetDatabase.GetAssetPath(texture) == row.path) return true;
                    }
                }
                catch { /* An unsupported shader/material is ignored by this advisory scan. */ }
            }
            return false;
        }

        private static string BuildChangeSummary(List<TextureRow> changedRows, bool includeHeader)
        {
            List<string> lines = new List<string>();
            if (includeHeader) lines.Add("変更前 → 変換後");
            foreach (TextureRow row in changedRows.Take(18))
                lines.Add(row.texture.name + "：" + row.currentSize + " → " + row.targetSize);
            if (changedRows.Count > 18) lines.Add("ほか " + (changedRows.Count - 18) + "件");
            return string.Join("\n", lines.ToArray());
        }

        private bool Rollback(List<TextureRollbackEntry> changed)
        {
            bool success = true;
            for (int i = changed.Count - 1; i >= 0; i--)
            {
                try
                {
                    TextureImporter importer = AssetImporter.GetAtPath(changed[i].assetPath) as TextureImporter;
                    if (importer == null) { success = false; continue; }
                    importer.maxTextureSize = changed[i].originalMaxTextureSize;
                    importer.SaveAndReimport();
                }
                catch (Exception ex) { success = false; Debug.LogException(ex); }
            }
            return success;
        }

        private static GUIStyle GetRedLabelStyle()
        {
            GUIStyle style = new GUIStyle(EditorStyles.boldLabel);
            style.normal.textColor = new Color(0.85f, 0.12f, 0.12f);
            return style;
        }
    }

    public static class AvatarOptimizerExport
    {
        [MenuItem("ASK.Lab/エクスポート/BOOTH用UnityPackageを書き出す")]
        public static void ExportBoothPackage()
        {
            string destination = EditorUtility.SaveFilePanel("BOOTH用UnityPackageを書き出す", "", "ASKLab-AvatarOptimizer.unitypackage", "unitypackage");
            if (string.IsNullOrEmpty(destination)) return;
            string[] assetPaths = { "Assets/ASK.Lab/AvatarOptimizer" };
            AssetDatabase.ExportPackage(assetPaths, destination, ExportPackageOptions.Recurse | ExportPackageOptions.IncludeDependencies);
            EditorUtility.RevealInFinder(destination);
            EditorUtility.DisplayDialog(OptimizerLocalization.Get(AvatarOptimizerSettings.instance.LanguageIndex, "exportCompleteTitle"), OptimizerLocalization.Get(AvatarOptimizerSettings.instance.LanguageIndex, "exportCompleteBody") + "\n" + destination, OptimizerLocalization.Get(AvatarOptimizerSettings.instance.LanguageIndex, "ok"));
        }
    }
}
