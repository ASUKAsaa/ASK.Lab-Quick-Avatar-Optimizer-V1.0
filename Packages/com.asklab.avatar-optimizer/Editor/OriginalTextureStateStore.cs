using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace ASK.Lab.AvatarOptimizer
{
    [Serializable]
    internal sealed class OriginalTextureStateEntry
    {
        public string guid;
        public string assetPath;
        public int originalMaxTextureSize;
        public int sourceWidth;
        public int sourceHeight;
        public string firstSeenAt;
    }

    /// <summary>
    /// Keeps each texture's highest non-upscaled import limit in the Unity project's
    /// ProjectSettings folder. This survives tool updates and editor restarts.
    /// Texture source files are not modified by this tool; only importer settings change.
    /// </summary>
    [FilePath("ProjectSettings/ASKLabAvatarOptimizerOriginalTextures.asset", FilePathAttribute.Location.ProjectFolder)]
    internal sealed class OriginalTextureStateStore : ScriptableSingleton<OriginalTextureStateStore>
    {
        [SerializeField] private List<OriginalTextureStateEntry> entries = new List<OriginalTextureStateEntry>();

        internal static OriginalTextureStateEntry GetOrCreate(string assetPath, TextureImporter importer)
        {
            if (string.IsNullOrEmpty(assetPath) || importer == null) return null;

            string guid = AssetDatabase.AssetPathToGUID(assetPath);
            if (string.IsNullOrEmpty(guid)) guid = assetPath;

            int width = 0;
            int height = 0;
            try { importer.GetSourceTextureWidthAndHeight(out width, out height); }
            catch { /* Fall back to the import setting when source dimensions cannot be queried. */ }

            int sourceDimension = Mathf.Max(width, height);
            int sourceLimit = ToSupportedLimit(sourceDimension);
            if (sourceLimit <= 0) sourceLimit = importer.maxTextureSize;

            OriginalTextureStateEntry entry = instance.entries.FirstOrDefault(e => e != null && e.guid == guid);
            if (entry == null)
            {
                // The original source dimensions remain available even after Max Size is lowered.
                int baseline = Mathf.Max(sourceLimit, importer.maxTextureSize);
                if (baseline <= 0) baseline = importer.maxTextureSize;

                entry = new OriginalTextureStateEntry
                {
                    guid = guid,
                    assetPath = assetPath,
                    originalMaxTextureSize = baseline,
                    sourceWidth = width,
                    sourceHeight = height,
                    firstSeenAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")
                };
                instance.entries.Add(entry);
                instance.Save(true);
            }
            else
            {
                entry.assetPath = assetPath;
                // Source dimensions can change when the user replaces the image at the same path.
                // Keep the original baseline, but refresh the dimensions used for the hard cap.
                if (entry.sourceWidth != width || entry.sourceHeight != height)
                {
                    entry.sourceWidth = width;
                    entry.sourceHeight = height;
                    instance.Save(true);
                }
            }

            return entry;
        }

        internal static int GetMaxAvailableSize(string assetPath, TextureImporter importer)
        {
            OriginalTextureStateEntry entry = GetOrCreate(assetPath, importer);
            if (entry == null) return importer != null ? importer.maxTextureSize : 0;
            int sourceLimit = ToSupportedLimit(Mathf.Max(entry.sourceWidth, entry.sourceHeight));
            return Mathf.Max(sourceLimit, Mathf.Max(entry.originalMaxTextureSize, importer.maxTextureSize));
        }

        internal static int GetOriginalMaxSize(string assetPath, TextureImporter importer)
        {
            OriginalTextureStateEntry entry = GetOrCreate(assetPath, importer);
            if (entry == null) return importer != null ? importer.maxTextureSize : 0;
            int maxAvailable = GetMaxAvailableSize(assetPath, importer);
            return Mathf.Min(entry.originalMaxTextureSize, maxAvailable);
        }

        private static int ToSupportedLimit(int sourceDimension)
        {
            if (sourceDimension <= 0) return 0;
            int[] supported = { 32, 64, 128, 256, 512, 1024, 2048, 4096, 8192, 16384 };
            for (int i = 0; i < supported.Length; i++)
                if (supported[i] >= sourceDimension) return supported[i];
            return supported[supported.Length - 1];
        }


    }
}
