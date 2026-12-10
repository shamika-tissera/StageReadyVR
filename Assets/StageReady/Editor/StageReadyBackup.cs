// Stage Ready - project backup.
// Zips Assets, Packages and ProjectSettings into "<ProjectName>_backup_<date>.zip" next to the project folder.
using System;
using System.IO;
using System.IO.Compression;
using UnityEditor;
using UnityEngine;

namespace StageReady.EditorTools
{
    public static class StageReadyBackup
    {
        [MenuItem("Stage Ready/Back Up Project (zip)", priority = 100)]
        static void MenuBackup() => Debug.Log(MakeBackup());

        /// <param name="excludeStageReady">Skip Assets/StageReady (used for the very first, pre-change backup).</param>
        public static string MakeBackup(bool excludeStageReady = false)
        {
            string root = Directory.GetParent(Application.dataPath).FullName;
            string parent = Directory.GetParent(root).FullName;
            string name = new DirectoryInfo(root).Name;
            string zipPath = Path.Combine(parent, $"{name}_backup_{DateTime.Now:yyyy-MM-dd_HHmm}.zip");
            if (File.Exists(zipPath)) File.Delete(zipPath);

            int count = 0;
            long bytes = 0;
            using (var fs = new FileStream(zipPath, FileMode.Create))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                foreach (string folder in new[] { "Assets", "Packages", "ProjectSettings" })
                {
                    string dir = Path.Combine(root, folder);
                    if (!Directory.Exists(dir)) continue;
                    foreach (string file in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                    {
                        string rel = file.Substring(root.Length + 1).Replace('\\', '/');
                        if (excludeStageReady && rel.StartsWith("Assets/StageReady")) continue;
                        var entry = zip.CreateEntry(rel, System.IO.Compression.CompressionLevel.Optimal);
                        using (var src = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                        using (var dst = entry.Open())
                        {
                            src.CopyTo(dst);
                            bytes += src.Length;
                        }
                        count++;
                    }
                }
            }
            return $"Backup written: {zipPath} ({count} files, {bytes / (1024f * 1024f):0.0} MB uncompressed)";
        }

        // Used by the bridge for the first backup, before any Stage Ready content exists.
        public static string MakePristineBackup() => MakeBackup(true);
    }
}
